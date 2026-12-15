using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Phone;
using MyMouse.HostCore.Theming;
using MyMouse.HostCore.Widgets;
using MyMouse.Protocol;

namespace MyMouse.HostCore.Tests;

/// <summary>La API sobre HostCore (docs/spec-v8-plugins-aiverse.md §3): acciones, entrada, pausa y eventos.</summary>
public class ApiBackendTests
{
    private const string Config = """
        { "bindings": [
            { "gesture": "circle", "action": { "type": "keys", "keys": "Ctrl+T" }, "help": "Pestaña nueva" },
            { "gesture": "check", "action": { "type": "keys", "keys": "F5" }, "app": "chrome.exe" }
          ],
          "widgets": [
            { "type": "volume" },
            { "type": "button", "label": "Copiar", "icon": "C", "action": { "type": "keys", "keys": "Ctrl+C" } }
          ] }
        """;

    private sealed class Injector : IInputInjector
    {
        public List<string> Calls { get; } = [];
        public void MoveRelative(int dx, int dy) => Calls.Add($"move {dx} {dy}");
        public void SetButton(MouseButton button, bool pressed) => Calls.Add($"{button} {(pressed ? "down" : "up")}");
        public void Scroll(int vertical, int horizontal) => Calls.Add($"scroll {vertical} {horizontal}");
        public void Zoom(int delta) => Calls.Add($"zoom {delta}");
        public void SystemGesture(SystemGestureCommand command) => Calls.Add($"gesture {command}");
        public void SetKey(byte usage, bool down) => Calls.Add($"key {usage} {down}");
    }

    private readonly FakeExecutor _executor = new();
    private readonly Injector _injector = new();
    private readonly PhoneHub _phone = new() { HostAppVersion = "8.0.0" };
    private readonly ApiEventHub _events = new();
    private readonly List<ApiEvent> _published = [];
    private readonly List<string> _notices = [];
    private readonly List<string> _log = [];
    private readonly GestureService _gestures;
    private readonly WidgetService _widgets;
    private readonly MyMouseApiBackend _backend;
    private bool _paused;
    private ThemeChoice _theme = new();

    public ApiBackendTests()
    {
        _gestures = new GestureService(_executor);
        var config = GestureConfig.Parse(Config);
        _gestures.SetConfig(config);
        _widgets = new WidgetService(_executor, new FakeVolume(), new FakeMedia());
        _widgets.SetWidgets(config.Widgets);
        _events.Published += _published.Add;
        var shell = new ApiBackendShell("8.0.0", () => _paused, () => _theme, () => "es",
            (who, title, text) => _notices.Add($"{who} | {title} | {text}"), _log.Add);
        _backend = new MyMouseApiBackend(shell, _gestures, _widgets, _phone, _executor, _injector, _events);
    }

    private static ClientIdentity Cli => ClientIdentity.User();

    [Fact]
    public void Lists_shapes_panel_buttons_and_builtins()
    {
        var ids = _backend.ListActions().Select(a => $"{a.Id} | {a.Source}").ToList();
        Assert.Equal(["shape:circle | shape", "shape:check | shape", "panel:1 | panel", "mymouse:pause | mymouse", "mymouse:lock | mymouse",
            "mymouse:keyboard | mymouse"], ids);
        Assert.Contains("Pestaña nueva", _backend.ListActions()[0].Name);
    }

    [Fact]
    public void Runs_a_shape_and_announces_it_as_action_ran_not_as_recognized()
    {
        _backend.RunAction("shape:circle", Cli);
        var keys = Assert.IsType<KeysAction>(Assert.Single(_executor.Executed));
        Assert.Equal("T", keys.Strokes[0].KeyName);
        var e = Assert.Single(_published);
        Assert.Equal("action.ran", e.Name);
        Assert.Equal("shape:circle", (string)e.Data["id"]!);
        Assert.Equal("mymouse", (string)e.Data["by"]!);
    }

    [Fact]
    public void A_shape_only_for_another_app_is_not_found_here()
    {
        var ex = Assert.Throws<ApiException>(() => _backend.RunAction("shape:check", Cli));
        Assert.Equal(ApiErrorCodes.NotFound, ex.DataCode);
        Assert.Empty(_executor.Executed);
    }

    [Fact]
    public void Runs_a_panel_button_and_rejects_the_volume_widget()
    {
        _backend.RunAction("panel:1", Cli);
        Assert.Single(_executor.Executed);
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => _backend.RunAction("panel:0", Cli)).DataCode);
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => _backend.RunAction("panel:x", Cli)).DataCode);
        Assert.Equal(ApiErrorCodes.NotFound, Assert.Throws<ApiException>(() => _backend.RunAction("otra:cosa", Cli)).DataCode);
    }

    [Fact]
    public void A_failing_action_is_failed()
    {
        _executor.Fail = true;
        Assert.Equal(ApiErrorCodes.Failed, Assert.Throws<ApiException>(() => _backend.RunAction("shape:circle", Cli)).DataCode);
        Assert.Equal(ApiErrorCodes.Failed, Assert.Throws<ApiException>(() => _backend.RunAction("panel:1", Cli)).DataCode);
        Assert.Equal(ApiErrorCodes.Failed, Assert.Throws<ApiException>(() => _backend.Text("hola")).DataCode);
    }

    [Fact]
    public void The_phone_keyboard_needs_the_phone()
    {
        Assert.Equal(ApiErrorCodes.PhoneNotConnected, Assert.Throws<ApiException>(() => _backend.RunAction("mymouse:keyboard", Cli)).DataCode);
    }

    [Fact]
    public void Paused_blocks_input_and_actions_but_not_resuming()
    {
        _paused = true;
        Assert.Equal(ApiErrorCodes.Paused, Assert.Throws<ApiException>(() => _backend.Move(1, 1)).DataCode);
        Assert.Equal(ApiErrorCodes.Paused, Assert.Throws<ApiException>(() => _backend.Key("ctrl+c")).DataCode);
        Assert.Equal(ApiErrorCodes.Paused, Assert.Throws<ApiException>(() => _backend.RunAction("shape:circle", Cli)).DataCode);
        _backend.RunAction("mymouse:pause", Cli);
        Assert.Equal(new MyMouseAction(MyMouseCommand.Pause), Assert.Single(_executor.Executed));
        Assert.Empty(_injector.Calls);
    }

    [Fact]
    public void Mouse_input_goes_to_the_injector()
    {
        _backend.Move(5, -3);
        _backend.Click(ApiMouseButton.Right, doubleClick: false);
        _backend.Click(ApiMouseButton.Left, doubleClick: true);
        _backend.Scroll(-2, 1);
        Assert.Equal(["move 5 -3", "Right down", "Right up", "Left down", "Left up", "Left down", "Left up", "scroll -240 120"], _injector.Calls);
    }

    [Fact]
    public void Keys_use_the_action_syntax_and_bad_keys_are_invalid_params()
    {
        _backend.Key("ctrl+shift+t");
        var keys = Assert.IsType<KeysAction>(Assert.Single(_executor.Executed));
        Assert.Equal(KeyChord.Parse("Ctrl+Shift+T"), keys.Strokes);
        var ex = Assert.Throws<ApiException>(() => _backend.Key("ctrl+patata"));
        Assert.Equal(RpcErrorCodes.InvalidParams, ex.Code);
        _backend.Text("ñandú");
        Assert.Equal(new TextAction("ñandú"), _executor.Executed[^1]);
    }

    [Fact]
    public void Notify_and_log_carry_the_client_name()
    {
        _backend.Notify(ClientIdentity.Hook("hook: x"), "CI", "Lista");
        _backend.Log(Cli, "warn", "cuidado");
        _backend.Log(Cli, "info", "hola");
        Assert.Equal(["hook: x | CI | Lista"], _notices);
        Assert.Equal(["[mymouse] WARN: cuidado", "[mymouse] hola"], _log);
    }

    [Fact]
    public void Status_says_phone_and_mode()
    {
        var off = _backend.GetStatus();
        Assert.False(off.Phone.Connected);
        Assert.Null(off.Phone.Transport);
        Assert.Equal("trackpad", off.Mode);

        using var attachment = _phone.Attach(2, (_, _) => ValueTask.CompletedTask);
        _phone.SetPhoneAppVersion("8.0.1");
        _phone.SetKeyboardMode(true);
        var on = _backend.GetStatus();
        Assert.Equal(new ApiPhone(true, "usb", "8.0.1"), on.Phone);
        Assert.Equal("keyboard", on.Mode);
        Assert.Equal("8.0.0", on.Version);
    }

    [Fact]
    public void Phone_and_mode_changes_are_events()
    {
        var attachment = _phone.Attach(2, (_, _) => ValueTask.CompletedTask);
        _phone.SetPhoneAppVersion("8.0.1"); // otro Changed, ya conectado: no repite el evento
        _phone.SetKeyboardMode(true);
        attachment.Dispose();
        Assert.Equal(["phone.connected", "mode.changed", "phone.disconnected", "mode.changed"], _published.Select(e => e.Name));
        Assert.Equal("keyboard", (string)_published[1].Data["mode"]!);
        Assert.Equal("trackpad", (string)_published[3].Data["mode"]!);
        Assert.Equal("usb", (string)_published[2].Data["transport"]!);
    }

    [Fact]
    public void Shapes_and_panel_presses_from_the_phone_are_events()
    {
        _gestures.Execute("circle");
        _gestures.Execute("square");
        _widgets.Press(1);
        Assert.Equal(["shape.recognized", "shape.recognized", "panel.pressed"], _published.Select(e => e.Name));
        Assert.Equal("""{"shape":"circle","status":"executed","action":"shape:circle","help":"Pestaña nueva"}""", _published[0].Data.ToJsonString(
            new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal("unassigned", (string)_published[1].Data["status"]!);
        Assert.False(_published[1].Data.ContainsKey("action"));
        Assert.Equal("panel:1", (string)_published[2].Data["id"]!);
        Assert.Equal("Copiar", (string)_published[2].Data["label"]!);
    }

    [Fact]
    public void Three_finger_gestures_are_events_through_the_observing_injector()
    {
        var observing = new ObservingInjector(_injector);
        observing.SystemGestureSent += _backend.OnSystemGesture;
        observing.SystemGesture(SystemGestureCommand.TaskView);
        observing.SystemGesture(SystemGestureCommand.AppSwitchStart);
        observing.SystemGesture(SystemGestureCommand.AppSwitchNext);
        observing.SystemGesture(SystemGestureCommand.AppSwitchEnd);
        Assert.Equal(["task_view", "app_switch"], _published.Select(e => (string)e.Data["gesture"]!));
        Assert.Equal(4, _injector.Calls.Count);
    }

    [Fact]
    public void The_theme_is_sent_as_colors()
    {
        _theme = new ThemeChoice(ThemeCatalog.DefaultId, ThemeCatalog.AccentAuto, Stars: false);
        var t = _backend.GetTheme();
        var def = ThemeCatalog.Resolve(ThemeCatalog.DefaultId);
        Assert.Equal(def.Id, t.Id);
        Assert.Equal(def.Base.Select(ThemeCatalog.Hex), t.Background);
        Assert.Equal(ThemeCatalog.Hex(def.Accent), t.Accent);
        Assert.False(t.Stars);
        Assert.All(t.Background.Append(t.Surface).Append(t.Text).Append(t.Dim), c => Assert.Matches("^#[0-9A-F]{6}$", c));

        _backend.PublishThemeChanged();
        Assert.Equal(def.Id, (string)_published[^1].Data["theme"]!["id"]!);
    }

    [Fact]
    public void Lifecycle_events()
    {
        _backend.PublishStarted();
        _backend.PublishLangChanged();
        _backend.PublishStopping();
        Assert.Equal(["mymouse.started", "lang.changed", "mymouse.stopping"], _published.Select(e => e.Name));
        Assert.Equal("8.0.0", (string)_published[0].Data["version"]!);
        Assert.Equal(JsonNode.Parse("""{"lang":"es"}""")!.ToJsonString(), _published[1].Data.ToJsonString());
    }
}
