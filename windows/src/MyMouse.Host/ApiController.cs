using System.Globalization;
using System.Windows.Threading;
using MyMouse.Api;
using MyMouse.Host.Ui;
using MyMouse.HostCore;
using MyMouse.HostCore.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Phone;
using MyMouse.HostCore.Theming;
using MyMouse.HostCore.Widgets;

namespace MyMouse.Host;

/// <summary>
/// La API de MyMouse en Windows (docs/spec-v8-plugins-aiverse.md §2–§3): la tubería del usuario, la aprobación de apps con un diálogo
/// y los eventos. La lógica está en MyMouse.Api y en <see cref="MyMouseApiBackend"/>; aquí solo se une con la aplicación.
/// </summary>
internal sealed class ApiController
{
    private readonly ApiHost _host;
    private readonly ApiPipeServer _server;

    public ApiController(Dispatcher ui, Func<bool> isPaused, Func<ThemeChoice> theme, Action<string, string> notify,
        GestureService gestures, WidgetService widgets, PhoneHub phone, IActionExecutor executor, ObservingInjector injector)
    {
        var shell = new ApiBackendShell(AppInfo.Version, isPaused, theme, () => Lang,
            (who, title, text) => notify(title is null ? who : $"{who}: {title}", text), FileLog.Write);
        Backend = new MyMouseApiBackend(shell, gestures, widgets, phone, executor, injector, new ApiEventHub());
        injector.SystemGestureSent += Backend.OnSystemGesture;

        var approvals = new AppApprovals(Path.Combine(HostConfig.Directory, "apps.json"));
        approvals.Problem += FileLog.Write;
        _host = new ApiHost(Backend, Backend.Events, Tokens, approvals, new DialogApprover(ui))
        {
            IsUserCli = IsUserCli,
        };
        _host.Log += FileLog.Write;
        PipeName = ApiPipe.DefaultName();
        _server = new ApiPipeServer(_host, PipeName);
    }

    public MyMouseApiBackend Backend { get; }

    /// <summary>Los tokens de <c>MYMOUSE_TOKEN</c> para los procesos que lance MyMouse (hooks y órdenes de plugins).</summary>
    public ApiTokens Tokens { get; } = new();

    public string PipeName { get; }

    /// <summary><c>es</c> si Windows está en español; si no, <c>en</c> (como <see cref="Loc"/>).</summary>
    public static string Lang =>
        (Loc.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "es" ? "es" : "en";

    /// <summary>
    /// El CLI <c>mymouse.exe</c> que se instala con MyMouse: el que lo usa es el propio usuario. Va en la subcarpeta <c>bin</c> porque en
    /// Windows <c>mymouse.exe</c> y <c>MyMouse.exe</c> serían el mismo fichero; esa carpeta es la que se añade al PATH.
    /// </summary>
    public static string CliPath => Path.Combine(AppContext.BaseDirectory, "bin", "mymouse.exe");

    private static bool IsUserCli(string path)
    {
        try
        {
            return string.Equals(Path.GetFullPath(path), Path.GetFullPath(CliPath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public Task RunAsync(CancellationToken ct)
    {
        Backend.PublishStarted();
        return _server.RunAsync(ct);
    }

    /// <summary>
    /// La pregunta de §2.4, en un diálogo del tema de MyMouse. Se enseña en el hilo de la interfaz; una a la vez, para que dos apps
    /// que llaman a la vez no tapen una a otra.
    /// </summary>
    private sealed class DialogApprover(Dispatcher ui) : IAppApprover
    {
        private readonly SemaphoreSlim _one = new(1, 1);

        public async Task<bool> ApproveAsync(AppApprovalRequest request, CancellationToken ct)
        {
            await _one.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await ui.InvokeAsync(() => Ask(request), DispatcherPriority.Normal, ct);
            }
            finally
            {
                _one.Release();
            }
        }

        private static bool Ask(AppApprovalRequest r)
        {
            var permissions = r.Permissions.Select(Describe).ToList();
            var list = permissions.Count == 0 ? Loc.T("api_app_nothing") : string.Join("\n", permissions);
            var text = Loc.F("api_app_body", r.ClientName, r.Path, list, r.Name);
            var warning = r.Permissions.Contains(ApiPermissions.Input) ? Loc.T("api_app_input") : null;
            var answer = Dialogs.Message(null, Loc.F("api_app_title", r.Name), text, warning, [Loc.T("api_allow"), Loc.T("api_not_now")]);
            FileLog.Write($"API: {r.ClientName} ({r.Path}): {(answer == 0 ? "permitida" : "no permitida")}");
            return answer == 0;
        }

        private static string Describe(string permission) => permission switch
        {
            ApiPermissions.Notify => Loc.T("api_perm_notify"),
            ApiPermissions.Actions => Loc.T("api_perm_actions"),
            ApiPermissions.Input => Loc.T("api_perm_input"),
            ApiPermissions.Events => Loc.T("api_perm_events"),
            ApiPermissions.Network => Loc.T("api_perm_network"),
            ApiPermissions.AgentsHooks => Loc.T("api_perm_agents"),
            _ when permission.StartsWith(ApiPermissions.FilesReadPrefix, StringComparison.Ordinal) =>
                Loc.F("api_perm_files_read", permission[ApiPermissions.FilesReadPrefix.Length..]),
            _ when permission.StartsWith(ApiPermissions.FilesWritePrefix, StringComparison.Ordinal) =>
                Loc.F("api_perm_files_write", permission[ApiPermissions.FilesWritePrefix.Length..]),
            _ => "• " + permission,
        };
    }
}
