using System.Globalization;
using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>
/// Los hooks de AiVerse en Codex CLI (<c>~/.codex/hooks.json</c>). Son como los de Claude Code, pero con el comando en una cadena que
/// Codex lanza con el shell del usuario (PowerShell en Windows), y Codex no los ejecuta hasta que el usuario los aprueba con
/// <c>/hooks</c>. AiVerse no puede aprobarlos por él. Sin probar con un Codex real: sale de su documentación y su código fuente.
/// </summary>
public static class CodexHooks
{
    public const string Topic = "codex.event";

    public static readonly string[] Events =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "SubagentStart", "SubagentStop",
        "PreCompact", "Stop", "Interrupt", "SessionEnd",
    ];

    private const string Arguments = "send aiverse " + Topic + " -";

    /// <summary>
    /// El comando: la ruta tal cual si no tiene espacios (vale en PowerShell, cmd y sh), o con <c>&amp; '…'</c> si los tiene (PowerShell,
    /// el shell de Codex en Windows).
    /// </summary>
    public static string Command(string cli) =>
        cli.Contains(' ') ? $"& '{cli.Replace("'", "''")}' {Arguments}" : $"{cli} {Arguments}";

    /// <summary>Añade (o pone al día) los hooks en el <c>hooks.json</c> ya leído.</summary>
    public static string? Add(JsonObject root, string cli)
    {
        if (root["hooks"] is not (null or JsonObject)) return "«hooks» no es un objeto";
        var hooks = root["hooks"] as JsonObject;
        if (hooks is null) root["hooks"] = hooks = [];
        foreach (var name in Events)
        {
            if (hooks[name] is not (null or JsonArray)) return $"«hooks.{name}» no es una lista";
            var groups = hooks[name] as JsonArray;
            if (groups is null) hooks[name] = groups = [];
            RemoveOurs(groups);
            var command = Command(cli);
            groups.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = command,
                    ["commandWindows"] = command,
                    ["async"] = true,
                    ["timeout"] = 10,
                }),
            });
        }
        return null;
    }

    /// <summary>Quita los hooks de AiVerse del <c>hooks.json</c> ya leído.</summary>
    public static void Remove(JsonObject root)
    {
        if (root["hooks"] is not JsonObject hooks) return;
        foreach (var (name, value) in hooks.ToList())
        {
            if (value is JsonArray groups && RemoveOurs(groups) && groups.Count == 0) hooks.Remove(name);
        }
        if (hooks.Count == 0) root.Remove("hooks");
    }

    private static bool RemoveOurs(JsonArray groups)
    {
        var removed = false;
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (groups[i] is not JsonObject group || group["hooks"] is not JsonArray handlers) continue;
            for (var j = handlers.Count - 1; j >= 0; j--)
            {
                if (handlers[j].Text("command")?.EndsWith(" " + Arguments, StringComparison.Ordinal) != true) continue;
                handlers.RemoveAt(j);
                removed = true;
                if (handlers.Count == 0) groups.RemoveAt(i);
            }
        }
        return removed;
    }
}

/// <summary>Una ventana de la cuota de Codex: el % gastado, cuánto dura y cuándo se renueva.</summary>
public sealed record CodexWindow(double Used, long? Minutes, DateTimeOffset? ResetsAt);

/// <summary>
/// Lo que AiVerse lee de las sesiones de Codex (<c>~/.codex/sessions/**/rollout-*.jsonl</c>): la primera línea
/// (<c>session_meta</c>) da la sesión y su carpeta, <c>turn_context</c> el modelo, y cada <c>token_count</c> los tokens acumulados de la
/// sesión, el contexto de la última petición y la cuota. Sin probar con un Codex real: sale de su código fuente.
/// </summary>
public static class CodexRollout
{
    /// <summary>
    /// Los tokens de Codex en las cuatro columnas de AiVerse. En OpenAI, <c>input_tokens</c> incluye lo leído de la caché y
    /// <c>output_tokens</c> incluye el razonamiento.
    /// </summary>
    public static Tokens Tokens(JsonNode? usage)
    {
        var input = usage.Number("input_tokens");
        var cached = usage.Number("cached_input_tokens");
        return new Tokens(Math.Max(0, input - cached), usage.Number("output_tokens"), cached, usage.Number("cache_write_input_tokens"));
    }

    public static CodexWindow? Window(JsonNode? node) => node.Decimal("used_percent") is { } used
        ? new CodexWindow(used, node.Decimal("window_minutes") is { } m ? (long)m : null,
            node.Decimal("resets_at") is { } r ? DateTimeOffset.FromUnixTimeSeconds((long)r) : null)
        : null;

    public static bool Time(JsonObject entry, out DateTimeOffset at) =>
        DateTimeOffset.TryParse(entry.Text("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at);
}
