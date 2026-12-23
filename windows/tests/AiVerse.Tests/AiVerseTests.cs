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
        var subagent = Assert.Single(Assert.Single(sessions.All).Subagents).Value;
        Assert.Equal(("Explore", false), (subagent.Type, subagent.Done));
        sessions.Apply(Hook("SubagentStop", more: ("agent_id", "a1")), Now);
        Assert.True(subagent.Done); // se queda a la vista, como terminado
        sessions.Apply(Hook("UserPromptSubmit"), Now);
        Assert.Empty(Assert.Single(sessions.All).Subagents);
    }

    [Fact]
    public void The_activity_says_what_each_tool_works_on_without_its_content()
    {
        var sessions = new Sessions();
        void Use(string tool, JsonObject input, string? agent = null)
        {
            var hook = Hook("PreToolUse", more: ("tool_name", tool));
            hook["cwd"] = @"C:\dev\demo";
            hook["tool_input"] = input;
            if (agent is not null) hook["agent_id"] = agent;
            sessions.Apply(hook, Now);
        }
        sessions.Apply(Hook("SubagentStart", more: [("agent_id", "a1"), ("agent_type", "Explore")]), Now);
        var session = Assert.Single(sessions.All);
        session.Cwd = @"C:\dev\demo";
        Use("Write", new JsonObject { ["content"] = "secreto", ["file_path"] = @"c:\dev\demo\src\a.cs" });
        Use("shell", new JsonObject { ["command"] = new JsonArray("git", "status") }, agent: "a1");
        Use("Bash", new JsonObject { ["command"] = "uno\ndos" });
        Use("Raro", new JsonObject { ["content"] = "secreto" });
        Assert.Equal(["src/a.cs", "git status", "uno…", null], session.Activity.Select(a => a.What));
        Assert.Equal([null, "Explore", null, null], session.Activity.Select(a => a.Agent));
        for (var i = 0; i < 50; i++) Use("Read", new JsonObject { ["file_path"] = "/otro/" + i });
        Assert.Equal((30, "/otro/49"), (session.Activity.Count, session.Activity[^1].What));

        var view = Views.Monitor(sessions, new Usage())["sessions"]![0]!;
        Assert.Equal("/otro/49", (string?)view["activity"]![0]!["what"]);
        Assert.Equal("Explore", (string?)view["subagents"]![0]!["type"]);
    }

    [Fact]
    public void A_session_counts_its_active_time_without_the_pauses_and_keeps_its_branch()
    {
        var file = Path.Combine(_dir, "t.jsonl");
        string At(string id, string time, string branch) =>
            Line(id, 1, at: $"2026-12-16T{time}Z").Replace("\"sessionId\"", $"\"gitBranch\":\"{branch}\",\"sessionId\"");
        File.WriteAllText(file, At("m1", "09:00:00", "master") + At("m2", "09:10:00", "master") + At("m3", "12:00:00", "rama")
            + At("m4", "12:05:00", "rama") + Line("m5", 1, sidechain: true, at: "2026-12-16T12:06:00Z").Replace("\"sessionId\"", "\"agentId\":\"a1\",\"sessionId\""));
        var usage = new Usage(t => t);
        usage.Scan(_dir);
        var info = usage.Info("s1")!.Value;
        Assert.Equal((TimeSpan.FromMinutes(15), "rama"), (info.Active, info.Branch));
        Assert.Equal(111, usage.SubagentContext("s1", "a1"));

        var state = Path.Combine(_dir, "state.json");
        usage.Save(state);
        var again = new Usage(t => t);
        again.Load(state);
        Assert.False(again.Scan(_dir));
        Assert.Equal(info, again.Info("s1"));

        // Un estado de la 1.3: se relee para saber cuándo empezó, sin contar los tokens dos veces.
        var root = Json.Object(File.ReadAllText(state))!;
        root.Remove("info");
        File.WriteAllText(state, root.ToJsonString());
        var old = new Usage(t => t);
        old.Load(state);
        Assert.True(old.Scan(_dir)); // hay algo que guardar y enseñar, aunque no haya tokens nuevos
        Assert.Equal(info, old.Info("s1"));
        Assert.Equal(usage.Buckets, old.Buckets);
        var history = Views.Consumption(old, new DateOnly(2026, 12, 16))["history"]![0]!;
        Assert.Equal((900, "claude"), ((long)history["active"]!, (string?)history["agent"]));
    }

    [Fact]
    public void Each_period_has_its_own_split_and_the_activity_starts_on_monday()
    {
        File.WriteAllText(Path.Combine(_dir, "t.jsonl"), Line("m1", 5)
            + Line("m2", 5, at: "2026-12-01T09:00:00Z").Replace("\"modelo\"", "\"otro\"").Replace("\"s1\"", "\"s2\""));
        var usage = new Usage(t => t);
        usage.Scan(_dir);
        var view = Views.Consumption(usage, new DateOnly(2026, 12, 16)); // miércoles
        Assert.Equal((1, 2), ((int)view["totals"]!["week"]!["sessions"]!, (int)view["totals"]!["month"]!["sessions"]!));
        Assert.Equal("modelo", (string?)Assert.Single(view["totals"]!["week"]!["models"]!.AsArray())!["name"]);
        Assert.Equal(2, view["totals"]!["all"]!["models"]!.AsArray().Count);
        var activity = view["profile"]!["activity"]!;
        Assert.Equal(("2026-08-17", 17 * 7 + 3), ((string?)activity["from"], activity["days"]!.AsArray().Count));
        Assert.Equal(116, (long)activity["days"]!.AsArray()[^1]!);
        var sunday = Views.Consumption(usage, new DateOnly(2026, 12, 20))["profile"]!["activity"]!;
        Assert.Equal(("2026-08-17", 18 * 7), ((string?)sunday["from"], sunday["days"]!.AsArray().Count));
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

    [Fact]
    public void The_history_carries_the_first_and_last_message_and_whether_it_opens()
    {
        string Say(string type, JsonNode content, string more = "") =>
            $$"""{"type":"{{type}}","sessionId":"s1","cwd":{{System.Text.Json.JsonSerializer.Serialize(_dir)}},"message":{"content":{{content.ToJsonString()}}}{{more}}}""" + "\n";
        JsonArray Text(string text) => [new JsonObject { ["type"] = "text", ["text"] = text }];
        var file = Path.Combine(_dir, "s1.jsonl");
        File.WriteAllText(file, Say("user", "algo interno", ",\"isMeta\":true") + Say("user", "<command-name>/clear</command-name>")
            + Say("user", Text("Arregla\n el   login")) + Line("m1", 5)
            + Say("assistant", Text(new string('x', 200_000))) + Say("assistant", Text("Hecho: ya entra"))
            + Say("user", new JsonArray(new JsonObject { ["type"] = "tool_result", ["content"] = new string('y', 200_000) }))
            + Say("assistant", Text("de un subagente"), ",\"isSidechain\":true") + "{a medias");
        var usage = new Usage(t => t);
        usage.Scan(_dir);
        var transcripts = new Transcripts();
        JsonNode History()
        {
            var view = Views.Consumption(usage, new DateOnly(2026, 12, 16));
            transcripts.Complete(view, usage.Files());
            return Assert.Single(view["history"]!.AsArray())!;
        }
        var item = History();
        Assert.Equal(("Arregla el login", true), ((string?)item["firstMessage"]!["text"], (bool)item["firstMessage"]!["user"]!));
        Assert.Equal(("Hecho: ya entra", false), ((string?)item["lastMessage"]!["text"], (bool)item["lastMessage"]!["user"]!));
        Assert.True((bool)item["canOpen"]!);

        File.AppendAllText(file, "\n" + Say("user", "gracias"));
        Assert.Equal("gracias", (string?)History()["lastMessage"]!["text"]);
        File.Delete(file); // Claude Code borra las viejas: se queda en el historial, pero ya no se abre
        Assert.Null(History()["canOpen"]);
    }

    [Fact]
    public void Codex_messages_come_from_its_events()
    {
        var file = Path.Combine(_dir, "rollout-x-c1.jsonl");
        File.WriteAllText(file, CodexLine("session_meta", new JsonObject { ["id"] = "c1", ["cwd"] = _dir })
            + CodexLine("event_msg", new JsonObject { ["type"] = "user_message", ["message"] = "hola" })
            + CodexLine("event_msg", new JsonObject { ["type"] = "agent_message", ["message"] = "qué tal" }));
        var usage = new Usage(t => t);
        usage.Scan(_dir, codex: true);
        Assert.Equal((file, true), usage.Files()["c1"]);
        Assert.Equal(new SessionText(_dir, new SessionMessage(true, "hola"), new SessionMessage(false, "qué tal")), new Transcripts().Read(file, codex: true));
    }

    [Fact]
    public async Task A_session_opens_in_PowerShell_or_in_a_herdr_workspace()
    {
        Assert.Equal("claude --resume 0f3a-9c", Opener.Command("0f3a-9c", codex: false));
        Assert.Equal("codex resume c1", Opener.Command("c1", codex: true));
        foreach (var bad in new[] { "", "a b", "a;calc", "--x", "$(x)", "a\"b" }) Assert.Null(Opener.Command(bad, codex: false));

        var window = Opener.PowerShell("claude --resume s1", _dir);
        Assert.Equal((_dir, true), (window.WorkingDirectory, window.UseShellExecute));
        Assert.Equal(["-NoLogo", "-NoExit", "-Command", "claude --resume s1"], window.ArgumentList);

        List<string> calls = [];
        Task<string?> Run(string[] a)
        {
            calls.Add(string.Join(' ', a));
            return Task.FromResult<string?>(a[0] == "workspace" ? """{"id":"1","result":{"workspace":{"workspace_id":"w2"},"root_pane":{"pane_id":"w2:p1"}}}""" : "");
        }
        Assert.True(await Opener.InHerdrAsync(Run, "claude --resume s1", "/x", "demo"));
        Assert.Equal(["workspace create --cwd /x --focus --label demo", "pane run w2:p1 claude --resume s1"], calls);
        Assert.False(await Opener.InHerdrAsync(_ => Task.FromResult<string?>(null), "claude --resume s1", "/x", "demo")); // parado
    }

    private static string? Command(JsonObject root) => (string?)root["statusLine"]?["command"];

    [Fact]
    public void The_status_line_is_wrapped_and_left_as_it_was()
    {
        var root = JsonNode.Parse("""{"statusLine":{"type":"command","command":"bash ~/.claude/statusline-command.sh | cat","padding":2}}""")!.AsObject();
        var before = root.DeepClone();
        var linked = StatusLine.Command(@"C:\dev\out\aiverse\AiVerse.exe", @"C:\Users\Ana Pi\state");
        Assert.Equal("""C:/dev/out/aiverse/AiVerse.exe statusline "C:/Users/Ana Pi/state" """.TrimEnd(), linked);

        Assert.Null(StatusLine.Wrap(root, linked));
        Assert.Equal(linked + " | bash ~/.claude/statusline-command.sh | cat", Command(root));
        Assert.Equal(2, (int)root["statusLine"]!["padding"]!);
        // Instalado en otra carpeta: se vuelve a envolver el comando de antes, no el envoltorio.
        var installed = StatusLine.Command(@"C:\Users\x\AppData\Local\MyMouse\plugins\aiverse\AiVerse.exe", @"C:\s");
        Assert.Null(StatusLine.Wrap(root, installed));
        Assert.Equal(installed + " | bash ~/.claude/statusline-command.sh | cat", Command(root));

        StatusLine.Unwrap(root);
        Assert.True(JsonNode.DeepEquals(before, root));
        StatusLine.Unwrap(root); // no es la suya: no la toca
        Assert.True(JsonNode.DeepEquals(before, root));
    }

    [Fact]
    public void Without_a_status_line_AiVerse_puts_its_own_and_takes_it_away()
    {
        var root = new JsonObject { ["model"] = "x" };
        var command = StatusLine.Command(@"C:\p\AiVerse.exe", @"C:\s");
        Assert.Null(StatusLine.Wrap(root, command));
        Assert.Equal(command + " --line", Command(root));
        Assert.Null(StatusLine.Wrap(root, command));
        Assert.Equal(command + " --line", Command(root));
        StatusLine.Unwrap(root);
        Assert.Null(root["statusLine"]);
        Assert.Equal("x", (string?)root["model"]);
    }

    [Theory]
    [InlineData("a.sh; b.sh")]
    [InlineData("a.sh && b.sh")]
    [InlineData("a.sh || b.sh")]
    [InlineData("a.sh & b.sh")]
    public void Several_commands_in_a_row_are_not_wrapped(string original)
    {
        var root = new JsonObject { ["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = original } };
        Assert.NotNull(StatusLine.Wrap(root, StatusLine.Command(@"C:\p\AiVerse.exe", @"C:\s")));
        Assert.Equal(original, Command(root));
        root["statusLine"]!["command"] = "a.sh 2>&1 | b.sh";
        Assert.Null(StatusLine.Wrap(root, StatusLine.Command(@"C:\p\AiVerse.exe", @"C:\s")));
    }

    [Fact]
    public void Hooks_and_status_line_are_changed_in_one_write()
    {
        var settings = Path.Combine(_dir, "settings.json");
        const string original = """{"statusLine":{"type":"command","command":"mía.sh"}}""";
        File.WriteAllText(settings, original);
        var backup = Path.Combine(_dir, "backup.json");
        Assert.Null(SettingsFile.Change(settings, backup, root =>
            ClaudeHooks.Add(root, "mymouse.exe") ?? StatusLine.Wrap(root, StatusLine.Command(@"C:\p\AiVerse.exe", @"C:\s"))));
        Assert.Equal(original, File.ReadAllText(backup));
        Assert.Null(SettingsFile.Change(settings, null, root =>
        {
            ClaudeHooks.Remove(root);
            StatusLine.Unwrap(root);
            return null;
        }));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(File.ReadAllText(settings))));
    }

    private static JsonObject StatusInput(string session, double? context, double? fiveHour, long resetsAt = 1_800_000_000) => new()
    {
        ["session_id"] = session,
        ["cwd"] = @"C:\dev\demo",
        ["model"] = new JsonObject { ["display_name"] = "Opus" },
        ["context_window"] = new JsonObject { ["used_percentage"] = context },
        ["rate_limits"] = fiveHour is null ? null : new JsonObject
        {
            ["five_hour"] = new JsonObject { ["used_percentage"] = fiveHour, ["resets_at"] = resetsAt },
            ["seven_day"] = new JsonObject { ["used_percentage"] = 40.4, ["resets_at"] = resetsAt + 86400 },
        },
    };

    [Fact]
    public void The_status_line_gives_the_quota_and_the_context()
    {
        var folder = Path.Combine(_dir, "statusline");
        StatusLine.Save(folder, StatusInput("s1", 23.4, 10), Now.AddMinutes(-1));
        StatusLine.Save(folder, StatusInput("s2", null, 12.6), Now);
        StatusLine.Save(folder, StatusInput("s3", 50, null), Now.AddSeconds(1)); // sin cuota: no tapa la de s2
        StatusLine.Save(folder, StatusInput("../fuera", 1, 1), Now);
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.DoesNotContain("demo", File.ReadAllText(Path.Combine(folder, "s1.json"))); // solo lo que usa

        var lines = StatusLines.Read(folder, Now.AddSeconds(2));
        Assert.Equal(23.4, lines.Context["s1"]);
        Assert.False(lines.Context.ContainsKey("s2"));
        Assert.Equal(12.6, lines.FiveHour?.Used);
        Assert.Equal(40.4, lines.SevenDay?.Used);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), lines.FiveHour?.ResetsAt);

        var view = Views.Monitor(new Sessions(), new Usage(), lines);
        Assert.Equal(13, (double)view["quota"]!["fiveHour"]!["used"]!);
        Assert.Equal("Opus · ctx 23% · 5h 10% · 7d 40%", StatusLine.Text(StatusInput("s1", 23.4, 10)));
        Assert.Equal("Opus", StatusLine.Text(StatusInput("s1", null, null)));
    }

    [Fact]
    public void A_window_that_already_reset_is_not_shown()
    {
        var folder = Path.Combine(_dir, "statusline");
        StatusLine.Save(folder, StatusInput("s1", 1, 90, resetsAt: Now.AddMinutes(-5).ToUnixTimeSeconds()), Now.AddMinutes(-10));
        var lines = StatusLines.Read(folder, Now);
        Assert.Null(lines.FiveHour);
        Assert.Equal(40.4, lines.SevenDay?.Used);
    }

    private async Task<string> RunWrapperAsync(string input, params string[] more)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AiVerse.exe"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in new[] { StatusLine.Verb, _dir }.Concat(more)) start.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(start)!;
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    [Fact]
    public async Task The_wrapper_passes_its_input_through_unchanged_and_keeps_its_part()
    {
        var data = StatusInput("s1", 23, 10);
        data["cwd"] = @"C:\dev\ñandú";
        var input = data.ToJsonString() + "\n";
        Assert.Equal(input, await RunWrapperAsync(input));
        Assert.Equal(23, StatusLines.Read(Path.Combine(_dir, StatusLine.Verb), DateTimeOffset.UtcNow).Context["s1"]);

        Assert.Equal("Opus · ctx 23% · 5h 10% · 7d 40%\n", await RunWrapperAsync(input, "--line"));
        // Lo que no es JSON pasa igual, y no se guarda nada.
        Assert.Equal("no es json ñ", await RunWrapperAsync("no es json ñ"));
    }

    // La respuesta de «herdr api snapshot» tal como la da herdr 0.9.4 (protocolo 22).
    private static JsonObject HerdrSnapshot(params JsonObject[] agents) => Herdr.Snapshot(new JsonObject
    {
        ["id"] = "cli:api:snapshot",
        ["result"] = new JsonObject
        {
            ["type"] = "session_snapshot",
            ["snapshot"] = new JsonObject { ["version"] = "0.9.4", ["protocol"] = 22, ["agents"] = new JsonArray([.. agents]) },
        },
    })!;

    private static JsonObject HerdrPane(string pane, string? agent, string status, string? session = null) => new()
    {
        ["pane_id"] = pane,
        ["terminal_id"] = "t" + pane,
        ["workspace_id"] = "w1",
        ["tab_id"] = "tab1",
        ["focused"] = false,
        ["revision"] = 1,
        ["agent"] = agent,
        ["agent_status"] = status,
        ["cwd"] = @"C:\dev\otro",
        ["agent_session"] = session is null ? null : new JsonObject { ["source"] = "hook", ["agent"] = agent, ["kind"] = "id", ["value"] = session },
        ["state_labels"] = new JsonObject { ["phase"] = "tests" },
    };

    [Fact]
    public void Herdr_agents_are_read_from_its_snapshot()
    {
        Assert.Null(Herdr.Snapshot(JsonNode.Parse("""{"id":"cli:api:snapshot","error":{"code":"server_not_running","message":"…"}}""")!.AsObject()));
        var snapshot = HerdrSnapshot(
            HerdrPane("p1", "codex", "blocked"),
            HerdrPane("p2", "claude", "working", session: "s1"),
            HerdrPane("p3", null, "unknown")); // un panel con una consola, sin agente
        var agents = Herdr.Agents(snapshot);
        Assert.Equal(2, agents.Count);
        Assert.Equal(new HerdrAgent("p1", "codex", "codex", null, SessionState.Waiting, null, @"C:\dev\otro", "tests"), agents[0]);
        Assert.Equal("s1", agents[1].SessionId);
    }

    [Fact]
    public void Herdr_adds_its_own_agents_and_only_marks_the_claude_ones()
    {
        var sessions = new Sessions();
        sessions.Apply(Hook("UserPromptSubmit"), Now);
        var agents = Herdr.Agents(HerdrSnapshot(
            HerdrPane("p1", "codex", "working"),
            HerdrPane("p2", "claude", "idle", session: "s1"),
            HerdrPane("p3", "claude", "idle", session: "s9")));
        Assert.Empty(sessions.SyncHerdr(agents, Now));
        Assert.Equal(2, sessions.All.Count); // s9 llegará por el registro: no se duplica
        var claude = sessions.All.Single(s => s.Id == "s1");
        Assert.True(claude.InHerdr);
        Assert.Equal(SessionState.Working, claude.State); // manda el hook
        var codex = sessions.All.Single(s => s.Id == Sessions.HerdrPrefix + "p1");
        Assert.Equal(("codex", SessionState.Working), (codex.Agent, codex.State));

        var blocked = agents.Select(a => a.PaneId == "p1" ? a with { State = SessionState.Waiting } : a).ToList();
        Assert.Same(codex, Assert.Single(sessions.SyncHerdr(blocked, Now)));

        Assert.Empty(sessions.SyncHerdr([], Now)); // herdr se para: sus agentes se van y la de Claude sigue
        Assert.Equal("s1", Assert.Single(sessions.All).Id);
        Assert.False(claude.InHerdr);
    }

    // Un error de sintaxis en la página la deja en blanco sin avisar: se comprueba con Node, si está (en el CI sí).
    [Fact]
    public async Task The_page_script_parses()
    {
        var node = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "node.exe" : "node")).FirstOrDefault(File.Exists);
        if (node is null) return;
        var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "aiverse", "ui", "index.html"));
        var start = html.IndexOf("<script>", StringComparison.Ordinal) + "<script>".Length;
        var script = Path.Combine(_dir, "page.js");
        File.WriteAllText(script, html[start..html.LastIndexOf("</script>", StringComparison.Ordinal)]);
        var check = new System.Diagnostics.ProcessStartInfo(node) { RedirectStandardError = true };
        check.ArgumentList.Add("--check");
        check.ArgumentList.Add(script);
        using var process = System.Diagnostics.Process.Start(check)!;
        var errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, errors);
    }

    [Fact]
    public void The_wrapper_runs_from_a_copy_so_the_plugin_folder_stays_free()
    {
        var exe = Path.Combine(_dir, "plugin", "AiVerse.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "v1");
        var bin = Path.Combine(_dir, "state", "bin");
        var copy = StatusLine.Deploy(exe, bin);
        Assert.Equal(Path.Combine(bin, "AiVerse.exe"), copy);
        Assert.Equal("v1", File.ReadAllText(copy));

        File.WriteAllText(exe, "v2 nueva");
        using (File.Open(copy, FileMode.Open, FileAccess.Read, FileShare.Read)) // una línea de estado la está usando
            Assert.Equal(copy, StatusLine.Deploy(exe, bin));
        Assert.Equal("v2 nueva", File.ReadAllText(StatusLine.Deploy(exe, bin))); // ya libre, se pone al día
    }

    // Las líneas de una sesión de Codex, con la forma de su código fuente (sin un Codex real con el que comprobarlas).
    private static string CodexLine(string type, JsonObject payload, string at = "2026-12-16T09:00:00Z") =>
        new JsonObject { ["timestamp"] = at, ["type"] = type, ["payload"] = payload }.ToJsonString() + "\n";

    private static JsonObject CodexUsage(long input, long cached, long output) => new()
    {
        ["input_tokens"] = input,
        ["cached_input_tokens"] = cached,
        ["output_tokens"] = output,
        ["reasoning_output_tokens"] = 0,
        ["total_tokens"] = input + output,
    };

    private static string CodexTokens(long total, long last, string at, double used = 12.5) => CodexLine("event_msg", new JsonObject
    {
        ["type"] = "token_count",
        ["info"] = new JsonObject
        {
            ["total_token_usage"] = CodexUsage(total, total / 2, 10),
            ["last_token_usage"] = CodexUsage(last, 0, 1),
            ["model_context_window"] = 200000,
        },
        ["rate_limits"] = new JsonObject
        {
            ["primary"] = new JsonObject { ["used_percent"] = used, ["window_minutes"] = 300, ["resets_at"] = 1_900_000_000 },
            ["secondary"] = new JsonObject { ["used_percent"] = 40.0, ["window_minutes"] = 10080, ["resets_at"] = null },
        },
    }, at);

    [Fact]
    public void Codex_sessions_count_their_totals_once_with_context_and_quota()
    {
        var folder = Path.Combine(_dir, "sessions", "2026", "12", "16");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "rollout-2026-12-16T09-00-00-c1.jsonl");
        File.WriteAllText(file,
            CodexLine("session_meta", new JsonObject { ["id"] = "c1", ["cwd"] = @"C:\dev\demo", ["source"] = "cli" })
            + CodexLine("turn_context", new JsonObject { ["model"] = "gpt-5-codex", ["cwd"] = @"C:\dev\demo" })
            + CodexTokens(1000, 1000, "2026-12-16T09:00:05Z")
            + CodexTokens(3000, 2000, "2026-12-16T09:00:09Z", used: 20));
        var usage = new Usage(t => t);
        Assert.True(usage.Scan(Path.Combine(_dir, "sessions"), codex: true));
        var (key, tokens) = Assert.Single(usage.Buckets);
        Assert.Equal(("c1", "demo", "gpt-5-codex"), (key.Session, key.Project, key.Model));
        Assert.Equal(new Tokens(1500, 10, 1500, 0), tokens); // los totales acumulados, contados una vez
        Assert.Equal(2000, usage.Context("c1")?.Context);
        Assert.Equal(1.0, usage.ContextPercent("c1"));
        var quota = usage.CodexQuota!.Value;
        Assert.Equal((20.0, 300L), (quota.Primary!.Used, quota.Primary.Minutes!.Value));
        Assert.Null(quota.Secondary!.ResetsAt);

        var state = Path.Combine(_dir, "state.json");
        usage.Save(state);
        var again = new Usage(t => t);
        again.Load(state);
        File.AppendAllText(file, CodexTokens(4000, 500, "2026-12-16T09:01:00Z"));
        Assert.True(again.Scan(Path.Combine(_dir, "sessions"), codex: true));
        Assert.Equal(new Tokens(2000, 10, 2000, 0), Assert.Single(again.Buckets).Value);
        Assert.Equal(12.5, again.CodexQuota!.Value.Primary!.Used);
        Assert.Equal(10080, (long)Views.Monitor(new Sessions(), again)["codexQuota"]!["secondary"]!["minutes"]!);
    }

    [Fact]
    public void A_claude_transcript_that_mentions_codex_words_still_counts()
    {
        var file = Path.Combine(_dir, "t.jsonl");
        var line = Line("m1", 5).Replace("\"modelo\"", "\"modelo\",\"note\":\"token_count session_meta\"");
        File.WriteAllText(file, line);
        var usage = new Usage(t => t);
        Assert.True(usage.Scan(_dir));
        Assert.Single(usage.Buckets);
    }

    [Fact]
    public void Codex_hooks_are_added_once_and_removed_without_touching_the_others()
    {
        var file = Path.Combine(_dir, "hooks.json");
        File.WriteAllText(file, """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"mío"}]}]},"otro":1}""");
        var cli = @"C:\Program Files\MyMouse\mymouse.exe";
        Assert.Null(SettingsFile.Change(file, null, root => CodexHooks.Add(root, cli)));
        Assert.Null(SettingsFile.Change(file, null, root => CodexHooks.Add(root, cli)));
        var root = Json.Object(File.ReadAllText(file))!;
        Assert.Equal(CodexHooks.Events.Length, root["hooks"]!.AsObject().Count);
        var stop = root["hooks"]!["Stop"]!.AsArray();
        Assert.Equal(2, stop.Count);
        Assert.Equal(@"& 'C:\Program Files\MyMouse\mymouse.exe' send aiverse codex.event -", stop[1]!["hooks"]![0].Text("command"));
        Assert.Equal(@"C:\x\mymouse.exe send aiverse codex.event -", CodexHooks.Command(@"C:\x\mymouse.exe"));

        Assert.Null(SettingsFile.Change(file, null, r => { CodexHooks.Remove(r); return null; }));
        Assert.Equal("""{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"mío"}]}]},"otro":1}""",
            Json.Object(File.ReadAllText(file))!.ToJsonString(new System.Text.Json.JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }));
    }

    [Fact]
    public void Codex_hooks_move_its_sessions_like_claude_ones()
    {
        var sessions = new Sessions();
        var now = DateTimeOffset.UtcNow;
        JsonObject Hook(string name) => new() { ["session_id"] = "c1", ["hook_event_name"] = name, ["cwd"] = "x" };
        sessions.Apply(Hook("UserPromptSubmit"), now, "codex");
        Assert.NotNull(sessions.Apply(Hook("PermissionRequest"), now, "codex"));
        var session = Assert.Single(sessions.All);
        Assert.Equal(("codex", SessionState.Waiting), (session.Agent, session.State));
        sessions.Apply(Hook("Interrupt"), now, "codex");
        Assert.Equal(SessionState.Idle, session.State);
        sessions.Apply(Hook("SessionEnd"), now, "codex");
        Assert.Empty(sessions.All);
    }
}
