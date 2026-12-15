using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Phone;
using MyMouse.HostCore.Plugins;
using MyMouse.HostCore.Shapes;
using MyMouse.HostCore.Theming;
using MyMouse.HostCore.Widgets;
using MyMouse.Protocol;

namespace MyMouse.HostCore.Api;

/// <summary>Lo que el backend necesita de la aplicación de Windows y no está en HostCore (avisos, pausa, tema, idioma).</summary>
public sealed record ApiBackendShell(
    string Version,
    Func<bool> IsPaused,
    Func<ThemeChoice> Theme,
    Func<string> Lang,
    Action<string, string?, string> Notify,
    Action<string> Log);

/// <summary>
/// La API de MyMouse (docs/spec-v8-plugins-aiverse.md §3) sobre los servicios de HostCore: formas, panel, móvil, teclado y ratón.
/// También publica los eventos que nacen aquí (móvil, modo, formas, panel y acciones). Los del tema, el idioma y el arranque los publica
/// la aplicación con <see cref="PublishThemeChanged"/>, <see cref="PublishLangChanged"/>, <see cref="PublishStarted"/> y <see cref="PublishStopping"/>.
/// </summary>
public sealed class MyMouseApiBackend : IMyMouseBackend
{
    public const string ShapePrefix = "shape:";
    public const string PanelPrefix = "panel:";
    public const string MyMousePrefix = "mymouse:";
    public const string PluginPrefix = "plugin:";

    private static readonly (string Id, MyMouseCommand Command)[] Builtins =
    [
        ("mymouse:pause", MyMouseCommand.Pause),
        ("mymouse:lock", MyMouseCommand.Lock),
        ("mymouse:keyboard", MyMouseCommand.Keyboard),
    ];

    private readonly ApiBackendShell _shell;
    private readonly GestureService _gestures;
    private readonly WidgetService? _widgets;
    private readonly PhoneHub _phone;
    private readonly IActionExecutor _executor;
    private readonly IInputInjector _injector;
    private readonly ApiEventHub _events;
    private readonly TimeProvider _time;
    private bool _wasConnected;
    private bool _wasKeyboard;

    /// <summary>Lo que lanza la propia API no se anuncia como forma reconocida ni como botón pulsado: ya sale como <c>action.ran</c>.</summary>
    [ThreadStatic]
    private static bool _fromApi;

    public MyMouseApiBackend(ApiBackendShell shell, GestureService gestures, WidgetService? widgets, PhoneHub phone,
        IActionExecutor executor, IInputInjector injector, ApiEventHub events, TimeProvider? time = null)
    {
        _shell = shell;
        _gestures = gestures;
        _widgets = widgets;
        _phone = phone;
        _executor = executor;
        _injector = injector;
        _events = events;
        _time = time ?? TimeProvider.System;

        _wasConnected = phone.Connected;
        _wasKeyboard = phone.KeyboardMode;
        phone.Changed += OnPhoneChanged;
        phone.KeyboardModeChanged += OnKeyboardModeChanged;
        gestures.Outcome += OnShape;
        if (widgets is not null) widgets.Pressed += OnPanel;
    }

    public ApiEventHub Events => _events;

    /// <summary>Las acciones de los plugins (v8.1). Se pone después de crear el gestor de plugins, que necesita la API.</summary>
    public IPluginActions? Plugins { get; set; }

    // ---- IMyMouseBackend ----

    public ApiStatus GetStatus()
    {
        var connected = _phone.Connected;
        return new ApiStatus(
            _shell.Version,
            new ApiPhone(connected, connected ? "usb" : null, connected ? _phone.PhoneAppVersion : null),
            connected && _phone.KeyboardMode ? "keyboard" : "trackpad",
            _shell.IsPaused());
    }

    public ApiTheme GetTheme() => ThemeOf(_shell.Theme());

    public string GetLang() => _shell.Lang();

    public void Notify(ClientIdentity who, string? title, string text) => _shell.Notify(who.Name, title, text);

    public IReadOnlyList<ApiAction> ListActions()
    {
        var config = _gestures.Config;
        var list = new List<ApiAction>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in config.Bindings)
        {
            if (!seen.Add(b.Gesture)) continue;
            var (general, rules) = config.RulesOf(b.Gesture);
            var rule = general ?? rules[0];
            list.Add(new ApiAction(ShapePrefix + b.Gesture, $"{ShapeCatalog.Label(b.Gesture)}: {rule.HelpText}", "shape"));
        }
        for (var i = 0; i < config.Widgets.Count; i++)
        {
            if (config.Widgets[i] is ButtonWidget button)
                list.Add(new ApiAction(PanelPrefix + i, button.Label, "panel"));
        }
        foreach (var (id, command) in Builtins)
            list.Add(new ApiAction(id, new MyMouseAction(command).DefaultHelp, "mymouse"));
        if (Plugins is { } plugins) list.AddRange(plugins.ListActions());
        return list;
    }

    public void RunAction(string id, ClientIdentity who)
    {
        _fromApi = true;
        try
        {
            Run(id, who);
        }
        finally
        {
            _fromApi = false;
        }
        _shell.Log($"API: {who.Name} lanzó la acción {id}");
        Publish(ApiEventNames.ActionRan, new JsonObject { ["id"] = id, ["by"] = who.Name });
    }

    private void Run(string id, ClientIdentity who)
    {
        if (id.StartsWith(PluginPrefix, StringComparison.Ordinal))
        {
            var slash = id.IndexOf('/', PluginPrefix.Length);
            if (slash < 0 || Plugins is not { } plugins) throw NotFound(id);
            CheckNotPaused();
            var trigger = ApiEvent.Create(ApiEventNames.ActionRan, new JsonObject { ["id"] = id, ["by"] = who.Name }, _time);
            plugins.RunAction(id[PluginPrefix.Length..slash], id[(slash + 1)..], "api", trigger);
            return;
        }

        if (id.StartsWith(ShapePrefix, StringComparison.Ordinal))
        {
            var name = id[ShapePrefix.Length..];
            if (!_gestures.Config.HasAction(name)) throw NotFound(id);
            CheckNotPaused();
            var status = _gestures.Execute(name);
            if (status == GestureStatus.Unassigned) throw NotFound(id); // tiene reglas, pero ninguna para la app activa
            if (status == GestureStatus.Error) throw ApiException.MyMouse(ApiErrorCodes.Failed, $"The action of '{name}' failed");
            return;
        }

        if (id.StartsWith(PanelPrefix, StringComparison.Ordinal))
        {
            var config = _gestures.Config;
            if (!byte.TryParse(id.AsSpan(PanelPrefix.Length), out var index) || index >= config.Widgets.Count
                || config.Widgets[index] is not ButtonWidget button || _widgets is null)
                throw NotFound(id);
            CheckNotPaused();
            if (_widgets.Press(index) != GestureStatus.Executed)
                throw ApiException.MyMouse(ApiErrorCodes.Failed, $"The panel button '{button.Label}' failed");
            return;
        }

        foreach (var (builtin, command) in Builtins)
        {
            if (builtin != id) continue;
            // Pausar/reanudar funciona también en pausa: es la forma de salir de ella.
            if (command != MyMouseCommand.Pause) CheckNotPaused();
            if (command == MyMouseCommand.Keyboard && !_phone.Connected)
                throw ApiException.MyMouse(ApiErrorCodes.PhoneNotConnected, "The phone is not connected by cable");
            Execute(new MyMouseAction(command));
            return;
        }

        throw NotFound(id);
    }

    public void Move(int dx, int dy)
    {
        CheckNotPaused();
        _injector.MoveRelative(dx, dy);
    }

    public void Click(ApiMouseButton button, bool doubleClick)
    {
        CheckNotPaused();
        var b = button switch
        {
            ApiMouseButton.Right => MouseButton.Right,
            ApiMouseButton.Middle => MouseButton.Middle,
            _ => MouseButton.Left,
        };
        for (var i = 0; i < (doubleClick ? 2 : 1); i++)
        {
            _injector.SetButton(b, true);
            _injector.SetButton(b, false);
        }
    }

    public void Scroll(int vertical, int horizontal)
    {
        CheckNotPaused();
        _injector.Scroll(vertical * 120, horizontal * 120);
    }

    public void Key(string keys)
    {
        IReadOnlyList<KeyStroke> strokes;
        try
        {
            strokes = KeyChord.Parse(keys);
        }
        catch (FormatException ex)
        {
            throw ApiException.InvalidParams("keys: " + ex.Message);
        }
        CheckNotPaused();
        Execute(new KeysAction(strokes));
    }

    public void Text(string text)
    {
        CheckNotPaused();
        Execute(new TextAction(text));
    }

    public void Log(ClientIdentity who, string level, string text) =>
        _shell.Log($"[{who.Name}] {(level == "info" ? "" : level.ToUpperInvariant() + ": ")}{text}");

    private void Execute(GestureAction action)
    {
        try
        {
            _executor.Execute(action);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            throw ApiException.MyMouse(ApiErrorCodes.Failed, ex.Message);
        }
    }

    private void CheckNotPaused()
    {
        if (_shell.IsPaused()) throw ApiException.MyMouse(ApiErrorCodes.Paused, "MyMouse is paused");
    }

    private static ApiException NotFound(string id) => ApiException.MyMouse(ApiErrorCodes.NotFound, $"No action '{id}'");

    // ---- Tema ----

    /// <summary>El tema del PC en colores: el degradado de la base, la superficie, el acento y los textos de las ventanas.</summary>
    public static ApiTheme ThemeOf(ThemeChoice choice)
    {
        var theme = choice.Theme;
        return new ApiTheme(theme.Id, [.. theme.Base.Select(ThemeCatalog.Hex)], ThemeCatalog.Hex(ThemeCatalog.SurfaceSolid(theme)),
            ThemeCatalog.Hex(choice.Accent), TextColor, DimColor, choice.ShowStars);
    }

    /// <summary>Los colores del texto de las ventanas de MyMouse (Theme.Text y Theme.Dim de la app de Windows).</summary>
    public const string TextColor = "#F4F5FA";
    public const string DimColor = "#B9BDD0";

    // ---- Eventos ----

    public void PublishThemeChanged() => Publish(ApiEventNames.ThemeChanged, new JsonObject { ["theme"] = ApiSession.ThemeJson(GetTheme()) });

    public void PublishLangChanged() => Publish(ApiEventNames.LangChanged, new JsonObject { ["lang"] = GetLang() });

    public void PublishStarted() => Publish(ApiEventNames.MyMouseStarted, new JsonObject { ["version"] = _shell.Version });

    public void PublishStopping() => Publish(ApiEventNames.MyMouseStopping, new JsonObject());

    /// <summary>Un gesto de 3 dedos (lo avisa <see cref="ObservingInjector"/>). El cambio de app se anuncia al empezar.</summary>
    public void OnSystemGesture(SystemGestureCommand command)
    {
        var name = command switch
        {
            SystemGestureCommand.TaskView => "task_view",
            SystemGestureCommand.ShowDesktop => "show_desktop",
            SystemGestureCommand.AppSwitchStart => "app_switch",
            _ => null,
        };
        if (name is not null) Publish(ApiEventNames.GestureTriggered, new JsonObject { ["gesture"] = name });
    }

    private void OnPhoneChanged()
    {
        var connected = _phone.Connected;
        if (connected == _wasConnected) return;
        _wasConnected = connected;
        var data = new JsonObject { ["transport"] = "usb" };
        if (connected && _phone.PhoneAppVersion is { } v) data["appVersion"] = v;
        Publish(connected ? ApiEventNames.PhoneConnected : ApiEventNames.PhoneDisconnected, data);
        if (!connected && _wasKeyboard)
        {
            _wasKeyboard = false;
            Publish(ApiEventNames.ModeChanged, new JsonObject { ["mode"] = "trackpad" });
        }
    }

    private void OnKeyboardModeChanged(bool on)
    {
        if (on == _wasKeyboard) return;
        _wasKeyboard = on;
        Publish(ApiEventNames.ModeChanged, new JsonObject { ["mode"] = on ? "keyboard" : "trackpad" });
    }

    private void OnShape(GestureOutcome o)
    {
        if (_fromApi) return;
        _events.Publish(ApiEventData.Shape(o.Name, o.Status, o.Binding, _time));
    }

    private void OnPanel(byte id, string label, GestureStatus status)
    {
        if (_fromApi) return;
        _events.Publish(ApiEventData.Panel(id, label, status, _time));
    }

    private void Publish(string name, JsonObject data) => _events.Publish(ApiEvent.Create(name, data, _time));
}

/// <summary>Pasa todo al inyector de verdad y avisa de los gestos de 3 dedos (para el evento <c>gesture.triggered</c>).</summary>
public sealed class ObservingInjector(IInputInjector inner) : IInputInjector
{
    public event Action<SystemGestureCommand>? SystemGestureSent;

    public void MoveRelative(int dx, int dy) => inner.MoveRelative(dx, dy);

    public void SetButton(MouseButton button, bool pressed) => inner.SetButton(button, pressed);

    public void Scroll(int vertical, int horizontal) => inner.Scroll(vertical, horizontal);

    public void Zoom(int delta) => inner.Zoom(delta);

    public void SystemGesture(SystemGestureCommand command)
    {
        inner.SystemGesture(command);
        SystemGestureSent?.Invoke(command);
    }

    public void SetKey(byte usage, bool down) => inner.SetKey(usage, down);
}
