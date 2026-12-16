using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>
/// Pone y quita los hooks de AiVerse en los ajustes de usuario de Claude Code (<c>settings.json</c>). Cada hook lanza el CLI de
/// MyMouse sin shell y en segundo plano (<c>mymouse send aiverse agent.event -</c>): no frena al agente y, si MyMouse está cerrada,
/// no le enseña ningún error. Solo toca sus propias entradas; las demás se quedan como estaban.
/// </summary>
public static class ClaudeHooks
{
    public static readonly string[] Events =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "Notification",
        "SubagentStart", "SubagentStop", "PreCompact", "Stop", "StopFailure", "SessionEnd",
    ];

    private static readonly string[] Arguments = ["send", "aiverse", "agent.event", "-"];

    /// <summary>Añade (o pone al día) los hooks. Devuelve <c>null</c> si fue bien o el motivo por el que no se tocó nada.</summary>
    public static string? Install(string settings, string cli, string? backup = null) =>
        SettingsFile.Change(settings, backup, root => Add(root, cli));

    /// <summary>Quita los hooks de AiVerse.</summary>
    public static string? Uninstall(string settings, string? backup = null) =>
        SettingsFile.Change(settings, backup, root =>
        {
            Remove(root);
            return null;
        });

    /// <summary>Añade los hooks a los ajustes ya leídos. Si devuelve un motivo, los ajustes no se deben guardar.</summary>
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
            groups.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = cli,
                    ["args"] = new JsonArray([.. Arguments.Select(a => (JsonNode)a)]),
                    ["async"] = true,
                    ["timeout"] = 10,
                }),
            });
        }
        return null;
    }

    /// <summary>Quita los hooks de AiVerse de los ajustes ya leídos.</summary>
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
                if (!IsOurs(handlers[j])) continue;
                handlers.RemoveAt(j);
                removed = true;
                if (handlers.Count == 0) groups.RemoveAt(i);
            }
        }
        return removed;
    }

    private static bool IsOurs(JsonNode? handler) =>
        handler is JsonObject o && o["args"] is JsonArray args
        && args.Select(a => a is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).SequenceEqual(Arguments);
}

/// <summary>Un fichero de ajustes en JSON de un agente (<c>settings.json</c> de Claude Code, <c>hooks.json</c> de Codex), que AiVerse cambia sin tocar lo que no es suyo.</summary>
public static class SettingsFile
{
    /// <summary>
    /// Lee los ajustes, les aplica <paramref name="change"/> y los guarda si cambiaron, con una copia de antes en
    /// <paramref name="backup"/>. Si <paramref name="change"/> devuelve un motivo, o el fichero no se entiende, no se guarda nada.
    /// </summary>
    public static string? Change(string settings, string? backup, Func<JsonObject, string?> change)
    {
        try
        {
            var text = File.Exists(settings) ? File.ReadAllText(settings) : "{}";
            // Si no se entiende el fichero, no se reescribe: se perdería lo que tiene.
            if (Json.Object(string.IsNullOrWhiteSpace(text) ? "{}" : text) is not { } root)
                return $"{settings} no es un JSON válido";
            var before = root.ToJsonString();
            if (change(root) is { } problem) return problem;
            if (root.ToJsonString() == before) return null;
            if (backup is not null && File.Exists(settings))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(settings, backup, overwrite: true);
            }
            Json.WriteFile(settings, root);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return ex.Message;
        }
    }
}
