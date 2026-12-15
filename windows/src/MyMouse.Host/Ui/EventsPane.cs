using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using MyMouse.Api;
using MyMouse.HostCore.Api;
using MyMouse.HostCore.Hooks;

namespace MyMouse.Host.Ui;

/// <summary>
/// Pestaña Eventos (docs/spec-v8-plugins-aiverse.md §5): los eventos de la API a la izquierda y, del elegido, los comandos que se
/// ejecutan cuando pasa. Se guarda en <c>%APPDATA%\MyMouse\hooks.json</c>. Un hook que falla tres veces seguidas sale con un aviso.
/// </summary>
internal sealed class EventsPane : Grid
{
    private readonly HostApp _app;
    private readonly EditorWindow _editor;
    private readonly StackPanel _list = new();
    private readonly StackPanel _detail = new() { Margin = new Thickness(20, 4, 20, 20) };
    private readonly TextBlock _title = Theme.Label("", 18, Theme.Text, FontWeights.SemiBold);
    private readonly TextBlock _subtitle = Theme.Label("", 12, Theme.Dim);
    private readonly StackPanel _rowsHost = new();
    private readonly TextBlock _status = Theme.Label("", 12, Theme.Dim);
    private readonly List<HookRow> _rows = [];
    private List<EventHook> _hooks = [];
    private string _selected = ApiEventNames.PhoneConnected;
    private bool _dirty;
    private bool _loading;

    public EventsPane(HostApp app, EditorWindow editor)
    {
        _app = app;
        _editor = editor;

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Border
        {
            Margin = new Thickness(16, 0, 8, 16),
            Background = Theme.CardBg,
            CornerRadius = new CornerRadius(10),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Focusable = false },
        };
        SetColumn(left, 0);
        Children.Add(left);

        _detail.Children.Add(_title);
        _subtitle.Margin = new Thickness(0, 2, 0, 0);
        _detail.Children.Add(_subtitle);
        var intro = Theme.Label(Loc.T("ev_intro"), 12, Theme.Dim);
        intro.TextWrapping = TextWrapping.Wrap;
        intro.TextTrimming = TextTrimming.None;
        intro.Margin = new Thickness(0, 12, 0, 8);
        _detail.Children.Add(intro);
        _detail.Children.Add(_rowsHost);

        var add = Theme.FlatButton(Loc.T("ev_add_command"));
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 10, 0, 0);
        add.Click += (_, _) =>
        {
            var row = AddRow(new EventHook(_selected, new HookCommand([""])), isNew: true);
            MarkDirty();
            row.FocusCommand();
        };
        _detail.Children.Add(add);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        var save = Theme.AccentButton(Loc.T("save"));
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);
        var openFile = Theme.FlatButton(Loc.T("ev_open_file"));
        openFile.Margin = new Thickness(8, 0, 0, 0);
        openFile.Click += (_, _) => OpenFile();
        buttons.Children.Add(openFile);
        _detail.Children.Add(buttons);
        _status.Margin = new Thickness(0, 10, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextTrimming = TextTrimming.None;
        _detail.Children.Add(_status);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _detail, Focusable = false };
        SetColumn(scroll, 1);
        Children.Add(scroll);

        Loaded += (_, _) => _app.HookRunner.FailuresChanged += OnFailuresChanged;
        Unloaded += (_, _) => _app.HookRunner.FailuresChanged -= OnFailuresChanged;
    }

    /// <summary>Vuelve a leer los hooks (al abrir la pestaña). No pisa lo que se está editando.</summary>
    public void Reload()
    {
        if (_dirty) return;
        _app.LoadHooks();
        _hooks = [.. _app.Hooks.Config.Hooks];
        ShowEvent(_selected);
    }

    public bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var choice = Dialogs.Message(_editor, Loc.T("save_changes_q"), Loc.T("ev_unsaved"), Loc.T("save"), Loc.T("discard"), Loc.T("cancel"));
        if (choice == 0) return Save();
        if (choice != 1) return false;
        _dirty = false;
        _hooks = [.. _app.Hooks.Config.Hooks];
        ShowEvent(_selected);
        return true;
    }

    private void ShowEvent(string name)
    {
        _loading = true;
        try
        {
            _selected = name;
            _title.Text = Label(name);
            _subtitle.Text = name + (ApiEventNames.All[name] is null ? "" : " · " + Loc.T("ev_needs_events"));
            _rows.Clear();
            _rowsHost.Children.Clear();
            foreach (var hook in _hooks.Where(h => h.Event == name)) AddRow(hook, isNew: false);
            if (_rows.Count == 0) _rowsHost.Children.Add(Theme.Label(Loc.T("ev_no_commands"), 13, Theme.Dim));
            RefreshList();
        }
        finally
        {
            _loading = false;
        }
    }

    private HookRow AddRow(EventHook hook, bool isNew)
    {
        if (_rows.Count == 0) _rowsHost.Children.Clear();
        var row = new HookRow(_editor, hook, isNew);
        row.Changed += () =>
        {
            if (!_loading) MarkDirty();
        };
        row.Removed += () =>
        {
            _rows.Remove(row);
            _rowsHost.Children.Remove(row);
            if (_rows.Count == 0) _rowsHost.Children.Add(Theme.Label(Loc.T("ev_no_commands"), 13, Theme.Dim));
            MarkDirty();
        };
        row.TestRequested += () => _ = TestAsync(row);
        row.SetFailures(_app.HookRunner.FailuresInARow(hook.Key));
        _rows.Add(row);
        _rowsHost.Children.Add(row);
        return row;
    }

    /// <summary>Pasa lo de las filas a la lista. false (y lo dice) si alguna tiene un error.</summary>
    private bool Collect()
    {
        var edited = new List<EventHook>();
        foreach (var row in _rows)
        {
            try
            {
                edited.Add(row.Get(_selected));
            }
            catch (FormatException ex)
            {
                _status.Foreground = Theme.Red;
                _status.Text = ex.Message;
                return false;
            }
        }
        // Los del evento elegido ocupan el sitio del primero que había; los demás, igual.
        var result = new List<EventHook>();
        var placed = false;
        foreach (var h in _hooks)
        {
            if (h.Event != _selected) result.Add(h);
            else if (!placed)
            {
                result.AddRange(edited);
                placed = true;
            }
        }
        if (!placed) result.AddRange(edited);
        _hooks = result;
        return true;
    }

    private bool Save()
    {
        if (!Collect()) return false;
        var config = HookConfig.Empty.WithHooks(_hooks);
        try
        {
            _app.HookStorage.Save(config);
        }
        catch (FormatException ex)
        {
            Dialogs.Message(_editor, Loc.T("ed_not_saved"), Loc.F("ev_file_errors", ex.Message));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.Message(_editor, Loc.T("ed_not_saved"), ex.Message);
            return false;
        }
        _app.Hooks.SetConfig(config);
        _dirty = false;
        ShowEvent(_selected);
        _status.Foreground = Theme.Green;
        _status.Text = Loc.T("ed_saved");
        return true;
    }

    private void MarkDirty()
    {
        _dirty = true;
        _status.Foreground = Theme.Dim;
        _status.Text = Loc.T("ev_not_saved_yet");
    }

    private void Select(string name)
    {
        if (name == _selected) return;
        if (_dirty && !Collect()) return; // sin guardar todavía, pero lo escrito se conserva al cambiar de evento
        ShowEvent(name);
    }

    private async Task TestAsync(HookRow row)
    {
        EventHook hook;
        try
        {
            hook = row.Get(_selected);
        }
        catch (FormatException ex)
        {
            row.ShowResult(ex.Message, Theme.Red);
            return;
        }
        row.ShowResult(Loc.T("ev_running"), Theme.Amber);
        try
        {
            var result = await _app.Hooks.Test(hook, Sample(_selected));
            if (result.Succeeded) row.ShowResult(Loc.T("ev_test_ok") + Output(result), Theme.Green);
            else if (result.TimedOut) row.ShowResult(Loc.F("ev_test_timeout", hook.Command.TimeoutSeconds), Theme.Red);
            else row.ShowResult(Loc.F("ev_test_exit", result.ExitCode) + Output(result), Theme.Red);
        }
        catch (Exception ex)
        {
            row.ShowResult(Loc.T("ed_could_not_run") + ex.Message, Theme.Red);
        }
    }

    private static string Output(HookResult r) => r.Output.Length == 0 ? "" : Environment.NewLine + (r.Output.Length > 300 ? r.Output[^300..] : r.Output);

    private void OnFailuresChanged(string key) => Dispatcher.BeginInvoke(() =>
    {
        foreach (var row in _rows) row.SetFailures(_app.HookRunner.FailuresInARow(row.Key(_selected)));
        RefreshList();
    });

    private void RefreshList()
    {
        _list.Children.Clear();
        foreach (var name in ApiEventNames.All.Keys)
        {
            var hooks = _hooks.Where(h => h.Event == name).ToList();
            var failing = hooks.Any(h => _app.HookRunner.FailuresInARow(h.Key) >= HookRunner.WarnAfter);
            var row = new DockPanel();
            var count = Theme.Label(hooks.Count == 0 ? "" : (failing ? "⚠ " : "") + hooks.Count, 12, failing ? Theme.Amber : Theme.Dim);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            var texts = new StackPanel();
            texts.Children.Add(Theme.Label(Label(name), 13, Theme.Text));
            texts.Children.Add(Theme.Label(name, 11, Theme.Dim));
            row.Children.Add(texts);
            var n = name;
            var button = CardChrome.Row(row, () => Select(n));
            if (name == _selected) button.Background = Theme.Hover;
            _list.Children.Add(button);
        }
    }

    private void OpenFile()
    {
        try
        {
            if (!File.Exists(_app.HookStorage.Path)) _app.HookStorage.Save(HookConfig.Empty.WithHooks(_app.Hooks.Config.Hooks));
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{_app.HookStorage.Path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            FileLog.Write($"No se pudo abrir hooks.json: {ex.Message}");
        }
    }

    /// <summary>El nombre del evento para la interfaz (ev_phone_connected…).</summary>
    public static string Label(string name) => Loc.T("ev_" + name.Replace('.', '_'));

    /// <summary>Un evento de ejemplo para el botón Probar, con los mismos campos que el de verdad.</summary>
    private ApiEvent Sample(string name)
    {
        var data = name switch
        {
            ApiEventNames.PhoneConnected => new JsonObject { ["transport"] = "usb", ["appVersion"] = AppInfo.Version },
            ApiEventNames.PhoneDisconnected => new JsonObject { ["transport"] = "usb" },
            ApiEventNames.ModeChanged => new JsonObject { ["mode"] = "keyboard" },
            ApiEventNames.ShapeRecognized => new JsonObject { ["shape"] = "circle", ["status"] = "executed" },
            ApiEventNames.GestureTriggered => new JsonObject { ["gesture"] = "task_view" },
            ApiEventNames.PanelPressed => new JsonObject { ["id"] = MyMouseApiBackend.PanelPrefix + "0", ["label"] = "Test", ["status"] = "executed" },
            ApiEventNames.ActionRan => new JsonObject { ["id"] = "test", ["by"] = "MyMouse" },
            ApiEventNames.ThemeChanged => new JsonObject { ["theme"] = ApiSession.ThemeJson(MyMouseApiBackend.ThemeOf(_app.Layout.Theme)) },
            ApiEventNames.LangChanged => new JsonObject { ["lang"] = ApiController.Lang },
            ApiEventNames.MyMouseStarted => new JsonObject { ["version"] = AppInfo.Version },
            _ => new JsonObject(),
        };
        return ApiEvent.Create(name, data);
    }
}

/// <summary>Un comando de un evento: el formulario, «Activado», Probar, Quitar y el aviso si falla seguido.</summary>
internal sealed class HookRow : Border
{
    private readonly CommandForm _form;
    private readonly CheckBox _enabled = Theme.Check(Loc.T("ev_enabled"), true);
    private readonly TextBlock _warning = Theme.Label("", 12, Theme.Amber);
    private readonly TextBlock _result = Theme.Label("", 12, Theme.Dim);

    public HookRow(Window owner, EventHook hook, bool isNew)
    {
        Background = Theme.CardBg;
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(14);
        Margin = new Thickness(0, 0, 0, 10);

        _form = new CommandForm(owner, Loc.T("ev_command_hint"));
        if (!isNew) _form.Set(hook.Command);
        _enabled.IsChecked = hook.Enabled;

        var panel = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var remove = Theme.FlatButton(Loc.T("ev_remove"), Theme.Hover, Theme.Red);
        remove.Click += (_, _) => Removed?.Invoke();
        DockPanel.SetDock(remove, Dock.Right);
        top.Children.Add(remove);
        var test = Theme.FlatButton(Loc.T("try"));
        test.Margin = new Thickness(0, 0, 8, 0);
        test.Click += (_, _) => TestRequested?.Invoke();
        DockPanel.SetDock(test, Dock.Right);
        top.Children.Add(test);
        top.Children.Add(_enabled);
        panel.Children.Add(top);
        panel.Children.Add(_form);
        foreach (var t in new[] { _warning, _result })
        {
            t.Margin = new Thickness(0, 8, 0, 0);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.Visibility = Visibility.Collapsed;
            panel.Children.Add(t);
        }
        Child = panel;

        _form.Changed += () => Changed?.Invoke();
        _enabled.Click += (_, _) => Changed?.Invoke();
    }

    public event Action? Changed;
    public event Action? Removed;
    public event Action? TestRequested;

    public EventHook Get(string eventName) => new(eventName, _form.Get(), _enabled.IsChecked == true);

    /// <summary>La clave con la que se cuentan sus fallos; vacía si el formulario no vale.</summary>
    public string Key(string eventName)
    {
        try
        {
            return Get(eventName).Key;
        }
        catch (FormatException)
        {
            return "";
        }
    }

    public void FocusCommand() => _form.Focus();

    public void SetFailures(int count)
    {
        _warning.Text = count >= HookRunner.WarnAfter ? Loc.F("ev_failing", count) : "";
        _warning.Visibility = _warning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowResult(string text, System.Windows.Media.Brush color)
    {
        _result.Text = text;
        _result.Foreground = color;
        _result.Visibility = Visibility.Visible;
    }
}
