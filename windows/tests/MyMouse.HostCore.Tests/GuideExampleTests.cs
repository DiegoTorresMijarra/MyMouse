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
/// Los plugins de ejemplo de la guía (plugins/README.md) de verdad: «Pomodoro» se enlaza desde plugins/examples, MyMouse arranca su
/// servicio de Node.js como un proceso, este se conecta al WebSocket de la API, pone su tarjeta, recibe su acción y avisa al terminar.
/// Si no hay Node.js en el PATH, el test no comprueba nada (el CI de Windows lo tiene).
/// </summary>
public sealed class GuideExampleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mymouse-guide-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _cts = new();

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static string Examples()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "plugins", "examples", "pomodoro", "plugin.json")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("No se encuentra plugins/examples");
        return Path.Combine(dir, "plugins", "examples");
    }

    private static bool HasNode()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "node.exe" } : ["node"];
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(d => names.Any(n => File.Exists(Path.Combine(d, n))));
    }

    [Fact]
    public void The_guide_examples_have_valid_manifests()
    {
        foreach (var dir in Directory.GetDirectories(Examples()))
        {
            var r = MyMouse.Plugins.ManifestReader.Parse(File.ReadAllText(Path.Combine(dir, "plugin.json")));
            Assert.True(r.Ok, $"{Path.GetFileName(dir)}: {string.Join("; ", r.Errors.Select(e => e.Message))}");
            Assert.Equal(Path.GetFileName(dir), r.Manifest!.Id);
        }
    }

    [Fact]
    public async Task Pomodoro_runs_its_node_service_against_the_real_websocket()
    {
        if (!HasNode()) return;

        var notices = new List<string>();
        var log = new List<string>();
        void Log(string line)
        {
            lock (log) log.Add(line);
        }

        var events = new ApiEventHub();
        var tokens = new ApiTokens();
        var executor = new FakeExecutor();
        var gestures = new GestureService(executor);
        var shell = new ApiBackendShell("8.1.0", () => false, () => new ThemeChoice(), () => "es",
            (who, title, text) =>
            {
                lock (notices) notices.Add($"{who} | {title} | {text}");
            }, Log);
        var backend = new MyMouseApiBackend(shell, gestures, new WidgetService(executor, new FakeVolume(), new FakeMedia()), new PhoneHub(),
            executor, new NoInput(), events);
        var host = new ApiHost(backend, events, tokens, new AppApprovals(null), new NoApps());
        var ws = new ApiWebSocketServer(host);
        ws.Start();
        _ = Task.Run(() => ws.RunAsync(_cts.Token));

        var paths = new PluginPaths(Path.Combine(_dir, "plugins"), Path.Combine(_dir, "config"), Path.Combine(_dir, "state"),
            Path.Combine(_dir, "plugins.json"));
        var runner = new HookRunner(new ProcessHookLauncher(), who => tokens.Issue(who), () => "mymouse-test", Log);
        var approver = new FakePluginApprover();
        var manager = new PluginManager(paths, new ProcessPluginLauncher(), runner, approver, events,
            new PluginHostInfo("8.1.0", tokens, () => "mymouse-test", () => ws.Port, () => "es", "mymouse", Log), TimeProvider.System);
        host.Plugins = manager;
        backend.Plugins = manager;
        manager.Load();

        // Como en la guía: enlazar la carpeta y activarlo. Con 3 s por pomodoro en su config.json, para no esperar 25 minutos.
        var linked = await manager.LinkAsync(Path.Combine(Examples(), "pomodoro"), watch: false, default);
        Assert.True(linked.Linked);
        Directory.CreateDirectory(paths.Config("pomodoro"));
        await File.WriteAllTextAsync(Path.Combine(paths.Config("pomodoro"), "config.json"), """{ "minutes": 0.05 }""");
        await manager.EnableAsync("pomodoro", default);

        try
        {
            var card = await WaitForAsync(() => manager.Cards.FirstOrDefault(c => c.Id == "pomodoro").Card, c => c is not null);
            Assert.Equal("Pomodoro de 0.05 min", card!.Text);
            Assert.Equal(("empezar", "Empezar"), (card.Buttons[0].Id, card.Buttons[0].Text));
            Assert.Equal("running", manager.List().Single().State);

            // La acción, como desde una forma o «mymouse action run plugin:pomodoro/empezar».
            backend.RunAction("plugin:pomodoro/empezar", ClientIdentity.User());
            card = await WaitForAsync(() => manager.Cards.Single(c => c.Id == "pomodoro").Card, c => c.Text.StartsWith("Pomodoro: quedan"));
            Assert.Equal("Parar", card.Buttons[0].Text);

            // A los 3 s, el aviso y la tarjeta como al principio.
            var notice = await WaitForAsync(() =>
            {
                lock (notices) return notices.FirstOrDefault();
            }, n => n is not null, TimeSpan.FromSeconds(15));
            Assert.EndsWith("| Pomodoro | 0.05 min de trabajo. ¡A descansar!", notice);
            await WaitForAsync(() => manager.Cards.Single(c => c.Id == "pomodoro").Card, c => c.Text == "Pomodoro de 0.05 min");
        }
        catch
        {
            lock (log) Console.WriteLine(string.Join("\n", log.Concat(manager.LogOf("pomodoro"))));
            throw;
        }
        finally
        {
            // plugin.stop: el servicio cierra el WebSocket y sale solo.
            await manager.StopAllAsync();
        }
        Assert.Contains(manager.LogOf("pomodoro"), l => l.EndsWith("servicio parado", StringComparison.Ordinal));
        Assert.DoesNotContain(manager.LogOf("pomodoro"), l => l.Contains("se mata", StringComparison.Ordinal));
    }

    private static async Task<T> WaitForAsync<T>(Func<T> get, Func<T, bool> done, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            var value = get();
            if (done(value)) return value;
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
