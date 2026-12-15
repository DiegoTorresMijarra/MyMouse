using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MyMouse.Api;
using MyMouse.HostCore.Plugins;
using MyMouse.Plugins;

namespace MyMouse.Host.Ui;

/// <summary>
/// La página «Plugins» (docs/spec-v8-plugins-aiverse.md §9): los plugins instalados con su estado, sus permisos y sus botones
/// (activar, desactivar, log, carpeta, desinstalar), instalar desde un .zip con su vista previa, las apps conectadas y el enlace a «Eventos».
/// </summary>
internal sealed class PluginsWindow : Window
{
    private readonly HostApp _app;
    private readonly StackPanel _plugins = new();
    private readonly StackPanel _apps = new();
    private readonly TextBlock _status = Note("", new Thickness(0));
    private bool _busy;

    public PluginsWindow(HostApp app)
    {
        _app = app;
        Title = Loc.T("pl_title");
        Width = 560;
        Height = 680;
        MinWidth = 420;
        MinHeight = 360;
        Background = Theme.Bg;
        FontFamily = Theme.Font;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (AppIcon.Frame is { } icon) Icon = icon;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(Theme.Label(Loc.T("pl_title"), 18, weight: FontWeights.SemiBold));
        panel.Children.Add(Note(Loc.T("pl_note"), new Thickness(0, 6, 0, 12)));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var install = Theme.AccentButton(Loc.T("pl_install"));
        install.Click += (_, _) => _ = InstallZipAsync();
        var github = Theme.FlatButton(Loc.T("pl_install_github"));
        github.Margin = new Thickness(8, 0, 0, 0);
        github.Click += (_, _) => _ = InstallGitHubAsync();
        var link = Theme.FlatButton(Loc.T("pl_link"));
        link.Margin = new Thickness(8, 0, 0, 0);
        link.Click += (_, _) => _ = LinkAsync();
        var folder = Theme.FlatButton(Loc.T("pl_open_folder"));
        folder.Margin = new Thickness(8, 0, 0, 0);
        folder.Click += (_, _) => OpenFolder(_app.PluginPaths.Root);
        actions.Children.Add(install);
        actions.Children.Add(github);
        actions.Children.Add(link);
        actions.Children.Add(folder);
        panel.Children.Add(new ScrollViewer
        {
            Content = actions,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        _status.Margin = new Thickness(0, 0, 0, 10);
        _status.Visibility = Visibility.Collapsed;
        panel.Children.Add(_status);
        panel.Children.Add(_plugins);

        panel.Children.Add(Section(Loc.T("pl_apps")));
        panel.Children.Add(Note(Loc.T("pl_apps_note"), new Thickness(0, 0, 0, 8)));
        panel.Children.Add(_apps);

        panel.Children.Add(Section(Loc.T("pl_events")));
        panel.Children.Add(Note(Loc.T("pl_events_note"), new Thickness(0, 0, 0, 8)));
        var events = Theme.FlatButton(Loc.T("pl_events_open"));
        events.HorizontalAlignment = HorizontalAlignment.Left;
        events.Click += (_, _) => _app.OpenEditor(EditorTab.Events);
        panel.Children.Add(events);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Theme.Bg };
        _app.Plugins.Changed += OnChanged;
        Closed += (_, _) => _app.Plugins.Changed -= OnChanged;
        Rebuild();
    }

    private void OnChanged() => Dispatcher.BeginInvoke(Rebuild, DispatcherPriority.Background);

    private void Rebuild()
    {
        _plugins.Children.Clear();
        var list = _app.Plugins.Plugins;
        if (list.Count == 0) _plugins.Children.Add(Note(Loc.T("pl_none"), new Thickness(0, 0, 0, 8)));
        foreach (var p in list) _plugins.Children.Add(Row(p));

        _apps.Children.Clear();
        var apps = _app.Api.Approvals.List();
        if (apps.Count == 0) _apps.Children.Add(Note(Loc.T("pl_apps_none"), new Thickness(0)));
        foreach (var a in apps)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var revoke = Theme.FlatButton(Loc.T("pl_revoke"));
            DockPanel.SetDock(revoke, Dock.Right);
            var path = a.Path;
            revoke.Click += (_, _) =>
            {
                _app.Api.Approvals.Revoke(path);
                FileLog.Write($"API: quitada la aprobación de {path}");
                Rebuild();
            };
            row.Children.Add(revoke);
            var text = new StackPanel();
            text.Children.Add(Theme.Label(a.Name, 13, weight: FontWeights.SemiBold));
            var detail = Theme.Label(a.Path + (a.Permissions.Count > 0 ? " · " + string.Join(", ", a.Permissions) : ""), 11, Theme.Dim);
            detail.ToolTip = a.Path;
            text.Children.Add(detail);
            row.Children.Add(text);
            _apps.Children.Add(row);
        }
    }

    private Border Row(PluginView p)
    {
        var info = p.Info;
        var stack = new StackPanel();
        var head = new DockPanel();
        var state = Theme.Chip(Loc.T("pl_state_" + info.State), info.State switch
        {
            "running" => Theme.Green,
            "error" or "invalid" => Theme.Red,
            "starting" => Theme.Amber,
            _ => Theme.Dim,
        });
        DockPanel.SetDock(state, Dock.Right);
        head.Children.Add(state);
        head.Children.Add(Theme.Label(info.Name, 15, weight: FontWeights.SemiBold));
        stack.Children.Add(head);
        if (info.Version is not null)
            stack.Children.Add(Theme.Label(Loc.F("pl_meta", info.Version, info.Author ?? "?"), 12, Theme.Dim));
        if (info.Linked)
        {
            var linked = Note(Loc.F(info.Watch ? "pl_linked_watch" : "pl_linked", info.Folder), new Thickness(0, 2, 0, 0));
            linked.ToolTip = info.Folder;
            stack.Children.Add(linked);
        }
        if (info.Error is { } error)
        {
            var red = Note(error, new Thickness(0, 6, 0, 0));
            red.Foreground = Theme.Red;
            stack.Children.Add(red);
        }
        if (p.Manifest is { } manifest && manifest.Permissions.Count > 0)
        {
            var perms = Note(string.Join("\n", manifest.Permissions.Select(PermissionText.Describe)), new Thickness(0, 6, 0, 0));
            stack.Children.Add(perms);
        }

        var buttons = new WrapPanel { Margin = new Thickness(-4, 10, 0, 0) };
        Button Add(string text, Action click, bool accent = false)
        {
            var b = accent ? Theme.AccentButton(text) : Theme.FlatButton(text);
            b.Margin = new Thickness(4, 0, 0, 4);
            b.Click += (_, _) => click();
            buttons.Children.Add(b);
            return b;
        }
        if (p.Manifest is not null)
        {
            if (info.Enabled) Add(Loc.T("pl_disable"), () => _ = RunAsync(() => _app.Plugins.DisableAsync(info.Id, default)));
            else Add(Loc.T("pl_enable"), () => _ = RunAsync(() => _app.Plugins.EnableAsync(info.Id, default)), accent: true);
        }
        if (_app.Plugins.PageOf(info.Id, PluginManager.PanelPage) is not null)
            Add(Loc.T("pl_open_page"), () => _app.Plugins.OpenPage(info.Id, PluginManager.PanelPage));
        if (_app.Plugins.PageOf(info.Id, PluginManager.SettingsPage) is not null)
            Add(Loc.T("pl_settings"), () => _app.Plugins.OpenPage(info.Id, PluginManager.SettingsPage));
        Add(Loc.T("pl_log"), () => ShowLog(info));
        Add(Loc.T("pl_folder"), () => OpenFolder(info.Folder));
        Add(Loc.T("pl_uninstall"), () =>
        {
            var confirm = Loc.F(info.Linked ? "pl_unlink_confirm" : "pl_uninstall_confirm", info.Name);
            if (Dialogs.Message(this, Loc.T("pl_uninstall"), confirm, Loc.T("pl_uninstall"), Loc.T("cancel")) == 0)
                _ = RunAsync(() => _app.Plugins.UninstallAsync(info.Id, default));
        });
        stack.Children.Add(buttons);
        var card = CardChrome.Wrap(stack);
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }

    private void ShowLog(ApiPluginInfo info)
    {
        var lines = _app.Plugins.LogOf(info.Id);
        var text = lines.Count == 0 ? Loc.T("pl_log_empty") : string.Join("\n", lines.TakeLast(40));
        Dialogs.Message(this, Loc.F("pl_log_title", info.Name), text);
    }

    // Instalar y enlazar (§9). La vista previa la enseña el gestor por PluginDialogApprover, igual que si llega por el CLI.

    private async Task InstallZipAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Plugin (*.zip)|*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        await RunAsync(() => _app.Plugins.InstallAsync(dialog.FileName, default));
    }

    private async Task InstallGitHubAsync()
    {
        var source = Dialogs.Prompt(this, Loc.T("pl_github_title"), Loc.T("pl_github_label"))?.Trim();
        if (string.IsNullOrEmpty(source)) return;
        if (GitHubPluginSpec.TryParse(source) is null)
        {
            Dialogs.Message(this, Loc.T("pl_github_title"), Loc.F("pl_github_invalid", source));
            return;
        }
        await RunAsync(() => _app.Plugins.InstallAsync(source, default), Loc.F("pl_downloading", source));
    }

    private async Task LinkAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("pl_link_pick") };
        if (dialog.ShowDialog(this) != true) return;
        await RunAsync(() => _app.Plugins.LinkAsync(dialog.FolderName, watch: false, default));
    }

    private async Task RunAsync(Func<Task> action, string? status = null)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = status ?? "";
        _status.Visibility = status is null ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            await action();
        }
        catch (ApiException ex) when (ex.DataCode == ApiErrorCodes.NotAllowed)
        {
            // El usuario dijo que no en la pantalla de permisos.
        }
        catch (ApiException ex)
        {
            Dialogs.Message(this, Loc.T("pl_title"), Loc.F("pl_failed", ex.Message));
        }
        finally
        {
            _busy = false;
            _status.Visibility = Visibility.Collapsed;
            Rebuild();
        }
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            FileLog.Write($"No se pudo abrir {folder}: {ex.Message}");
        }
    }

    private static TextBlock Section(string text)
    {
        var t = Theme.Label(text, 15, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(0, 18, 0, 4);
        return t;
    }

    private static TextBlock Note(string text, Thickness margin)
    {
        var t = Theme.Label(text, 12, Theme.Dim);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        t.Margin = margin;
        return t;
    }
}

/// <summary>Los textos de un plugin para la vista previa y la pantalla de permisos.</summary>
internal static class PluginTexts
{
    public static string Permissions(IReadOnlyList<string> permissions) =>
        permissions.Count == 0 ? Loc.T("api_app_nothing") : string.Join("\n", permissions.Select(PermissionText.Describe));

    /// <summary>Lo que ejecutará: su servicio, sus órdenes y sus hooks, con la línea de órdenes de cada uno.</summary>
    public static string Runs(PluginManifest m)
    {
        var lang = ApiController.Lang;
        var lines = new List<string>();
        if (m.Service is { } service) lines.Add(Loc.F("pl_runs_service", service));
        foreach (var a in m.Actions.Where(a => a.Command is not null)) lines.Add(Loc.F("pl_runs_action", a.Name.For(lang), a.Command!));
        foreach (var e in m.Events) lines.Add(Loc.F("pl_runs_event", e.On, e.Command));
        return lines.Count == 0 ? Loc.T("pl_runs_nothing") : string.Join("\n", lines);
    }
}

/// <summary>La pantalla de permisos al activar un plugin, en el hilo de la interfaz y de una en una.</summary>
internal sealed class PluginDialogApprover(Dispatcher ui) : IPluginApprover
{
    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task<bool> ApproveAsync(PluginManifest manifest, IReadOnlyList<string> added, bool firstTime, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ui.InvokeAsync(() => Ask(manifest, added, firstTime), DispatcherPriority.Normal, ct);
        }
        finally
        {
            _one.Release();
        }
    }

    public async Task<bool> ConfirmInstallAsync(PluginInstallPreview preview, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ui.InvokeAsync(() => Preview(preview), DispatcherPriority.Normal, ct);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>La vista previa de §9: quién, qué versión, de dónde, qué podrá hacer y qué ejecutará.</summary>
    private static bool Preview(PluginInstallPreview p)
    {
        var m = p.Manifest;
        var name = m.Name.For(ApiController.Lang);
        var then = p.Linked ? Loc.T("pl_preview_linked")
            : p.OldVersion is { } old ? Loc.F("pl_preview_update", old)
            : Loc.T("pl_preview_new");
        var body = Loc.F("pl_preview_body", name, m.Version, m.Author, p.Source, PluginTexts.Permissions(m.Permissions), PluginTexts.Runs(m), then);
        var warning = m.Has(ApiPermissions.Input) ? Loc.T("api_app_input") : null;
        var title = Loc.F(p.Linked ? "pl_link_title" : "pl_preview_title", name);
        var button = Loc.T(p.Linked ? "pl_link_button" : "pl_install_button");
        var answer = Dialogs.Message(null, title, body, warning, [button, Loc.T("cancel")]);
        FileLog.Write($"Plugin {m.Id}: {(p.Linked ? "enlace" : "instalación")} {(answer == 0 ? "aceptada" : "cancelada")} ({p.Source})");
        return answer == 0;
    }

    private static bool Ask(PluginManifest m, IReadOnlyList<string> added, bool firstTime)
    {
        var name = m.Name.For(ApiController.Lang);
        var text = firstTime
            ? Loc.F("pl_enable_body", name, PluginTexts.Permissions(m.Permissions), PluginTexts.Runs(m))
            : Loc.F("pl_enable_new", name, PluginTexts.Permissions(added));
        var warning = added.Contains(ApiPermissions.Input) ? Loc.T("api_app_input") : null;
        var answer = Dialogs.Message(null, Loc.F("pl_enable_title", name), text, warning, [Loc.T("pl_enable"), Loc.T("cancel")]);
        FileLog.Write($"Plugin {m.Id}: permisos {(answer == 0 ? "aceptados" : "no aceptados")}");
        return answer == 0;
    }
}

/// <summary>Las tarjetas que ponen los plugins con <c>toolbox.setCard</c>: el nombre del plugin, su texto y sus botones.</summary>
internal sealed class PluginCardsCard : IToolboxCard
{
    private readonly HostApp _app;
    private readonly StackPanel _view = new();
    private string _signature = "";

    public PluginCardsCard(HostApp app) => _app = app;

    public FrameworkElement View => _view;

    public Action? Resized { get; set; }

    private bool HasPanel(string id) => _app.Plugins.PageOf(id, PluginManager.PanelPage) is not null;

    public bool Refresh()
    {
        var cards = _app.Plugins.Cards;
        var signature = string.Join("|", cards.Select(c => $"{c.Id}:{c.Name}:{c.Card.Text}:{HasPanel(c.Id)}:{string.Join(",", c.Card.Buttons.Select(b => b.Id + "=" + b.Text))}"));
        if (signature == _signature) return false;
        _signature = signature;
        _view.Children.Clear();
        foreach (var (id, name, card) in cards)
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.CardTitle(name));
            var text = Theme.Label(card.Text, 13);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            text.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(text);
            // Su página panel (§8) se abre también desde la tarjeta.
            var panel = HasPanel(id);
            if (card.Buttons.Count > 0 || panel)
            {
                var row = new WrapPanel { Margin = new Thickness(-4, 8, 0, 0) };
                if (panel)
                {
                    var open = Theme.FlatButton(Loc.T("pl_open_page"), Theme.Hover);
                    open.Margin = new Thickness(4, 0, 0, 0);
                    var pluginId = id;
                    open.Click += (_, _) => _app.Plugins.OpenPage(pluginId, PluginManager.PanelPage);
                    row.Children.Add(open);
                }
                foreach (var b in card.Buttons)
                {
                    var button = Theme.FlatButton(b.Text, Theme.Hover);
                    button.Margin = new Thickness(4, 0, 0, 0);
                    var buttonId = b.Id;
                    button.Click += (_, _) => _app.Plugins.PressCard(id, buttonId);
                    row.Children.Add(button);
                }
                stack.Children.Add(row);
            }
            _view.Children.Add(CardChrome.Wrap(stack));
        }
        if (_view.Children.Count > 0 && _view.Children[^1] is FrameworkElement last) last.Margin = new Thickness(0);
        _view.Visibility = cards.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        return true;
    }
}
