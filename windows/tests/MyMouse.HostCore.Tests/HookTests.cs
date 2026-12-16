using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using MyMouse.Api;
using MyMouse.HostCore.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Hooks;
using MyMouse.HostCore.Widgets;
using MyMouse.Protocol;

namespace MyMouse.HostCore.Tests;

/// <summary>Un lanzador que no lanza nada: apunta lo que le piden y termina como se le diga.</summary>
internal sealed class FakeLauncher : IHookLauncher
{
    public List<HookStart> Started { get; } = [];
    public Func<HookStart, HookResult> Result { get; set; } = _ => new HookResult(0, false, "");
    public bool FailToStart { get; set; }
    public TaskCompletionSource<HookStart> Next { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<HookResult> Start(HookStart start)
    {
        if (FailToStart) throw new System.ComponentModel.Win32Exception(2, "No existe");
        lock (Started) Started.Add(start);
        var next = Next;
        Next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        next.TrySetResult(start);
        return Task.FromResult(Result(start));
    }
}

public class CommandLineTests
{
    [Theory]
    [InlineData("powershell -File hola.ps1", new[] { "powershell", "-File", "hola.ps1" })]
    [InlineData("\"C:\\Mis scripts\\hola.ps1\" uno", new[] { "C:\\Mis scripts\\hola.ps1", "uno" })]
    [InlineData("  a   b  ", new[] { "a", "b" })]
    [InlineData("echo \"dijo \\\"hola\\\"\"", new[] { "echo", "dijo \"hola\"" })]
    [InlineData("\"C:\\carpeta con espacio\\\\\" x", new[] { "C:\\carpeta con espacio\\", "x" })]
    [InlineData("a \"\" b", new[] { "a", "", "b" })]
    [InlineData("C:\\ruta\\sin\\comillas.exe", new[] { "C:\\ruta\\sin\\comillas.exe" })]
    [InlineData("", new string[0])]
    public void Split_sigue_las_reglas_de_Windows(string line, string[] expected) => Assert.Equal(expected, CommandLine.Split(line));

    public static TheoryData<string[]> RoundTrips() => new()
    {
        new[] { "powershell", "-File", "C:\\Mis scripts\\hola.ps1" },
        new[] { "x", "con \"comillas\"", "", "C:\\carpeta con espacio\\", "fin\\\\" },
        new[] { "node", "{\"a\":1}" },
    };

    [Theory]
    [MemberData(nameof(RoundTrips))]
    public void Join_y_Split_vuelven_a_lo_mismo(string[] args) => Assert.Equal(args, CommandLine.Split(CommandLine.Join(args)));

    [Fact]
    public void Join_solo_entrecomilla_lo_que_hace_falta() =>
        Assert.Equal("powershell -File \"C:\\Mis scripts\\hola.ps1\"", CommandLine.Join(["powershell", "-File", "C:\\Mis scripts\\hola.ps1"]));
}

public class CommandActionConfigTests
{
    [Fact]
    public void Se_lee_y_se_escribe_en_gestures_json()
    {
        var config = GestureConfig.Parse("""
            { "bindings": [
              { "gesture": "circle", "action": { "type": "command", "command": ["powershell", "-File", "C:\\s\\a.ps1"], "cwd": "C:\\s", "timeout": 5 } },
              { "gesture": "z", "action": { "type": "command", "command": ["notify.exe"] } }
            ],
              "widgets": [ { "type": "button", "label": "Script", "action": { "type": "command", "command": ["a.exe", "b"] } } ] }
            """);
        Assert.Empty(config.Warnings);
        var circle = Assert.IsType<CommandAction>(config.Bindings[0].Action);
        Assert.Equal(new HookCommand(["powershell", "-File", "C:\\s\\a.ps1"], "C:\\s", 5), circle.Command);
        Assert.Equal(new HookCommand(["notify.exe"]), ((CommandAction)config.Bindings[1].Action).Command);
        Assert.Equal("Ejecutar notify.exe", config.Bindings[1].Action.DefaultHelp);

        var again = GestureConfig.Parse(config.ToJson());
        Assert.Equal(config.Bindings, again.Bindings);
        Assert.Equal(config.Widgets, again.Widgets);
        Assert.DoesNotContain("timeout\": 30", config.ToJson());
        Assert.Equal("command powershell -File C:\\s\\a.ps1", ActionText.Summary(circle));
        Assert.Equal(ActionKind.Command, ActionText.KindOf(circle));
    }

    [Theory]
    [InlineData("{ \"type\": \"command\" }")]
    [InlineData("{ \"type\": \"command\", \"command\": [] }")]
    [InlineData("{ \"type\": \"command\", \"command\": \"a.exe\" }")]
    [InlineData("{ \"type\": \"command\", \"command\": [1] }")]
    [InlineData("{ \"type\": \"command\", \"command\": [\"a.exe\"], \"timeout\": 0 }")]
    [InlineData("{ \"type\": \"command\", \"command\": [\"a.exe\"], \"timeout\": \"5\" }")]
    public void Un_comando_mal_escrito_se_descarta_con_aviso(string action)
    {
        var config = GestureConfig.Parse($$"""{ "bindings": [ { "gesture": "z", "action": {{action}} } ] }""");
        Assert.Empty(config.Bindings);
        Assert.Single(config.Warnings);
    }
}

public class HookConfigTests
{
    [Fact]
    public void Se_lee_y_se_escribe()
    {
        var config = HookConfig.Parse("""
            {
              // Comentarios permitidos
              "hooks": [
                { "event": "phone.connected", "command": ["powershell", "-File", "conectado.ps1"], "cwd": "C:\\s" },
                { "event": "shape.recognized", "command": ["log.exe"], "timeout": 5, "enabled": false },
                { "event": "nope", "command": ["x.exe"] },
                { "event": "mode.changed" },
              ]
            }
            """);
        Assert.Equal(2, config.Hooks.Count);
        Assert.Equal(2, config.Warnings.Count);
        Assert.Equal(new EventHook("phone.connected", new HookCommand(["powershell", "-File", "conectado.ps1"], "C:\\s")), config.Hooks[0]);
        Assert.False(config.Hooks[1].Enabled);
        Assert.Empty(config.For("shape.recognized"));
        Assert.Single(config.For("phone.connected"));

        var again = HookConfig.Parse(config.ToJson());
        Assert.Equal(config.Hooks, again.Hooks);
        Assert.Empty(again.Warnings);
    }

    [Fact]
    public void Guardar_no_pisa_un_fichero_con_errores()
    {
        var path = Path.Combine(Path.GetTempPath(), "mymouse-hooks-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var storage = new HookConfigStorage(path);
            Assert.Empty(storage.Load().Hooks);
            var config = HookConfig.Empty.WithHooks([new EventHook("mymouse.started", new HookCommand(["a.exe"]))]);
            storage.Save(config);
            Assert.Equal(config.Hooks, storage.Load().Hooks);

            File.WriteAllText(path, "{ roto");
            Assert.Throws<FormatException>(() => storage.Save(config));
            Assert.Equal("{ roto", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class HookRunnerTests
{
    private readonly FakeLauncher _launcher = new();
    private readonly List<ClientIdentity> _tokens = [];
    private readonly List<string> _log = [];
    private readonly HookRunner _runner;

    public HookRunnerTests() => _runner = new HookRunner(_launcher, who =>
    {
        _tokens.Add(who);
        return "token-" + _tokens.Count;
    }, () => @"\\.\pipe\mymouse-S-1", _log.Add)
    {
        CliPath = @"C:\MyMouse\bin\mymouse.exe",
    };

    [Fact]
    public async Task Pasa_el_evento_por_la_entrada_y_las_variables()
    {
        var e = new ApiEvent("phone.connected", 1797336000000, new JsonObject { ["transport"] = "usb" });
        var result = await _runner.Run("k", "hook: phone.connected", new HookCommand(["a.exe", "b"]), e);

        Assert.True(result.Succeeded);
        var start = Assert.Single(_launcher.Started);
        const string json = """{"event":"phone.connected","time":1797336000000,"data":{"transport":"usb"}}""";
        Assert.Equal(json + "\n", start.StandardInput);
        Assert.Equal("phone.connected", start.Environment["MYMOUSE_EVENT"]);
        Assert.Equal(json, start.Environment["MYMOUSE_EVENT_JSON"]);
        Assert.Equal(@"\\.\pipe\mymouse-S-1", start.Environment["MYMOUSE_SOCKET"]);
        Assert.Equal("token-1", start.Environment["MYMOUSE_TOKEN"]);
        Assert.Equal(@"C:\MyMouse\bin\mymouse.exe", start.Environment["MYMOUSE_CLI"]);
        Assert.Equal(ClientKind.Hook, _tokens[0].Kind);
        Assert.Equal("hook: phone.connected", _tokens[0].Name);
    }

    [Fact]
    public async Task Cuenta_los_fallos_seguidos_y_un_exito_los_borra()
    {
        var e = ApiEvent.Create("mymouse.started");
        var changed = new List<string>();
        _runner.FailuresChanged += changed.Add;
        _launcher.Result = _ => new HookResult(1, false, "algo falló");
        await _runner.Run("k", "h", new HookCommand(["a.exe"]), e);
        _launcher.Result = _ => new HookResult(null, true, "");
        await _runner.Run("k", "h", new HookCommand(["a.exe"]), e);
        _launcher.FailToStart = true;
        Assert.Throws<System.ComponentModel.Win32Exception>(() => { _ = _runner.Run("k", "h", new HookCommand(["a.exe"]), e); }); // al lanzar, no al esperar
        Assert.Equal(HookRunner.WarnAfter, _runner.FailuresInARow("k"));
        Assert.Equal(0, _runner.FailuresInARow("otro"));
        Assert.Contains(_log, l => l.Contains("salió con 1: algo falló"));
        Assert.Contains(_log, l => l.Contains("se cortó a los 30 s"));

        _launcher.FailToStart = false;
        _launcher.Result = _ => new HookResult(0, false, "");
        await _runner.Run("k", "h", new HookCommand(["a.exe"]), e);
        Assert.Equal(0, _runner.FailuresInARow("k"));
        Assert.Equal(4, changed.Count);
    }

    [Fact]
    public void Una_forma_con_ejecutar_comando_recibe_shape_recognized()
    {
        var inner = new FakeExecutor();
        var gestures = new GestureService(new HookingActionExecutor(inner, _runner));
        gestures.SetConfig(GestureConfig.Parse("""
            { "bindings": [
              { "gesture": "circle", "action": { "type": "command", "command": ["a.exe"] }, "help": "Mi script" },
              { "gesture": "z", "action": { "type": "keys", "keys": "Ctrl+Z" } }
            ] }
            """));

        Assert.Equal(GestureStatus.Executed, gestures.Execute("circle"));
        var e = JsonNode.Parse(Assert.Single(_launcher.Started).StandardInput)!;
        Assert.Equal("shape.recognized", (string?)e["event"]);
        Assert.Equal("circle", (string?)e["data"]!["shape"]);
        Assert.Equal("shape:circle", (string?)e["data"]!["action"]);
        Assert.Equal("Mi script", (string?)e["data"]!["help"]);
        Assert.Equal("executed", (string?)e["data"]!["status"]);
        Assert.Equal("hook: shape.recognized", _tokens[0].Name);

        Assert.Equal(GestureStatus.Executed, gestures.Execute("z"));
        Assert.IsType<KeysAction>(Assert.Single(inner.Executed));

        _launcher.FailToStart = true;
        Assert.Equal(GestureStatus.Error, gestures.Execute("circle"));
    }

    [Fact]
    public void Un_boton_del_panel_con_ejecutar_comando_recibe_panel_pressed()
    {
        var widgets = new WidgetService(new HookingActionExecutor(new FakeExecutor(), _runner), new FakeVolume(), new FakeMedia());
        widgets.SetWidgets(GestureConfig.Parse("""
            { "bindings": [], "widgets": [ { "type": "volume" }, { "type": "button", "label": "Script", "action": { "type": "command", "command": ["a.exe"] } } ] }
            """).Widgets);

        Assert.Equal(GestureStatus.Executed, widgets.Press(1));
        var e = JsonNode.Parse(Assert.Single(_launcher.Started).StandardInput)!;
        Assert.Equal("panel.pressed", (string?)e["event"]);
        Assert.Equal("panel:1", (string?)e["data"]!["id"]);
        Assert.Equal("Script", (string?)e["data"]!["label"]);
    }

    [Fact]
    public void Probar_desde_el_editor_manda_un_action_ran_de_prueba()
    {
        new HookingActionExecutor(new FakeExecutor(), _runner).Execute(new CommandAction(new HookCommand(["a.exe"])));
        var e = JsonNode.Parse(Assert.Single(_launcher.Started).StandardInput)!;
        Assert.Equal("action.ran", (string?)e["event"]);
        Assert.Equal("test", (string?)e["data"]!["id"]);
    }
}

public class HookServiceTests
{
    private readonly FakeLauncher _launcher = new();
    private readonly ApiEventHub _events = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeMilliseconds(1797336000000));
    private readonly List<string> _log = [];
    private readonly HookService _service;

    public HookServiceTests()
    {
        var runner = new HookRunner(_launcher, _ => "t", () => "pipe", _log.Add);
        _service = new HookService(_events, runner, _log.Add, _time);
    }

    [Fact]
    public async Task Un_evento_lanza_sus_hooks_activados()
    {
        _service.SetConfig(HookConfig.Empty.WithHooks(
        [
            new EventHook("phone.connected", new HookCommand(["conectado.exe"])),
            new EventHook("phone.connected", new HookCommand(["apagado.exe"]), Enabled: false),
            new EventHook("phone.disconnected", new HookCommand(["otro.exe"])),
        ]));
        var next = _launcher.Next.Task;
        _events.Publish(ApiEvent.Create("phone.connected", new JsonObject { ["transport"] = "usb" }, _time));

        var start = await next.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("conectado.exe", start.Command.Program);
        Assert.Equal("phone.connected", start.Environment["MYMOUSE_EVENT"]);
        await Task.Delay(200);
        Assert.Single(_launcher.Started);
    }

    [Fact]
    public async Task Un_hook_que_se_dispara_a_si_mismo_se_frena()
    {
        _service.SetConfig(HookConfig.Empty.WithHooks([new EventHook("action.ran", new HookCommand(["bucle.exe"]))]));
        for (var i = 0; i < HookService.MaxRuns + 5; i++) _events.Publish(ApiEvent.Create("action.ran", null, _time));
        await WaitForAsync(() => _launcher.Started.Count >= HookService.MaxRuns);
        Assert.Equal(5, _log.Count(l => l.Contains("se salta")));

        _time.Advance(HookService.Window);
        _events.Publish(ApiEvent.Create("action.ran", null, _time));
        await WaitForAsync(() => _launcher.Started.Count == HookService.MaxRuns + 1);
    }

    [Fact]
    public void Al_cerrarse_MyMouse_el_hook_se_lanza_antes_de_volver()
    {
        _service.SetConfig(HookConfig.Empty.WithHooks([new EventHook("mymouse.stopping", new HookCommand(["adios.exe"]))]));
        _events.Publish(ApiEvent.Create("mymouse.stopping", null, _time));
        Assert.Equal("adios.exe", Assert.Single(_launcher.Started).Command.Program);
    }

    [Fact]
    public async Task Probar_lanza_el_hook_con_el_evento_de_ejemplo()
    {
        var hook = new EventHook("mode.changed", new HookCommand(["m.exe"]));
        var result = await _service.Test(hook, ApiEvent.Create("mode.changed", new JsonObject { ["mode"] = "keyboard" }));
        Assert.True(result.Succeeded);
        Assert.Contains("keyboard", Assert.Single(_launcher.Started).StandardInput);
    }

    private async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        lock (_launcher.Started) Assert.True(condition());
    }
}

/// <summary>El lanzador de verdad, con procesos del sistema (cmd en Windows, sh en los demás).</summary>
public class ProcessHookLauncherTests
{
    private static readonly bool Windows = OperatingSystem.IsWindows();

    private static Task<HookResult> Run(string[] args, int timeout = 30) =>
        new ProcessHookLauncher().Start(new HookStart(new HookCommand(args, null, timeout), "{\"event\":\"x\"}\n",
            new Dictionary<string, string> { ["MYMOUSE_EVENT"] = "phone.connected" }));

    [Fact]
    public async Task El_programa_lee_el_evento_de_la_entrada()
    {
        var result = await Run(Windows ? ["cmd", "/c", "more"] : ["cat"]);
        Assert.True(result.Succeeded, result.Output);
        Assert.Contains("{\"event\":\"x\"}", result.Output);
    }

    [Fact]
    public async Task Recibe_las_variables_de_entorno()
    {
        var result = await Run(Windows ? ["cmd", "/c", "echo %MYMOUSE_EVENT%"] : ["sh", "-c", "echo $MYMOUSE_EVENT"]);
        Assert.Equal("phone.connected", result.Output);
    }

    [Fact]
    public async Task Da_el_codigo_de_salida()
    {
        var result = await Run(Windows ? ["cmd", "/c", "exit 3"] : ["sh", "-c", "exit 3"]);
        Assert.Equal(3, result.ExitCode);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Se_corta_si_pasa_del_tiempo()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await Run(Windows ? ["ping", "-n", "30", "127.0.0.1"] : ["sleep", "30"], timeout: 1);
        Assert.True(result.TimedOut);
        Assert.Null(result.ExitCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
    }

    [Fact]
    public void Un_programa_que_no_existe_no_arranca() =>
        Assert.ThrowsAny<Exception>(() => { _ = Run(["mymouse-no-existe-" + Guid.NewGuid().ToString("N")]); });
}
