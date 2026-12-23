using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using AiVerse;

// El servicio de AiVerse (docs/spec-v8-plugins-aiverse.md §12). Solo ve: los hooks de Claude Code le llegan como plugin.message (los
// reenvía «mymouse send aiverse agent.event -»), y lo completa con el registro de sesiones y las transcripciones de ~/.claude. Lo mismo
// con Codex CLI, si está instalado: sus hooks llegan como codex.event y sus sesiones están en ~/.codex/sessions.
// No abre ningún puerto ni sale a internet.

// Lanzado por la línea de estado de Claude Code, no por MyMouse: solo envuelve y sale.
if (args is [StatusLine.Verb, ..]) return StatusLine.Run(args);

var port = Arg("--port") ?? Environment.GetEnvironmentVariable("MYMOUSE_PORT");
var token = Arg("--token") ?? Environment.GetEnvironmentVariable("MYMOUSE_TOKEN");
if (port is null || token is null)
{
    Console.Error.WriteLine("AiVerse es un plugin de MyMouse: lo arranca MyMouse con --port y --token.");
    return 2;
}
var spanish = (Environment.GetEnvironmentVariable("MYMOUSE_LANG") ?? "es").StartsWith("es", StringComparison.Ordinal);

var claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } custom
    ? custom
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
var settings = Path.Combine(claude, "settings.json");
var codex = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } codexHome
    ? codexHome
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
var codexHooks = Path.Combine(codex, "hooks.json");
var stateDir = Environment.GetEnvironmentVariable("MYMOUSE_PLUGIN_STATE_DIR") ?? Path.Combine(AppContext.BaseDirectory, "state");
var configDir = Environment.GetEnvironmentVariable("MYMOUSE_PLUGIN_CONFIG_DIR") ?? stateDir;
var usageFile = Path.Combine(stateDir, "usage.json");
var configFile = Path.Combine(configDir, "config.json");
var backup = Path.Combine(stateDir, "claude-settings.backup.json");
var codexBackup = Path.Combine(stateDir, "codex-hooks.backup.json");
var config = File.Exists(configFile) ? Json.Object(File.ReadAllText(configFile)) ?? [] : [];
bool Flag(string name, bool otherwise) => config[name] is JsonValue v && v.TryGetValue<bool>(out var on) ? on : otherwise;
var notifyWhenWaiting = Flag("notifyWhenWaiting", false);
var readHerdr = Flag("herdr", true); // herdr es opcional: se lee si está instalado, salvo que el usuario lo apague
string? herdrState = null; // null: no instalado · "off" · "stopped" · "on"

var gate = new object(); // protege sessions y usage
var sessions = new Sessions();
var usage = new Usage();
var transcripts = new Transcripts();
var sending = new SemaphoreSlim(1, 1);
var stop = new CancellationTokenSource();
var herdrNow = new SemaphoreSlim(0); // al cambiar la casilla de herdr, se lee enseguida
var nextId = 0;
string? card = null;
var badge = 0; // cuántas te esperan, sobre el icono de la bandeja
(string? Session, DateTime Until) goTo = default; // la sesión que se pulsó en el resumen de la bandeja, hasta que cargue el panel
string? hooksProblem = null;
string? statusLineProblem = null;
// null: no hay Codex · "pending": hooks puestos, sin ningún evento todavía (hay que aprobarlos con /hooks) · "ok" · o el problema
string? codexState = null;
var statusLines = StatusLines.Empty;

using var socket = new ClientWebSocket();
await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None);
await CallAsync("initialize", new JsonObject
{
    ["api"] = 1,
    ["client"] = new JsonObject { ["name"] = "aiverse", ["version"] = "1.4.0" },
    ["permissions"] = new JsonArray("notify", "toolbox", "pages"),
    ["token"] = token,
});
await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "initialized" });

// Los hooks y la línea de estado van en el mismo settings.json: se cambian a la vez, con una sola copia de antes.
var cli = Environment.GetEnvironmentVariable("MYMOUSE_CLI");
var self = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AiVerse.exe");
var wrapper = StatusLine.Command(StatusLine.Deploy(self, Path.Combine(stateDir, "bin")), stateDir);
hooksProblem = SettingsFile.Change(settings, backup, root =>
{
    if (cli is null) return "MyMouse no dijo dónde está su CLI";
    if (ClaudeHooks.Add(root, cli) is { } problem) return problem;
    statusLineProblem = StatusLine.Wrap(root, wrapper);
    return null;
});
if (hooksProblem is not null) Console.WriteLine($"No se pusieron los hooks de Claude Code: {hooksProblem}");
if (statusLineProblem is not null) Console.WriteLine($"No se envolvió la línea de estado: {statusLineProblem}");

// Codex: solo si está instalado (tiene su carpeta). Sus hooks no se ejecutan hasta que el usuario los aprueba en Codex con /hooks.
if (Directory.Exists(codex) && cli is not null)
{
    codexState = SettingsFile.Change(codexHooks, codexBackup, root => CodexHooks.Add(root, cli))
        ?? (Flag("codexSeen", false) ? "ok" : "pending");
    if (codexState is not ("ok" or "pending")) Console.WriteLine($"No se pusieron los hooks de Codex: {codexState}");
}

// Lo que se abre desde el Historial hereda el entorno: que no se lleve el token de MyMouse.
foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(n => n.StartsWith("MYMOUSE_", StringComparison.OrdinalIgnoreCase)).ToList())
    Environment.SetEnvironmentVariable(name, null);

lock (gate) usage.Load(usageFile);
var watching = Task.Run(WatchSessionsAsync);
var counting = Task.Run(CountUsageAsync);
var herding = Task.Run(WatchHerdrAsync);

while (await ReceiveAsync() is { } message)
{
    var method = message.Text("method");
    var data = message["params"];
    switch (method)
    {
        case "plugin.message" when data.Text("topic") == "agent.event" && data!["data"] is JsonObject hook:
        {
            Session? waiting;
            lock (gate) waiting = sessions.Apply(hook, DateTimeOffset.UtcNow);
            if (waiting is not null) await WarnAsync(waiting);
            await PublishMonitorAsync();
            break;
        }
        case "plugin.message" when data.Text("topic") == CodexHooks.Topic && data!["data"] is JsonObject hook:
        {
            Session? waiting;
            lock (gate) waiting = sessions.Apply(hook, DateTimeOffset.UtcNow, "codex");
            if (codexState == "pending")
            {
                codexState = "ok";
                config["codexSeen"] = true;
                Json.WriteFile(configFile, config);
            }
            if (waiting is not null) await WarnAsync(waiting);
            await PublishMonitorAsync();
            break;
        }
        case "plugin.action" when data.Text("id") == "open":
        case "plugin.open":
            await NotifyServerAsync("page.open", new JsonObject { ["page"] = "panel" });
            break;
        case "page.event" when data.Text("topic") == "ready":
            await PublishMonitorAsync(force: true);
            await PublishUsageAsync();
            if (data.Text("page") == "panel" && goTo.Session is not null)
            {
                if (DateTime.UtcNow < goTo.Until) await GoAsync(goTo.Session);
                goTo = default;
            }
            break;
        case "page.event" when data.Text("topic") == "panel": // del resumen de la bandeja: abrir el panel, quizá en una sesión
            goTo = (data!["data"].Text("session"), DateTime.UtcNow.AddSeconds(15));
            await NotifyServerAsync("page.open", new JsonObject { ["page"] = "panel" });
            // Si ya estaba abierto, no vuelve a mandar «ready»: se le dice ahora.
            if (goTo.Session is not null) await GoAsync(goTo.Session);
            break;
        case "page.event" when data.Text("topic") == "notify" && data!["data"] is JsonValue value && value.TryGetValue<bool>(out var wanted):
            notifyWhenWaiting = wanted;
            config["notifyWhenWaiting"] = wanted;
            Json.WriteFile(configFile, config);
            await PublishMonitorAsync(force: true);
            break;
        case "page.event" when data.Text("topic") == "herdr" && data!["data"] is JsonValue value && value.TryGetValue<bool>(out var wanted):
            readHerdr = wanted;
            config["herdr"] = wanted;
            Json.WriteFile(configFile, config);
            herdrNow.Release();
            break;
        case "page.event" when data.Text("topic") == "open" && data!["data"].Text("id") is { } session:
            _ = OpenAsync(session, data["data"].Text("where") == "herdr");
            break;
        case "lang.changed":
            spanish = (data.Text("lang") ?? "es").StartsWith("es", StringComparison.Ordinal);
            await PublishMonitorAsync(force: true);
            break;
        case "plugin.stop":
            // Al desactivarlo o desinstalarlo se quitan los hooks y se deja la línea de estado de antes. Al cerrar MyMouse o actualizar
            // el plugin se quedan.
            if (data.Text("reason") is "disable" or "uninstall"
                && SettingsFile.Change(settings, backup, root =>
                {
                    ClaudeHooks.Remove(root);
                    StatusLine.Unwrap(root);
                    return null;
                }) is { } problem)
                Console.WriteLine($"No se quitaron los hooks de Claude Code: {problem}");
            if (data.Text("reason") is "disable" or "uninstall" && File.Exists(codexHooks)
                && SettingsFile.Change(codexHooks, codexBackup, root =>
                {
                    CodexHooks.Remove(root);
                    return null;
                }) is { } codexProblem)
                Console.WriteLine($"No se quitaron los hooks de Codex: {codexProblem}");
            await stop.CancelAsync();
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            await Task.WhenAll(watching, counting, herding);
            return 0;
    }
}
await stop.CancelAsync();
await Task.WhenAll(watching, counting, herding);
return 0;

// Las sesiones abiertas, cada 2 s: descubre las que ya estaban y quita las cerradas. Los hooks llegan al momento. En la misma vuelta,
// lo que dejó la línea de estado (cuota y contexto en %).
async Task WatchSessionsAsync()
{
    var folder = Path.Combine(claude, "sessions");
    var lines = Path.Combine(stateDir, StatusLine.Verb);
    while (!stop.IsCancellationRequested)
    {
        try
        {
            var registry = ClaudeRegistry.Read(folder);
            var read = StatusLines.Read(lines, DateTimeOffset.UtcNow);
            List<Session> waiting;
            lock (gate)
            {
                waiting = sessions.Sync(registry, DateTimeOffset.UtcNow);
                statusLines = read;
            }
            foreach (var s in waiting) await WarnAsync(s);
            await PublishMonitorAsync();
            await Task.Delay(TimeSpan.FromSeconds(2), stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Sesiones: {ex.Message}");
            await Task.Delay(TimeSpan.FromSeconds(10));
        }
    }
}

// herdr, si está instalado y encendido: cada 3 s con su servidor en marcha, cada 30 s sin él. Al apagarlo, sus agentes se van.
async Task WatchHerdrAsync()
{
    while (!stop.IsCancellationRequested)
    {
        var wait = TimeSpan.FromSeconds(30);
        try
        {
            var exe = Herdr.Find();
            var snapshot = exe is not null && readHerdr ? await Herdr.SnapshotAsync(exe, stop.Token) : null;
            var agents = snapshot is null ? [] : Herdr.Agents(snapshot);
            herdrState = exe is null ? null : !readHerdr ? "off" : snapshot is null ? "stopped" : "on";
            if (snapshot is not null) wait = TimeSpan.FromSeconds(3);
            List<Session> waiting;
            lock (gate) waiting = sessions.SyncHerdr(agents, DateTimeOffset.UtcNow);
            foreach (var s in waiting) await WarnAsync(s);
            await PublishMonitorAsync();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"herdr: {ex.Message}");
        }
        try
        {
            await herdrNow.WaitAsync(wait, stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
    }
}

// El consumo, cada 10 s. La primera vuelta lee todas las transcripciones y puede tardar: va aparte.
async Task CountUsageAsync()
{
    var projects = Path.Combine(claude, "projects");
    var rollouts = Path.Combine(codex, "sessions");
    while (!stop.IsCancellationRequested)
    {
        try
        {
            if (usage.Scan(projects, gate) | usage.Scan(rollouts, gate, codex: true))
            {
                lock (gate) usage.Save(usageFile);
                await PublishMonitorAsync(force: true);
                await PublishUsageAsync();
            }
            await Task.Delay(TimeSpan.FromSeconds(10), stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Consumo: {ex.Message}");
            await Task.Delay(TimeSpan.FromSeconds(30));
        }
    }
}

// Vuelve a abrir una sesión del Historial y le dice a la página cómo fue. La página solo manda el id: la carpeta y el agente salen de la
// transcripción.
async Task OpenAsync(string id, bool inHerdr)
{
    string? problem = null;
    try
    {
        (string File, bool Codex) where;
        bool known, live;
        lock (gate)
        {
            known = usage.Files().TryGetValue(id, out where);
            live = sessions.All.Any(s => s.Id == id);
        }
        var cwd = known ? transcripts.Read(where.File, where.Codex)?.Cwd : null;
        if (live) problem = "live";
        else if (cwd is null || Opener.Command(id, where.Codex) is not { } command) problem = "gone";
        else if (!Directory.Exists(cwd)) problem = "folder";
        else if (!inHerdr) System.Diagnostics.Process.Start(Opener.PowerShell(command, cwd))?.Dispose();
        else if (Herdr.Find() is not { } exe || !await Opener.InHerdrAsync(
            async a => await Herdr.RunAsync(exe, a, stop.Token) is { Ok: true, Output: var output } ? output : null,
            command, cwd, Usage.ProjectName(cwd))) problem = "herdr";
    }
    catch (OperationCanceledException)
    {
        return;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"No se abrió la sesión: {ex.Message}");
        problem = "failed";
    }
    await NotifyServerAsync("page.post", new JsonObject
    {
        ["topic"] = "opened",
        ["data"] = new JsonObject { ["id"] = id, ["where"] = inHerdr ? "herdr" : "powershell", ["problem"] = problem },
    });
}

Task GoAsync(string id) => NotifyServerAsync("page.post", new JsonObject { ["page"] = "panel", ["topic"] = "go", ["data"] = id });

Task WarnAsync(Session s) => notifyWhenWaiting
    ? NotifyServerAsync("notify.show", new JsonObject
    {
        ["title"] = "AiVerse",
        ["text"] = spanish ? $"{Views.Name(s)} te espera." : $"{Views.Name(s)} is waiting for you.",
    })
    : Task.CompletedTask;

// La tarjeta solo se manda cuando cambia su texto; la página, siempre (si no está abierta, no le llega a nadie).
async Task PublishMonitorAsync(bool force = false)
{
    JsonObject view;
    string text;
    int waiting;
    lock (gate)
    {
        view = Views.Monitor(sessions, usage, statusLines);
        text = Views.Card(sessions.All.Count, sessions.Count(SessionState.Working), sessions.Count(SessionState.Waiting), spanish);
        waiting = sessions.Count(SessionState.Waiting);
    }
    view["notify"] = notifyWhenWaiting;
    view["hooksProblem"] = hooksProblem;
    view["statusLineProblem"] = statusLineProblem;
    view["herdr"] = herdrState;
    view["codex"] = codexState;
    if (force || text != card)
    {
        card = text;
        await NotifyServerAsync("toolbox.setCard", new JsonObject { ["text"] = text });
    }
    if (waiting != badge)
    {
        badge = waiting;
        await NotifyServerAsync("tray.setBadge", new JsonObject { ["count"] = Math.Min(waiting, 999) });
    }
    await NotifyServerAsync("page.post", new JsonObject { ["topic"] = "monitor", ["data"] = view });
}

Task PublishUsageAsync()
{
    JsonObject view;
    Dictionary<string, (string File, bool Codex)> files;
    lock (gate)
    {
        view = Views.Consumption(usage, DateOnly.FromDateTime(DateTime.Now));
        files = usage.Files();
    }
    transcripts.Complete(view, files); // lee ficheros: fuera del candado
    return NotifyServerAsync("page.post", new JsonObject { ["topic"] = "usage", ["data"] = view });
}

// Antes de entrar en el bucle: se espera la respuesta de initialize.
async Task CallAsync(string method, JsonObject parameters)
{
    await NotifyServerAsync(method, parameters);
    if (await ReceiveAsync() is not { } answer || answer["error"] is not null)
        throw new InvalidOperationException($"MyMouse rechazó {method}");
}

// Una llamada cuya respuesta no se espera: si falla, MyMouse lo anota en el registro del plugin.
Task NotifyServerAsync(string method, JsonObject parameters) => SendAsync(new JsonObject
{
    ["jsonrpc"] = "2.0",
    ["id"] = Interlocked.Increment(ref nextId),
    ["method"] = method,
    ["params"] = parameters,
});

async Task SendAsync(JsonObject message)
{
    var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
    await sending.WaitAsync();
    try
    {
        if (socket.State == WebSocketState.Open) await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }
    catch (WebSocketException)
    {
        // MyMouse se cerró: el bucle de lectura termina.
    }
    finally
    {
        sending.Release();
    }
}

async Task<JsonObject?> ReceiveAsync()
{
    var buffer = new byte[64 * 1024];
    using var text = new MemoryStream();
    while (true)
    {
        WebSocketReceiveResult result;
        try
        {
            result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        }
        catch (WebSocketException)
        {
            return null;
        }
        if (result.MessageType == WebSocketMessageType.Close) return null;
        text.Write(buffer, 0, result.Count);
        if (result.EndOfMessage) return Json.Object(Encoding.UTF8.GetString(text.ToArray())) ?? [];
    }
}

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
