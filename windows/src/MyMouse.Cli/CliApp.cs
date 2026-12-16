using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyMouse.Api;

namespace MyMouse.Cli;

/// <summary>Códigos de salida del CLI (docs/spec-v8-plugins-aiverse.md §4).</summary>
internal static class CliExit
{
    public const int Ok = 0;
    public const int NotRunning = 1;
    public const int Usage = 2;
    public const int Failed = 3;
    public const int Interrupted = 130;
}

/// <summary>La orden no es válida: falta un argumento, sobra uno o la opción no existe.</summary>
internal sealed class CliUsageException(string message) : Exception(message);

/// <summary>
/// El CLI <c>mymouse</c>: lee la orden, abre la conexión con los permisos que necesita y escribe la respuesta. Las conexiones salen de
/// <c>connect</c> (la tubería del usuario en <see cref="Program"/>, una tubería de prueba en los tests).
/// </summary>
internal sealed class CliApp(
    TextWriter output,
    TextWriter error,
    TextReader input,
    Func<CancellationToken, Task<Stream>> connect,
    CliTexts texts,
    string version,
    string? token = null)
{
    // El token de MYMOUSE_TOKEN (hooks y órdenes de plugins). Es de un solo uso: se gasta en la primera conexión.
    private string? _token = string.IsNullOrEmpty(token) ? null : token;

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        try
        {
            var command = CliArgs.Parse(args, texts);
            return await RunAsync(command, ct).ConfigureAwait(false);
        }
        catch (CliUsageException ex)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return CliExit.Usage;
        }
        catch (CliApiException ex)
        {
            await error.WriteLineAsync(Describe(ex)).ConfigureAwait(false);
            return CliExit.Failed;
        }
        catch (CliClosedException)
        {
            await error.WriteLineAsync(texts["closed"]).ConfigureAwait(false);
            return CliExit.NotRunning;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return CliExit.Interrupted;
        }
    }

    private async Task<int> RunAsync(CliArgs a, CancellationToken ct)
    {
        _lastArgument = a.Args.Count > 0 ? a.Args[^1] : null;
        switch (a.Command)
        {
            case null:
                await error.WriteLineAsync(texts["help"]).ConfigureAwait(false);
                return CliExit.Usage;
            case "help" or "--help" or "-h":
                await output.WriteLineAsync(texts["help"]).ConfigureAwait(false);
                return CliExit.Ok;
            case "--version":
                await output.WriteLineAsync("mymouse " + version).ConfigureAwait(false);
                return CliExit.Ok;

            case "status":
                a.Expect(0);
                return await WithMyMouseAsync([], async c =>
                {
                    var result = await c.CallAsync("status.get", null, ct).ConfigureAwait(false);
                    await WriteAsync(a, result, () => StatusText(result)).ConfigureAwait(false);
                    return CliExit.Ok;
                }, ct).ConfigureAwait(false);

            case "notify":
            {
                a.Expect(1, "arg_text");
                var parameters = new JsonObject { ["text"] = a.Args[0] };
                if (a.Title is not null) parameters["title"] = a.Title;
                return await CallAsync(a, ["notify"], "notify.show", parameters, ct).ConfigureAwait(false);
            }

            case "action":
                switch (a.Sub("list", "run"))
                {
                    case "list":
                        a.Expect(1);
                        return await WithMyMouseAsync(["actions"], async c =>
                        {
                            var result = await c.CallAsync("action.list", null, ct).ConfigureAwait(false);
                            await WriteAsync(a, result, () => ActionsText(result)).ConfigureAwait(false);
                            return CliExit.Ok;
                        }, ct).ConfigureAwait(false);
                    default:
                        a.Expect(2, "arg_id");
                        return await CallAsync(a, ["actions"], "action.run", new JsonObject { ["id"] = a.Args[1] }, ct).ConfigureAwait(false);
                }

            case "key":
                a.Expect(1, "arg_keys");
                return await CallAsync(a, ["input"], "input.key", new JsonObject { ["keys"] = a.Args[0] }, ct).ConfigureAwait(false);

            case "type":
                a.Expect(1, "arg_text");
                return await CallAsync(a, ["input"], "input.text", new JsonObject { ["text"] = a.Args[0] }, ct).ConfigureAwait(false);

            case "send":
            {
                if (a.Args.Count < 1) throw a.Missing("arg_plugin");
                if (a.Args.Count < 2) throw a.Missing("arg_topic");
                if (a.Args.Count > 3) throw new CliUsageException(texts.F("extra", a.Args[3]));
                JsonNode? data = null;
                if (a.Args.Count == 3)
                {
                    var text = a.Args[2] == "-" ? await input.ReadToEndAsync(ct).ConfigureAwait(false) : a.Args[2];
                    try
                    {
                        data = JsonNode.Parse(text);
                    }
                    catch (JsonException ex)
                    {
                        throw new CliUsageException(texts.F("bad_json", ex.Message));
                    }
                }
                _lastArgument = a.Args[0];
                var parameters = new JsonObject { ["plugin"] = a.Args[0], ["topic"] = a.Args[1], ["data"] = data };
                return await CallAsync(a, ["actions"], "plugin.send", parameters, ct).ConfigureAwait(false);
            }

            case "events":
                return await EventsAsync(a, ct).ConfigureAwait(false);

            case "api":
                a.Sub("schema");
                a.Expect(1);
                await output.WriteLineAsync(a.Json ? ApiSchemaText.Read().TrimEnd() : SchemaText()).ConfigureAwait(false);
                return CliExit.Ok;

            case "app":
                switch (a.Sub("list", "revoke"))
                {
                    case "list":
                        a.Expect(1);
                        return await WithMyMouseAsync(["plugins.manage"], async c =>
                        {
                            var result = await c.CallAsync("app.list", null, ct).ConfigureAwait(false);
                            await WriteAsync(a, result, () => AppsText(result)).ConfigureAwait(false);
                            return CliExit.Ok;
                        }, ct).ConfigureAwait(false);
                    default:
                        a.Expect(2, "arg_app");
                        return await WithMyMouseAsync(["plugins.manage"], async c =>
                        {
                            var result = await c.CallAsync("app.revoke", new JsonObject { ["app"] = a.Args[1] }, ct).ConfigureAwait(false);
                            await WriteAsync(a, result, () => texts.F("revoked", Int(result?["removed"]))).ConfigureAwait(false);
                            return CliExit.Ok;
                        }, ct).ConfigureAwait(false);
                }

            case "plugin":
                return await PluginAsync(a, ct).ConfigureAwait(false);
            case "mcp":
                // Un servidor MCP por la entrada y la salida estándar, hasta que el agente la cierre (docs/spec-v8-plugins-aiverse.md §10).
                a.Expect(0);
                return await new McpServer(input, output, error, connect, version, a.AllowInput).RunAsync(ct).ConfigureAwait(false);

            default:
                throw new CliUsageException(texts.F("unknown_command", a.Command));
        }
    }

    private async Task<int> PluginAsync(CliArgs a, CancellationToken ct)
    {
        var sub = a.Sub("list", "install", "enable", "disable", "uninstall", "link");
        if (sub == "list")
        {
            a.Expect(1);
            return await WithMyMouseAsync(["plugins.manage"], async c =>
            {
                var result = await c.CallAsync("plugin.list", null, ct).ConfigureAwait(false);
                await WriteAsync(a, result, () => PluginsText(result)).ConfigureAwait(false);
                return CliExit.Ok;
            }, ct).ConfigureAwait(false);
        }
        a.Expect(2, sub switch { "install" => "arg_source", "link" => "arg_folder", _ => "arg_plugin_id" });
        var arg = a.Args[1];
        // MyMouse no sabe en qué carpeta está la consola: las rutas van completas. Lo que no es un .zip ni un fichero es de GitHub.
        if (sub == "link") arg = Path.GetFullPath(arg);
        else if (sub == "install" && (arg.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || File.Exists(arg))) arg = Path.GetFullPath(arg);
        var parameters = sub switch
        {
            "install" => new JsonObject { ["source"] = arg },
            "link" => new JsonObject { ["folder"] = arg, ["watch"] = a.Watch },
            _ => new JsonObject { ["id"] = arg },
        };
        return await WithMyMouseAsync(["plugins.manage"], async c =>
        {
            // La vista previa sale en MyMouse, y la orden espera a que el usuario conteste.
            if (sub is "install" or "link") await error.WriteLineAsync(texts["plugin_preview_wait"]).ConfigureAwait(false);
            var result = await c.CallAsync("plugin." + sub, parameters, ct).ConfigureAwait(false);
            var plugin = result?["plugin"];
            await WriteAsync(a, result, () => sub switch
            {
                "install" or "link" when plugin?["enabled"]?.GetValue<bool>() == true =>
                    texts.F(sub == "link" ? "plugin_linked_enabled" : "plugin_updated", (string?)plugin?["name"], (string?)plugin?["version"]),
                "install" => texts.F("plugin_installed", (string?)plugin?["name"], (string?)plugin?["version"], (string?)plugin?["id"]),
                "link" => texts.F("plugin_linked", (string?)plugin?["name"], (string?)plugin?["version"], (string?)plugin?["id"]),
                "enable" => texts.F("plugin_enabled", (string?)plugin?["name"], StateText((string?)plugin?["state"])),
                "disable" => texts.F("plugin_disabled", (string?)plugin?["name"]),
                _ => texts.F("plugin_uninstalled", arg),
            }).ConfigureAwait(false);
            return CliExit.Ok;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Una llamada sin nada que enseñar: solo el código de salida, o el <c>result</c> con <c>--json</c>.</summary>
    private Task<int> CallAsync(CliArgs a, string[] permissions, string method, JsonNode parameters, CancellationToken ct) =>
        WithMyMouseAsync(permissions, async c =>
        {
            var result = await c.CallAsync(method, parameters, ct).ConfigureAwait(false);
            if (a.Json) await output.WriteLineAsync(RpcCodec.Compact(result)).ConfigureAwait(false);
            return CliExit.Ok;
        }, ct);

    private async Task<int> EventsAsync(CliArgs a, CancellationToken ct)
    {
        IReadOnlyList<string> names = a.Args.Count > 0 ? a.Args : [.. ApiEventNames.All.Keys];
        return await WithMyMouseAsync(["events"], async c =>
        {
            var result = await c.CallAsync("events.subscribe", new JsonObject
            {
                ["events"] = new JsonArray([.. names.Select(n => (JsonNode)n)]),
            }, ct).ConfigureAwait(false);
            if (!a.Json)
            {
                var subscribed = result?["events"]?.AsArray().Select(e => (string?)e) ?? names;
                await error.WriteLineAsync(texts.F("events_listening", string.Join(", ", subscribed))).ConfigureAwait(false);
            }

            try
            {
                while (await c.NextNotificationAsync(ct).ConfigureAwait(false) is { } message)
                {
                    switch ((string?)message["method"])
                    {
                        case "event":
                            var e = message["params"];
                            await output.WriteLineAsync(a.Json ? RpcCodec.Compact(e) : EventText(e)).ConfigureAwait(false);
                            await output.FlushAsync(ct).ConfigureAwait(false);
                            break;
                        case "events.lost":
                            await error.WriteLineAsync(texts["events_lost"]).ConfigureAwait(false);
                            return CliExit.Failed;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return CliExit.Ok; // Ctrl+C: es la forma normal de salir
            }
            await error.WriteLineAsync(texts["closed"]).ConfigureAwait(false);
            return CliExit.NotRunning;
        }, ct).ConfigureAwait(false);
    }

    private async Task<int> WithMyMouseAsync(string[] permissions, Func<CliConnection, Task<int>> body, CancellationToken ct)
    {
        Stream stream;
        try
        {
            stream = await connect(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or SocketException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync(texts["not_running"]).ConfigureAwait(false);
            return CliExit.NotRunning;
        }

        var token = _token;
        _token = null;
        CliConnection connection;
        try
        {
            connection = await CliConnection.OpenAsync(stream, version, permissions, token, ct).ConfigureAwait(false);
        }
        catch (CliApiException ex) when (token is not null && ex.DataCode == "invalid_token")
        {
            // El token ya se usó o caducó (un hook que llama dos veces a mymouse): se conecta como el CLI del usuario, que es lo que es.
            return await WithMyMouseAsync(permissions, body, ct).ConfigureAwait(false);
        }
        await using (connection.ConfigureAwait(false))
            return await body(connection).ConfigureAwait(false);
    }

    private async Task WriteAsync(CliArgs a, JsonNode? result, Func<string> text) =>
        await output.WriteLineAsync(a.Json ? RpcCodec.Compact(result) : text()).ConfigureAwait(false);

    internal string Describe(CliApiException ex)
    {
        var subject = ex.Method switch
        {
            "action.run" => "err_not_found_action",
            "app.revoke" => "err_not_found_app",
            "plugin.send" => "err_plugin_not_running",
            "plugin.enable" or "plugin.disable" or "plugin.uninstall" => "err_not_found_plugin",
            _ => "err_not_found",
        };
        return (ex.Code, ex.DataCode) switch
        {
            (RpcErrorCodes.MethodNotFound, _) => texts.F("err_method", ex.Method),
            (RpcErrorCodes.InvalidParams, _) => texts.F("err_params", ex.Method, ex.Message),
            (_, "not_allowed") when ex.Method is "plugin.install" or "plugin.link" => texts["err_install_cancelled"],
            (_, "not_allowed") => texts.F("err_not_allowed", ex.Message),
            (_, "not_found") => texts.F(subject, _lastArgument ?? ex.Message),
            (_, "phone_not_connected") => texts["err_phone_not_connected"],
            (_, "paused") => texts["err_paused"],
            (_, "failed") => texts.F("err_failed", ex.Message),
            (_, "rate_limited") => texts["err_rate_limited"],
            (_, "unsupported_api") => texts.F("err_unsupported_api", ApiProtocol.Version),
            _ => texts.F("err_other", ex.Method, ex.DataCode ?? ex.Code.ToString(CultureInfo.InvariantCulture), ex.Message),
        };
    }

    // Lo que no se encontró: el último argumento de la orden (el id de la acción, la app o el plugin); en send, el plugin.
    private string? _lastArgument;

    private string StatusText(JsonNode? s)
    {
        var lines = new List<string> { texts.F("status_version", (string?)s?["mymouse"]?["version"]) };
        var phone = s?["phone"];
        if (phone?["connected"] is JsonValue c && c.TryGetValue<bool>(out var connected) && connected)
        {
            var app = (string?)phone["appVersion"] ?? "?";
            var transport = (string?)phone["transport"];
            lines.Add(transport == "usb" ? texts.F("status_phone_usb", app) : texts.F("status_phone_other", transport ?? "?", app));
        }
        else
        {
            lines.Add(texts["status_phone_off"]);
        }
        var mode = (string?)s?["mode"];
        lines.Add(texts.F("status_mode", mode is "trackpad" or "keyboard" ? texts["mode_" + mode] : mode));
        if (s?["paused"] is JsonValue p && p.TryGetValue<bool>(out var paused) && paused) lines.Add(texts["status_paused"]);
        return string.Join(Environment.NewLine, lines);
    }

    private string ActionsText(JsonNode? result)
    {
        var actions = result?["actions"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        if (actions.Count == 0) return texts["no_actions"];
        var width = actions.Max(x => ((string?)x["id"])?.Length ?? 0) + 2;
        return string.Join(Environment.NewLine, actions.Select(x => ((string?)x["id"] ?? "").PadRight(width) + (string?)x["name"]));
    }

    private string AppsText(JsonNode? result)
    {
        var apps = result?["apps"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        if (apps.Count == 0) return texts["no_apps"];
        var lines = new List<string>();
        foreach (var app in apps)
        {
            lines.Add($"{(string?)app["name"]}  {(string?)app["path"]}");
            var permissions = app["permissions"]?.AsArray().Select(p => (string?)p).ToList() ?? [];
            var when = DateTimeOffset.TryParse((string?)app["approvedAt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : (string?)app["approvedAt"];
            lines.Add(texts.F("app_line", permissions.Count == 0 ? texts["app_no_permissions"] : string.Join(", ", permissions), when));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private string PluginsText(JsonNode? result)
    {
        var plugins = result?["plugins"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        if (plugins.Count == 0) return texts["no_plugins"];
        var width = plugins.Max(x => ((string?)x["id"])?.Length ?? 0) + 2;
        return string.Join(Environment.NewLine, plugins.Select(x =>
        {
            var line = $"{((string?)x["id"] ?? "").PadRight(width)}{(string?)x["name"]} {(string?)x["version"]} · {StateText((string?)x["state"])}";
            return x["error"] is JsonValue e && e.TryGetValue<string>(out var err) ? $"{line} · {err}" : line;
        }));
    }

    private string StateText(string? state) => state is null ? "?" : texts.Has("state_" + state) ? texts["state_" + state] : state;

    private static string EventText(JsonNode? e)
    {
        var time = e?["time"] is JsonValue v && v.TryGetValue<long>(out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : "--:--:--";
        var data = e?["data"];
        var tail = data is null || data is JsonObject { Count: 0 } ? "" : " " + RpcCodec.Compact(data);
        return $"{time} {(string?)e?["event"]}{tail}";
    }

    private string SchemaText()
    {
        var schema = JsonNode.Parse(ApiSchemaText.Read())!;
        var lines = new List<string> { (string?)schema["title"] ?? "MyMouse API", "", texts["schema_methods"] };
        var methods = schema["x-methods"]!.AsObject();
        var width = methods.Max(m => m.Key.Length) + 2;
        foreach (var (name, m) in methods)
        {
            var permission = (string?)m?["permission"];
            lines.Add($"  {name.PadRight(width)}{(permission is null ? "" : $"[{permission}] ")}{(string?)m?["summary"]}");
        }
        lines.Add("");
        lines.Add(texts["schema_events"]);
        var events = schema["x-events"]!.AsObject();
        width = events.Max(e => e.Key.Length) + 2;
        foreach (var (name, e) in events)
        {
            var permission = (string?)e?["permission"];
            lines.Add($"  {name.PadRight(width)}{(permission is null ? "" : $"[{permission}] ")}{(string?)e?["summary"]}");
        }
        lines.Add("");
        lines.Add(texts["schema_more"]);
        return string.Join(Environment.NewLine, lines);
    }

    private static int Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
}
