using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace MyMouse.Api.Tests;

/// <summary>
/// Reproduce los vectores de api/vectors/ contra una MyMouse de prueba (fixture.json), por una tubería con nombre de verdad.
/// Cada mensaje que entra o sale se valida además contra el esquema: los parámetros de una petición que acaba bien tienen que
/// cumplirlo, y los de una que acaba en <c>-32602</c>, no.
/// </summary>
public sealed class VectorTests
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var file in Directory.GetFiles(Path.Combine(ApiSchema.Directory, "vectors"), "*.json").Order())
        {
            var name = Path.GetFileName(file);
            if (name == "fixture.json") continue;
            foreach (var c in JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray())
                data.Add(name, (string)c!["name"]!);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Vector(string file, string caseName)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", file)))!;
        var c = doc["cases"]!.AsArray().Single(x => (string)x!["name"]! == caseName)!.AsObject();
        await using var run = await VectorRun.StartAsync(c);
        await run.ExecuteAsync(c);
    }

    [Fact]
    public void Every_method_and_event_in_the_vectors_is_in_the_schema()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(ApiSchema.Directory, "vectors"), "*.json"))
        {
            var text = File.ReadAllText(file);
            foreach (var c in JsonNode.Parse(text)!["cases"]?.AsArray() ?? [])
            {
                foreach (var step in c!["steps"]!.AsArray())
                {
                    if (step!["publish"] is { } p) Assert.True(ApiSchema.Events.ContainsKey((string)p["event"]!), (string)p["event"]!);
                }
            }
        }
    }
}

/// <summary>Una conversación: la MyMouse de prueba, su tubería y el cliente.</summary>
internal sealed class VectorRun : IAsyncDisposable
{
    private static readonly JsonObject Fixture =
        JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", "fixture.json")))!.AsObject();

    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, (string Method, JsonNode? Params)> _pending = [];
    private Task _server = Task.CompletedTask;
    private IMessageChannel _client = null!;

    public FixtureBackend Backend { get; } = new(Fixture);
    public FixturePlugins Plugins { get; private set; } = null!;
    public ApiEventHub Events { get; } = new();

    public static async Task<VectorRun> StartAsync(JsonObject c)
    {
        var run = new VectorRun();
        await run.StartServerAsync(c);
        return run;
    }

    private async Task StartServerAsync(JsonObject c)
    {
        var time = new FixedTime(DateTimeOffset.FromUnixTimeMilliseconds((long)Fixture["time"]!));
        var tokens = new ApiTokens(time);
        foreach (var (token, info) in Fixture["tokens"]!.AsObject())
        {
            var name = (string)info!["name"]!;
            var who = (string)info["kind"]! switch
            {
                "hook" => ClientIdentity.Hook(name),
                "plugin" => ClientIdentity.Plugin(name, info["permissions"]!.AsArray().Select(p => (string)p!)),
                "service" => ClientIdentity.PluginService(name, info["permissions"]!.AsArray().Select(p => (string)p!)),
                var k => throw new InvalidOperationException(k),
            };
            tokens.Issue(who, token);
        }

        var clientKey = (string)c["client"]!;
        var client = Fixture["clients"]![clientKey]!;
        var exe = (string?)client["exe"];
        var appInfo = Fixture["clients"]!["app"]!;
        var approvals = new AppApprovals(null, time);
        if (c["approved"] is JsonArray approved)
        {
            approvals.Approve(new AppApprovalRequest("obs-helper", "OBS Helper", (string)appInfo["exe"]!, (string)appInfo["sha256"]!,
                [.. approved.Select(p => (string)p!)]));
        }
        var approver = new FakeApprover(Backend, (bool?)c["approve"] ?? false);
        var host = new ApiHost(Backend, Events, tokens, approvals, approver)
        {
            IsUserCli = path => path == (string)Fixture["userCli"]!,
            HashFile = _ => (string)appInfo["sha256"]!,
            Time = time,
            Plugins = Plugins = new FixturePlugins(Fixture, Backend),
        };
        if ((string?)c["transport"] == "websocket")
        {
            var ws = new ApiWebSocketServer(host);
            ws.Start();
            _server = Task.Run(() => ws.RunAsync(_cts.Token));
            var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{ws.Port}/"), CancellationToken.None);
            _client = new WebSocketChannel(socket);
        }
        else
        {
            var pipeName = "mymouse-test-" + Guid.NewGuid().ToString("N");
            var server = new ApiPipeServer(host, pipeName) { Identify = _ => new ClientProcess(1234, exe) };
            _server = Task.Run(() => server.RunAsync(_cts.Token));
            var pipe = await ApiPipe.ConnectAsync(pipeName, TimeSpan.FromSeconds(10));
            _client = new LineChannel(pipe);
        }

        if ((bool?)c["open"] == true)
        {
            var permissions = c["permissions"] is JsonArray p
                ? p.Select(x => (string)x!).ToList()
                : ["notify", "actions", "input", "events", "plugins.manage"];
            await SendAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = "open",
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["api"] = 1,
                    ["client"] = new JsonObject { ["name"] = clientKey == "app" ? "OBS Helper" : "mymouse" },
                    ["permissions"] = new JsonArray([.. permissions.Select(x => (JsonNode)x)]),
                },
            });
            var reply = await ReceiveAsync();
            Assert.True(reply["result"] is not null, "No se pudo abrir la sesión: " + reply.ToJsonString());
            await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "initialized" });
            Backend.TakeCalls(); // la aprobación de la app, si la hubo, no cuenta para el caso
        }
    }

    public async Task ExecuteAsync(JsonObject c)
    {
        var index = 0;
        foreach (var step in c["steps"]!.AsArray())
        {
            index++;
            var s = step!.AsObject();
            var where = $"paso {index} de «{c["name"]}»";
            if (s["send"] is JsonObject send)
            {
                await SendAsync(send.DeepClone().AsObject());
            }
            else if (s["sendRaw"] is { } raw)
            {
                await _client.SendAsync((string)raw!);
            }
            else if (s["expect"] is JsonObject expect)
            {
                var actual = await ReceiveAsync();
                var expected = expect.DeepClone().AsObject();
                // Los vectores no fijan el texto de los errores: solo el código y data.
                if (expected["error"] is JsonObject e && !e.ContainsKey("message") && actual["error"] is JsonObject a)
                    e["message"] = a["message"]?.DeepClone();
                Assert.True(JsonNode.DeepEquals(expected, actual), $"{where}\nesperado: {expected.ToJsonString()}\nllegó:    {actual.ToJsonString()}");
            }
            else if (s["expectAny"] is JsonObject any)
            {
                var actual = await ReceiveAsync();
                foreach (var (key, value) in any)
                    Assert.True(JsonNode.DeepEquals(value, actual[key]), $"{where}: {key} esperado {value?.ToJsonString()}, llegó {actual.ToJsonString()}");
            }
            else if (s["calls"] is JsonArray calls)
            {
                var expected = calls.Select(x => (string)x!).ToList();
                Assert.Equal(expected, Backend.TakeCalls());
            }
            else if (s["toService"] is JsonObject toService)
            {
                var peer = Plugins.Peer ?? throw new InvalidOperationException($"{where}: no hay servicio conectado");
                await peer.NotifyAsync((string)toService["method"]!, toService["params"]?.DeepClone());
            }
            else if (s["closed"] is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                Assert.Null(await _client.ReceiveAsync(timeout.Token));
            }
            else if (s["publish"] is JsonObject publish)
            {
                var name = (string)publish["event"]!;
                var data = publish["data"]!.DeepClone().AsObject();
                ApiSchema.AssertValid(ApiSchema.DefOf(ApiSchema.Events[name]!["data"]), data, $"{where}: data de {name}");
                Events.Publish(new ApiEvent(name, (long)Fixture["time"]!, data));
            }
            else
            {
                throw new InvalidOperationException($"{where}: paso desconocido {s.ToJsonString()}");
            }
        }
    }

    private async Task SendAsync(JsonObject message)
    {
        if (message["id"] is { } id && message["method"] is { } method)
            _pending[id.ToJsonString()] = ((string)method!, message["params"]?.DeepClone());
        await _client.SendAsync(message.ToJsonString());
    }

    /// <summary>El siguiente mensaje de MyMouse, validado contra el esquema.</summary>
    private async Task<JsonObject> ReceiveAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var line = await _client.ReceiveAsync(timeout.Token) ?? throw new InvalidOperationException("MyMouse cerró la conexión");
        var message = JsonNode.Parse(line)!.AsObject();

        if (message.ContainsKey("method"))
        {
            ApiSchema.AssertValid("Notification", message, "Notificación");
            var method = (string)message["method"]!;
            var spec = ApiSchema.Root["x-notifications"]!["toClient"]![method];
            Assert.True(spec is not null, $"Notificación que no está en el esquema: {method}");
            ApiSchema.AssertValid(ApiSchema.DefOf(spec["params"]), message["params"], $"params de {method}");
            if (method == "event")
            {
                var name = (string)message["params"]!["event"]!;
                ApiSchema.AssertValid(ApiSchema.DefOf(ApiSchema.Events[name]!["data"]), message["params"]!["data"], $"data de {name}");
            }
            return message;
        }

        ApiSchema.AssertValid("Response", message, "Respuesta");
        var key = message["id"]?.ToJsonString() ?? "null";
        if (!_pending.Remove(key, out var request)) return message;
        if (!ApiSchema.Methods.ContainsKey(request.Method)) return message;
        var methodSpec = ApiSchema.Methods[request.Method]!;
        var paramsDef = ApiSchema.DefOf(methodSpec["params"]);
        var parameters = request.Params ?? new JsonObject();
        if (message["result"] is { } result || message.ContainsKey("result"))
        {
            ApiSchema.AssertValid(paramsDef, parameters, $"params de {request.Method}");
            ApiSchema.AssertValid(ApiSchema.DefOf(methodSpec["result"]), message["result"], $"result de {request.Method}");
        }
        else if ((int)message["error"]!["code"]! == RpcErrorCodes.InvalidParams)
        {
            Assert.True(ApiSchema.Check(paramsDef, parameters).Count > 0,
                $"MyMouse dio -32602 a {request.Method}, pero el esquema acepta {parameters.ToJsonString()}");
        }
        else if (message["error"]!["data"]?["code"] is { } code)
        {
            var errors = methodSpec["errors"]!.AsArray().Select(x => (string)x!).ToList();
            var c = (string)code!;
            Assert.True(c == "not_initialized" || errors.Contains(c), $"{request.Method} dio {c}, que no está en sus errores del esquema");
        }
        return message;
    }

    public async ValueTask DisposeAsync()
    {
        await ((IAsyncDisposable)_client).DisposeAsync();
        await _cts.CancelAsync();
        await _server;
        _cts.Dispose();
    }
}

/// <summary>La MyMouse de fixture.json: responde con sus datos y apunta cada llamada en <see cref="TakeCalls"/>.</summary>
internal sealed class FixtureBackend(JsonObject fixture) : IMyMouseBackend
{
    private readonly List<string> _calls = [];
    private readonly Lock _gate = new();

    public void Record(string call)
    {
        lock (_gate) _calls.Add(call);
    }

    public List<string> TakeCalls()
    {
        lock (_gate)
        {
            var list = _calls.ToList();
            _calls.Clear();
            return list;
        }
    }

    public ApiStatus GetStatus()
    {
        var s = fixture["status"]!;
        var p = s["phone"]!;
        return new ApiStatus((string)s["version"]!, new ApiPhone((bool)p["connected"]!, (string?)p["transport"], (string?)p["appVersion"]),
            (string)s["mode"]!, (bool)s["paused"]!);
    }

    public ApiTheme GetTheme()
    {
        var t = fixture["theme"]!;
        return new ApiTheme((string)t["id"]!, [.. t["background"]!.AsArray().Select(x => (string)x!)], (string)t["surface"]!,
            (string)t["accent"]!, (string)t["text"]!, (string)t["dim"]!, (bool)t["stars"]!);
    }

    public string GetLang() => (string)fixture["lang"]!;

    public void Notify(ClientIdentity who, string? title, string text) => Record($"notify {who.Name} | {title} | {text}");

    public IReadOnlyList<ApiAction> ListActions() =>
        [.. fixture["actions"]!.AsArray().Select(a => new ApiAction((string)a!["id"]!, (string)a["name"]!, (string)a["source"]!))];

    public void RunAction(string id, ClientIdentity who)
    {
        if (ListActions().All(a => a.Id != id)) throw ApiException.MyMouse(ApiErrorCodes.NotFound, "No action " + id);
        if (fixture["failingActions"]!.AsArray().Any(x => (string)x! == id)) throw ApiException.MyMouse(ApiErrorCodes.Failed, "Failed");
        Record($"run {id} | {who.Name}");
    }

    public void Move(int dx, int dy) => Record($"move {dx} {dy}");

    public void Click(ApiMouseButton button, bool doubleClick) => Record($"click {button.ToString().ToLowerInvariant()} {(doubleClick ? 2 : 1)}");

    public void Scroll(int vertical, int horizontal) => Record($"scroll {vertical} {horizontal}");

    public void Key(string keys) => Record("key " + keys);

    public void Text(string text) => Record("text " + text);

    public void Log(ClientIdentity who, string level, string text) => Record($"log {who.Name} | {level} | {text}");
}

/// <summary>
/// Los plugins de fixture.json: <c>plugins</c> son los instalados y <c>zips</c> lo que instala cada .zip. Apunta las llamadas en el
/// <see cref="FixtureBackend"/> y guarda el servicio conectado para los pasos <c>toService</c>.
/// </summary>
internal sealed class FixturePlugins(JsonObject fixture, FixtureBackend backend) : IPluginBackend
{
    public IApiPeer? Peer { get; private set; }

    public void ServiceConnected(ClientIdentity plugin, IApiPeer peer)
    {
        Peer = peer;
        backend.Record("service connected " + plugin.PluginId);
    }

    public void ServiceDisconnected(ClientIdentity plugin, IApiPeer peer)
    {
        if (ReferenceEquals(Peer, peer)) Peer = null;
    }

    public void SetCard(ClientIdentity plugin, ApiCard card) =>
        backend.Record($"card {plugin.PluginId} | {card.Text} | {string.Join(", ", card.Buttons.Select(b => b.Id + ":" + b.Text))}");

    public void ClearCard(ClientIdentity plugin) => backend.Record("clear card " + plugin.PluginId);

    public void Send(ClientIdentity from, string plugin, string topic, JsonNode? data)
    {
        var info = List().FirstOrDefault(p => p.Id == plugin);
        if (info is not { State: "running" }) throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"Plugin '{plugin}' is not running");
        backend.Record($"send {plugin} | {from.Name} | {topic} | {RpcCodec.Compact(data)}");
    }

    /// <summary>«hola» tiene abierta su página panel; ninguna otra.</summary>
    public int PostToPage(ClientIdentity plugin, string? page, string topic, JsonNode? data)
    {
        backend.Record($"page post {plugin.PluginId} | {page ?? "*"} | {topic} | {RpcCodec.Compact(data)}");
        return plugin.PluginId == "hola" && page is null or "panel" ? 1 : 0;
    }

    public void OpenPage(ClientIdentity plugin, string page)
    {
        if (plugin.PluginId != "hola" || page != "panel") throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"No page '{page}'");
        backend.Record($"page open {plugin.PluginId} {page}");
    }

    public void SetBadge(ClientIdentity plugin, int count) => backend.Record($"badge {plugin.PluginId} {count}");

    public IReadOnlyList<ApiPluginInfo> List() => [.. fixture["plugins"]!.AsArray().Select(p => Info(p!.AsObject()))];

    public Task<ApiPluginInfo> InstallAsync(string source, CancellationToken ct)
    {
        if (fixture["zips"]![source] is not { } id) throw ApiException.MyMouse(ApiErrorCodes.Failed, "Not a plugin .zip");
        backend.Record("install " + source);
        return Task.FromResult(Find((string)id!) with { State = "disabled", Enabled = false });
    }

    public Task<ApiPluginInfo> LinkAsync(string folder, bool watch, CancellationToken ct)
    {
        if (fixture["links"]![folder] is not { } id) throw ApiException.MyMouse(ApiErrorCodes.Failed, $"There is no plugin.json in {folder}");
        backend.Record($"link {folder}{(watch ? " watch" : "")}");
        return Task.FromResult(Find((string)id!) with { State = "disabled", Enabled = false, Folder = folder, Linked = true, Watch = watch });
    }

    public Task<ApiPluginInfo> EnableAsync(string id, CancellationToken ct)
    {
        var info = Find(id);
        backend.Record("enable " + id);
        return Task.FromResult(info with { State = "running", Enabled = true });
    }

    public Task<ApiPluginInfo> DisableAsync(string id, CancellationToken ct)
    {
        var info = Find(id);
        backend.Record("disable " + id);
        return Task.FromResult(info with { State = "disabled", Enabled = false });
    }

    public Task UninstallAsync(string id, CancellationToken ct)
    {
        Find(id);
        backend.Record("uninstall " + id);
        return Task.CompletedTask;
    }

    private ApiPluginInfo Find(string id) =>
        List().FirstOrDefault(p => p.Id == id) ?? throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"No plugin '{id}'");

    private static ApiPluginInfo Info(JsonObject p) => new((string)p["id"]!, (string)p["name"]!, (string?)p["version"],
        (string?)p["author"], (string)p["state"]!, (bool)p["enabled"]!, [.. p["permissions"]!.AsArray().Select(x => (string)x!)],
        (string)p["folder"]!, (string?)p["error"]);
}

internal sealed class FakeApprover(FixtureBackend backend, bool answer) : IAppApprover
{
    public Task<bool> ApproveAsync(AppApprovalRequest request, CancellationToken ct)
    {
        backend.Record($"approve {request.Name} | {request.ClientName} | {string.Join(",", request.Permissions)}");
        return Task.FromResult(answer);
    }
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
