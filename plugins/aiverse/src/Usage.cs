using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace AiVerse;

public readonly record struct Tokens(long Input, long Output, long CacheRead, long CacheWrite)
{
    public long Total => Input + Output + CacheRead + CacheWrite;
    /// <summary>Lo que ocupa el contexto en esa petición.</summary>
    public long Context => Input + CacheRead + CacheWrite;

    public static Tokens operator +(Tokens a, Tokens b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite);

    public static Tokens operator -(Tokens a, Tokens b) =>
        new(a.Input - b.Input, a.Output - b.Output, a.CacheRead - b.CacheRead, a.CacheWrite - b.CacheWrite);

    public static Tokens Max(Tokens a, Tokens b) => new(Math.Max(a.Input, b.Input), Math.Max(a.Output, b.Output),
        Math.Max(a.CacheRead, b.CacheRead), Math.Max(a.CacheWrite, b.CacheWrite));

    public JsonObject ToJson() => new()
    {
        ["input"] = Input,
        ["output"] = Output,
        ["cacheRead"] = CacheRead,
        ["cacheWrite"] = CacheWrite,
        ["total"] = Total,
    };

    public JsonArray ToArray() => new(Input, Output, CacheRead, CacheWrite);

    public static Tokens From(JsonNode? node) => node is JsonArray { Count: 4 } a
        ? new((long)a[0]!, (long)a[1]!, (long)a[2]!, (long)a[3]!)
        : default;
}

/// <summary>Lo gastado en una sesión, un día, una hora y un modelo.</summary>
public readonly record struct UsageKey(string Session, DateOnly Day, int Hour, string Model, string Project);

/// <summary>
/// Cuándo empezó una sesión, su última respuesta, el tiempo que ha estado activa y su rama de git. El tiempo suma los huecos entre
/// respuestas de menos de <see cref="Pause"/>: una sesión que se reanuda al día siguiente no cuenta la noche.
/// </summary>
public readonly record struct SessionInfo(DateTimeOffset First, DateTimeOffset Last, TimeSpan Active, string? Branch)
{
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);

    public SessionInfo With(DateTimeOffset at, string? branch) => new(
        at < First ? at : First,
        at > Last ? at : Last,
        at > Last && at - Last < Pause ? Active + (at - Last) : Active,
        at >= Last ? branch ?? Branch : Branch);
}

/// <summary>
/// El consumo, sacado de las transcripciones de Claude Code (<c>~/.claude/projects/**/*.jsonl</c>). Se lee solo lo nuevo de cada
/// fichero y lo contado se guarda, porque Claude Code borra las transcripciones viejas. Una respuesta se repite en varias líneas (y
/// en las sesiones reanudadas): se cuenta una vez, por su id. Lo mismo con las sesiones de Codex (<see cref="CodexRollout"/>), que
/// dan los tokens acumulados de cada sesión: se cuentan una vez, por la sesión.
/// </summary>
public sealed class Usage
{
    private readonly Dictionary<string, long> _offsets = [];
    private readonly Dictionary<string, Tokens> _messages = [];
    private readonly Dictionary<UsageKey, Tokens> _buckets = [];
    private readonly Dictionary<string, (long Context, string Model, DateTimeOffset At)> _context = [];
    private readonly Dictionary<string, SessionInfo> _info = [];
    // El contexto de cada subagente, por la sesión y su id. Solo sirve mientras se ve: no se guarda.
    private readonly Dictionary<(string Session, string Agent), (long Context, DateTimeOffset At)> _subagents = [];
    private readonly Dictionary<string, string> _codexBranches = [];
    private readonly Dictionary<string, (string Session, string Project, string Model)> _codexFiles = [];
    private readonly Dictionary<string, long> _windows = [];
    private readonly Func<DateTimeOffset, DateTimeOffset> _local;

    /// <summary>La última cuota que dio Codex (ventana principal y secundaria), o <c>null</c>.</summary>
    public (CodexWindow? Primary, CodexWindow? Secondary, DateTimeOffset At)? CodexQuota { get; private set; }

    public Usage(Func<DateTimeOffset, DateTimeOffset>? local = null) => _local = local ?? (t => t.ToLocalTime());

    public IReadOnlyDictionary<UsageKey, Tokens> Buckets => _buckets;

    public (long Context, string Model)? Context(string session) =>
        _context.TryGetValue(session, out var c) ? (c.Context, c.Model) : null;

    /// <summary>Lo que ocupa el contexto de un subagente, o <c>null</c> si no se sabe.</summary>
    public long? SubagentContext(string session, string agent) =>
        _subagents.TryGetValue((session, agent), out var c) ? c.Context : null;

    public SessionInfo? Info(string session) => _info.TryGetValue(session, out var info) ? info : null;

    public bool IsCodex(string session) => _messages.ContainsKey(CodexPrefix + session);

    /// <summary>La transcripción de cada sesión. Puede que ya no esté: Claude Code borra las viejas.</summary>
    public Dictionary<string, (string File, bool Codex)> Files()
    {
        // La de Claude Code se llama como la sesión; la de Codex dice dentro de cuál es.
        var files = _codexFiles.ToDictionary(p => p.Key, p => p.Value.Session);
        Dictionary<string, (string File, bool Codex)> found = [];
        foreach (var file in _offsets.Keys)
        {
            var codex = files.TryGetValue(file, out var session);
            found[session ?? Path.GetFileNameWithoutExtension(file)] = (file, codex);
        }
        return found;
    }

    private const string CodexPrefix = "codex:";

    // Devuelve si dice algo nuevo de la sesión.
    private bool Seen(string session, DateTimeOffset at, string? branch)
    {
        var known = _info.TryGetValue(session, out var info);
        var now = (known ? info : new SessionInfo(at, at, TimeSpan.Zero, branch)).With(at, branch);
        _info[session] = now;
        return !known || now != info;
    }

    /// <summary>El contexto en % de una sesión de Codex, que da el tamaño de su ventana; <c>null</c> para las demás.</summary>
    public double? ContextPercent(string session) =>
        _windows.TryGetValue(session, out var window) && window > 0 && _context.TryGetValue(session, out var c) ? 100.0 * c.Context / window : null;

    /// <summary>
    /// Lee lo nuevo de las transcripciones. Devuelve si cambió algo. La primera vez puede tardar: <paramref name="gate"/> se toma solo
    /// fichero a fichero, para que entre medias se pueda seguir mirando el consumo y atendiendo a las sesiones.
    /// </summary>
    /// <param name="codex">Si la carpeta es la de las sesiones de Codex.</param>
    public bool Scan(string folder, object? gate = null, bool codex = false)
    {
        gate ??= new object();
        var changed = false;
        if (!Directory.Exists(folder)) return false;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(folder, "*.jsonl", options))
        {
            try
            {
                lock (gate) changed |= ReadFile(file, codex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Se lee en la siguiente vuelta.
            }
        }
        return changed;
    }

    private bool ReadFile(string file, bool codex)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var offset = _offsets.GetValueOrDefault(file);
        if (stream.Length < offset) offset = 0; // se reescribió
        if (stream.Length == offset) return false;
        stream.Position = offset;
        var changed = false;
        using var line = new MemoryStream();
        var buffer = new byte[64 * 1024];
        var position = offset;
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            var start = 0;
            int end;
            while ((end = Array.IndexOf(buffer, (byte)'\n', start, read - start)) >= 0)
            {
                line.Write(buffer, start, end - start);
                var text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length);
                changed |= codex ? AddCodex(file, text) : Add(text);
                position += line.Length + 1;
                line.SetLength(0);
                start = end + 1;
            }
            line.Write(buffer, start, read - start);
        }
        // Una última línea sin terminar se deja para cuando esté entera.
        _offsets[file] = position;
        return changed;
    }

    private bool Add(string text)
    {
        if (!text.Contains("\"usage\"", StringComparison.Ordinal) || Json.Object(text) is not { } entry) return false;
        if (entry.Text("type") != "assistant" || entry["message"] is not JsonObject message || message["usage"] is not JsonObject usage)
            return false;
        if (message.Text("id") is not { } id || entry.Text("sessionId") is not { } session) return false;
        if (!DateTimeOffset.TryParse(entry.Text("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
            return false;
        var model = message.Text("model") ?? "?";
        if (model == "<synthetic>") return false;
        var now = new Tokens(usage.Number("input_tokens"), usage.Number("output_tokens"),
            usage.Number("cache_read_input_tokens"), usage.Number("cache_creation_input_tokens"));

        var seen = false;
        if (entry["isSidechain"] is not JsonValue side || !side.TryGetValue<bool>(out var isSide) || !isSide)
        {
            if (!_context.TryGetValue(session, out var last) || at >= last.At) _context[session] = (now.Context, model, at);
            seen = Seen(session, at, entry.Text("gitBranch") is { Length: > 0 } branch ? branch : null);
        }
        else if (entry.Text("agentId") is { } agent && (!_subagents.TryGetValue((session, agent), out var previous) || at >= previous.At))
        {
            _subagents[(session, agent)] = (now.Context, at);
        }

        var counted = _messages.GetValueOrDefault(id);
        var total = Tokens.Max(counted, now);
        if (total == counted) return seen;
        _messages[id] = total;
        var local = _local(at);
        var project = entry.Text("cwd") is { } cwd ? ProjectName(cwd) : "?";
        var key = new UsageKey(session, DateOnly.FromDateTime(local.DateTime), local.Hour, model, project);
        _buckets[key] = _buckets.GetValueOrDefault(key) + (total - counted);
        return true;
    }

    private bool AddCodex(string file, string text)
    {
        if (Json.Object(text) is not { } entry || entry["payload"] is not JsonObject payload) return false;
        var known = _codexFiles.TryGetValue(file, out var meta);
        switch (entry.Text("type"))
        {
            case "session_meta" when (payload.Text("id") ?? payload.Text("session_id")) is { } session:
                _codexFiles[file] = (session, payload.Text("cwd") is { } cwd ? ProjectName(cwd) : "?", known ? meta.Model : "codex");
                if (payload["git"].Text("branch") is { Length: > 0 } branch) _codexBranches[session] = branch;
                return false;
            case "turn_context" when known && payload.Text("model") is { } model:
                _codexFiles[file] = meta with { Model = model };
                return false;
            case "event_msg" when known && payload.Text("type") == "token_count" && CodexRollout.Time(entry, out var at):
            {
                var changed = false;
                if (payload["rate_limits"] is JsonObject limits && (CodexQuota is null || at >= CodexQuota.Value.At))
                {
                    var primary = CodexRollout.Window(limits["primary"]);
                    var secondary = CodexRollout.Window(limits["secondary"]);
                    if ((primary ?? secondary) is not null)
                    {
                        CodexQuota = (primary, secondary, at);
                        changed = true;
                    }
                }
                if (payload["info"] is not JsonObject info) return changed;
                if (info.Decimal("model_context_window") is { } window) _windows[meta.Session] = (long)window;
                var last = CodexRollout.Tokens(info["last_token_usage"]);
                if (!_context.TryGetValue(meta.Session, out var before) || at >= before.At)
                    _context[meta.Session] = (last.Input + last.CacheRead + last.CacheWrite, meta.Model, at);
                changed |= Seen(meta.Session, at, _codexBranches.GetValueOrDefault(meta.Session));
                var id = CodexPrefix + meta.Session;
                var counted = _messages.GetValueOrDefault(id);
                var total = Tokens.Max(counted, CodexRollout.Tokens(info["total_token_usage"]));
                if (total == counted) return changed;
                _messages[id] = total;
                var local = _local(at);
                var key = new UsageKey(meta.Session, DateOnly.FromDateTime(local.DateTime), local.Hour, meta.Model, meta.Project);
                _buckets[key] = _buckets.GetValueOrDefault(key) + (total - counted);
                return true;
            }
            default:
                return false;
        }
    }

    public static string ProjectName(string cwd)
    {
        // Un worktree de Claude Code (<repo>/.claude/worktrees/<nombre>) es el mismo proyecto que su repo.
        var path = cwd.Replace('\\', '/').TrimEnd('/');
        var worktree = path.IndexOf("/.claude/worktrees/", StringComparison.Ordinal);
        if (worktree >= 0) path = path[..worktree];
        var slash = path.LastIndexOf('/');
        return slash >= 0 && slash + 1 < path.Length ? path[(slash + 1)..] : path;
    }

    public void Save(string file) => Json.WriteFile(file, new JsonObject
    {
        ["offsets"] = new JsonObject(_offsets.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
        ["messages"] = new JsonObject(_messages.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value.ToArray()))),
        ["buckets"] = new JsonArray([.. _buckets.Select(p => (JsonNode)new JsonArray(p.Key.Session,
            p.Key.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.Key.Hour, p.Key.Model, p.Key.Project, p.Value.ToArray()))]),
        ["context"] = new JsonObject(_context.Select(p => KeyValuePair.Create(p.Key,
            (JsonNode?)new JsonArray(p.Value.Context, p.Value.Model, p.Value.At.ToUnixTimeMilliseconds())))),
        ["info"] = new JsonObject(_info.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)new JsonArray(
            p.Value.First.ToUnixTimeMilliseconds(), p.Value.Last.ToUnixTimeMilliseconds(), (long)p.Value.Active.TotalMilliseconds, p.Value.Branch)))),
        ["codexFiles"] = new JsonObject(_codexFiles.Select(p => KeyValuePair.Create(p.Key,
            (JsonNode?)new JsonArray(p.Value.Session, p.Value.Project, p.Value.Model)))),
        ["windows"] = new JsonObject(_windows.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
        ["codexQuota"] = CodexQuota is not { } q ? null : new JsonObject
        {
            ["primary"] = Save(q.Primary),
            ["secondary"] = Save(q.Secondary),
            ["at"] = q.At.ToUnixTimeMilliseconds(),
        },
    });

    // Guardada con los mismos nombres que da Codex, para leerla igual.
    private static JsonObject? Save(CodexWindow? w) => w is null ? null : new JsonObject
    {
        ["used_percent"] = w.Used,
        ["window_minutes"] = w.Minutes,
        ["resets_at"] = w.ResetsAt?.ToUnixTimeSeconds(),
    };

    public void Load(string file)
    {
        try
        {
            if (!File.Exists(file) || Json.Object(File.ReadAllText(file)) is not { } root) return;
            // Un estado de antes de la 1.4 no tiene cuándo empezó cada sesión: se releen las transcripciones que queden. Lo ya contado no
            // se cuenta otra vez, porque va por el id de cada respuesta.
            var info = root["info"] as JsonObject;
            foreach (var (path, value) in info is null ? [] : root["offsets"] as JsonObject ?? []) _offsets[path] = (long)value!;
            foreach (var (session, value) in info ?? [])
            {
                var a = value!.AsArray();
                _info[session] = new SessionInfo(DateTimeOffset.FromUnixTimeMilliseconds((long)a[0]!),
                    DateTimeOffset.FromUnixTimeMilliseconds((long)a[1]!), TimeSpan.FromMilliseconds((long)a[2]!), (string?)a[3]);
            }
            foreach (var (id, value) in root["messages"] as JsonObject ?? []) _messages[id] = Tokens.From(value);
            foreach (var item in root["buckets"] as JsonArray ?? [])
            {
                var a = item!.AsArray();
                var day = DateOnly.ParseExact((string)a[1]!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                _buckets[new UsageKey((string)a[0]!, day, (int)a[2]!, (string)a[3]!, (string)a[4]!)] = Tokens.From(a[5]);
            }
            foreach (var (session, value) in root["context"] as JsonObject ?? [])
            {
                var a = value!.AsArray();
                _context[session] = ((long)a[0]!, (string)a[1]!, DateTimeOffset.FromUnixTimeMilliseconds((long)a[2]!));
            }
            foreach (var (path, value) in root["codexFiles"] as JsonObject ?? [])
            {
                var a = value!.AsArray();
                _codexFiles[path] = ((string)a[0]!, (string)a[1]!, (string)a[2]!);
            }
            foreach (var (session, value) in root["windows"] as JsonObject ?? []) _windows[session] = (long)value!;
            if (root["codexQuota"] is JsonObject quota)
                CodexQuota = (CodexRollout.Window(quota["primary"]), CodexRollout.Window(quota["secondary"]),
                    DateTimeOffset.FromUnixTimeMilliseconds(quota.Number("at")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException
            or ArgumentException or NullReferenceException)
        {
            // Un estado roto se descarta y se vuelve a contar lo que quede en disco.
            _offsets.Clear();
            _messages.Clear();
            _buckets.Clear();
            _context.Clear();
            _info.Clear();
            _codexFiles.Clear();
            _windows.Clear();
            CodexQuota = null;
        }
    }
}
