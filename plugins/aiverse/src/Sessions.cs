using System.Text.Json.Nodes;

namespace AiVerse;

public enum SessionState
{
    Idle,
    Working,
    Waiting,
}

/// <summary>Una sesión de un agente que está abierta ahora.</summary>
public sealed class Session
{
    public required string Id { get; init; }
    public string Agent { get; set; } = "claude";
    public string? Cwd { get; set; }
    public string? Name { get; set; }
    public SessionState State { get; set; }
    /// <summary>En qué está: la herramienta que usa o lo que pregunta.</summary>
    public string? Detail { get; set; }
    public DateTimeOffset Since { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public string? Transcript { get; set; }
    /// <summary>Se ha visto en el registro de sesiones de Claude Code: cuando desaparece de él, está cerrada.</summary>
    public bool Registered { get; set; }
    public Dictionary<string, Subagent> Subagents { get; } = [];
    /// <summary>Lo último que ha hecho, de lo más viejo a lo más nuevo. Solo en memoria.</summary>
    public List<Activity> Activity { get; } = [];
    /// <summary>Está en un panel de herdr.</summary>
    public bool InHerdr { get; set; }
}

/// <summary>Una sesión viva según <c>~/.claude/sessions</c>.</summary>
public sealed record RegisteredSession(string Id, string? Cwd, string? Name, string? Status, DateTimeOffset StatusAt);

/// <summary>El estado de las sesiones, a partir de los hooks y del registro. No es seguro entre hilos: lo protege quien lo usa.</summary>
public sealed class Sessions
{
    // Sin registro que la confirme, una sesión de la que no se sabe nada en este tiempo se da por cerrada.
    private static readonly TimeSpan Forget = TimeSpan.FromHours(12);

    private const int MaxActivity = 30;

    private readonly Dictionary<string, Session> _sessions = [];

    public IReadOnlyCollection<Session> All => _sessions.Values;

    public int Count(SessionState state) => _sessions.Values.Count(s => s.State == state);

    /// <summary>
    /// Aplica el JSON que un hook de Claude Code (o de Codex, que manda lo mismo) recibe. Devuelve la sesión si acaba de ponerse a
    /// esperar al usuario.
    /// </summary>
    public Session? Apply(JsonObject hook, DateTimeOffset now, string agentName = "claude")
    {
        if (hook.Text("session_id") is not { Length: > 0 } id || hook.Text("hook_event_name") is not { } name) return null;
        if (name == "SessionEnd")
        {
            _sessions.Remove(id);
            return null;
        }
        var session = Get(id, now);
        session.Agent = agentName;
        session.LastSeen = now;
        session.Cwd ??= hook.Text("cwd");
        session.Transcript = hook.Text("transcript_path") ?? session.Transcript;
        var agent = hook.Text("agent_id");
        var tool = hook.Text("tool_name");
        var before = session.State;
        if (name == "PreToolUse" && tool is not null) Note(session, hook, tool, agent, now);
        switch (name)
        {
            case "SessionStart":
                if (hook.Text("source") != "compact") Set(session, SessionState.Idle, null, now);
                break;
            case "UserPromptSubmit":
                foreach (var done in session.Subagents.Where(p => p.Value.Done).Select(p => p.Key).ToList()) session.Subagents.Remove(done);
                Set(session, SessionState.Working, null, now);
                break;
            case "PreToolUse" when tool is "AskUserQuestion" or "ExitPlanMode":
            case "PermissionRequest":
                Set(session, SessionState.Waiting, tool, now);
                break;
            case "PreToolUse":
            case "PostToolUse":
                Set(session, SessionState.Working, tool, now);
                break;
            case "PreCompact":
                Set(session, SessionState.Working, "compact", now);
                break;
            case "Notification":
                if (hook.Text("notification_type") is "permission_prompt" or "agent_needs_input" or "elicitation_dialog")
                    Set(session, SessionState.Waiting, session.Detail, now);
                else if (hook.Text("notification_type") == "idle_prompt")
                    Set(session, SessionState.Idle, null, now);
                break;
            case "SubagentStart" when agent is not null:
                session.Subagents[agent] = new Subagent { Type = hook.Text("agent_type") ?? "agent" };
                Set(session, SessionState.Working, session.Detail, now);
                break;
            case "SubagentStop" when agent is not null:
                if (session.Subagents.TryGetValue(agent, out var stopped)) stopped.Done = true;
                break;
            case "Stop":
            case "StopFailure":
            case "Interrupt": // de Codex: el usuario paró el turno
                // Un subagente en segundo plano puede seguir: se quita con su SubagentStop.
                Set(session, SessionState.Idle, name == "StopFailure" ? hook.Text("error") : null, now);
                break;
        }
        return before != SessionState.Waiting && session.State == SessionState.Waiting ? session : null;
    }

    /// <summary>
    /// Pone al día las sesiones con el registro de Claude Code: descubre las que ya estaban abiertas, quita las cerradas y corrige el
    /// estado si el registro es más nuevo que el último hook. Devuelve las que acaban de ponerse a esperar.
    /// </summary>
    public List<Session> Sync(IReadOnlyList<RegisteredSession> registry, DateTimeOffset now)
    {
        List<Session> waiting = [];
        var live = registry.Select(r => r.Id).ToHashSet();
        foreach (var gone in _sessions.Values.Where(s => !live.Contains(s.Id) && (s.Registered || now - s.LastSeen > Forget)).ToList())
            _sessions.Remove(gone.Id);
        foreach (var entry in registry)
        {
            var isNew = !_sessions.ContainsKey(entry.Id);
            var session = Get(entry.Id, now);
            session.Registered = true;
            session.Cwd ??= entry.Cwd;
            session.Name = entry.Name ?? session.Name;
            session.LastSeen = now;
            SessionState? state = entry.Status switch
            {
                "busy" => SessionState.Working,
                "waiting" => SessionState.Waiting,
                "idle" => SessionState.Idle,
                _ => null,
            };
            if (state is not { } value) continue;
            if (!isNew && entry.StatusAt <= session.Since) continue;
            var before = session.State;
            var at = entry.StatusAt > DateTimeOffset.UnixEpoch && entry.StatusAt < now ? entry.StatusAt : now;
            Set(session, value, value == SessionState.Idle ? null : session.Detail, at);
            if (!isNew && before != SessionState.Waiting && value == SessionState.Waiting) waiting.Add(session);
        }
        return waiting;
    }

    /// <summary>Las sesiones que solo se conocen por herdr llevan este prefijo y el id de su panel.</summary>
    public const string HerdrPrefix = "herdr:";

    /// <summary>
    /// Pone al día las sesiones con lo que ve herdr. Una sesión de Claude Code que ya se conoce solo se marca: su estado sigue saliendo
    /// de los hooks, que son más finos. Los demás agentes salen como sesiones propias, que se van al cerrarse su panel (o con una lista
    /// vacía, si herdr se para o se apaga). Devuelve las que acaban de ponerse a esperar.
    /// </summary>
    public List<Session> SyncHerdr(IReadOnlyList<HerdrAgent> agents, DateTimeOffset now)
    {
        List<Session> waiting = [];
        HashSet<string> seen = [];
        foreach (var s in _sessions.Values) s.InHerdr = false;
        foreach (var a in agents)
        {
            if (a.SessionId is { } known && _sessions.TryGetValue(known, out var claude))
            {
                claude.InHerdr = true;
                continue;
            }
            // Una de Claude Code que todavía no ha llegado por el registro: llegará en la siguiente vuelta, sin duplicarla.
            if (a.Kind == "claude" && a.SessionId is not null) continue;
            var id = HerdrPrefix + a.PaneId;
            seen.Add(id);
            var isNew = !_sessions.ContainsKey(id);
            var session = Get(id, now);
            session.Agent = a.Kind ?? a.Agent;
            session.InHerdr = true;
            session.Name = a.Name ?? a.Agent;
            session.Cwd = a.Cwd ?? session.Cwd;
            session.LastSeen = now;
            var before = session.State;
            Set(session, a.State, a.Detail, now);
            if (!isNew && before != SessionState.Waiting && a.State == SessionState.Waiting) waiting.Add(session);
        }
        foreach (var gone in _sessions.Keys.Where(k => k.StartsWith(HerdrPrefix, StringComparison.Ordinal) && !seen.Contains(k)).ToList())
            _sessions.Remove(gone);
        return waiting;
    }

    private static void Note(Session session, JsonObject hook, string tool, string? agent, DateTimeOffset now)
    {
        var who = agent is null ? null : hook.Text("agent_type") ?? session.Subagents.GetValueOrDefault(agent)?.Type;
        session.Activity.Add(new Activity(now, tool, AiVerse.Activity.Describe(hook["tool_input"], session.Cwd), who));
        if (session.Activity.Count > MaxActivity) session.Activity.RemoveAt(0);
    }

    private Session Get(string id, DateTimeOffset now)
    {
        if (!_sessions.TryGetValue(id, out var session))
            _sessions[id] = session = new Session { Id = id, Since = DateTimeOffset.MinValue, LastSeen = now };
        return session;
    }

    private static void Set(Session session, SessionState state, string? detail, DateTimeOffset now)
    {
        if (session.State != state || session.Since == DateTimeOffset.MinValue) session.Since = now;
        session.State = state;
        session.Detail = detail;
    }
}
