using System.Text.Json.Nodes;
using AiVerse;
using MyMouse.Plugins;

namespace AiVerse.Tests;

public sealed class AiVerseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aiverse-tests").FullName;
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static JsonObject Hook(string name, string session = "s1", params (string Key, string Value)[] more)
    {
        var o = new JsonObject { ["session_id"] = session, ["hook_event_name"] = name, ["cwd"] = @"C:\dev\demo" };
        foreach (var (key, value) in more) o[key] = value;
        return o;
    }

    [Fact]
    public void The_manifest_is_valid()
    {
        var result = ManifestReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "aiverse", "plugin.json")));
        Assert.NotNull(result.Manifest);
        Assert.Equal("aiverse", result.Manifest.Id);
    }

    [Fact]
    public void Hooks_move_a_session_between_working_waiting_and_idle()
    {
        var sessions = new Sessions();
        sessions.Apply(Hook("SessionStart"), Now);
        Assert.Equal(SessionState.Idle, Assert.Single(sessions.All).State);
        sessions.Apply(Hook("UserPromptSubmit"), Now);
        Assert.Equal(1, sessions.Count(SessionState.Working));

        var waiting = sessions.Apply(Hook("PermissionRequest", more: ("tool_name", "Bash")), Now);
        Assert.Equal("Bash", waiting?.Detail);
        Assert.Null(sessions.Apply(Hook("Notification", more: ("notification_type", "permission_prompt")), Now)); // ya esperaba

        sessions.Apply(Hook("PostToolUse", more: ("tool_name", "Bash")), Now);
        Assert.Equal(1, sessions.Count(SessionState.Working));
        sessions.Apply(Hook("Stop"), Now);
        Assert.Equal(1, sessions.Count(SessionState.Idle));
        sessions.Apply(Hook("SessionEnd"), Now);
        Assert.Empty(sessions.All);
    }

    [Fact]
    public void Subagents_are_listed_while_they_run()
    {
        var sessions = new Sessions();
        sessions.Apply(Hook("SubagentStart", more: [("agent_id", "a1"), ("agent_type", "Explore")]), Now);
        Assert.Equal("Explore", Assert.Single(Assert.Single(sessions.All).Subagents).Value);
        sessions.Apply(Hook("SubagentStop", more: ("agent_id", "a1")), Now);
        Assert.Empty(Assert.Single(sessions.All).Subagents);
    }

    [Fact]
    public void The_registry_finds_open_sessions_and_removes_closed_ones()
    {
        var sessions = new Sessions();
        sessions.Sync([new RegisteredSession("s1", @"C:\dev\demo", "Mi sesión", "busy", Now)], Now);
        var session = Assert.Single(sessions.All);
        Assert.Equal((SessionState.Working, "Mi sesión"), (session.State, session.Name));

        // Un hook más nuevo gana a un registro viejo; un registro más nuevo gana al hook.
        sessions.Apply(Hook("PermissionRequest"), Now.AddSeconds(1));
        sessions.Sync([new RegisteredSession("s1", null, null, "busy", Now)], Now.AddSeconds(2));
        Assert.Equal(SessionState.Waiting, session.State);
        sessions.Sync([new RegisteredSession("s1", null, null, "idle", Now.AddSeconds(3))], Now.AddSeconds(4));
        Assert.Equal(SessionState.Idle, session.State);

        sessions.Sync([], Now.AddSeconds(5));
        Assert.Empty(sessions.All);
    }

    [Fact]
    public void The_registry_reads_only_live_processes()
    {
        File.WriteAllText(Path.Combine(_dir, "1.json"), """{"pid":1,"sessionId":"a","cwd":"x","status":"busy","statusUpdatedAt":1000}""");
        File.WriteAllText(Path.Combine(_dir, "2.json"), """{"pid":2,"sessionId":"b"}""");
        File.WriteAllText(Path.Combine(_dir, "3.json"), "{ roto");
        var found = Assert.Single(ClaudeRegistry.Read(_dir, pid => pid == 1));
        Assert.Equal(("a", "busy"), (found.Id, found.Status));
    }

    [Fact]
    public void Hooks_are_added_once_and_removed_without_touching_the_others()
    {
        var settings = Path.Combine(_dir, "settings.json");
        const string original = """{"model":"x","hooks":{"Stop":[{"hooks":[{"type":"command","command":"mío.cmd"}]}]}}""";
        File.WriteAllText(settings, original);
        var backup = Path.Combine(_dir, "state", "backup.json");

        Assert.Null(ClaudeHooks.Install(settings, @"C:\a\mymouse.exe", backup));
        Assert.Equal(original, File.ReadAllText(backup));
        Assert.Null(ClaudeHooks.Install(settings, @"C:\b\mymouse.exe"));
        var root = JsonNode.Parse(File.ReadAllText(settings))!;
        Assert.Equal(2, root["hooks"]!["Stop"]!.AsArray().Count);
        var ours = root["hooks"]!["Stop"]![1]!["hooks"]![0]!;
        Assert.Equal(@"C:\b\mymouse.exe", (string?)ours["command"]);
        Assert.True((bool)ours["async"]!);
        Assert.Equal(ClaudeHooks.Events.Length, root["hooks"]!.AsObject().Count);

        Assert.Null(ClaudeHooks.Uninstall(settings));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(File.ReadAllText(settings))));
    }

    [Fact]
    public void A_broken_settings_file_is_left_alone()
    {
        var settings = Path.Combine(_dir, "settings.json");
        File.WriteAllText(settings, "{ roto");
        Assert.NotNull(ClaudeHooks.Install(settings, "mymouse.exe"));
        Assert.Equal("{ roto", File.ReadAllText(settings));
    }

    private static string Line(string id, long output, bool sidechain = false, string at = "2026-12-16T09:30:00Z") => new JsonObject
    {
        ["type"] = "assistant",
        ["sessionId"] = "s1",
        ["timestamp"] = at,
        ["cwd"] = @"C:\dev\demo\.claude\worktrees\w1",
        ["isSidechain"] = sidechain,
        ["message"] = new JsonObject
        {
            ["id"] = id,
            ["model"] = "modelo",
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = 1,
                ["output_tokens"] = output,
                ["cache_read_input_tokens"] = 100,
                ["cache_creation_input_tokens"] = 10,
            },
        },
    }.ToJsonString() + "\n";

    [Fact]
    public void Usage_counts_each_message_once_and_reads_only_what_is_new()
    {
        var file = Path.Combine(_dir, "t.jsonl");
        File.WriteAllText(file, Line("m1", 5) + Line("m1", 7) + "{\"usage\" roto\n" + Line("m2", 3, sidechain: true));
        var usage = new Usage(t => t);
        Assert.True(usage.Scan(_dir));
        var (key, tokens) = Assert.Single(usage.Buckets);
        Assert.Equal(("demo", 9), (key.Project, key.Hour));
        Assert.Equal(new Tokens(2, 10, 200, 20), tokens);
        Assert.Equal(111, usage.Context("s1")?.Context); // el del subagente no cuenta
        Assert.False(usage.Scan(_dir));

        var state = Path.Combine(_dir, "state.json");
        usage.Save(state);
        var again = new Usage(t => t);
        again.Load(state);
        File.AppendAllText(file, Line("m1", 7) + Line("m3", 1));
        Assert.True(again.Scan(_dir));
        Assert.Equal(new Tokens(3, 11, 300, 30), Assert.Single(again.Buckets).Value);
    }

    [Fact]
    public void The_views_carry_the_card_and_the_totals()
    {
        Assert.Equal("2 trabajando · 1 te espera", Views.Card(3, 2, 1, spanish: true));
        File.WriteAllText(Path.Combine(_dir, "t.jsonl"), Line("m1", 5));
        var usage = new Usage(t => t);
        usage.Scan(_dir);
        var view = Views.Consumption(usage, new DateOnly(2026, 12, 16));
        Assert.Equal(116, (long)view["totals"]!["today"]!["total"]!);
        Assert.Equal(30, view["totals"]!["days"]!.AsArray().Count);
        Assert.Equal(1, (int)view["profile"]!["sessions"]!);
    }
}
