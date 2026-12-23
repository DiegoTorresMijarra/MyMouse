using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AiVerse;

/// <summary>Un agente que herdr ve en uno de sus paneles.</summary>
public sealed record HerdrAgent(string PaneId, string? Kind, string Agent, string? SessionId, SessionState State, string? Name, string? Cwd, string? Detail);

/// <summary>
/// herdr (https://herdr.dev), la fuente opcional: un multiplexor de terminal que sabe qué agente hay en cada panel y en qué estado
/// (<c>idle</c>, <c>working</c>, <c>blocked</c>, <c>done</c>). Se lee con su CLI (<c>herdr api snapshot</c>), como recomienda su
/// documentación, sin depender del nombre de su tubería. Solo lee: no manda nada a los paneles.
/// </summary>
public static class Herdr
{
    /// <summary>El <c>herdr.exe</c> del PATH (u otro programa), o <c>null</c> si no está instalado.</summary>
    public static string? Find(string name = "herdr")
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var exe = Path.Combine(dir.Trim('"'), OperatingSystem.IsWindows() ? name + ".exe" : name);
                if (File.Exists(exe)) return exe;
            }
            catch (ArgumentException)
            {
                // Una entrada del PATH con caracteres raros: se salta.
            }
        }
        return null;
    }

    /// <summary>
    /// Lanza <c>herdr api snapshot</c> y devuelve lo que contesta: la foto de la sesión, o <c>null</c> si su servidor no está en marcha
    /// o no contesta a tiempo.
    /// </summary>
    public static async Task<JsonObject?> SnapshotAsync(string exe, CancellationToken cancel) =>
        await RunAsync(exe, ["api", "snapshot"], cancel) is { Output: var output } ? Snapshot(Json.Object(output)) : null;

    /// <summary>Lanza el CLI de herdr y devuelve lo que escribe y si fue bien, o <c>null</c> si no contesta en 5 s.</summary>
    public static async Task<(string Output, bool Ok)?> RunAsync(string exe, string[] arguments, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var process = Process.Start(start);
        if (process is null) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var reading = process.StandardOutput.ReadToEndAsync(timeout.Token);
            _ = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (await reading, process.ExitCode == 0);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            return null;
        }
    }

    /// <summary>
    /// La foto que hay en la respuesta de <c>herdr api snapshot</c>: <c>{id, result: {type: "session_snapshot", snapshot}}</c> en la 0.9.
    /// Con el servidor parado viene <c>error</c>, y se devuelve <c>null</c>.
    /// </summary>
    public static JsonObject? Snapshot(JsonObject? answer) =>
        new[] { answer?["result"]?["snapshot"], answer?["result"], answer }.OfType<JsonObject>().FirstOrDefault(o => o["agents"] is JsonArray);

    /// <summary>Los agentes de la foto. Los paneles sin agente no cuentan.</summary>
    public static List<HerdrAgent> Agents(JsonObject snapshot)
    {
        List<HerdrAgent> agents = [];
        if (snapshot["agents"] is not JsonArray list) return agents;
        foreach (var node in list)
        {
            if (node is not JsonObject a || a.Text("pane_id") is not { Length: > 0 } pane) continue;
            var kind = a.Text("agent");
            var status = a.Text("agent_status");
            if (kind is null && status is null or "unknown") continue;
            var session = a["agent_session"] is JsonObject s && s.Text("kind") == "id" ? s.Text("value") : null;
            var state = status switch
            {
                "working" => SessionState.Working,
                "blocked" => SessionState.Waiting,
                _ => SessionState.Idle,
            };
            var labels = a["state_labels"] is JsonObject l
                ? string.Join(", ", l.Select(p => p.Value is JsonValue v && v.TryGetValue<string>(out var t) ? t : null).OfType<string>())
                : null;
            agents.Add(new HerdrAgent(pane, kind, a.Text("display_agent") ?? kind ?? "agent", session, state,
                a.Text("name") ?? a.Text("title"), a.Text("foreground_cwd") ?? a.Text("cwd"), labels is { Length: > 0 } ? labels : null));
        }
        return agents;
    }
}
