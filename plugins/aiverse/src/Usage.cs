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
/// El consumo, sacado de las transcripciones de Claude Code (<c>~/.claude/projects/**/*.jsonl</c>). Se lee solo lo nuevo de cada
/// fichero y lo contado se guarda, porque Claude Code borra las transcripciones viejas. Una respuesta se repite en varias líneas (y
/// en las sesiones reanudadas): se cuenta una vez, por su id.
/// </summary>
public sealed class Usage
{
    private readonly Dictionary<string, long> _offsets = [];
    private readonly Dictionary<string, Tokens> _messages = [];
    private readonly Dictionary<UsageKey, Tokens> _buckets = [];
    private readonly Dictionary<string, (long Context, string Model, DateTimeOffset At)> _context = [];
    private readonly Func<DateTimeOffset, DateTimeOffset> _local;

    public Usage(Func<DateTimeOffset, DateTimeOffset>? local = null) => _local = local ?? (t => t.ToLocalTime());

    public IReadOnlyDictionary<UsageKey, Tokens> Buckets => _buckets;

    public (long Context, string Model)? Context(string session) =>
        _context.TryGetValue(session, out var c) ? (c.Context, c.Model) : null;

    /// <summary>
    /// Lee lo nuevo de las transcripciones. Devuelve si cambió algo. La primera vez puede tardar: <paramref name="gate"/> se toma solo
    /// fichero a fichero, para que entre medias se pueda seguir mirando el consumo y atendiendo a las sesiones.
    /// </summary>
    public bool Scan(string folder, object? gate = null)
    {
        gate ??= new object();
        var changed = false;
        if (!Directory.Exists(folder)) return false;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(folder, "*.jsonl", options))
        {
            try
            {
                lock (gate) changed |= ReadFile(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Se lee en la siguiente vuelta.
            }
        }
        return changed;
    }

    private bool ReadFile(string file)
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
                changed |= Add(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length));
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

        if (entry["isSidechain"] is not JsonValue side || !side.TryGetValue<bool>(out var isSide) || !isSide)
        {
            if (!_context.TryGetValue(session, out var last) || at >= last.At) _context[session] = (now.Context, model, at);
        }

        var counted = _messages.GetValueOrDefault(id);
        var total = Tokens.Max(counted, now);
        if (total == counted) return false;
        _messages[id] = total;
        var local = _local(at);
        var project = entry.Text("cwd") is { } cwd ? ProjectName(cwd) : "?";
        var key = new UsageKey(session, DateOnly.FromDateTime(local.DateTime), local.Hour, model, project);
        _buckets[key] = _buckets.GetValueOrDefault(key) + (total - counted);
        return true;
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
    });

    public void Load(string file)
    {
        try
        {
            if (!File.Exists(file) || Json.Object(File.ReadAllText(file)) is not { } root) return;
            foreach (var (path, value) in root["offsets"] as JsonObject ?? []) _offsets[path] = (long)value!;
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException
            or ArgumentException or NullReferenceException)
        {
            // Un estado roto se descarta y se vuelve a contar lo que quede en disco.
            _offsets.Clear();
            _messages.Clear();
            _buckets.Clear();
            _context.Clear();
        }
    }
}
