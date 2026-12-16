using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Hooks;
using MyMouse.HostCore.Phone;
using MyMouse.HostCore.Plugins;
using MyMouse.HostCore.Theming;
using MyMouse.HostCore.Widgets;

namespace MyMouse.HostCore.Tests;

/// <summary>
/// El servicio de AiVerse de verdad contra MyMouse: se conecta al WebSocket, pone los hooks en una carpeta de Claude de mentira,
/// recibe por «plugin.send» lo que mandaría un hook, actualiza su tarjeta y quita los hooks al desactivarlo.
/// </summary>
public sealed class AiVerseServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mymouse-aiverse-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _cts = new();
    private readonly string? _claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");

    public void Dispose()
    {
        _cts.Cancel();
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", _claude);
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "plugins", "aiverse", "plugin.json")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("No se encuentra plugins/aiverse");
        return dir;
    }

    [Fact]
    public async Task AiVerse_installs_its_hooks_shows_a_session_and_removes_them_when_disabled()
    {
        var events = new ApiEventHub();
        var tokens = new ApiTokens();
        var executor = new FakeExecutor();
        var shell = new ApiBackendShell("8.2.0", () => false, () => new ThemeChoice(), () => "es", (_, _, _) => { }, _ => { });
        var backend = new MyMouseApiBackend(shell, new GestureService(executor),
            new WidgetService(executor, new FakeVolume(), new FakeMedia()), new PhoneHub(), executor, new NoInput(), events);
        var host = new ApiHost(backend, events, tokens, new AppApprovals(null), new NoApps());
        var ws = new ApiWebSocketServer(host);
        ws.Start();
        _ = Task.Run(() => ws.RunAsync(_cts.Token));

        var paths = new PluginPaths(Path.Combine(_dir, "plugins"), Path.Combine(_dir, "config"), Path.Combine(_dir, "state"),
            Path.Combine(_dir, "plugins.json"));
        var runner = new HookRunner(new ProcessHookLauncher(), who => tokens.Issue(who), () => "mymouse-test", _ => { });
        var manager = new PluginManager(paths, new ProcessPluginLauncher(), runner, new FakePluginApprover(), events,
            new PluginHostInfo("8.2.0", tokens, () => "mymouse-test", () => ws.Port, () => "es", "mymouse-cli", _ => { }),
            TimeProvider.System);
        host.Plugins = manager;
        backend.Plugins = manager;
        manager.Load();

        // La carpeta del plugin, como en su .zip: el manifiesto, la página y el ejecutable compilado.
        var folder = Path.Combine(_dir, "aiverse");
        Directory.CreateDirectory(Path.Combine(folder, "ui"));
        File.Copy(Path.Combine(Repo(), "plugins", "aiverse", "plugin.json"), Path.Combine(folder, "plugin.json"));
        File.Copy(Path.Combine(Repo(), "plugins", "aiverse", "ui", "index.html"), Path.Combine(folder, "ui", "index.html"));
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "AiVerse*"))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        if (!File.Exists(Path.Combine(folder, "AiVerse.exe"))) return; // solo se compila como .exe en Windows

        var claude = Path.Combine(_dir, "claude");
        Directory.CreateDirectory(claude);
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", claude);
        var settings = Path.Combine(claude, "settings.json");

        await manager.LinkAsync(folder, watch: false, default);
        await manager.EnableAsync("aiverse", default);
        try
        {
            await WaitForAsync(() => manager.Cards.FirstOrDefault(c => c.Id == "aiverse").Card?.Text, t => t == "AiVerse · sin sesiones");
            Assert.Contains("mymouse-cli", await File.ReadAllTextAsync(settings));

            manager.Send(ClientIdentity.User(), "aiverse", "agent.event",
                new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = "UserPromptSubmit", ["cwd"] = _dir });
            await WaitForAsync(() => manager.Cards.Single(c => c.Id == "aiverse").Card.Text, t => t == "1 trabajando · 0 te esperan");

            await manager.DisableAsync("aiverse", default);
            Assert.DoesNotContain("mymouse-cli", await File.ReadAllTextAsync(settings));
        }
        finally
        {
            await manager.StopAllAsync();
        }
    }

    private static async Task WaitForAsync(Func<string?> get, Func<string?, bool> done)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        string? value;
        while (!done(value = get()))
        {
            if (DateTime.UtcNow > until) throw new TimeoutException($"No llegó a tiempo; lo último: {value}");
            await Task.Delay(50);
        }
    }

    private sealed class NoApps : IAppApprover
    {
        public Task<bool> ApproveAsync(AppApprovalRequest request, CancellationToken ct) => Task.FromResult(false);
    }

    private sealed class NoInput : IInputInjector
    {
        public void MoveRelative(int dx, int dy) { }
        public void SetButton(MyMouse.Protocol.MouseButton button, bool pressed) { }
        public void Scroll(int vertical, int horizontal) { }
        public void Zoom(int delta) { }
        public void SystemGesture(MyMouse.Protocol.SystemGestureCommand command) { }
        public void SetKey(byte usage, bool down) { }
    }
}
