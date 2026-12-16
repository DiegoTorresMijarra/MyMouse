using System.ComponentModel;
using System.Diagnostics;

namespace AiVerse;

/// <summary>
/// Las sesiones de Claude Code abiertas, según <c>~/.claude/sessions/&lt;pid&gt;.json</c>. No está documentado: es un complemento de
/// los hooks, y si cambia de forma solo se pierde el descubrimiento de las sesiones que ya estaban abiertas.
/// </summary>
public static class ClaudeRegistry
{
    public static List<RegisteredSession> Read(string folder, Func<int, bool>? alive = null)
    {
        alive ??= IsAlive;
        List<RegisteredSession> list = [];
        if (!Directory.Exists(folder)) return list;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                if (Json.Object(File.ReadAllText(file)) is not { } o || o.Text("sessionId") is not { } id) continue;
                if (!alive((int)o.Number("pid"))) continue;
                var at = o.Number("statusUpdatedAt");
                list.Add(new RegisteredSession(id, o.Text("cwd"), o.Text("name"), o.Text("status"),
                    DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(at, 0, 253_402_300_799_000))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Se está escribiendo: se lee en la siguiente vuelta.
            }
        }
        return list;
    }

    private static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return true; // existe, pero no se deja preguntar
        }
    }
}
