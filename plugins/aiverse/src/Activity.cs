using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>Una cosa que ha hecho una sesión: la herramienta, sobre qué, y el subagente que la usó (<c>null</c>: la sesión misma).</summary>
public sealed record Activity(DateTimeOffset At, string Tool, string? What, string? Agent)
{
    private const int MaxLength = 160;
    // Los que dicen mejor qué hace cada herramienta, por orden. Del contenido (lo que escribe o cambia) no se coge nada.
    private static readonly string[] Fields =
        ["file_path", "notebook_path", "command", "pattern", "description", "url", "query", "path", "subject", "skill"];

    /// <summary>
    /// Sobre qué trabaja una herramienta, en una línea: el fichero (sin la carpeta de la sesión), el comando, lo que busca… Solo se
    /// enseña en la página: no se guarda en disco.
    /// </summary>
    public static string? Describe(JsonNode? input, string? cwd)
    {
        if (input is not JsonObject o) return null;
        foreach (var field in Fields)
        {
            var text = o[field] is JsonArray list // Codex da el comando en trozos
                ? string.Join(' ', list.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>())
                : o.Text(field);
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (field.EndsWith("path", StringComparison.Ordinal)) text = Relative(text, cwd);
            text = text.Trim();
            var end = text.IndexOfAny(['\r', '\n']);
            if (end >= 0) text = text[..end].TrimEnd() + "…";
            return text.Length > MaxLength ? text[..MaxLength] + "…" : text;
        }
        return null;
    }

    private static string Relative(string path, string? cwd)
    {
        var clean = path.Replace('\\', '/');
        var folder = cwd?.Replace('\\', '/').TrimEnd('/') + "/";
        return folder.Length > 1 && clean.Length > folder.Length && clean.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            ? clean[folder.Length..]
            : clean;
    }
}

/// <summary>Un subagente de una sesión. Al terminar se queda a la vista hasta que el usuario pide otra cosa.</summary>
public sealed class Subagent
{
    public required string Type { get; init; }
    public bool Done { get; set; }
}
