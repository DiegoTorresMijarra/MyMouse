using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyMouse.Api;

namespace MyMouse.Cli;

/// <summary>
/// <c>mymouse mcp</c> (docs/spec-v8-plugins-aiverse.md §10): un servidor MCP por la entrada y la salida estándar, para que un agente
/// (Claude Code, Codex…) avise, mire el estado y lance acciones de MyMouse. Por dentro usa la API por la tubería, como el resto del CLI.
/// <para>
/// Habla las dos épocas de MCP: la actual (2026-07-28), sin estado, en la que cada petición trae su versión en <c>_meta</c> y existe
/// <c>server/discover</c>; y la anterior (2025-11-25 y antes), que empieza con <c>initialize</c>. Un mensaje por línea, sin saltos dentro.
/// </para>
/// <para>
/// La conexión con MyMouse se abre con la primera herramienta y se reabre si MyMouse se cierra; si no está abierta, la herramienta lo
/// dice como error (<c>isError</c>) para que el agente se lo cuente al usuario. Pide solo <c>notify</c> y <c>actions</c>; el ratón y el
/// teclado (<c>input</c>) solo con <c>--allow-input</c>.
/// </para>
/// </summary>
internal sealed class McpServer(
    TextReader input,
    TextWriter output,
    TextWriter log,
    Func<CancellationToken, Task<Stream>> connect,
    string version,
    bool allowInput)
{
    public const string ModernVersion = "2026-07-28";

    /// <summary>Las versiones con <c>initialize</c> que se aceptan; si el cliente pide otra, se le ofrece la primera.</summary>
    public static readonly string[] LegacyVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    public const int UnsupportedProtocolVersion = -32022;

    private const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    private const string ClientInfoKey = "io.modelcontextprotocol/clientInfo";
    private const string ServerInfoKey = "io.modelcontextprotocol/serverInfo";

    private const string Instructions =
        "MyMouse turns the user's Android phone into the trackpad and keyboard of this Windows PC. Use these tools to tell the user " +
        "something with a Windows notification (for example when a long task finishes), to check MyMouse's status, and to run " +
        "MyMouse actions: the same ones the user triggers by drawing a shape on the phone or pressing a panel button. Call list_actions " +
        "before run_action. If a tool says MyMouse is not running, ask the user to open it.";

    private CliConnection? _connection;
    private string _agent = "agent";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        await log.WriteLineAsync($"mymouse mcp {version}: MCP server on stdio{(allowInput ? " (with --allow-input)" : "")}").ConfigureAwait(false);
        try
        {
            while (await input.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var reply = await HandleLineAsync(line, ct).ConfigureAwait(false);
                if (reply is null) continue;
                // Un mensaje por línea y nada más en la salida: "\n" y no WriteLine, que en Windows pondría "\r\n".
                await output.WriteAsync(reply.ToJsonString() + "\n").ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            await CloseAsync().ConfigureAwait(false);
        }
        return CliExit.Ok; // el agente cerró la entrada: se acabó la sesión
    }

    /// <summary>Un mensaje del cliente → la respuesta, o <c>null</c> si era una notificación o una respuesta.</summary>
    internal async Task<JsonObject?> HandleLineAsync(string line, CancellationToken ct)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return Error(null, RpcErrorCodes.ParseError, "Parse error");
        }
        if (node is not JsonObject message || (string?)message["jsonrpc"] != "2.0")
            return Error(null, RpcErrorCodes.InvalidRequest, "Invalid request: one JSON-RPC 2.0 object per line");

        var id = message["id"]?.DeepClone();
        if (message.ContainsKey("result") || message.ContainsKey("error")) return null; // una respuesta del cliente: no le pedimos nada
        if (message["method"] is not JsonValue mv || !mv.TryGetValue<string>(out var method))
            return Error(id, RpcErrorCodes.InvalidRequest, "Invalid request: method is required");
        if (id is null) return null; // notificaciones (notifications/initialized, cancelled…): nada que contestar

        var parameters = message["params"] as JsonObject ?? [];
        var meta = parameters["_meta"] as JsonObject;
        var requested = meta?[VersionKey] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (meta?[ClientInfoKey]?["name"] is JsonValue n && n.TryGetValue<string>(out var agent)) _agent = agent;

        // La época actual: la versión va en cada petición. server/discover es siempre de esta época.
        var modern = requested is not null || method == "server/discover";
        if (requested is not null && requested != ModernVersion)
        {
            return Error(id, UnsupportedProtocolVersion, "Unsupported protocol version", new JsonObject
            {
                ["supported"] = new JsonArray(ModernVersion, LegacyVersions[0]),
                ["requested"] = requested,
            });
        }

        JsonObject result;
        try
        {
            result = method switch
            {
                "server/discover" => Discover(),
                "initialize" when !modern => Initialize(parameters),
                "ping" => [],
                "tools/list" => new JsonObject { ["tools"] = Tools() },
                "tools/call" => await CallToolAsync(parameters, ct).ConfigureAwait(false),
                _ => throw new McpError(RpcErrorCodes.MethodNotFound, $"Method not found: {method}"),
            };
        }
        catch (McpError e)
        {
            return Error(id, e.Code, e.Message);
        }

        if (modern)
        {
            result["resultType"] = "complete";
            var resultMeta = result["_meta"] as JsonObject ?? [];
            resultMeta[ServerInfoKey] = ServerInfo();
            result["_meta"] = resultMeta;
            if (method == "tools/list")
            {
                result["ttlMs"] = 3_600_000; // las herramientas solo cambian con --allow-input, al arrancar
                result["cacheScope"] = "private";
            }
        }
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    }

    private JsonObject Discover() => new()
    {
        ["supportedVersions"] = new JsonArray([ModernVersion, .. LegacyVersions.Select(x => (JsonNode)x)]),
        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
        ["instructions"] = Instructions,
        ["ttlMs"] = 3_600_000,
        ["cacheScope"] = "private",
    };

    private JsonObject Initialize(JsonObject parameters)
    {
        var asked = (string?)parameters["protocolVersion"];
        if ((string?)parameters["clientInfo"]?["name"] is { Length: > 0 } agent) _agent = agent;
        return new JsonObject
        {
            ["protocolVersion"] = asked is not null && LegacyVersions.Contains(asked) ? asked : LegacyVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = ServerInfo(),
            ["instructions"] = Instructions,
        };
    }

    private JsonObject ServerInfo() => new() { ["name"] = "mymouse", ["title"] = "MyMouse", ["version"] = version };

    // --- Herramientas -------------------------------------------------------------------------------------------------------------

    private sealed record Tool(string Name, string Title, string Description, JsonObject Properties, string[] Required, bool ReadOnly,
        bool Input = false);

    private static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

    private static readonly Tool[] All =
    [
        new("notify", "Notify the user", "Show a Windows notification on the user's PC. Use it to tell the user that something finished or needs them.",
            new JsonObject { ["text"] = Str("What to tell the user (short)."), ["title"] = Str("Optional title.") }, ["text"], ReadOnly: false),
        new("status", "MyMouse status", "MyMouse's version, whether the phone is connected (and how), the mode (trackpad or keyboard) and whether it is paused.",
            [], [], ReadOnly: true),
        new("list_actions", "List MyMouse actions", "The actions run_action can run: shapes (shape:<shape>), panel buttons (panel:<n>), MyMouse's own (mymouse:pause, mymouse:lock, mymouse:keyboard) and plugin actions (plugin:<id>/<action>), each with what it does.",
            [], [], ReadOnly: true),
        new("run_action", "Run a MyMouse action", "Run one of the actions from list_actions, as if the user drew that shape or pressed that button. It can press shortcuts or open apps on the PC.",
            new JsonObject { ["id"] = Str("The action id from list_actions, such as shape:circle.") }, ["id"], ReadOnly: false),
        new("send_to_plugin", "Send to a MyMouse plugin", "Send a message to the service of an installed MyMouse plugin (it gets plugin.message {from, topic, data}).",
            new JsonObject
            {
                ["plugin"] = Str("The plugin id."),
                ["topic"] = Str("What the message is about; the plugin decides which topics it understands."),
                ["data"] = new JsonObject { ["description"] = "Optional JSON data for the plugin." },
            }, ["plugin", "topic"], ReadOnly: false),
        new("press_keys", "Press keys on the PC", "Press a keyboard shortcut on the PC, such as ctrl+shift+t, or several separated by commas.",
            new JsonObject { ["keys"] = Str("The shortcut: modifiers and a key joined by +, such as ctrl+c or win+d.") }, ["keys"], ReadOnly: false, Input: true),
        new("type_text", "Type text on the PC", "Type a text on the PC, in whatever window has the focus.",
            new JsonObject { ["text"] = Str("The text to type.") }, ["text"], ReadOnly: false, Input: true),
        new("click", "Click the mouse", "Click a mouse button where the pointer is.",
            new JsonObject
            {
                ["button"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("left", "right", "middle"), ["description"] = "Which button (left by default)." },
                ["double"] = new JsonObject { ["type"] = "boolean", ["description"] = "Double click." },
            }, [], ReadOnly: false, Input: true),
        new("move_mouse", "Move the mouse", "Move the mouse pointer by a number of pixels from where it is.",
            new JsonObject
            {
                ["dx"] = new JsonObject { ["type"] = "integer", ["description"] = "Pixels to the right (negative: to the left)." },
                ["dy"] = new JsonObject { ["type"] = "integer", ["description"] = "Pixels down (negative: up)." },
            }, ["dx", "dy"], ReadOnly: false, Input: true),
        new("scroll", "Scroll", "Turn the mouse wheel where the pointer is.",
            new JsonObject
            {
                ["v"] = new JsonObject { ["type"] = "integer", ["description"] = "Wheel steps up (negative: down)." },
                ["h"] = new JsonObject { ["type"] = "integer", ["description"] = "Wheel steps to the right (negative: to the left)." },
            }, [], ReadOnly: false, Input: true),
    ];

    private IEnumerable<Tool> Offered => All.Where(t => allowInput || !t.Input);

    private JsonArray Tools() => [.. Offered.Select(t => (JsonNode)new JsonObject
    {
        ["name"] = t.Name,
        ["title"] = t.Title,
        ["description"] = t.Description,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = t.Properties.DeepClone(),
            ["required"] = new JsonArray([.. t.Required.Select(r => (JsonNode)r)]),
            ["additionalProperties"] = false,
        },
        ["annotations"] = new JsonObject
        {
            ["title"] = t.Title,
            ["readOnlyHint"] = t.ReadOnly,
            ["destructiveHint"] = false,
            ["idempotentHint"] = t.ReadOnly,
            ["openWorldHint"] = false,
        },
    })];

    private async Task<JsonObject> CallToolAsync(JsonObject parameters, CancellationToken ct)
    {
        var name = (string?)parameters["name"];
        var tool = Offered.FirstOrDefault(t => t.Name == name)
            ?? throw new McpError(RpcErrorCodes.InvalidParams, name is not null && All.Any(t => t.Name == name)
                ? $"Tool '{name}' needs mymouse mcp --allow-input"
                : $"Unknown tool: {name}");
        var args = parameters["arguments"] as JsonObject ?? [];
        foreach (var required in tool.Required)
        {
            if (args[required] is null) return Failure($"Missing argument '{required}'.");
        }

        try
        {
            return tool.Name switch
            {
                "notify" => await NotifyAsync(args, ct).ConfigureAwait(false),
                "status" => await StatusAsync(ct).ConfigureAwait(false),
                "list_actions" => await ListActionsAsync(ct).ConfigureAwait(false),
                "run_action" => await DoAsync("action.run", new JsonObject { ["id"] = Text(args, "id") }, $"Ran {Text(args, "id")}.", ct).ConfigureAwait(false),
                "send_to_plugin" => await DoAsync("plugin.send", new JsonObject
                {
                    ["plugin"] = Text(args, "plugin"),
                    ["topic"] = Text(args, "topic"),
                    ["data"] = args["data"]?.DeepClone(),
                }, $"Sent '{Text(args, "topic")}' to {Text(args, "plugin")}.", ct).ConfigureAwait(false),
                "press_keys" => await DoAsync("input.key", new JsonObject { ["keys"] = Text(args, "keys") }, $"Pressed {Text(args, "keys")}.", ct).ConfigureAwait(false),
                "type_text" => await DoAsync("input.text", new JsonObject { ["text"] = Text(args, "text") }, "Typed the text.", ct).ConfigureAwait(false),
                "click" => await DoAsync("input.click", Copy(args, "button", "double"), "Clicked.", ct).ConfigureAwait(false),
                "move_mouse" => await DoAsync("input.move", Copy(args, "dx", "dy"), "Moved the pointer.", ct).ConfigureAwait(false),
                _ => await DoAsync("input.scroll", Copy(args, "v", "h"), "Scrolled.", ct).ConfigureAwait(false),
            };
        }
        catch (ArgumentException e)
        {
            return Failure(e.Message);
        }
        catch (CliApiException e)
        {
            return Failure(Describe(e));
        }
        catch (MyMouseNotRunningException)
        {
            return Failure("MyMouse is not running on this PC (or it is older than 8.2). Ask the user to open MyMouse and try again.");
        }
    }

    private async Task<JsonObject> NotifyAsync(JsonObject args, CancellationToken ct)
    {
        var parameters = new JsonObject { ["text"] = Text(args, "text") };
        if (args["title"] is not null) parameters["title"] = Text(args, "title");
        return await DoAsync("notify.show", parameters, "Shown on the PC.", ct).ConfigureAwait(false);
    }

    private async Task<JsonObject> StatusAsync(CancellationToken ct)
    {
        var status = await CallAsync("status.get", null, ct).ConfigureAwait(false) as JsonObject ?? [];
        var phone = status["phone"];
        var connected = phone?["connected"] is JsonValue c && c.TryGetValue<bool>(out var b) && b;
        var paused = status["paused"] is JsonValue p && p.TryGetValue<bool>(out var pb) && pb;
        var text = $"MyMouse {(string?)status["mymouse"]?["version"]}. " +
            (connected ? $"Phone connected by {(string?)phone?["transport"] ?? "?"} (app {(string?)phone?["appVersion"] ?? "?"}). " : "Phone not connected. ") +
            $"Mode: {(string?)status["mode"]}." + (paused ? " Paused." : "");
        return Success(text, status);
    }

    private async Task<JsonObject> ListActionsAsync(CancellationToken ct)
    {
        var result = await CallAsync("action.list", null, ct).ConfigureAwait(false) as JsonObject ?? [];
        var actions = result["actions"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var text = actions.Count == 0
            ? "There are no actions: the user has not assigned any shape or panel button."
            : string.Join("\n", actions.Select(a => $"{(string?)a["id"]}: {(string?)a["name"]}"));
        return Success(text, result);
    }

    private async Task<JsonObject> DoAsync(string method, JsonObject parameters, string done, CancellationToken ct)
    {
        await CallAsync(method, parameters, ct).ConfigureAwait(false);
        return Success(done, null);
    }

    private static string Text(JsonObject args, string name) =>
        args[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new ArgumentException($"'{name}' must be a string.");

    private static JsonObject Copy(JsonObject args, params string[] names)
    {
        var copy = new JsonObject();
        foreach (var name in names)
            if (args[name] is { } value) copy[name] = value.DeepClone();
        return copy;
    }

    private static JsonObject Success(string text, JsonObject? structured)
    {
        var result = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) };
        if (structured is not null) result["structuredContent"] = structured.DeepClone();
        return result;
    }

    private static JsonObject Failure(string text) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = true,
    };

    private static string Describe(CliApiException e) => e.DataCode switch
    {
        "not_found" when e.Method == "action.run" => $"{e.Message}. Call list_actions to see the ids.",
        "not_found" or "failed" when e.Method == "plugin.send" => $"{e.Message}. The plugin may not be installed, enabled or running.",
        "paused" => "MyMouse is paused: the user has to resume it first.",
        "phone_not_connected" => "This needs the phone connected to the PC by USB cable.",
        "rate_limited" => "Too many notifications in a row: wait a few seconds.",
        "not_allowed" => $"MyMouse did not allow it: {e.Message}.",
        _ => e.DataCode is null ? e.Message : $"{e.Message} ({e.DataCode}).",
    };

    // --- La conexión con MyMouse --------------------------------------------------------------------------------------------------

    private sealed class MyMouseNotRunningException : Exception;

    private sealed class McpError(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }

    /// <summary>Una llamada a la API. Si MyMouse se cerró desde la anterior, se vuelve a conectar una vez.</summary>
    private async Task<JsonNode?> CallAsync(string method, JsonNode? parameters, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var connection = await ConnectionAsync(ct).ConfigureAwait(false);
            try
            {
                return await connection.CallAsync(method, parameters, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is CliClosedException or IOException && attempt == 0)
            {
                await CloseAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is CliClosedException or IOException)
            {
                await CloseAsync().ConfigureAwait(false);
                throw new MyMouseNotRunningException();
            }
        }
    }

    private async Task<CliConnection> ConnectionAsync(CancellationToken ct)
    {
        if (_connection is not null) return _connection;
        Stream stream;
        try
        {
            stream = await connect(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or IOException or SocketException or UnauthorizedAccessException)
        {
            throw new MyMouseNotRunningException();
        }
        string[] permissions = allowInput ? [ApiPermissions.Notify, ApiPermissions.Actions, ApiPermissions.Input] : [ApiPermissions.Notify, ApiPermissions.Actions];
        var name = $"MyMouse MCP ({_agent})";
        if (name.Length > ApiProtocol.MaxClientNameLength) name = name[..(ApiProtocol.MaxClientNameLength - 1)] + ")";
        try
        {
            _connection = await CliConnection.OpenAsync(stream, version, permissions, null, ct, name).ConfigureAwait(false);
        }
        catch (CliClosedException)
        {
            throw new MyMouseNotRunningException();
        }
        await log.WriteLineAsync(string.Format(CultureInfo.InvariantCulture, "mymouse mcp: connected to MyMouse {0} as \"{1}\"",
            (string?)_connection.Init["mymouse"]?["version"], name)).ConfigureAwait(false);
        return _connection;
    }

    private async Task CloseAsync()
    {
        if (_connection is null) return;
        await _connection.DisposeAsync().ConfigureAwait(false);
        _connection = null;
    }

    private static JsonObject Error(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null) error["data"] = data;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = error };
    }
}
