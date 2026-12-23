using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyMouse.Api;

/// <summary>El proceso que se conectó: lo da la tubería (en Windows, <c>GetNamedPipeClientProcessId</c>). Null si no se supo.</summary>
public sealed record ClientProcess(int? ProcessId, string? ExePath)
{
    public static ClientProcess Unknown { get; } = new(null, null);
}

/// <summary>Lo que comparten todas las conexiones: MyMouse, los eventos, los tokens y las apps aprobadas.</summary>
public sealed class ApiHost(IMyMouseBackend backend, ApiEventHub events, ApiTokens tokens, AppApprovals approvals, IAppApprover approver)
{
    public IMyMouseBackend Backend { get; } = backend;
    public ApiEventHub Events { get; } = events;
    public ApiTokens Tokens { get; } = tokens;
    public AppApprovals Approvals { get; } = approvals;
    public IAppApprover Approver { get; } = approver;

    /// <summary>¿Es esta ruta el CLI <c>mymouse.exe</c> de la carpeta de MyMouse? Entonces el cliente es el usuario.</summary>
    public Func<string, bool> IsUserCli { get; init; } = _ => false;

    /// <summary>Huella del ejecutable de una app. Se puede cambiar en los tests.</summary>
    public Func<string, string> HashFile { get; init; } = AppApprovals.HashFile;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Los plugins (v8.1). Sin ellos, <c>toolbox.*</c>, <c>plugin.*</c> y <c>page.*</c> responden <c>-32601</c>.</summary>
    public IPluginBackend? Plugins { get; set; }

    /// <summary>Líneas para el log de MyMouse (en español, como el resto del log).</summary>
    public event Action<string>? Log;

    internal void Write(string line) => Log?.Invoke(line);
}

/// <summary>
/// Una conexión a la API (api/README.md): <c>initialize</c>, <c>initialized</c> y después los métodos, cada uno con su permiso.
/// Las peticiones se atienden en orden; los eventos se mandan aparte, entre respuestas.
/// </summary>
public sealed class ApiSession(ApiHost host, IMessageChannel channel, ClientProcess process, ApiTransport transport = ApiTransport.Pipe) : IApiPeer
{
    private enum State { New, Initializing, Ready }

    private State _state;
    private ClientIdentity? _who;
    private HashSet<string> _granted = new(StringComparer.Ordinal);
    private EventSubscription? _subscription;
    private Task? _pump;
    private bool _startPump;
    private readonly Queue<DateTimeOffset> _notifies = new();
    private readonly CancellationTokenSource _close = new();
    private bool _closeAfterReply;
    private bool _serviceRegistered;

    /// <summary>Tiempo que tiene una conexión del WebSocket para terminar <c>initialize</c>/<c>initialized</c> (§7.3).</summary>
    public static readonly TimeSpan ServiceInitializeTimeout = TimeSpan.FromSeconds(10);

    public ApiTransport Transport => transport;

    public ClientIdentity? Identity => _who;

    public IReadOnlyCollection<string> Granted => _granted;

    /// <summary>Atiende la conexión hasta que el cliente la cierra o se cancela.</summary>
    public async Task RunAsync(CancellationToken outer)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(outer, _close.Token);
        var ct = linked.Token;
        if (transport == ApiTransport.WebSocket)
        {
            // Un servicio que no se presenta a tiempo no se queda con la conexión abierta.
            _ = Task.Delay(ServiceInitializeTimeout, host.Time, ct).ContinueWith(_ =>
            {
                if (_state != State.Ready) Close();
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await channel.ReceiveAsync(ct).ConfigureAwait(false);
                }
                catch (LineTooLongException ex)
                {
                    await channel.SendAsync(RpcCodec.Error(null, RpcErrorCodes.InvalidRequest, ex.Message), ct).ConfigureAwait(false);
                    continue;
                }
                if (line is null) break;
                if (line.Length == 0) continue;

                var reply = await HandleAsync(line, ct).ConfigureAwait(false);
                if (reply is not null) await channel.SendAsync(reply, ct).ConfigureAwait(false);
                if (_closeAfterReply) break;
                if (_startPump)
                {
                    _startPump = false;
                    _pump = PumpEventsAsync(_subscription!, ct);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // El cliente se fue o MyMouse se cierra.
        }
        finally
        {
            if (_serviceRegistered) host.Plugins?.ServiceDisconnected(_who!, this);
            _subscription?.Dispose();
            if (_pump is not null)
            {
                try
                {
                    await _pump.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                {
                }
            }
            if (_who is not null) host.Write($"API: se desconectó {_who.Name}");
        }
    }

    /// <summary>Atiende un mensaje y devuelve la respuesta (null para notificaciones y respuestas). Público para los tests de vectores.</summary>
    public async Task<string?> HandleAsync(string line, CancellationToken ct = default)
    {
        RpcIncoming message;
        try
        {
            message = RpcCodec.Decode(line);
        }
        catch (RpcFormatException ex)
        {
            return RpcCodec.Error(ex.Id, ex.Code, ex.Message);
        }
        if (message is not RpcRequest request) return null; // MyMouse no hace peticiones: una respuesta no se espera

        try
        {
            var result = await DispatchAsync(request, ct).ConfigureAwait(false);
            return request.IsNotification ? null : RpcCodec.Result(request.Id, result);
        }
        catch (ApiException ex)
        {
            return request.IsNotification ? null : RpcCodec.Error(request.Id, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            host.Write($"API: error en {request.Method} de {_who?.Name ?? "?"}: {ex}");
            return request.IsNotification ? null : RpcCodec.Error(request.Id, RpcErrorCodes.InternalError, "Internal error");
        }
    }

    private async Task<JsonNode?> DispatchAsync(RpcRequest request, CancellationToken ct)
    {
        if (request.Method == "initialize")
        {
            if (request.IsNotification) return null;
            if (_state != State.New) throw new ApiException(RpcErrorCodes.InvalidRequest, "Already initialized");
            return await InitializeAsync(Params(request), ct).ConfigureAwait(false);
        }
        if (request.Method == "initialized")
        {
            if (_state == State.Initializing)
            {
                _state = State.Ready;
                if (_who!.IsService && host.Plugins is { } plugins)
                {
                    _serviceRegistered = true;
                    plugins.ServiceConnected(_who, this);
                }
            }
            return null;
        }
        if (_state != State.Ready)
            throw ApiException.MyMouse(ApiErrorCodes.NotInitialized, "Call initialize first, then send initialized");

        var p = Params(request);
        var backend = host.Backend;
        switch (request.Method)
        {
            case "ping":
                return "pong";

            case "status.get":
                return StatusJson(backend.GetStatus());

            case "theme.get":
                return ThemeJson(backend.GetTheme());

            case "lang.get":
                return new JsonObject { ["lang"] = backend.GetLang() };

            case "events.subscribe":
                return Subscribe(p);

            case "events.unsubscribe":
                return Unsubscribe(p);

            case "notify.show":
            {
                Require(ApiPermissions.Notify);
                var title = p.OptionalString("title", ApiProtocol.MaxNotifyTitleLength);
                var text = p.RequiredString("text", ApiProtocol.MaxNotifyTextLength);
                CheckNotifyRate();
                backend.Notify(_who!, title, text);
                return new JsonObject();
            }

            case "action.list":
            {
                Require(ApiPermissions.Actions);
                var list = new JsonArray();
                foreach (var a in backend.ListActions())
                    list.Add(new JsonObject { ["id"] = a.Id, ["name"] = a.Name, ["source"] = a.Source });
                return new JsonObject { ["actions"] = list };
            }

            case "action.run":
                Require(ApiPermissions.Actions);
                backend.RunAction(p.RequiredString("id", 200), _who!);
                return new JsonObject();

            case "input.move":
                Require(ApiPermissions.Input);
                backend.Move(p.RequiredInt("dx", -ApiProtocol.MaxMove, ApiProtocol.MaxMove), p.RequiredInt("dy", -ApiProtocol.MaxMove, ApiProtocol.MaxMove));
                return new JsonObject();

            case "input.click":
            {
                Require(ApiPermissions.Input);
                var button = p.OptionalString("button", 10) switch
                {
                    null or "left" => ApiMouseButton.Left,
                    "right" => ApiMouseButton.Right,
                    "middle" => ApiMouseButton.Middle,
                    _ => throw ApiException.InvalidParams("button: left, right or middle"),
                };
                backend.Click(button, p.OptionalBool("double") ?? false);
                return new JsonObject();
            }

            case "input.scroll":
            {
                Require(ApiPermissions.Input);
                var v = p.OptionalInt("v", -ApiProtocol.MaxScrollSteps, ApiProtocol.MaxScrollSteps);
                var h = p.OptionalInt("h", -ApiProtocol.MaxScrollSteps, ApiProtocol.MaxScrollSteps);
                if (v is null && h is null) throw ApiException.InvalidParams("v or h is required");
                backend.Scroll(v ?? 0, h ?? 0);
                return new JsonObject();
            }

            case "input.key":
                Require(ApiPermissions.Input);
                backend.Key(p.RequiredString("keys", 200));
                return new JsonObject();

            case "input.text":
                Require(ApiPermissions.Input);
                backend.Text(p.RequiredString("text", ApiProtocol.MaxInputTextLength));
                return new JsonObject();

            case "log.write":
            {
                var level = p.OptionalString("level", 10) ?? "info";
                if (level is not ("info" or "warn" or "error")) throw ApiException.InvalidParams("level: info, warn or error");
                backend.Log(_who!, level, p.RequiredString("text", ApiProtocol.MaxLogTextLength));
                return new JsonObject();
            }

            case "app.list":
            {
                Require(ApiPermissions.PluginsManage);
                var apps = new JsonArray();
                foreach (var a in host.Approvals.List())
                {
                    apps.Add(new JsonObject
                    {
                        ["name"] = a.Name,
                        ["path"] = a.Path,
                        ["sha256"] = a.Sha256,
                        ["permissions"] = new JsonArray([.. a.Permissions.Select(x => (JsonNode)x)]),
                        ["approvedAt"] = a.ApprovedAt.ToString("O"),
                    });
                }
                return new JsonObject { ["apps"] = apps };
            }

            case "app.revoke":
            {
                Require(ApiPermissions.PluginsManage);
                var app = p.RequiredString("app", 1000);
                var removed = host.Approvals.Revoke(app);
                if (removed == 0) throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"No approved app '{app}'");
                host.Write($"API: {_who!.Name} quitó la aprobación de {app}");
                return new JsonObject { ["removed"] = removed };
            }

            case "toolbox.setCard":
            case "toolbox.clearCard":
            case "plugin.send":
            case "plugin.list":
            case "plugin.install":
            case "plugin.link":
            case "plugin.enable":
            case "plugin.disable":
            case "plugin.uninstall":
            case "page.post":
            case "page.open":
            case "tray.setBadge":
                if (host.Plugins is not { } plugins) throw MethodNotFound(request.Method);
                return await DispatchPluginAsync(plugins, request.Method, p, ct).ConfigureAwait(false);

            default:
                throw MethodNotFound(request.Method);
        }
    }

    private static ApiException MethodNotFound(string method) => new(RpcErrorCodes.MethodNotFound, $"Method not found: {method}");

    // ---- Plugins (v8.1) ----

    private async Task<JsonNode?> DispatchPluginAsync(IPluginBackend plugins, string method, ParamReader p, CancellationToken ct)
    {
        switch (method)
        {
            case "toolbox.setCard":
            {
                Require(ApiPermissions.Toolbox);
                var text = p.RequiredString("text", ApiCard.MaxText);
                var buttons = new List<ApiCardButton>();
                if (p.Node["buttons"] is { } node)
                {
                    if (node is not JsonArray array || array.Count > ApiCard.MaxButtons)
                        throw ApiException.InvalidParams($"buttons: an array of at most {ApiCard.MaxButtons}");
                    foreach (var item in array)
                    {
                        if (item is not JsonObject o) throw ApiException.InvalidParams("buttons: objects with id and text");
                        var b = new ParamReader(o, "buttons[].");
                        buttons.Add(new ApiCardButton(b.RequiredString("id", ApiCard.MaxButtonId), b.RequiredString("text", ApiCard.MaxButtonText)));
                    }
                }
                plugins.SetCard(_who!, new ApiCard(text, buttons));
                return new JsonObject();
            }

            case "toolbox.clearCard":
                Require(ApiPermissions.Toolbox);
                plugins.ClearCard(_who!);
                return new JsonObject();

            case "plugin.send":
            {
                Require(ApiPermissions.Actions);
                var target = p.RequiredString("plugin", 40);
                var topic = p.RequiredString("topic", ApiProtocol.MaxTopicLength);
                plugins.Send(_who!, target, topic, p.Node["data"]?.DeepClone());
                return new JsonObject();
            }

            case "page.post":
            {
                Require(ApiPermissions.Pages);
                var page = p.OptionalString("page", 40);
                var topic = p.RequiredString("topic", ApiProtocol.MaxTopicLength);
                var delivered = plugins.PostToPage(_who!, page, topic, p.Node["data"]?.DeepClone());
                return new JsonObject { ["delivered"] = delivered };
            }

            case "page.open":
                Require(ApiPermissions.Pages);
                plugins.OpenPage(_who!, p.RequiredString("page", 40));
                return new JsonObject();

            case "tray.setBadge":
                Require(ApiPermissions.Pages);
                plugins.SetBadge(_who!, p.RequiredInt("count", 0, 999));
                return new JsonObject();

            case "plugin.list":
                Require(ApiPermissions.PluginsManage);
                return new JsonObject { ["plugins"] = new JsonArray([.. plugins.List().Select(x => (JsonNode)x.ToJson())]) };

            case "plugin.install":
            {
                Require(ApiPermissions.PluginsManage);
                var info = await plugins.InstallAsync(p.RequiredString("source", 2000), ct).ConfigureAwait(false);
                host.Write($"API: {_who!.Name} instaló el plugin {info.Id}");
                return new JsonObject { ["plugin"] = info.ToJson() };
            }

            case "plugin.link":
            {
                Require(ApiPermissions.PluginsManage);
                var info = await plugins.LinkAsync(p.RequiredString("folder", 2000), p.OptionalBool("watch") ?? false, ct).ConfigureAwait(false);
                host.Write($"API: {_who!.Name} enlazó el plugin {info.Id} desde {info.Folder}");
                return new JsonObject { ["plugin"] = info.ToJson() };
            }

            case "plugin.enable":
                Require(ApiPermissions.PluginsManage);
                return new JsonObject { ["plugin"] = (await plugins.EnableAsync(p.RequiredString("id", 40), ct).ConfigureAwait(false)).ToJson() };

            case "plugin.disable":
                Require(ApiPermissions.PluginsManage);
                return new JsonObject { ["plugin"] = (await plugins.DisableAsync(p.RequiredString("id", 40), ct).ConfigureAwait(false)).ToJson() };

            default: // plugin.uninstall
                Require(ApiPermissions.PluginsManage);
                await plugins.UninstallAsync(p.RequiredString("id", 40), ct).ConfigureAwait(false);
                return new JsonObject();
        }
    }

    // ---- IApiPeer: lo que MyMouse manda al servicio de un plugin ----

    public async Task NotifyAsync(string method, JsonNode? parameters)
    {
        if (_close.IsCancellationRequested) return;
        try
        {
            await channel.SendAsync(RpcCodec.Notification(method, parameters), _close.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    public void Close()
    {
        try
        {
            _close.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ---- initialize ----

    private async Task<JsonNode> InitializeAsync(ParamReader p, CancellationToken ct)
    {
        var api = p.RequiredInt("api", 0, int.MaxValue);
        if (p.Node["client"] is not JsonObject clientNode) throw ApiException.InvalidParams("client: object with name is required");
        var client = new ParamReader(clientNode, "client.");
        var clientName = client.RequiredString("name", ApiProtocol.MaxClientNameLength);
        var clientVersion = client.OptionalString("version", 40);
        var token = p.OptionalString("token", 200);
        var requested = p.OptionalStringArray("permissions", 50, 300) ?? [];

        if (!ApiProtocol.SupportedVersions.Contains(api))
        {
            throw new ApiException(RpcErrorCodes.MyMouse, $"API version {api} is not supported", ApiErrorCodes.UnsupportedApi)
            {
                Extra = new Dictionary<string, object> { ["supported"] = ApiProtocol.SupportedVersions },
            };
        }

        var who = await IdentifyAsync(clientName, token, requested, ct).ConfigureAwait(false);
        _who = who;
        _granted = new HashSet<string>(ApiPermissions.Grant(who, requested), StringComparer.Ordinal);
        _state = State.Initializing;
        host.Write($"API: conectado {who.Name} ({KindText(who.Kind)}{(clientVersion is null ? "" : ", " + clientVersion)}), permisos: {string.Join(", ", _granted.Order(StringComparer.Ordinal))}");

        var backend = host.Backend;
        return new JsonObject
        {
            ["api"] = ApiProtocol.Version,
            ["mymouse"] = new JsonObject { ["version"] = backend.GetStatus().Version },
            ["lang"] = backend.GetLang(),
            ["theme"] = ThemeJson(backend.GetTheme()),
            ["granted"] = new JsonArray([.. _granted.Order(StringComparer.Ordinal).Select(x => (JsonNode)x)]),
        };
    }

    private async Task<ClientIdentity> IdentifyAsync(string clientName, string? token, IReadOnlyList<string> requested, CancellationToken ct)
    {
        if (transport == ApiTransport.WebSocket)
        {
            // Por el WebSocket solo entra el servicio de un plugin, con su token. Si no, se cierra la conexión (§2.3).
            var service = token is null ? null : host.Tokens.Redeem(token);
            if (service is { IsService: true }) return service;
            _closeAfterReply = true;
            throw ApiException.MyMouse(ApiErrorCodes.InvalidToken, "Only plugin services connect here, with the token MyMouse gave them");
        }

        if (token is not null)
        {
            var who = host.Tokens.Redeem(token);
            if (who is null || who.IsService)
                throw ApiException.MyMouse(ApiErrorCodes.InvalidToken, "The token is not valid (unknown, already used or expired)");
            return who;
        }

        if (process.ExePath is { } exe && host.IsUserCli(exe)) return ClientIdentity.User(clientName); // «mymouse», o «MyMouse MCP (agente)»

        if (process.ExePath is not { } path)
            throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "MyMouse could not identify the program that connected");

        string sha;
        try
        {
            sha = host.HashFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "MyMouse could not read the program that connected");
        }

        var asked = requested.Where(r => ApiPermissions.IsKnown(r) && r != ApiPermissions.PluginsManage && !ApiPermissions.PluginOnly.Contains(r))
            .Distinct(StringComparer.Ordinal).ToList();
        var approved = host.Approvals.Find(path, sha, asked);
        if (approved is not null) return ClientIdentity.App(clientName, path, sha, approved.Permissions);

        var request = new AppApprovalRequest(ExeName(path), clientName, path, sha, asked);
        host.Write($"API: {clientName} ({path}) pide permiso: {string.Join(", ", asked)}");
        if (!await host.Approver.ApproveAsync(request, ct).ConfigureAwait(false))
        {
            host.Write($"API: el usuario no dejó entrar a {clientName}");
            throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "The user did not allow this app to use MyMouse");
        }
        var saved = host.Approvals.Approve(request);
        return ClientIdentity.App(clientName, path, sha, saved.Permissions);
    }

    /// <summary>El nombre del ejecutable sin carpeta ni extensión, con rutas de Windows también fuera de Windows.</summary>
    private static string ExeName(string path) => Path.GetFileNameWithoutExtension(path[(path.LastIndexOfAny(['\\', '/']) + 1)..]);

    private static string KindText(ClientKind kind) => kind switch
    {
        ClientKind.User => "usuario",
        ClientKind.Hook => "hook",
        ClientKind.Plugin => "plugin",
        _ => "app",
    };

    // ---- Eventos ----

    private JsonObject Subscribe(ParamReader p)
    {
        var names = p.OptionalStringArray("events", 50, 64) ?? throw ApiException.InvalidParams("events is required");
        if (names.Count == 0) throw ApiException.InvalidParams("events: at least one event");
        foreach (var n in names)
        {
            if (!ApiEventNames.All.TryGetValue(n, out var permission))
                throw ApiException.InvalidParams($"events: unknown event '{n}'");
            if (permission is not null) Require(permission);
        }
        if (_subscription is null)
        {
            _subscription = host.Events.Subscribe();
            _startPump = true;
        }
        _subscription.Add(names);
        return new JsonObject { ["events"] = new JsonArray([.. _subscription.Names.Select(x => (JsonNode)x)]) };
    }

    private JsonObject Unsubscribe(ParamReader p)
    {
        var names = p.OptionalStringArray("events", 50, 64);
        if (_subscription is not null)
        {
            _subscription.Remove(names ?? [.. _subscription.Names]);
        }
        var left = _subscription?.Names ?? [];
        return new JsonObject { ["events"] = new JsonArray([.. left.Select(x => (JsonNode)x)]) };
    }

    private async Task PumpEventsAsync(EventSubscription subscription, CancellationToken ct)
    {
        await foreach (var e in subscription.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            await channel.SendAsync(RpcCodec.Notification("event", e.ToJson()), ct).ConfigureAwait(false);
        if (subscription.Lost)
        {
            host.Write($"API: {_who?.Name} no leía sus eventos; se le cierra la suscripción");
            if (ReferenceEquals(_subscription, subscription)) _subscription = null;
            await channel.SendAsync(RpcCodec.Notification("events.lost", new JsonObject()), ct).ConfigureAwait(false);
        }
    }

    // ---- Permisos y límites ----

    private void Require(string permission)
    {
        if (!_granted.Contains(permission))
            throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, $"This needs the '{permission}' permission");
    }

    private void CheckNotifyRate()
    {
        var now = host.Time.GetUtcNow();
        while (_notifies.Count > 0 && now - _notifies.Peek() >= ApiProtocol.NotifyWindow) _notifies.Dequeue();
        if (_notifies.Count >= ApiProtocol.NotifyBurst)
            throw ApiException.MyMouse(ApiErrorCodes.RateLimited, $"At most {ApiProtocol.NotifyBurst} notifications every {ApiProtocol.NotifyWindow.TotalSeconds:0} s");
        _notifies.Enqueue(now);
    }

    // ---- JSON ----

    private static ParamReader Params(RpcRequest request) => request.Params switch
    {
        null => new ParamReader([], ""),
        JsonObject o => new ParamReader(o, ""),
        _ => throw ApiException.InvalidParams("params must be an object"),
    };

    public static JsonObject StatusJson(ApiStatus s)
    {
        var phone = new JsonObject { ["connected"] = s.Phone.Connected };
        if (s.Phone.Transport is not null) phone["transport"] = s.Phone.Transport;
        if (s.Phone.AppVersion is not null) phone["appVersion"] = s.Phone.AppVersion;
        return new JsonObject
        {
            ["mymouse"] = new JsonObject { ["version"] = s.Version },
            ["phone"] = phone,
            ["mode"] = s.Mode,
            ["paused"] = s.Paused,
        };
    }

    public static JsonObject ThemeJson(ApiTheme t) => new()
    {
        ["id"] = t.Id,
        ["background"] = new JsonArray([.. t.Background.Select(x => (JsonNode)x)]),
        ["surface"] = t.Surface,
        ["accent"] = t.Accent,
        ["text"] = t.Text,
        ["dim"] = t.Dim,
        ["stars"] = t.Stars,
    };
}

/// <summary>Lee los parámetros de un método; cada fallo es un <c>-32602</c> que dice qué campo está mal.</summary>
internal sealed class ParamReader(JsonObject node, string prefix)
{
    public JsonObject Node { get; } = node;

    public string RequiredString(string name, int maxLength) =>
        OptionalString(name, maxLength) ?? throw ApiException.InvalidParams($"{prefix}{name} is required");

    public string? OptionalString(string name, int maxLength)
    {
        if (!Node.TryGetPropertyValue(name, out var value) || value is null) return null;
        if (value is not JsonValue v || !v.TryGetValue<string>(out var text))
            throw ApiException.InvalidParams($"{prefix}{name} must be a string");
        if (text.Length == 0) throw ApiException.InvalidParams($"{prefix}{name} cannot be empty");
        if (text.Length > maxLength) throw ApiException.InvalidParams($"{prefix}{name} is longer than {maxLength} characters");
        return text;
    }

    public int RequiredInt(string name, int min, int max) =>
        OptionalInt(name, min, max) ?? throw ApiException.InvalidParams($"{prefix}{name} is required");

    public int? OptionalInt(string name, int min, int max)
    {
        if (!Node.TryGetPropertyValue(name, out var value) || value is null) return null;
        if (value is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<int>(out var number))
            throw ApiException.InvalidParams($"{prefix}{name} must be an integer");
        if (number < min || number > max) throw ApiException.InvalidParams($"{prefix}{name} must be between {min} and {max}");
        return number;
    }

    public bool? OptionalBool(string name)
    {
        if (!Node.TryGetPropertyValue(name, out var value) || value is null) return null;
        if (value is not JsonValue v || !v.TryGetValue<bool>(out var b))
            throw ApiException.InvalidParams($"{prefix}{name} must be true or false");
        return b;
    }

    public IReadOnlyList<string>? OptionalStringArray(string name, int maxItems, int maxLength)
    {
        if (!Node.TryGetPropertyValue(name, out var value) || value is null) return null;
        if (value is not JsonArray array) throw ApiException.InvalidParams($"{prefix}{name} must be an array of strings");
        if (array.Count > maxItems) throw ApiException.InvalidParams($"{prefix}{name} has more than {maxItems} items");
        var list = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonValue v || !v.TryGetValue<string>(out var text) || text.Length == 0 || text.Length > maxLength)
                throw ApiException.InvalidParams($"{prefix}{name} must be an array of strings");
            list.Add(text);
        }
        return list;
    }
}
