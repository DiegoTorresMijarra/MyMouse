using System.Text;
using System.Text.Json.Nodes;

namespace MyMouse.Api.Tests;

public sealed class ChannelTests
{
    private static LineChannel Reader(string text, int max = ApiProtocol.MaxMessageBytes) =>
        new(new MemoryStream(Encoding.UTF8.GetBytes(text)), max);

    [Fact]
    public async Task Reads_lines_with_lf_crlf_and_a_last_line_without_break()
    {
        var ch = Reader("uno\ndos\r\ntres");
        Assert.Equal("uno", await ch.ReceiveAsync());
        Assert.Equal("dos", await ch.ReceiveAsync());
        Assert.Equal("tres", await ch.ReceiveAsync());
        Assert.Null(await ch.ReceiveAsync());
    }

    [Fact]
    public async Task A_line_too_long_is_skipped_and_the_next_one_is_read()
    {
        var ch = Reader(new string('x', 50) + "\nok\n", max: 10);
        await Assert.ThrowsAsync<LineTooLongException>(() => ch.ReceiveAsync());
        Assert.Equal("ok", await ch.ReceiveAsync());
    }

    [Fact]
    public async Task Utf8_survives_buffer_boundaries()
    {
        var text = string.Concat(Enumerable.Repeat("ñandú ", 5000));
        var ch = Reader(text + "\n");
        Assert.Equal(text, await ch.ReceiveAsync());
    }

    [Fact]
    public async Task Writes_one_line_per_message_and_refuses_breaks()
    {
        var stream = new MemoryStream();
        var ch = new LineChannel(stream);
        await ch.SendAsync("{\"a\":1}");
        Assert.Equal("{\"a\":1}\n", Encoding.UTF8.GetString(stream.ToArray()));
        await Assert.ThrowsAsync<ArgumentException>(() => ch.SendAsync("a\nb"));
    }

    [Fact]
    public void The_codec_writes_jsonrpc_first_and_keeps_accents()
    {
        Assert.Equal("""{"jsonrpc":"2.0","id":7,"result":{"text":"ñandú"}}""", RpcCodec.Result(7, new JsonObject { ["text"] = "ñandú" }));
        Assert.Equal("""{"jsonrpc":"2.0","method":"event","params":{}}""", RpcCodec.Notification("event", new JsonObject()));
        Assert.Equal("""{"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":"x"}}""", RpcCodec.Error(null, -32700, "x"));
    }
}

public sealed class TokenTests
{
    [Fact]
    public void A_token_works_once()
    {
        var tokens = new ApiTokens();
        var token = tokens.Issue(ClientIdentity.Hook("hook: x"));
        Assert.True(token.Length >= 32);
        Assert.Equal("hook: x", tokens.Redeem(token)!.Name);
        Assert.Null(tokens.Redeem(token));
    }

    [Fact]
    public void A_token_expires()
    {
        var time = new FixedTime(DateTimeOffset.UnixEpoch);
        var tokens = new ApiTokens(time);
        var token = tokens.Issue(ClientIdentity.Hook("h"));
        time.Now += ApiTokens.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Null(tokens.Redeem(token));
    }

    [Fact]
    public void Each_kind_gets_what_it_may()
    {
        string[] all = ["notify", "actions", "input", "events", "toolbox", "pages", "plugins.manage", "network", "files.read:C:\\x", "raro"];
        Assert.Equal(["notify", "actions", "input", "events", "plugins.manage", "network", "files.read:C:\\x"], ApiPermissions.Grant(ClientIdentity.User(), all));
        Assert.Equal(["notify", "actions", "input", "events", "network", "files.read:C:\\x"], ApiPermissions.Grant(ClientIdentity.Hook("h"), all));
        Assert.Equal(["notify", "toolbox", "network", "files.read:C:\\x"],
            ApiPermissions.Grant(ClientIdentity.Plugin("hola", ["notify", "toolbox", "plugins.manage"]), all));
        Assert.Equal(["input", "network", "files.read:C:\\x"],
            ApiPermissions.Grant(ClientIdentity.App("a", "a.exe", "00", ["input", "toolbox", "plugins.manage"]), all));
    }
}

public sealed class ApprovalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mymouse-api-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static AppApprovalRequest Request(string sha = "aa", params string[] permissions) =>
        new("obs", "OBS", "/apps/obs.exe", sha, permissions.Length == 0 ? ["notify"] : permissions);

    [Fact]
    public void Approvals_are_saved_and_read_back()
    {
        var file = Path.Combine(_dir, "apps.json");
        new AppApprovals(file).Approve(Request("aa", "notify", "input", "network"));
        var again = new AppApprovals(file);
        var app = Assert.Single(again.List());
        Assert.Equal(["notify", "input"], app.Permissions); // los informativos no se guardan: no dan acceso a nada
        Assert.NotNull(again.Find("/apps/obs.exe", "AA", ["notify"]));
    }

    [Fact]
    public void A_different_hash_or_a_new_permission_needs_asking_again()
    {
        var approvals = new AppApprovals(null);
        approvals.Approve(Request("aa", "notify"));
        Assert.Null(approvals.Find("/apps/obs.exe", "bb", ["notify"]));
        Assert.Null(approvals.Find("/apps/obs.exe", "aa", ["notify", "input"]));
        Assert.NotNull(approvals.Find("/apps/obs.exe", "aa", ["notify", "network"]));
        Assert.Null(approvals.Find("/apps/otra.exe", "aa", ["notify"]));
    }

    [Fact]
    public void Revoke_by_name_or_path()
    {
        var approvals = new AppApprovals(null);
        approvals.Approve(Request());
        Assert.Equal(1, approvals.Revoke("OBS"));
        Assert.Empty(approvals.List());
        approvals.Approve(Request());
        Assert.Equal(1, approvals.Revoke("/apps/obs.exe"));
        Assert.Equal(0, approvals.Revoke("nada"));
    }

    [Fact]
    public void A_broken_file_is_reported_and_starts_empty()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "apps.json");
        File.WriteAllText(file, "{ no es json");
        var approvals = new AppApprovals(file);
        string? problem = null;
        approvals.Problem += p => problem = p;
        Assert.Empty(approvals.List());
        Assert.NotNull(problem);
    }

    [Fact]
    public void Hashes_files_with_sha256()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "a.bin");
        File.WriteAllText(file, "abc");
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", AppApprovals.HashFile(file));
    }
}

public sealed class EventHubTests
{
    [Fact]
    public void A_subscriber_gets_only_its_events_in_order()
    {
        var hub = new ApiEventHub();
        using var s = hub.Subscribe();
        s.Add(["mode.changed"]);
        hub.Publish(ApiEvent.Create("phone.connected"));
        hub.Publish(ApiEvent.Create("mode.changed", new JsonObject { ["mode"] = "keyboard" }));
        hub.Publish(ApiEvent.Create("mode.changed", new JsonObject { ["mode"] = "trackpad" }));
        Assert.True(s.Reader.TryRead(out var a));
        Assert.Equal("keyboard", (string)a!.Data["mode"]!);
        Assert.True(s.Reader.TryRead(out var b));
        Assert.Equal("trackpad", (string)b!.Data["mode"]!);
        Assert.False(s.Reader.TryRead(out _));
    }

    [Fact]
    public void A_subscriber_that_does_not_read_loses_the_subscription()
    {
        var hub = new ApiEventHub();
        var s = hub.Subscribe(capacity: 2);
        s.Add(["mode.changed"]);
        for (var i = 0; i < 3; i++) hub.Publish(ApiEvent.Create("mode.changed"));
        Assert.True(s.Lost);
        Assert.True(s.Reader.TryRead(out _));
        Assert.True(s.Reader.TryRead(out _));
        Assert.True(s.Reader.Completion.IsCompleted);
        hub.Publish(ApiEvent.Create("mode.changed")); // ya no está en el reparto
        Assert.False(s.Reader.TryRead(out _));
    }

    [Fact]
    public void Published_is_raised_for_hooks()
    {
        var hub = new ApiEventHub();
        var seen = new List<string>();
        hub.Published += e => seen.Add(e.Name);
        hub.Publish(ApiEvent.Create("mymouse.started"));
        Assert.Equal(["mymouse.started"], seen);
        Assert.Equal("mymouse.started", (string)ApiEvent.Create("mymouse.started").ToJson()["event"]!);
    }
}

public sealed class PipeTests
{
    [Fact]
    public async Task The_pipe_server_identifies_the_client_process_on_windows()
    {
        var name = "mymouse-test-" + Guid.NewGuid().ToString("N");
        ClientProcess? seen = null;
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", "fixture.json")))!.AsObject();
        var host = new ApiHost(new FixtureBackend(fixture), new ApiEventHub(), new ApiTokens(), new AppApprovals(null),
            new FakeApprover(new FixtureBackend(fixture), false));
        var server = new ApiPipeServer(host, name)
        {
            Identify = pipe =>
            {
                seen = ApiPipeServer.IdentifyClient(pipe);
                return seen;
            },
        };
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => server.RunAsync(cts.Token));
        await using (var client = new LineChannel(await ApiPipe.ConnectAsync(name, TimeSpan.FromSeconds(10))))
        {
            await client.SendAsync(RpcCodec.Request(1, "ping", null));
            Assert.Contains("not_initialized", await client.ReceiveAsync());
        }
        await cts.CancelAsync();
        await run;

        Assert.NotNull(seen);
        if (OperatingSystem.IsWindows())
        {
            // docs/spec-v8-plugins-aiverse.md §14.6: GetNamedPipeClientProcessId da este mismo proceso y su ejecutable.
            Assert.Equal(Environment.ProcessId, seen!.ProcessId);
            Assert.Equal(Environment.ProcessPath, seen.ExePath, ignoreCase: true);
        }
        else
        {
            Assert.Equal(ClientProcess.Unknown, seen);
        }
    }

    [Fact]
    public void The_pipe_name_is_per_user()
    {
        Assert.StartsWith("mymouse-", ApiPipe.DefaultName());
        Assert.True(ApiPipe.DefaultName().Length > "mymouse-".Length);
        if (OperatingSystem.IsWindows()) Assert.StartsWith("mymouse-S-1-", ApiPipe.DefaultName());
    }
}
