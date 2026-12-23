using System.Text;
using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>Un mensaje de una sesión, en una línea y recortado. <paramref name="User"/>: lo escribió el usuario; si no, el agente.</summary>
public sealed record SessionMessage(bool User, string Text);

/// <summary>La carpeta donde empezó una sesión y su primer y último mensaje.</summary>
public sealed record SessionText(string? Cwd, SessionMessage? First, SessionMessage? Last);

/// <summary>
/// Lee de las transcripciones lo que hace falta para reconocer una sesión en el Historial y volver a abrirla. Solo mira el principio
/// y el final de cada fichero, y se queda con lo leído en memoria mientras el fichero no cambie. No guarda nada en disco.
/// </summary>
public sealed class Transcripts
{
    private const int MaxLength = 300;
    private const long MaxHead = 8 * 1024 * 1024;
    private const long MaxTail = 8 * 1024 * 1024;

    private readonly Dictionary<string, (long Length, SessionText Text)> _read = [];

    /// <summary>Lo que dice el fichero, o <c>null</c> si ya no está o no se puede leer.</summary>
    public SessionText? Read(string file, bool codex)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return null;
            lock (_read)
            {
                if (_read.TryGetValue(file, out var known) && known.Length == info.Length) return known.Text;
            }
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            var (cwd, first) = Head(stream, codex);
            var text = new SessionText(cwd, first, Tail(stream, length, codex));
            lock (_read) _read[file] = (length, text);
            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Completa el historial de la página: el primer y el último mensaje, y si la sesión se puede volver a abrir.</summary>
    public void Complete(JsonObject consumption, IReadOnlyDictionary<string, (string File, bool Codex)> files)
    {
        foreach (var item in consumption["history"]!.AsArray().OfType<JsonObject>())
        {
            if (item.Text("id") is not { } id || !files.TryGetValue(id, out var where) || Read(where.File, where.Codex) is not { } text) continue;
            item["firstMessage"] = Json(text.First);
            item["lastMessage"] = Json(text.Last);
            item["canOpen"] = Opener.CanOpen(id, text.Cwd);
        }
    }

    private static JsonObject? Json(SessionMessage? m) => m is null ? null : new JsonObject { ["user"] = m.User, ["text"] = m.Text };

    private static (string? Cwd, SessionMessage? First) Head(FileStream stream, bool codex)
    {
        stream.Position = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 64 * 1024, leaveOpen: true);
        string? cwd = null;
        long read = 0;
        while (read < MaxHead && reader.ReadLine() is { } line)
        {
            read += line.Length;
            if (AiVerse.Json.Object(line) is not { } entry) continue;
            cwd ??= (codex ? entry["payload"] : entry).Text("cwd");
            if (Message(entry, codex) is { User: true } message) return (cwd, message);
        }
        return (cwd, null);
    }

    private static SessionMessage? Tail(FileStream stream, long length, bool codex)
    {
        for (long size = 128 * 1024; ; size *= 4)
        {
            size = Math.Min(size, length);
            stream.Position = length - size;
            var bytes = new byte[size];
            var got = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            var lines = Encoding.UTF8.GetString(bytes, 0, got).Split('\n');
            // La primera línea puede estar cortada, salvo que se haya leído desde el principio.
            for (var i = lines.Length - 1; i >= (size == length ? 0 : 1); i--)
            {
                if (lines[i].Length > 0 && AiVerse.Json.Object(lines[i]) is { } entry && Message(entry, codex) is { } message) return message;
            }
            if (size == length || size >= MaxTail) return null;
        }
    }

    /// <summary>El mensaje de una línea, o <c>null</c> si es otra cosa: una herramienta, un subagente, un comando o algo que añade el agente.</summary>
    public static SessionMessage? Message(JsonObject entry, bool codex)
    {
        if (codex)
        {
            if (entry.Text("type") != "event_msg" || entry["payload"] is not JsonObject payload) return null;
            return payload.Text("type") switch
            {
                "user_message" => Clean(true, payload.Text("message")),
                "agent_message" => Clean(false, payload.Text("message")),
                _ => null,
            };
        }
        var user = entry.Text("type") == "user";
        if (!user && entry.Text("type") != "assistant") return null;
        if (Is(entry, "isSidechain") || Is(entry, "isMeta") || Is(entry, "isCompactSummary") || entry["message"] is not JsonObject message) return null;
        var text = message.Text("content");
        if (text is null && message["content"] is JsonArray parts)
        {
            text = string.Join(' ', parts.Where(p => p.Text("type") == "text").Select(p => p.Text("text")).OfType<string>()
                .Where(t => !(user && Added(t))));
        }
        return user && text is not null && Added(text) ? null : Clean(user, text);
    }

    // Lo que Claude Code mete en los mensajes del usuario va entre etiquetas: <command-name>, <system-reminder>, <task-notification>…
    private static bool Added(string text)
    {
        var start = text.TrimStart();
        return start.StartsWith("Caveat:", StringComparison.Ordinal) || start.StartsWith("[Request interrupted", StringComparison.Ordinal)
            || (start.Length > 1 && start[0] == '<' && char.IsAsciiLetterLower(start[1]) && start.IndexOf('>') is > 0 and < 80);
    }

    private static bool Is(JsonObject entry, string name) => entry[name] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    private static SessionMessage? Clean(bool user, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Para una línea basta con el principio: así un mensaje enorme no cuesta más.
        var line = string.Join(' ', text[..Math.Min(text.Length, 4 * MaxLength)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length == 0) return null;
        return new SessionMessage(user, line.Length > MaxLength ? line[..MaxLength].TrimEnd() + "…" : line);
    }
}
