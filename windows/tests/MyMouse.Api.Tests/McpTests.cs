using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.Cli;

namespace MyMouse.Api.Tests;

/// <summary>
/// <c>mymouse mcp</c> (docs/spec-v8-plugins-aiverse.md §10) contra la MyMouse de prueba de los vectores, por una tubería de verdad:
/// las dos épocas de MCP (2026-07-28 sin estado y 2025-11-25 con <c>initialize</c>), sus herramientas y <c>--allow-input</c>.
/// </summary>
public sealed class McpTests : IAsyncLifetime
{
    private static readonly JsonObject Fixture =
        JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", "fixture.json")))!.AsObject();

    /// <summary>El <c>_meta</c> de la época actual: la versión y quién es el cliente.</summary>
    private static JsonObject Meta(string version = "2026-07-28") => new()
    {
        ["io.modelcontextprotocol/protocolVersion"] = version,
        ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "claude-code", ["version"] = "3.0" },
    };

    /// <summary>Una petición; con <paramref name="modern"/>, con el <c>_meta</c> de la época actual.</summary>
    private static string Req(object id, string method, string parameters = "{}", bool modern = true, string version = "2026-07-28")
    {
        var p = JsonNode.Parse(parameters)!.AsObject();
        if (modern) p["_meta"] = Meta(version);
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonValue.Create(id), ["method"] = method, ["params"] = p }.ToJsonString();
    }

    private readonly CancellationTokenSource _server = new();
    private readonly string _pipe = "mymouse-mcp-test-" + Guid.NewGuid().ToString("N");
    private readonly FixtureBackend _backend = new(Fixture);
    private Task _serverTask = Task.CompletedTask;
    private readonly List<string> _log = [];

    public Task InitializeAsync()
    {
        var time = new FixedTime(DateTimeOffset.FromUnixTimeMilliseconds((long)Fixture["time"]!));
        var userCli = (string)Fixture["userCli"]!;
        var host = new ApiHost(_backend, new ApiEventHub(), new ApiTokens(time), new AppApprovals(null, time), new FakeApprover(_backend, false))
        {
            IsUserCli = path => path == userCli,
            Time = time,
            Plugins = new FixturePlugins(Fixture, _backend),
        };
        host.Log += line =>
        {
            lock (_log) _log.Add(line);
        };
        var server = new ApiPipeServer(host, _pipe) { Identify = _ => new ClientProcess(4321, userCli) };
        _serverTask = Task.Run(() => server.RunAsync(_server.Token));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.CancelAsync();
        await _serverTask;
        _server.Dispose();
    }

    /// <summary>Lo que contesta <c>mymouse mcp</c> a estas líneas, una respuesta por línea (las notificaciones no tienen).</summary>
    private async Task<List<JsonObject>> McpAsync(string[] lines, bool allowInput = false, string? pipe = null)
    {
        var output = new StringWriter();
        var args = allowInput ? new[] { "mcp", "--allow-input" } : ["mcp"];
        var app = new CliApp(output, new StringWriter(), new StringReader(string.Join("\n", lines) + "\n"),
            async c => await ApiPipe.ConnectAsync(pipe ?? _pipe, TimeSpan.FromSeconds(pipe is null ? 10 : 0.2), c), CliTexts.English, "8.2.0");
        Assert.Equal(CliExit.Ok, await app.RunAsync(args, CancellationToken.None));
        var text = output.ToString();
        Assert.DoesNotContain("\r", text); // un mensaje por línea, con "\n"
        return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject())];
    }

    private static string Call(int id, string tool, string arguments = "{}", bool modern = true, string version = "2026-07-28") =>
        Req(id, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(arguments) }.ToJsonString(), modern, version);

    private static string Text(JsonObject reply) => (string)reply["result"]!["content"]![0]!["text"]!;

    [Fact]
    public async Task Discover_dice_las_versiones_y_que_tiene_herramientas()
    {
        var reply = Assert.Single(await McpAsync([Req("d", "server/discover")]));
        var result = reply["result"]!;
        Assert.Equal("d", (string?)reply["id"]);
        Assert.Equal("complete", (string?)result["resultType"]);
        Assert.Equal(["2026-07-28", "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"], result["supportedVersions"]!.AsArray().Select(v => (string?)v));
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("mymouse", (string?)result["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]);
        Assert.Contains("list_actions", (string?)result["instructions"]);
    }

    [Fact]
    public async Task Una_version_desconocida_da_el_error_con_las_que_hay()
    {
        var reply = Assert.Single(await McpAsync([Call(1, "status", version: "1900-01-01")]));
        Assert.Equal(-32022, (int)reply["error"]!["code"]!);
        Assert.Equal(["2026-07-28", "2025-11-25"], reply["error"]!["data"]!["supported"]!.AsArray().Select(v => (string?)v));
        Assert.Equal("1900-01-01", (string?)reply["error"]!["data"]!["requested"]);
        Assert.Empty(_backend.TakeCalls());
    }

    [Fact]
    public async Task Con_initialize_habla_la_version_anterior()
    {
        var replies = await McpAsync([
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"codex","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""",
            """{"jsonrpc":"2.0","id":3,"method":"ping"}""",
            Call(4, "notify", """{"text":"Tests en verde","title":"CI"}""", modern: false),
        ]);
        Assert.Equal(4, replies.Count);
        var init = replies[0]["result"]!;
        Assert.Equal("2025-06-18", (string?)init["protocolVersion"]);
        Assert.Equal("MyMouse", (string?)init["serverInfo"]!["title"]);
        Assert.Equal("8.2.0", (string?)init["serverInfo"]!["version"]);
        Assert.Null(replies[1]["result"]!["resultType"]); // la época anterior no lo tiene
        Assert.Equal(["notify", "status", "list_actions", "run_action", "send_to_plugin"],
            replies[1]["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]));
        Assert.Equal("{}", replies[2]["result"]!.ToJsonString());
        Assert.Equal("Shown on the PC.", Text(replies[3]));
        // MyMouse lo ve con el nombre del agente, en el log y en el aviso.
        Assert.Equal(["notify MyMouse MCP (codex) | CI | Tests en verde"], _backend.TakeCalls());
        lock (_log) Assert.Contains(_log, l => l.Contains("conectado MyMouse MCP (codex)") && l.Contains("permisos: actions, notify"));
    }

    [Fact]
    public async Task Una_version_anterior_desconocida_recibe_la_ultima_que_conoce()
    {
        var reply = Assert.Single(await McpAsync([
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2023-01-01","capabilities":{},"clientInfo":{"name":"x"}}}""",
        ]));
        Assert.Equal("2025-11-25", (string?)reply["result"]!["protocolVersion"]);
    }

    [Fact]
    public async Task Las_herramientas_de_siempre()
    {
        var replies = await McpAsync([
            Req(1, "tools/list"),
            Call(2, "status"),
            Call(3, "list_actions"),
            Call(4, "run_action", """{"id":"shape:circle"}"""),
            Call(5, "send_to_plugin", """{"plugin":"hola","topic":"saludo","data":{"de":"claude"}}"""),
        ]);
        var list = replies[0]["result"]!;
        Assert.Equal("complete", (string?)list["resultType"]);
        Assert.Equal("private", (string?)list["cacheScope"]);
        Assert.True((int)list["ttlMs"]! > 0);
        var tools = list["tools"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(["notify", "status", "list_actions", "run_action", "send_to_plugin"], tools.Select(t => (string?)t["name"]));
        Assert.All(tools, t => Assert.Equal("object", (string?)t["inputSchema"]!["type"]));
        Assert.True((bool)tools[1]["annotations"]!["readOnlyHint"]!);
        Assert.Equal(["id"], tools[3]["inputSchema"]!["required"]!.AsArray().Select(r => (string?)r));

        Assert.Equal("MyMouse 8.0.0. Phone connected by usb (app 8.0.0). Mode: trackpad.", Text(replies[1]));
        Assert.Equal("trackpad", (string?)replies[1]["result"]!["structuredContent"]!["mode"]);
        Assert.Contains("shape:circle: Círculo: Abrir el navegador", Text(replies[2]));
        Assert.Equal(3, replies[2]["result"]!["structuredContent"]!["actions"]!.AsArray().Count);
        Assert.Equal("Ran shape:circle.", Text(replies[3]));
        Assert.Equal("Sent 'saludo' to hola.", Text(replies[4]));
        Assert.All(replies.Skip(1), r => Assert.Null(r["result"]!["isError"]));
        Assert.Equal(["run shape:circle | MyMouse MCP (claude-code)", "send hola | MyMouse MCP (claude-code) | saludo | {\"de\":\"claude\"}"],
            _backend.TakeCalls());
    }

    [Fact]
    public async Task Los_errores_de_MyMouse_van_dentro_del_resultado_para_el_agente()
    {
        var replies = await McpAsync([
            Call(1, "run_action", """{"id":"shape:nope"}"""),
            Call(2, "run_action", "{}"),
            Call(3, "notify", """{"text":42}"""),
            Call(4, "press_keys", """{"keys":"ctrl+c"}"""),
            Call(5, "nope"),
            Req(6, "resources/list"),
            "esto no es json",
        ]);
        Assert.True((bool)replies[0]["result"]!["isError"]!);
        Assert.Contains("list_actions", Text(replies[0]));
        Assert.Equal("Missing argument 'id'.", Text(replies[1]));
        Assert.Equal("'text' must be a string.", Text(replies[2]));
        // Sin --allow-input no hay ratón ni teclado: ni en la lista ni al llamarlas.
        Assert.Equal(-32602, (int)replies[3]["error"]!["code"]!);
        Assert.Contains("--allow-input", (string?)replies[3]["error"]!["message"]);
        Assert.Equal(-32602, (int)replies[4]["error"]!["code"]!);
        Assert.Equal(-32601, (int)replies[5]["error"]!["code"]!);
        Assert.Equal(-32700, (int)replies[6]["error"]!["code"]!);
        Assert.Empty(_backend.TakeCalls());
    }

    [Fact]
    public async Task Con_allow_input_tambien_raton_y_teclado()
    {
        var replies = await McpAsync([
            Req(1, "tools/list"),
            Call(2, "press_keys", """{"keys":"ctrl+shift+t"}"""),
            Call(3, "type_text", """{"text":"hola"}"""),
            Call(4, "click", """{"button":"right"}"""),
            Call(5, "move_mouse", """{"dx":10,"dy":-5}"""),
            Call(6, "scroll", """{"v":-2}"""),
        ], allowInput: true);
        Assert.Equal(["notify", "status", "list_actions", "run_action", "send_to_plugin", "press_keys", "type_text", "click", "move_mouse", "scroll"],
            replies[0]["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]));
        Assert.All(replies.Skip(1), r => Assert.Null(r["result"]!["isError"]));
        Assert.Equal(["key ctrl+shift+t", "text hola", "click right 1", "move 10 -5", "scroll -2 0"], _backend.TakeCalls());
        lock (_log) Assert.Contains(_log, l => l.Contains("conectado MyMouse MCP (claude-code)") && l.Contains("input"));
    }

    [Fact]
    public async Task Sin_MyMouse_abierta_lo_dice_al_agente_y_sigue()
    {
        var replies = await McpAsync([
            Req(1, "tools/list"),
            Call(2, "notify", """{"text":"hola"}"""),
        ], pipe: "mymouse-no-existe-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(5, replies[0]["result"]!["tools"]!.AsArray().Count);
        Assert.True((bool)replies[1]["result"]!["isError"]!);
        Assert.Contains("MyMouse is not running", Text(replies[1]));
    }
}
