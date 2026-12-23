using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MyMouse.Api;
using MyMouse.HostCore.Plugins;

namespace MyMouse.Host.Ui;

/// <summary>
/// Las páginas HTML de los plugins en el PC (docs/spec-v8-plugins-aiverse.md §8): una ventana con WebView2 por página abierta. Las
/// páginas se sirven desde la carpeta del plugin con su política de contenido, hablan con su servicio por <c>window.mymouse</c> y
/// reciben el tema y el idioma cuando cambian.
/// </summary>
internal sealed class PluginPagesHost : IPluginPages
{
    /// <summary>Dónde se descarga el runtime de WebView2 si falta (casi nunca: viene con Windows 11 y con Windows 10 actualizado).</summary>
    public const string RuntimeDownload = "https://developer.microsoft.com/microsoft-edge/webview2/";

    private readonly Dispatcher _ui;
    private readonly PluginManager _plugins;
    private readonly Func<ApiTheme> _theme;
    private readonly Func<string> _lang;
    private readonly Action<string, string, Action?> _notify;
    private readonly ConcurrentDictionary<(string Plugin, string Page), PluginPageWindow> _open = new();
    private Task<CoreWebView2Environment>? _environment;

    public PluginPagesHost(Dispatcher ui, PluginManager plugins, ApiEventHub events, Func<ApiTheme> theme, Func<string> lang,
        Action<string, string, Action?> notify)
    {
        _ui = ui;
        _plugins = plugins;
        _theme = theme;
        _lang = lang;
        _notify = notify;
        events.Published += e =>
        {
            if (e.Name is ApiEventNames.ThemeChanged or ApiEventNames.LangChanged)
                _ui.BeginInvoke(() => { foreach (var w in _open.Values) w.Restyle(_theme(), _lang()); });
        };
    }

    /// <summary>¿Está el runtime de WebView2? Si no, no se pueden abrir páginas.</summary>
    public static bool RuntimeAvailable()
    {
        try
        {
            return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return false;
        }
    }

    public void Open(PluginPageRequest page) => _ui.BeginInvoke(() =>
    {
        if (_open.TryGetValue((page.PluginId, page.Page), out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        if (!RuntimeAvailable())
        {
            FileLog.Write("No se puede abrir la página de un plugin: falta el runtime de WebView2");
            _notify(page.PluginName, Loc.T("pg_no_runtime"), () => OpenOutside(RuntimeDownload));
            return;
        }
        _environment ??= CoreWebView2Environment.CreateAsync(null, UserDataFolder);
        var window = new PluginPageWindow(page, _environment, _theme(), _lang(), OnMessage);
        _open[(page.PluginId, page.Page)] = window;
        window.Closed += (_, _) =>
        {
            _open.TryRemove(new KeyValuePair<(string, string), PluginPageWindow>((page.PluginId, page.Page), window));
            if (page.Page == PluginManager.TrayPage) _trayClosed[page.PluginId] = DateTime.UtcNow;
        };
        window.Show();
    });

    private readonly Dictionary<string, DateTime> _trayClosed = [];

    /// <summary>Clic en el icono propio de un plugin: abre su página <c>tray</c>, o la cierra si estaba abierta.</summary>
    public void ToggleTray(string pluginId)
    {
        if (_open.TryGetValue((pluginId, PluginManager.TrayPage), out var window))
        {
            window.CloseTray();
            return;
        }
        // Si se cerró hace un instante por perder el foco, el clic en el icono era para cerrarla (como la toolbox).
        if (_trayClosed.TryGetValue(pluginId, out var at) && DateTime.UtcNow - at < TimeSpan.FromMilliseconds(300)) return;
        if (_plugins.PageOf(pluginId, PluginManager.TrayPage) is { } page) Open(page);
    }

    public int Post(string pluginId, string? page, string topic, JsonNode? data)
    {
        var json = PluginPageContent.MessageJson(topic, data);
        var count = 0;
        foreach (var ((plugin, name), window) in _open)
        {
            if (plugin != pluginId || (page is not null && page != name)) continue;
            count++;
            _ui.BeginInvoke(() => window.Send(json));
        }
        return count;
    }

    public void CloseAll(string pluginId) => _ui.BeginInvoke(() =>
    {
        foreach (var ((plugin, _), window) in _open)
        {
            if (plugin == pluginId) window.Close();
        }
    });

    private void OnMessage(PluginPageRequest page, PageMessage message) => _plugins.PageEvent(page.PluginId, page.Page, message);

    /// <summary>Los datos de WebView2 (caché, almacenamiento de las páginas): junto a los de MyMouse, nunca junto al .exe.</summary>
    private static string UserDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyMouse", "WebView2");

    /// <summary>Un enlace de una página que sale de su plugin: se abre en el navegador, solo si es http o https.</summary>
    public static void OpenOutside(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return;
        try
        {
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            FileLog.Write($"No se pudo abrir {u.AbsoluteUri}: {ex.Message}");
        }
    }
}

/// <summary>Una página de un plugin en su ventana.</summary>
internal sealed class PluginPageWindow : Window
{
    private readonly PluginPageRequest _page;
    private readonly Task<CoreWebView2Environment> _environment;
    private readonly Action<PluginPageRequest, PageMessage> _onMessage;
    private readonly WebView2 _web = new();
    private readonly List<string> _pending = [];
    private ApiTheme _theme;
    private string _lang;
    private string? _scriptId;
    private bool _loaded;
    private bool _closed;
    private bool _closing;
    private readonly bool _tray;

    /// <summary>Lo que midió la última vez cada página de la bandeja, para abrirla ya con su tamaño.</summary>
    private static readonly Dictionary<string, double> TrayHeights = [];
    private const double TrayWidth = 390;
    private const double TrayGap = 12;
    private readonly SemaphoreSlim _injecting = new(1, 1);

    public PluginPageWindow(PluginPageRequest page, Task<CoreWebView2Environment> environment, ApiTheme theme, string lang,
        Action<PluginPageRequest, PageMessage> onMessage)
    {
        _page = page;
        _environment = environment;
        _theme = theme;
        _lang = lang;
        _onMessage = onMessage;
        Title = page.Page == PluginManager.SettingsPage ? Loc.F("pg_settings_title", page.PluginName) : page.PluginName;
        Background = Theme.Bg;
        _tray = page.Page == PluginManager.TrayPage;
        if (_tray)
        {
            // Junto a la barra de tareas, sin marco, y se va al pulsar fuera.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = TrayWidth;
            Height = TrayHeights.GetValueOrDefault(page.PluginId, 420);
            SourceInitialized += (_, _) =>
            {
                NativeUi.ApplySystemFrame(new System.Windows.Interop.WindowInteropHelper(this).Handle);
                PlaceTray(Height);
            };
            Loaded += (_, _) => PlaceTray(Height); // WPF puede recolocarla al mostrarla
            // Cerrarla dentro del propio cambio de foco lo corta: Windows se lo da a otra aplicación y el panel recién abierto se queda detrás.
            Deactivated += (_, _) => Dispatcher.BeginInvoke(CloseTray);
        }
        else
        {
            Width = 480;
            Height = 640;
            MinWidth = 280;
            MinHeight = 240;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        Closing += (_, _) => _closing = true;
        if (AppIcon.Frame is { } icon) Icon = icon;
        _web.DefaultBackgroundColor = ToColor(theme.Background[0]);
        Content = _web;
        Loaded += async (_, _) =>
        {
            try
            {
                await InitializeAsync();
            }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or ArgumentException
                or System.Runtime.InteropServices.COMException)
            {
                FileLog.Write($"Plugin {_page.PluginId}: no se pudo abrir la página {_page.Page}: {ex.Message}");
                Close();
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _web.Dispose();
        };
    }

    /// <summary>Cierra la de la bandeja. Al cerrarse pierde el foco y vuelve a pasar por aquí: solo vale la primera vez.</summary>
    public void CloseTray()
    {
        if (!_closing) Close();
    }

    private void PlaceTray(double height)
    {
        if (_closing) return;
        var area = NativeUi.GetTrayArea();
        var s = area.Scale;
        height = Math.Min(height, area.Work.Height / s * 0.85);
        Height = height;
        int w = (int)Math.Round(TrayWidth * s), h = (int)Math.Round(height * s), gap = (int)Math.Round(TrayGap * s);
        var x = area.Edge == NativeUi.TaskbarEdge.Left ? area.Work.Left + gap : area.Work.Right - gap - w;
        var y = area.Edge == NativeUi.TaskbarEdge.Top ? area.Work.Top + gap : area.Work.Bottom - gap - h;
        NativeUi.SetWindowPos(new System.Windows.Interop.WindowInteropHelper(this).Handle, NativeUi.HWND_TOPMOST, x, y, w, h, NativeUi.SWP_NOACTIVATE);
    }

    private async Task InitializeAsync()
    {
        await _web.EnsureCoreWebView2Async(await _environment);
        if (_closed) return;
        var core = _web.CoreWebView2;
        var settings = core.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsWebMessageEnabled = true;
        if (_tray) settings.IsZoomControlEnabled = false; // su ventana mide lo que su contenido

        // Todo lo que pide la página pasa por aquí: lo de su origen sale de la carpeta del plugin y lo demás no se carga.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnRequest;
        core.NavigationStarting += (_, e) =>
        {
            if (PluginPageContent.IsOwn(_page.PluginId, e.Uri)) return;
            e.Cancel = true;
            PluginPagesHost.OpenOutside(e.Uri);
        };
        core.FrameNavigationStarting += (_, e) => e.Cancel = !PluginPageContent.IsOwn(_page.PluginId, e.Uri);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            PluginPagesHost.OpenOutside(e.Uri);
        };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.WebMessageReceived += (_, e) =>
        {
            if (!PluginPageContent.IsOwn(_page.PluginId, e.Source)) return;
            if (_tray && PluginPageContent.ParseTray(e.WebMessageAsJson) is { } own)
            {
                if (own.Close) CloseTray();
                else if (own.Height is { } height) PlaceTray(TrayHeights[_page.PluginId] = height);
                return;
            }
            if (PluginPageContent.ParseMessage(e.WebMessageAsJson) is { } message) _onMessage(_page, message);
        };
        core.NavigationCompleted += (_, _) =>
        {
            _loaded = true;
            foreach (var json in _pending) core.PostWebMessageAsJson(json);
            _pending.Clear();
            if (_tray) _web.Focus(); // para el teclado y Esc
        };

        await InjectBridgeAsync();
        core.Navigate(_page.StartUri);
    }

    /// <summary>El script de <c>window.mymouse</c>, con el tema y el idioma de ahora (para que una recarga los tenga al día).</summary>
    private async Task InjectBridgeAsync()
    {
        // De uno en uno: si cambian el tema y el idioma a la vez, no se quedan dos scripts.
        await _injecting.WaitAsync();
        try
        {
            if (_closed || _web.CoreWebView2 is not { } core) return;
            if (_scriptId is not null) core.RemoveScriptToExecuteOnDocumentCreated(_scriptId);
            _scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(PluginPageContent.BridgeScript(_page, _theme, _lang));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            FileLog.Write($"Plugin {_page.PluginId}: no se pudo preparar la página {_page.Page}: {ex.Message}");
        }
        finally
        {
            _injecting.Release();
        }
    }

    private void OnRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var environment = _web.CoreWebView2.Environment;
        var own = PluginPageContent.IsOwn(_page.PluginId, e.Request.Uri);
        var path = own && e.Request.Method == "GET" ? PluginPageContent.Resolve(_page.PluginId, _page.Folder, e.Request.Uri) : null;
        if (path is null)
        {
            e.Response = environment.CreateWebResourceResponse(null, own ? 404 : 403, own ? "Not Found" : "Forbidden", "");
            return;
        }
        try
        {
            // Se lee entero para no dejar el fichero abierto (al actualizar o desinstalar el plugin se borra su carpeta).
            var bytes = File.ReadAllBytes(path);
            e.Response = environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", PluginPageContent.Headers(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        }
    }

    /// <summary>Lo que manda el servicio con <c>page.post</c>. Si la página aún no ha cargado, espera.</summary>
    public void Send(string json)
    {
        if (_closed) return;
        if (_loaded && _web.CoreWebView2 is { } core) core.PostWebMessageAsJson(json);
        else if (_pending.Count < 100) _pending.Add(json);
    }

    /// <summary>Cambió el tema o el idioma: a la página (<c>themechange</c>/<c>langchange</c>) y al fondo de la ventana.</summary>
    public void Restyle(ApiTheme theme, string lang)
    {
        var themeChanged = ApiSession.ThemeJson(theme).ToJsonString() != ApiSession.ThemeJson(_theme).ToJsonString();
        var langChanged = lang != _lang;
        _theme = theme;
        _lang = lang;
        Background = Theme.Bg;
        _web.DefaultBackgroundColor = ToColor(theme.Background[0]);
        if (_closed || _web.CoreWebView2 is null) return;
        _ = InjectBridgeAsync();
        if (themeChanged) Send(PluginPageContent.ThemeJson(theme));
        if (langChanged) Send(PluginPageContent.LangJson(lang));
    }

    private static System.Drawing.Color ToColor(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return System.Drawing.Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return System.Drawing.Color.Black;
    }
}
