using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Hooks;
using MyMouse.HostCore.Plugins;
using MyMouse.Plugins;

namespace MyMouse.HostCore.Tests;

/// <summary>Un servicio que no es un proceso: termina cuando se le dice o cuando lo matan.</summary>
internal sealed class FakePluginProcess : IPluginProcess
{
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<int> Exited => _exit.Task;
    public bool Killed { get; private set; }

    public void Exit(int code) => _exit.TrySetResult(code);

    public void Kill()
    {
        Killed = true;
        _exit.TrySetResult(-1);
    }
}

internal sealed class FakePluginLauncher : IPluginLauncher
{
    public List<(PluginLaunch Launch, FakePluginProcess Process)> Started { get; } = [];
    public bool FailToStart { get; set; }

    public FakePluginProcess Last => Started[^1].Process;

    public IPluginProcess Start(PluginLaunch launch, Action<string> output)
    {
        if (FailToStart) throw new System.ComponentModel.Win32Exception(2, "No existe");
        var process = new FakePluginProcess();
        lock (Started) Started.Add((launch, process));
        output("hola desde el servicio");
        return process;
    }
}

/// <summary>Lo que MyMouse le manda al servicio. Al recibir <c>plugin.stop</c>, sale con 0 si se le pide.</summary>
internal sealed class FakePeer(Action? onStop = null) : IApiPeer
{
    public List<(string Method, JsonNode? Params)> Sent { get; } = [];
    public bool Closed { get; private set; }

    public Task NotifyAsync(string method, JsonNode? parameters)
    {
        lock (Sent) Sent.Add((method, parameters));
        if (method == "plugin.stop") onStop?.Invoke();
        return Task.CompletedTask;
    }

    public void Close() => Closed = true;
}

internal sealed class FakePluginApprover : IPluginApprover
{
    public bool Answer { get; set; } = true;
    public List<(string Id, IReadOnlyList<string> Added, bool FirstTime)> Asked { get; } = [];

    public Task<bool> ApproveAsync(PluginManifest manifest, IReadOnlyList<string> added, bool firstTime, CancellationToken ct)
    {
        Asked.Add((manifest.Id, added, firstTime));
        return Task.FromResult(Answer);
    }

    /// <summary>Lo que contesta la vista previa al instalar o enlazar, y las vistas previas enseñadas.</summary>
    public bool InstallAnswer { get; set; } = true;
    public List<PluginInstallPreview> Previews { get; } = [];

    public Task<bool> ConfirmInstallAsync(PluginInstallPreview preview, CancellationToken ct)
    {
        Previews.Add(preview);
        return Task.FromResult(InstallAnswer);
    }
}

/// <summary>El gestor de plugins (docs/spec-v8-plugins-aiverse.md §7 y §9) contra carpetas temporales y procesos de mentira.</summary>
public sealed class PluginTests : IDisposable
{
    private const string Hola = """
        {
          "id": "hola", "name": { "es": "Hola", "en": "Hello" }, "version": "1.0.0", "api": 1, "author": "TheCoop",
          "permissions": ["notify", "toolbox"],
          "service": { "command": ["Hola.exe", "--verbose"] },
          "tray": true,
          "actions": [
            { "id": "saludar", "name": { "es": "Saludar" }, "command": ["mymouse", "notify", "Hola"] },
            { "id": "contar", "name": { "es": "Contar" } }
          ],
          "events": [{ "on": "phone.connected", "command": ["tools/refresh.exe"] }]
        }
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mymouse-plugins-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-15T10:00:00Z"));
    private readonly FakePluginLauncher _launcher = new();
    private readonly FakeLauncher _orders = new();
    private readonly FakePluginApprover _approver = new();
    private readonly ApiEventHub _events = new();
    private readonly ApiTokens _tokens;
    private readonly List<string> _log = [];
    private readonly List<(string Plugin, string Text)> _warnings = [];
    private readonly PluginPaths _paths;

    public PluginTests()
    {
        _tokens = new ApiTokens(_time);
        _paths = new PluginPaths(Path.Combine(_dir, "plugins"), Path.Combine(_dir, "config"), Path.Combine(_dir, "state"), Path.Combine(_dir, "plugins.json"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private PluginManager NewManager()
    {
        var runner = new HookRunner(_orders, who => _tokens.Issue(who), () => "mymouse-test", line => { lock (_log) _log.Add(line); });
        var host = new PluginHostInfo("8.1.0", _tokens, () => "mymouse-test", () => 4567, () => "es", @"C:\MyMouse\bin\mymouse.exe",
            line => { lock (_log) _log.Add(line); });
        var manager = new PluginManager(_paths, _launcher, runner, _approver, _events, host, _time);
        manager.Warning += (p, t) => _warnings.Add((p, t));
        return manager;
    }

    private string Zip(string manifest, string? folder = null, params (string Name, string Text)[] files)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var prefix = folder is null ? "" : folder + "/";
        void Add(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(prefix + name).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Add("plugin.json", manifest);
        Add("Hola.exe", "MZ");
        foreach (var (name, text) in files) Add(name, text);
        return path;
    }

    private async Task<PluginManager> InstalledAndEnabledAsync()
    {
        var m = NewManager();
        m.Load();
        await m.InstallAsync(Zip(Hola), default);
        await m.EnableAsync("hola", default);
        return m;
    }

    private static ClientIdentity Service(string id = "hola") => ClientIdentity.PluginService(id, ["notify", "toolbox"]);

    [Fact]
    public async Task Installing_a_zip_leaves_it_disabled_and_enabling_asks_for_its_permissions()
    {
        var m = NewManager();
        m.Load();
        var info = await m.InstallAsync(Zip(Hola, folder: "hola-1.0.0"), default);
        Assert.Equal("hola", info.Id);
        Assert.Equal("Hola", info.Name);
        Assert.Equal("disabled", info.State);
        Assert.False(info.Enabled);
        Assert.True(File.Exists(Path.Combine(_paths.Folder("hola"), "Hola.exe")));
        Assert.Empty(_launcher.Started);

        info = await m.EnableAsync("hola", default);
        var asked = Assert.Single(_approver.Asked);
        Assert.Equal(("hola", true), (asked.Id, asked.FirstTime));
        Assert.Equal(["notify", "toolbox"], asked.Added);
        Assert.Equal("starting", info.State);
        var (launch, _) = Assert.Single(_launcher.Started);
        Assert.Equal(Path.Combine(_paths.Folder("hola"), "Hola.exe"), launch.Program);
        Assert.Equal(["--verbose", "--port", "4567", "--token", launch.Environment["MYMOUSE_TOKEN"]], launch.Arguments);
        Assert.Equal(_paths.Folder("hola"), launch.WorkingDirectory);
        Assert.Equal("4567", launch.Environment["MYMOUSE_PORT"]);
        Assert.Equal(_paths.Config("hola"), launch.Environment["MYMOUSE_PLUGIN_CONFIG_DIR"]);
        Assert.Equal(_paths.State("hola"), launch.Environment["MYMOUSE_PLUGIN_STATE_DIR"]);
        Assert.Equal(@"C:\MyMouse\bin\mymouse.exe", launch.Environment["MYMOUSE_CLI"]);
        Assert.True(Directory.Exists(_paths.State("hola")));
        // El token es el del servicio: solo vale en el WebSocket.
        Assert.True(_tokens.Redeem(launch.Environment["MYMOUSE_TOKEN"])!.IsService);
    }

    [Fact]
    public async Task If_the_user_does_not_accept_it_stays_disabled()
    {
        var m = NewManager();
        m.Load();
        await m.InstallAsync(Zip(Hola), default);
        _approver.Answer = false;
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.EnableAsync("hola", default));
        Assert.Equal(ApiErrorCodes.NotAllowed, ex.DataCode);
        Assert.False(m.List()[0].Enabled);
        Assert.Empty(_launcher.Started);
    }

    [Fact]
    public async Task The_service_connects_puts_its_card_and_receives_its_actions()
    {
        var m = await InstalledAndEnabledAsync();
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        Assert.Equal("running", m.List()[0].State);

        m.SetCard(Service(), new ApiCard("2 sesiones", [new ApiCardButton("abrir", "Abrir")]));
        var (id, name, card) = Assert.Single(m.Cards);
        Assert.Equal(("hola", "Hola", "2 sesiones"), (id, name, card.Text));

        m.PressCard("hola", "abrir");
        m.RunAction("hola", "contar", "shape", ApiEvent.Create(ApiEventNames.ShapeRecognized));
        Assert.True(m.OpenFromTray("hola"));
        m.Send(ClientIdentity.User(), "hola", "agent.event", new JsonObject { ["x"] = 1 });
        Assert.Equal(["plugin.action", "plugin.action", "plugin.open", "plugin.message"], peer.Sent.Select(s => s.Method));
        Assert.Equal("""{"id":"abrir","from":"card"}""", peer.Sent[0].Params!.ToJsonString());
        Assert.Equal("""{"id":"contar","from":"shape"}""", peer.Sent[1].Params!.ToJsonString());
        Assert.Equal("""{"from":"mymouse","topic":"agent.event","data":{"x":1}}""", peer.Sent[3].Params!.ToJsonString());

        m.ServiceDisconnected(Service(), peer);
        Assert.Empty(m.Cards);
        var notRunning = Assert.Throws<ApiException>(() => m.Send(ClientIdentity.User(), "hola", "x", null));
        Assert.Equal(ApiErrorCodes.NotFound, notRunning.DataCode);
    }

    [Fact]
    public async Task An_action_with_command_runs_as_an_order_with_the_plugin_identity()
    {
        var m = await InstalledAndEnabledAsync();
        m.RunAction("hola", "saludar", "api", ApiEvent.Create(ApiEventNames.ActionRan, new JsonObject { ["id"] = "plugin:hola/saludar" }));
        var start = Assert.Single(_orders.Started);
        Assert.Equal([@"C:\MyMouse\bin\mymouse.exe", "notify", "Hola"], start.Command.Arguments); // «mymouse» es el CLI de esta MyMouse
        Assert.Equal(_paths.Folder("hola"), start.Command.WorkingDirectory);
        Assert.Equal("hola", start.Environment["MYMOUSE_PLUGIN_ID"]);
        Assert.Equal(@"C:\MyMouse\bin\mymouse.exe", start.Environment["MYMOUSE_CLI"]);
        var who = _tokens.Redeem(start.Environment["MYMOUSE_TOKEN"])!;
        Assert.Equal((ClientKind.Plugin, "hola", false), (who.Kind, who.PluginId, who.IsService));
        Assert.Contains("\"event\":\"action.ran\"", start.StandardInput);
    }

    [Fact]
    public async Task Actions_are_listed_with_their_api_ids_only_while_enabled()
    {
        var m = await InstalledAndEnabledAsync();
        Assert.Equal(["plugin:hola/saludar", "plugin:hola/contar"], m.ListActions().Select(a => a.Id));
        Assert.Equal("Hola: Saludar", m.ListActions()[0].Name);
        Assert.Equal(2, m.EditorActions.Count);
        Assert.Equal(("hola", "Hola"), Assert.Single(m.TrayEntries));
        await m.DisableAsync("hola", default);
        Assert.Empty(m.ListActions());
        Assert.Empty(m.TrayEntries);
        Assert.Equal(2, m.EditorActions.Count); // el editor las sigue enseñando
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => m.RunAction("hola", "saludar", "api", ApiEvent.Create("x"))).DataCode);
    }

    [Fact]
    public async Task An_action_for_the_service_fails_if_it_is_not_connected()
    {
        var m = await InstalledAndEnabledAsync();
        var ex = Assert.Throws<ApiException>(() => m.RunAction("hola", "contar", "api", ApiEvent.Create("x")));
        Assert.Equal(ApiErrorCodes.Failed, ex.DataCode);
    }

    [Fact]
    public async Task Disabling_sends_plugin_stop_and_kills_it_after_3_seconds()
    {
        var m = await InstalledAndEnabledAsync();
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        m.SetCard(Service(), new ApiCard("x", []));

        var disabling = m.DisableAsync("hola", default);
        Assert.Equal("plugin.stop", peer.Sent.Last().Method);
        Assert.Equal("disable", (string?)peer.Sent.Last().Params!["reason"]);
        Assert.False(disabling.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(3));
        var info = await disabling;
        Assert.True(_launcher.Last.Killed);
        Assert.True(peer.Closed);
        Assert.Equal("disabled", info.State);
        Assert.Empty(m.Cards);
        Assert.Single(_launcher.Started); // no se reinicia: se estaba parando
    }

    [Fact]
    public async Task A_service_that_closes_on_plugin_stop_is_not_killed()
    {
        var m = await InstalledAndEnabledAsync();
        var process = _launcher.Last;
        m.ServiceConnected(Service(), new FakePeer(() => process.Exit(0)));
        await m.DisableAsync("hola", default);
        Assert.False(process.Killed);
    }

    [Fact]
    public async Task A_crash_restarts_once_and_a_second_crash_within_a_minute_disables_it()
    {
        var m = await InstalledAndEnabledAsync();
        _launcher.Last.Exit(3);
        await WaitUntil(() => _launcher.Started.Count == 2);
        Assert.Equal("starting", m.List()[0].State);

        _time.Advance(TimeSpan.FromSeconds(30));
        _launcher.Last.Exit(3);
        // El aviso sale justo después de cambiar el estado, fuera del cerrojo: se esperan los dos.
        await WaitUntil(() => m.List()[0].State == "error" && _warnings.Count > 0);
        Assert.False(m.List()[0].Enabled);
        Assert.Equal(2, _launcher.Started.Count);
        Assert.Equal("Hola", Assert.Single(_warnings).Plugin);
        // Queda guardado: al abrir MyMouse otra vez no arranca.
        var again = NewManager();
        again.Load();
        Assert.False(again.List()[0].Enabled);
    }

    [Fact]
    public async Task Two_crashes_more_than_a_minute_apart_restart_both_times()
    {
        var m = await InstalledAndEnabledAsync();
        _launcher.Last.Exit(1);
        await WaitUntil(() => _launcher.Started.Count == 2);
        _time.Advance(TimeSpan.FromMinutes(2));
        _launcher.Last.Exit(1);
        await WaitUntil(() => _launcher.Started.Count == 3);
        Assert.True(m.List()[0].Enabled);
    }

    [Fact]
    public async Task Exiting_with_0_is_not_a_crash()
    {
        var m = await InstalledAndEnabledAsync();
        _launcher.Last.Exit(0);
        await WaitUntil(() => m.List()[0].State == "stopped");
        Assert.Single(_launcher.Started);
        Assert.True(m.List()[0].Enabled);
    }

    [Fact]
    public async Task A_service_that_does_not_connect_in_10_seconds_is_killed()
    {
        var m = await InstalledAndEnabledAsync();
        var first = _launcher.Last;
        _time.Advance(TimeSpan.FromSeconds(10));
        await WaitUntil(() => first.Killed && _launcher.Started.Count == 2); // cuenta como caída: un reintento
        Assert.Contains(m.LogOf("hola"), l => l.Contains("no se conectó en 10 s"));
    }

    [Fact]
    public async Task A_service_that_cannot_start_is_an_error()
    {
        var m = NewManager();
        m.Load();
        await m.InstallAsync(Zip(Hola), default);
        _launcher.FailToStart = true;
        var info = await m.EnableAsync("hola", default);
        Assert.Equal("error", info.State);
        Assert.StartsWith("No arranca", info.Error);
        Assert.Single(_warnings);
    }

    [Fact]
    public async Task Enabled_plugins_start_when_MyMouse_opens()
    {
        await InstalledAndEnabledAsync();
        var again = NewManager();
        again.Load();
        Assert.Equal(2, _launcher.Started.Count);
        Assert.Empty(_approver.Asked.Skip(1)); // ya aceptado: no vuelve a preguntar
    }

    [Fact]
    public async Task An_update_with_new_permissions_is_disabled_until_accepted_again()
    {
        var m = await InstalledAndEnabledAsync();
        var process = _launcher.Last;
        m.ServiceConnected(Service(), new FakePeer(() => process.Exit(0)));
        var info = await m.InstallAsync(Zip(Hola.Replace("\"1.0.0\"", "\"1.1.0\"").Replace("\"toolbox\"]", "\"toolbox\", \"network\"]")), default);
        Assert.Equal("1.1.0", info.Version);
        Assert.False(info.Enabled);
        Assert.Contains("permisos nuevos", info.Error);

        await m.EnableAsync("hola", default);
        Assert.Equal(["network"], _approver.Asked[^1].Added);
        Assert.False(_approver.Asked[^1].FirstTime);
    }

    [Fact]
    public async Task An_update_without_new_permissions_keeps_running()
    {
        var m = await InstalledAndEnabledAsync();
        var process = _launcher.Last;
        m.ServiceConnected(Service(), new FakePeer(() => process.Exit(0)));
        var info = await m.InstallAsync(Zip(Hola.Replace("\"1.0.0\"", "\"1.0.1\"")), default);
        Assert.True(info.Enabled);
        Assert.Equal(2, _launcher.Started.Count);
        Assert.Single(_approver.Asked);
    }

    [Fact]
    public async Task Uninstalling_deletes_the_folder_but_not_its_config_and_state()
    {
        var m = await InstalledAndEnabledAsync();
        var process = _launcher.Last;
        m.ServiceConnected(Service(), new FakePeer(() => process.Exit(0)));
        await m.UninstallAsync("hola", default);
        Assert.False(Directory.Exists(_paths.Folder("hola")));
        Assert.True(Directory.Exists(_paths.Config("hola")));
        Assert.Empty(m.List());
        Assert.Equal(ApiErrorCodes.NotFound, (await Assert.ThrowsAsync<ApiException>(() => m.UninstallAsync("hola", default))).DataCode);
    }

    [Theory]
    [InlineData("""{"id":"x"}""")]
    [InlineData("no es json")]
    public async Task A_zip_with_a_wrong_manifest_is_not_installed(string manifest)
    {
        var m = NewManager();
        m.Load();
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync(Zip(manifest), default));
        Assert.Equal(ApiErrorCodes.Failed, ex.DataCode);
        Assert.False(Directory.Exists(_paths.Folder("x")));
    }

    [Fact]
    public async Task A_zip_for_a_newer_MyMouse_is_not_installed()
    {
        var m = NewManager();
        m.Load();
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync(Zip(Hola.Replace("\"api\": 1", "\"api\": 1, \"minMyMouse\": \"9.0\"")), default));
        Assert.Contains("9.0", ex.Message);
    }

    [Fact]
    public void A_zip_with_paths_outside_the_folder_is_rejected()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "evil.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("plugin.json").Open())) w.Write(Hola);
            using (var w = new StreamWriter(zip.CreateEntry("../../evil.exe").Open())) w.Write("MZ");
        }
        Assert.Throws<InvalidDataException>(() => PluginPackage.Read(path));
    }

    [Fact]
    public void A_zip_without_plugin_json_is_rejected()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "photos.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("a/foto.jpg").Open())) w.Write("x");
        Assert.Contains("plugin.json", Assert.Throws<InvalidDataException>(() => PluginPackage.Read(path)).Message);
    }

    [Theory]
    [InlineData("dueño/repo")]
    [InlineData("hola.zip")]
    [InlineData("solo-un-nombre")]
    public async Task The_source_must_be_a_full_zip_path_or_github(string source)
    {
        var m = NewManager();
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync(source, default));
        Assert.Equal(RpcErrorCodes.InvalidParams, ex.Code);
    }

    [Fact]
    public async Task A_folder_whose_id_does_not_match_is_invalid()
    {
        Directory.CreateDirectory(Path.Combine(_paths.Root, "otro"));
        await File.WriteAllTextAsync(Path.Combine(_paths.Root, "otro", "plugin.json"), Hola);
        var m = NewManager();
        m.Load();
        var info = Assert.Single(m.List());
        Assert.Equal("invalid", info.State);
        Assert.Contains("«hola»", info.Error);
        Assert.Equal(ApiErrorCodes.Failed, (await Assert.ThrowsAsync<ApiException>(() => m.EnableAsync("otro", default))).DataCode);
    }

    [Fact]
    public async Task Manifest_events_run_their_orders()
    {
        await InstalledAndEnabledAsync();
        _events.Publish(ApiEvent.Create(ApiEventNames.PhoneConnected, new JsonObject { ["transport"] = "usb" }));
        var start = await _orders.Next.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("tools/refresh.exe", start.Command.Program); // no existe en la carpeta: se busca en el PATH
        Assert.Contains("phone.connected", start.StandardInput);
    }

    [Fact]
    public async Task Theme_and_lang_changes_reach_the_services()
    {
        var m = await InstalledAndEnabledAsync();
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        _events.Publish(ApiEvent.Create(ApiEventNames.LangChanged, new JsonObject { ["lang"] = "en" }));
        Assert.Equal(("lang.changed", """{"lang":"en"}"""), (peer.Sent[0].Method, peer.Sent[0].Params!.ToJsonString()));
    }

    [Fact]
    public async Task A_service_MyMouse_did_not_start_is_turned_away()
    {
        var m = NewManager();
        m.Load();
        await m.InstallAsync(Zip(Hola), default);
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer); // desactivado: nadie lo lanzó
        Assert.True(peer.Closed);
    }

    [Fact]
    public async Task The_settings_file_remembers_enabled_and_approved()
    {
        await InstalledAndEnabledAsync();
        var settings = new PluginSettingsFile(_paths.StateFile).Load();
        Assert.Equal(new PluginSettings(true, ["notify", "toolbox"]).Enabled, settings["hola"].Enabled);
        Assert.Equal(["notify", "toolbox"], settings["hola"].Approved);
    }

    [Fact]
    public void Programs_resolve_to_the_plugin_folder_the_cli_or_the_path()
    {
        var folder = Path.Combine(_dir, "p");
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        File.WriteAllText(Path.Combine(folder, "bin", "tool.exe"), "MZ");
        Assert.Equal(Path.Combine(folder, "bin", "tool.exe"), PluginManager.Resolve(folder, "bin/tool.exe"));
        Assert.Equal(Path.Combine(folder, "bin", "tool.exe"), PluginManager.Resolve(folder, "bin/tool"));
        Assert.Equal("cli.exe", PluginManager.Resolve(folder, "mymouse", "cli.exe"));
        Assert.Equal("node", PluginManager.Resolve(folder, "node", "cli.exe"));
    }

    [Fact]
    public async Task A_plugin_action_in_a_shape_goes_through_the_executor()
    {
        var m = await InstalledAndEnabledAsync();
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        var executor = new HookingActionExecutor(new NoExecutor(), new HookRunner(_orders, _ => "t", () => "s", _ => { })) { Plugins = m };
        executor.Execute(new PluginAction("hola", "contar"), ApiEvent.Create(ApiEventNames.PanelPressed));
        Assert.Equal("""{"id":"contar","from":"panel"}""", peer.Sent.Single().Params!.ToJsonString());
        Assert.Throws<InvalidOperationException>(() => executor.Execute(new PluginAction("nada", "x")));
    }

    // ---- Instalar desde GitHub y enlazar (§9) ----

    [Fact]
    public async Task Installing_from_github_shows_the_preview_and_cleans_the_download()
    {
        var m = NewManager();
        m.Load();
        m.GitHub = new FakeGitHub()
            .Json("https://api.github.com/repos/ana/repo/releases/latest", FakeGitHub.Release("v1", ("hola-plugin.zip", 10)))
            .Bytes("https://github.com/ana/repo/releases/download/v1/hola-plugin.zip", FakeGitHub.Zip(("plugin.json", Hola), ("Hola.exe", "MZ")))
            .Source();

        var info = await m.InstallAsync("https://github.com/ana/repo", default);
        Assert.Equal(("hola", false), (info.Id, info.Enabled));
        var preview = Assert.Single(_approver.Previews);
        Assert.Equal("GitHub ana/repo@v1 (hola-plugin.zip)", preview.Source);
        Assert.Equal((null, false, 2), (preview.OldVersion, preview.Linked, preview.Files));
        Assert.True(File.Exists(Path.Combine(_paths.Folder("hola"), "Hola.exe")));
        Assert.Equal(["hola"], Directory.GetDirectories(_paths.Root).Select(Path.GetFileName));
        Assert.Contains(m.LogOf("hola"), l => l.Contains("desde GitHub ana/repo@v1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_github_or_when_it_fails_nothing_is_installed()
    {
        var m = NewManager();
        m.Load();
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync("ana/repo", default));
        Assert.Equal(ApiErrorCodes.Failed, ex.DataCode);

        m.GitHub = new FakeGitHub().Source();
        ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync("ana/repo@2.0", default));
        Assert.Equal(ApiErrorCodes.Failed, ex.DataCode);
        Assert.Contains("ana/repo@2.0", ex.Message);
        Assert.Empty(_approver.Previews);
        Assert.Empty(Directory.GetDirectories(_paths.Root));
    }

    [Fact]
    public async Task Cancelling_the_preview_installs_nothing()
    {
        var m = NewManager();
        m.Load();
        _approver.InstallAnswer = false;
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync(Zip(Hola), default));
        Assert.Equal(ApiErrorCodes.NotAllowed, ex.DataCode);
        Assert.Empty(m.List());
        Assert.False(Directory.Exists(_paths.Folder("hola")));
    }

    [Fact]
    public async Task An_update_shows_the_version_it_replaces()
    {
        var m = await InstalledAndEnabledAsync();
        await m.InstallAsync(Zip(Hola.Replace("\"1.0.0\"", "\"1.0.1\"")), default);
        Assert.Equal("1.0.0", _approver.Previews[^1].OldVersion);
        Assert.Equal("1.0.1", _approver.Previews[^1].Manifest.Version);
    }

    private string DevFolder(string manifest = Hola)
    {
        var folder = Path.Combine(_dir, "dev", "hola-plugin");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.json"), manifest);
        File.WriteAllText(Path.Combine(folder, "Hola.exe"), "MZ");
        return folder;
    }

    [Fact]
    public async Task A_linked_plugin_runs_from_its_folder_and_survives_a_restart()
    {
        var folder = DevFolder();
        var m = NewManager();
        m.Load();
        var info = await m.LinkAsync(folder + Path.DirectorySeparatorChar, watch: false, default);
        Assert.Equal((folder, true, false, false), (info.Folder, info.Linked, info.Watch, info.Enabled));
        var preview = Assert.Single(_approver.Previews);
        Assert.Equal((folder, true), (preview.Source, preview.Linked));
        Assert.False(Directory.Exists(_paths.Folder("hola"))); // no se copia

        await m.EnableAsync("hola", default);
        var (launch, _) = Assert.Single(_launcher.Started);
        Assert.Equal(Path.Combine(folder, "Hola.exe"), launch.Program);
        Assert.Equal(folder, launch.WorkingDirectory);
        Assert.Equal(folder, launch.Environment["MYMOUSE_PLUGIN_DIR"]);
        Assert.Equal(_paths.Config("hola"), launch.Environment["MYMOUSE_PLUGIN_CONFIG_DIR"]);

        var saved = JsonNode.Parse(File.ReadAllText(_paths.StateFile))!["plugins"]!["hola"]!;
        Assert.Equal(folder, (string?)saved["link"]);

        await m.StopAllAsync();
        var again = NewManager();
        again.Load();
        var reloaded = Assert.Single(again.List());
        Assert.Equal((folder, true, true), (reloaded.Folder, reloaded.Linked, reloaded.Enabled));
        Assert.Equal(2, _launcher.Started.Count);
        await again.StopAllAsync();
    }

    [Fact]
    public async Task Uninstalling_a_linked_plugin_removes_only_the_link()
    {
        var folder = DevFolder();
        var m = NewManager();
        m.Load();
        await m.LinkAsync(folder, watch: false, default);
        await m.UninstallAsync("hola", default);
        Assert.Empty(m.List());
        Assert.True(File.Exists(Path.Combine(folder, "plugin.json")));
        Assert.Null(JsonNode.Parse(File.ReadAllText(_paths.StateFile))!["plugins"]!["hola"]);
    }

    [Fact]
    public async Task Installed_and_linked_do_not_mix()
    {
        var folder = DevFolder();
        var m = NewManager();
        m.Load();
        await m.InstallAsync(Zip(Hola), default);
        var ex = await Assert.ThrowsAsync<ApiException>(() => m.LinkAsync(folder, watch: false, default));
        Assert.Contains("uninstall", ex.Message);
        await m.UninstallAsync("hola", default);

        await m.LinkAsync(folder, watch: false, default);
        ex = await Assert.ThrowsAsync<ApiException>(() => m.InstallAsync(Zip(Hola), default));
        Assert.Contains("linked", ex.Message);

        // Enlazarlo otra vez cambia el watch.
        var info = await m.LinkAsync(folder, watch: true, default);
        Assert.True(info.Watch);
        Assert.Equal("1.0.0", _approver.Previews[^1].OldVersion);
    }

    [Fact]
    public async Task Linking_needs_a_full_folder_with_a_valid_plugin_json()
    {
        var m = NewManager();
        m.Load();
        Assert.Equal(RpcErrorCodes.InvalidParams, (await Assert.ThrowsAsync<ApiException>(() => m.LinkAsync("hola", false, default))).Code);
        var empty = Path.Combine(_dir, "vacia");
        Directory.CreateDirectory(empty);
        Assert.Contains("plugin.json", (await Assert.ThrowsAsync<ApiException>(() => m.LinkAsync(empty, false, default))).Message);
        var bad = DevFolder("""{ "id": "Hola" }""");
        Assert.Equal(ApiErrorCodes.Failed, (await Assert.ThrowsAsync<ApiException>(() => m.LinkAsync(bad, false, default))).DataCode);
        Assert.Empty(_approver.Previews);
    }

    [Fact]
    public async Task A_linked_folder_that_disappeared_is_shown_as_invalid()
    {
        var folder = DevFolder();
        var m = NewManager();
        m.Load();
        await m.LinkAsync(folder, watch: false, default);
        Directory.Delete(folder, recursive: true);
        var again = NewManager();
        again.Load();
        var info = Assert.Single(again.List());
        Assert.Equal(("invalid", true), (info.State, info.Linked));
        Assert.Contains(folder, info.Error);
    }

    /// <summary>Un vigilante de mentira: guarda a quién avisar para poder simular cambios.</summary>
    private sealed class FakeWatcher
    {
        public List<(string Folder, Action<string> Changed, bool Disposed)> Watches { get; } = [];

        public IDisposable Start(string folder, Action<string> changed)
        {
            var index = Watches.Count;
            Watches.Add((folder, changed, false));
            return new Stop(() => Watches[index] = Watches[index] with { Disposed = true });
        }

        public void Change(string path) => Watches.Last(w => !w.Disposed).Changed(path);

        private sealed class Stop(Action stop) : IDisposable
        {
            public void Dispose() => stop();
        }
    }

    [Fact]
    public async Task With_watch_a_change_reloads_the_plugin_once_things_settle()
    {
        var folder = DevFolder();
        var watcher = new FakeWatcher();
        var m = NewManager();
        m.Watcher = watcher.Start;
        m.Load();
        await m.LinkAsync(folder, watch: true, default);
        await m.EnableAsync("hola", default);
        Assert.Equal(folder, Assert.Single(watcher.Watches).Folder);
        var first = _launcher.Last;

        // Lo de las carpetas ocultas y node_modules no cuenta.
        watcher.Change(Path.Combine(".git", "index"));
        watcher.Change(Path.Combine("node_modules", "x.js"));
        _time.Advance(PluginManager.WatchDelay * 2);
        await Task.Delay(50);
        Assert.Single(_launcher.Started);

        // Varios cambios seguidos: una sola recarga, un segundo después del último.
        watcher.Change("Hola.exe");
        _time.Advance(TimeSpan.FromMilliseconds(500));
        watcher.Change("Hola.dll");
        _time.Advance(TimeSpan.FromMilliseconds(600));
        await Task.Delay(50);
        Assert.Single(_launcher.Started);
        _time.Advance(TimeSpan.FromMilliseconds(500));
        await WaitUntil(() => _launcher.Started.Count == 2);
        Assert.True(first.Killed); // no estaba conectado: se mata enseguida
        Assert.Equal(2, watcher.Watches.Count);
        Assert.True(watcher.Watches[0].Disposed);
        Assert.Contains(m.LogOf("hola"), l => l.Contains("se recarga", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_watch_a_broken_or_greedier_manifest_stops_it_until_fixed()
    {
        var folder = DevFolder();
        var watcher = new FakeWatcher();
        var m = NewManager();
        m.Watcher = watcher.Start;
        m.Load();
        await m.LinkAsync(folder, watch: true, default);
        await m.EnableAsync("hola", default);

        File.WriteAllText(Path.Combine(folder, "plugin.json"), "{ roto");
        watcher.Change("plugin.json");
        _time.Advance(PluginManager.WatchDelay);
        await WaitUntil(() => m.List()[0].State == "invalid");

        File.WriteAllText(Path.Combine(folder, "plugin.json"), Hola);
        watcher.Change("plugin.json");
        _time.Advance(PluginManager.WatchDelay);
        await WaitUntil(() => _launcher.Started.Count == 2);
        Assert.True(m.List()[0].Enabled);

        File.WriteAllText(Path.Combine(folder, "plugin.json"), Hola.Replace("\"toolbox\"]", "\"toolbox\", \"input\"]"));
        watcher.Change("plugin.json");
        _time.Advance(PluginManager.WatchDelay);
        await WaitUntil(() => !m.List()[0].Enabled);
        Assert.Contains("permisos nuevos", m.List()[0].Error);
        Assert.Equal(2, _launcher.Started.Count);
    }

    private sealed class NoExecutor : IActionExecutor
    {
        public void Execute(GestureAction action) => throw new InvalidOperationException("no debería llegar aquí");
    }

    // ---- Páginas (§8) ----

    private static string WithPages(string manifest) => manifest
        .Replace("\"permissions\": [\"notify\", \"toolbox\"]", "\"permissions\": [\"notify\", \"toolbox\", \"pages\"]")
        .Replace("\"tray\": true,", """
            "tray": true,
            "pages": {
              "panel": { "path": "ui/index.html", "pc": true, "phone": true },
              "settings": { "path": "ui/settings.html", "pc": true },
              "movil": { "path": "ui/movil.html", "phone": true }
            },
            """);

    private async Task<(PluginManager Manager, FakePages Pages)> WithPagesAsync()
    {
        var m = NewManager();
        var pages = new FakePages();
        m.Pages = pages;
        m.Load();
        await m.InstallAsync(Zip(WithPages(Hola)), default);
        await m.EnableAsync("hola", default);
        return (m, pages);
    }

    [Fact]
    public async Task The_tray_opens_the_panel_page_if_there_is_one()
    {
        var (m, pages) = await WithPagesAsync();
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        Assert.True(m.OpenFromTray("hola"));
        var page = Assert.Single(pages.Opened);
        Assert.Equal(("hola", "Hola", "panel", "ui/index.html"), (page.PluginId, page.PluginName, page.Page, page.Path));
        Assert.Equal(_paths.Folder("hola"), page.Folder);
        Assert.Empty(peer.Sent); // ya no manda plugin.open

        // Sin ventanas de páginas (otra plataforma), la bandeja sigue mandando plugin.open.
        m.Pages = null;
        Assert.True(m.OpenFromTray("hola"));
        Assert.Equal("plugin.open", peer.Sent.Single().Method);
    }

    [Fact]
    public async Task A_tray_page_gives_the_plugin_its_own_icon_with_a_badge()
    {
        var (m, _) = await WithPagesAsync();
        Assert.Empty(m.TrayIcons); // con tray: true pero sin página tray, solo la entrada del menú

        await m.InstallAsync(Zip(WithPages(Hola).Replace("\"tray\": true,", "\"tray\": true, \"icon\": \"ui/hola.ico\",")
            .Replace("\"movil\"", "\"tray\": { \"path\": \"ui/index.html\", \"pc\": true }, \"movil\"")), default);
        await m.EnableAsync("hola", default);
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        m.SetCard(Service(), new ApiCard("1 te espera", []));
        m.SetBadge(Service(), 1);
        Assert.Equal(new PluginTrayIcon("hola", "Hola", Path.Combine(_paths.Folder("hola"), "ui/hola.ico"), 1, "1 te espera"), Assert.Single(m.TrayIcons));

        m.ServiceDisconnected(Service(), peer);
        Assert.Equal((0, null), (m.TrayIcons[0].Badge, m.TrayIcons[0].Card)); // sin servicio, el número ya no vale
        await m.DisableAsync("hola", default);
        Assert.Empty(m.TrayIcons);
    }

    [Fact]
    public void The_tray_page_talks_to_its_window()
    {
        Assert.Equal((512.0, false), PluginPageContent.ParseTray("""{"type":"size","height":512}"""));
        Assert.Equal((null, true), PluginPageContent.ParseTray("""{"type":"close"}"""));
        foreach (var other in new[] { """{"topic":"ready","data":null}""", """{"type":"size","height":-1}""", "[]", "{", null })
            Assert.Null(PluginPageContent.ParseTray(other));
    }

    [Fact]
    public async Task Pages_open_only_for_the_pc_and_while_enabled()
    {
        var (m, pages) = await WithPagesAsync();
        m.OpenPage("hola", "settings");
        Assert.Equal("settings", Assert.Single(pages.Opened).Page);
        Assert.NotNull(m.PageOf("hola", "panel"));
        Assert.Null(m.PageOf("hola", "movil"));
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => m.OpenPage("hola", "movil")).DataCode);
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => m.OpenPage("hola", "nada")).DataCode);
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => m.OpenPage("reloj", "panel")).DataCode);

        await m.DisableAsync("hola", default);
        Assert.Null(m.PageOf("hola", "panel"));
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => m.OpenPage("hola", "panel")).DataCode);

        m.Pages = null;
        Assert.Equal(ApiErrorCodes.Failed, Assert.Throws<ApiException>(() => m.OpenPage("hola", "panel")).DataCode);
    }

    [Fact]
    public async Task The_service_opens_and_posts_to_its_own_pages()
    {
        var (m, pages) = await WithPagesAsync();
        IPluginBackend api = m;
        var service = ClientIdentity.PluginService("hola", ["pages"]);
        Assert.Equal(0, api.PostToPage(service, null, "count", 1));
        api.OpenPage(service, "panel");
        Assert.Equal(1, api.PostToPage(service, null, "count", 2));
        Assert.Equal(0, api.PostToPage(service, "settings", "count", 3));
        Assert.Equal(("hola", (string?)"settings", "count", "3"), pages.Posted[^1]);
        Assert.Equal(ApiErrorCodes.NotAllowed, Assert.Throws<ApiException>(() => api.PostToPage(ClientIdentity.User(), null, "x", null)).DataCode);
    }

    [Fact]
    public async Task What_a_page_sends_reaches_its_service_as_page_event()
    {
        var (m, _) = await WithPagesAsync();
        m.PageEvent("hola", "panel", new PageMessage("plus", null)); // sin servicio, se pierde
        var peer = new FakePeer();
        m.ServiceConnected(Service(), peer);
        m.PageEvent("hola", "panel", new PageMessage("plus", new JsonObject { ["n"] = 1 }));
        m.PageEvent("hola", "settings", new PageMessage("ready", null));
        Assert.Equal(["page.event", "page.event"], peer.Sent.Select(s => s.Method));
        Assert.Equal("""{"page":"panel","topic":"plus","data":{"n":1}}""", peer.Sent[0].Params!.ToJsonString());
        Assert.Equal("""{"page":"settings","topic":"ready"}""", peer.Sent[1].Params!.ToJsonString());
    }

    [Fact]
    public async Task Disabling_updating_or_uninstalling_closes_its_pages()
    {
        var (m, pages) = await WithPagesAsync();
        await m.InstallAsync(Zip(WithPages(Hola)), default);
        await m.DisableAsync("hola", default);
        await m.UninstallAsync("hola", default);
        Assert.Equal(["hola", "hola", "hola"], pages.Closed);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}

public class PluginActionConfigTests
{
    [Fact]
    public void A_plugin_action_reads_and_writes_in_gestures_json()
    {
        var json = """{ "bindings": [ { "gesture": "circle", "action": { "type": "plugin", "plugin": "hola", "action": "saludar" } } ] }""";
        var config = GestureConfig.Parse(json);
        var action = Assert.IsType<PluginAction>(Assert.Single(config.Bindings).Action);
        Assert.Equal(("hola", "saludar", "plugin:hola/saludar"), (action.Plugin, action.Action, action.ApiId));
        Assert.Equal(ActionKind.Plugin, ActionText.KindOf(action));
        Assert.Equal("plugin hola/saludar", ActionText.Summary(action));
        var again = GestureConfig.Parse(config.ToJson());
        Assert.Equal(action, again.Bindings[0].Action);
    }

    [Fact]
    public void A_wrong_plugin_action_is_a_warning()
    {
        var config = GestureConfig.Parse("""{ "bindings": [ { "gesture": "circle", "action": { "type": "plugin", "plugin": "Hola!", "action": "x" } } ] }""");
        Assert.Empty(config.Bindings);
        Assert.Single(config.Warnings);
    }
}
