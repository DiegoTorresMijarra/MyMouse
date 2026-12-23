using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Hooks;
using MyMouse.Plugins;

namespace MyMouse.HostCore.Plugins;

/// <summary>Las acciones de los plugins, para la API (<c>action.list</c>/<c>action.run</c>) y para las formas y botones.</summary>
public interface IPluginActions
{
    /// <summary><c>plugin:&lt;id&gt;/&lt;acción&gt;</c> de los plugins activados, con el nombre «Plugin: Acción».</summary>
    IReadOnlyList<ApiAction> ListActions();

    /// <summary>
    /// Lanza la acción: su orden si tiene <c>command</c>, o <c>plugin.action {id, from}</c> a su servicio. <c>not_found</c> si el plugin
    /// no está activado o no tiene esa acción; <c>failed</c> si no se pudo.
    /// </summary>
    void RunAction(string pluginId, string actionId, string from, ApiEvent trigger);
}

/// <summary>Pregunta al usuario si acepta los permisos de un plugin antes de activarlo (la pantalla de permisos de §9).</summary>
public interface IPluginApprover
{
    /// <param name="added">Los permisos que el usuario no ha aceptado aún (todos, la primera vez).</param>
    /// <param name="firstTime">Nunca se había activado: se enseñan también sus órdenes y su servicio.</param>
    Task<bool> ApproveAsync(PluginManifest manifest, IReadOnlyList<string> added, bool firstTime, CancellationToken ct);

    /// <summary>
    /// La vista previa antes de instalar o enlazar (§9): nombre, autor, versión, firma, de dónde viene, los permisos y lo que se
    /// ejecutará. Si el usuario no quiere, no se instala nada.
    /// </summary>
    Task<bool> ConfirmInstallAsync(PluginInstallPreview preview, CancellationToken ct);
}

/// <summary>Un plugin como lo enseña la página «Plugins».</summary>
public sealed record PluginView(ApiPluginInfo Info, PluginManifest? Manifest, IReadOnlyList<string> Problems, ApiCard? Card)
{
    public string Id => Info.Id;
}

/// <summary>Lo que el gestor necesita de fuera: la API para los tokens, el CLI, el idioma, la versión y el log.</summary>
public sealed record PluginHostInfo(
    string MyMouseVersion,
    ApiTokens Tokens,
    Func<string> Socket,
    Func<int> WebSocketPort,
    Func<string> Lang,
    string CliPath,
    Action<string> Log);

/// <summary>
/// Los plugins de MyMouse para Windows (docs/spec-v8-plugins-aiverse.md §7 y §9): los encuentra en su carpeta, los instala desde un
/// .zip, los activa con la pantalla de permisos y lleva su servicio (arranque, 10 s para conectarse, <c>plugin.stop</c> y 3 s, un
/// reintento si se cae), sus órdenes, sus hooks, su tarjeta y su entrada en la bandeja. Es también la parte de plugins de la API.
/// </summary>
public sealed class PluginManager : IPluginBackend, IPluginActions
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(1);
    public const int LogLines = 200;
    public const int MaxEventRuns = 10;
    public static readonly TimeSpan EventWindow = TimeSpan.FromSeconds(10);

    private readonly PluginPaths _paths;
    private readonly PluginSettingsFile _settingsFile;
    private readonly IPluginLauncher _launcher;
    private readonly HookRunner _runner;
    private readonly IPluginApprover _approver;
    private readonly PluginHostInfo _host;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _plugins = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _eventRuns = new(StringComparer.Ordinal);
    private Dictionary<string, PluginSettings> _settings = new(StringComparer.Ordinal);

    public PluginManager(PluginPaths paths, IPluginLauncher launcher, HookRunner runner, IPluginApprover approver, ApiEventHub events,
        PluginHostInfo host, TimeProvider? time = null)
    {
        _paths = paths;
        _settingsFile = new PluginSettingsFile(paths.StateFile);
        _launcher = launcher;
        _runner = runner;
        _approver = approver;
        _host = host;
        _time = time ?? TimeProvider.System;
        events.Published += OnEvent;
    }

    /// <summary>Cambió algo que enseña la interfaz: la lista, un estado o una tarjeta. Puede llegar desde cualquier hilo.</summary>
    public event Action? Changed;

    /// <summary>Un aviso para el usuario: el nombre del plugin y el texto (p. ej. que se desactivó por caerse).</summary>
    public event Action<string, string>? Warning;

    /// <summary>Las ventanas de las páginas (§8). Las pone MyMouse para Windows; sin ellas no se abren páginas.</summary>
    public IPluginPages? Pages { get; set; }

    /// <summary>De dónde se descargan los plugins de GitHub (§9). Sin él, instalar desde GitHub da <c>failed</c>.</summary>
    public GitHubPluginSource? GitHub { get; set; }

    /// <summary>
    /// Vigila la carpeta de un plugin enlazado con <c>--watch</c>: recibe la carpeta y a quién avisar (con la ruta relativa de lo
    /// que cambió) y devuelve con qué dejar de vigilar. Por defecto, <see cref="FolderWatcher"/>; los tests ponen el suyo.
    /// </summary>
    public Func<string, Action<string>, IDisposable> Watcher { get; set; } = FolderWatcher.Start;

    /// <summary>Cuánto se espera tras el último cambio en una carpeta vigilada antes de reiniciar (se juntan los cambios seguidos).</summary>
    public static readonly TimeSpan WatchDelay = TimeSpan.FromSeconds(1);

    // ---- Lo que ve la interfaz ----

    public IReadOnlyList<PluginView> Plugins
    {
        get
        {
            lock (_gate) return [.. _plugins.Values.OrderBy(e => e.Id, StringComparer.Ordinal).Select(View)];
        }
    }

    public IReadOnlyList<(string Id, string Name, ApiCard Card)> Cards
    {
        get
        {
            lock (_gate)
            {
                return [.. _plugins.Values.Where(e => e.Card is not null).OrderBy(e => e.Id, StringComparer.Ordinal)
                    .Select(e => (e.Id, NameOf(e), e.Card!))];
            }
        }
    }

    /// <summary>Las entradas de la bandeja: los plugins activados con <c>tray: true</c>.</summary>
    public IReadOnlyList<(string Id, string Name)> TrayEntries
    {
        get
        {
            lock (_gate)
            {
                return [.. _plugins.Values.Where(e => e.Enabled && e.Manifest is { Tray: true }).OrderBy(e => e.Id, StringComparer.Ordinal)
                    .Select(e => (e.Id, NameOf(e)))];
            }
        }
    }

    /// <summary>Los iconos propios de la bandeja: los plugins activados con <c>tray: true</c> y una página <c>tray</c> para el PC.</summary>
    public IReadOnlyList<PluginTrayIcon> TrayIcons
    {
        get
        {
            lock (_gate)
            {
                return [.. _plugins.Values.Where(e => e.Enabled && e.Manifest is { Tray: true } m && m.Page(TrayPage) is { Pc: true })
                    .OrderBy(e => e.Id, StringComparer.Ordinal)
                    .Select(e => new PluginTrayIcon(e.Id, NameOf(e), e.Manifest!.Icon is { } icon ? Path.Combine(e.Folder, icon) : null, e.Badge, e.Card?.Text))];
            }
        }
    }

    /// <summary>Las acciones para el editor: (plugin, acción, «Plugin: Acción»), de todos los plugins válidos, activados o no.</summary>
    public IReadOnlyList<(string Plugin, string Action, string Name)> EditorActions
    {
        get
        {
            var lang = _host.Lang();
            lock (_gate)
            {
                return [.. _plugins.Values.Where(e => e.Manifest is not null).OrderBy(e => e.Id, StringComparer.Ordinal)
                    .SelectMany(e => e.Manifest!.Actions.Select(a => (e.Id, a.Id, $"{e.Manifest.Name.For(lang)}: {a.Name.For(lang)}")))];
            }
        }
    }

    public IReadOnlyList<string> LogOf(string id)
    {
        lock (_gate) return _plugins.TryGetValue(id, out var e) ? [.. e.Log] : [];
    }

    // ---- Cargar ----

    /// <summary>Lee la carpeta de plugins y <c>plugins.json</c>, y arranca los activados. Se llama una vez al abrir MyMouse.</summary>
    public void Load()
    {
        List<Entry> start;
        lock (_gate)
        {
            _settings = _settingsFile.Load();
            _plugins.Clear();
            if (Directory.Exists(_paths.Root))
            {
                foreach (var dir in Directory.GetDirectories(_paths.Root).Order(StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith('.')) continue; // instalaciones a medias
                    var entry = ReadFolder(name, dir);
                    _plugins[entry.Id] = entry;
                }
            }
            foreach (var (id, s) in _settings.Where(x => x.Value.Link is not null).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (_plugins.ContainsKey(id))
                {
                    _host.Log($"Plugin {id}: está instalado y enlazado a la vez; se usa el instalado y no {s.Link}");
                    continue;
                }
                var entry = ReadFolder(id, s.Link!, linked: true);
                entry.Watch = s.Watch;
                _plugins[id] = entry;
            }
            start = [.. _plugins.Values.Where(e => e.Enabled)];
        }
        foreach (var e in Linked()) StartWatching(e);
        foreach (var e in start) Activate(e);
        Changed?.Invoke();
    }

    private Entry ReadFolder(string id, string dir, bool linked = false)
    {
        var entry = new Entry(id, dir) { Linked = linked };
        var settings = _settings.GetValueOrDefault(id);
        entry.Approved = settings?.Approved;
        var file = Path.Combine(dir, ManifestReader.FileName);
        if (!Directory.Exists(dir))
        {
            entry.Problems = [$"No existe su carpeta: {dir}"];
        }
        else if (!File.Exists(file))
        {
            entry.Problems = ["No tiene plugin.json"];
        }
        else
        {
            ManifestResult result;
            try
            {
                result = ManifestReader.Parse(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result = new ManifestResult(null, [new ManifestError("json", ex.Message)]);
            }
            if (!result.Ok) entry.Problems = [.. result.Errors.Select(e => e.Message)];
            else if (result.Manifest!.Id != id) entry.Problems = [$"Su id es «{result.Manifest.Id}» pero su carpeta se llama «{id}»"];
            else if (ManifestReader.Incompatibility(result.Manifest, _host.MyMouseVersion) is { } why) entry.Problems = [why];
            else entry.Manifest = result.Manifest;
        }

        if (entry.Manifest is null)
        {
            entry.State = "invalid";
            return entry;
        }
        entry.Enabled = settings?.Enabled == true;
        if (entry.Enabled && PendingPermissions(entry).Count > 0)
        {
            // Una versión nueva que pide permisos nuevos no arranca hasta que el usuario los acepte.
            entry.Enabled = false;
            entry.Error = "Pide permisos nuevos: actívalo otra vez para verlos";
        }
        entry.State = "disabled";
        return entry;
    }

    // ---- Activar, desactivar, instalar, desinstalar (también desde la API) ----

    public IReadOnlyList<ApiPluginInfo> List()
    {
        lock (_gate) return [.. _plugins.Values.OrderBy(e => e.Id, StringComparer.Ordinal).Select(Info)];
    }

    public async Task<ApiPluginInfo> EnableAsync(string id, CancellationToken ct)
    {
        Entry entry;
        IReadOnlyList<string> added;
        bool firstTime;
        lock (_gate)
        {
            entry = Find(id);
            if (entry.Manifest is null) throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Plugin '{id}' cannot be loaded: {string.Join("; ", entry.Problems)}");
            if (entry.Enabled) return Info(entry);
            added = PendingPermissions(entry);
            firstTime = entry.Approved is null;
        }

        if (firstTime || added.Count > 0)
        {
            if (!await _approver.ApproveAsync(entry.Manifest!, added, firstTime, ct).ConfigureAwait(false))
            {
                Write(entry, "el usuario no aceptó sus permisos");
                throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "The user did not accept the plugin's permissions");
            }
        }

        lock (_gate)
        {
            if (!_plugins.TryGetValue(id, out var current) || current != entry) throw NotFound(id);
            entry.Enabled = true;
            entry.Approved = [.. entry.Manifest!.Permissions];
            entry.Error = null;
            entry.LastCrash = null;
            SaveSettings();
        }
        Write(entry, "activado");
        Activate(entry);
        Changed?.Invoke();
        lock (_gate) return Info(entry);
    }

    public async Task<ApiPluginInfo> DisableAsync(string id, CancellationToken ct)
    {
        Entry entry;
        lock (_gate)
        {
            entry = Find(id);
            entry.Enabled = false;
            entry.Error = null;
            SaveSettings();
        }
        Pages?.CloseAll(id);
        await StopAsync(entry, "disable").ConfigureAwait(false);
        lock (_gate)
        {
            entry.Card = null;
            entry.Badge = 0;
            if (entry.Manifest is not null) entry.State = "disabled";
        }
        Write(entry, "desactivado");
        Changed?.Invoke();
        lock (_gate) return Info(entry);
    }

    public async Task UninstallAsync(string id, CancellationToken ct)
    {
        Entry entry;
        lock (_gate)
        {
            entry = Find(id);
            entry.Enabled = false;
        }
        Pages?.CloseAll(id);
        StopWatching(entry);
        await StopAsync(entry, "uninstall").ConfigureAwait(false);
        // De un plugin enlazado solo se quita el enlace: su carpeta es del desarrollador y no se toca.
        if (!entry.Linked)
        {
            try
            {
                if (Directory.Exists(entry.Folder)) Directory.Delete(entry.Folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Could not delete {entry.Folder}: {ex.Message}");
            }
        }
        lock (_gate)
        {
            _plugins.Remove(id);
            _settings.Remove(id);
            SaveSettings();
        }
        _host.Log(entry.Linked
            ? $"Plugin {id}: enlace quitado (su carpeta {entry.Folder} se queda)"
            : $"Plugin {id}: desinstalado (su configuración y su estado se quedan)");
        Changed?.Invoke();
    }

    /// <summary>
    /// Instala o actualiza desde <paramref name="source"/>: la ruta completa de un .zip o <c>dueño/repo[/carpeta][@versión]</c> de
    /// GitHub (§9). Antes enseña la vista previa; si el usuario no quiere, <c>not_allowed</c>. Queda desactivado si es nuevo; si es una
    /// actualización y no pide permisos nuevos, sigue como estaba. <c>failed</c> si no se pudo descargar o no es un plugin.
    /// </summary>
    public async Task<ApiPluginInfo> InstallAsync(string source, CancellationToken ct)
    {
        var parsed = PluginSource.Parse(source)
            ?? throw ApiException.InvalidParams("source: the full path of a .zip, or owner/repo[/folder][@version] on GitHub");
        string? download = null;
        try
        {
            PluginPackage package;
            string from;
            switch (parsed)
            {
                case PluginSource.Zip zip:
                    package = ReadPackage(zip.Path, null);
                    from = Path.GetFileName(zip.Path);
                    break;
                case PluginSource.GitHub gh:
                {
                    var github = GitHub ?? throw ApiException.MyMouse(ApiErrorCodes.Failed, "Installing from GitHub is not available");
                    download = Path.Combine(_paths.Root, $".download-{Guid.NewGuid():N}");
                    GitHubDownload got;
                    try
                    {
                        Directory.CreateDirectory(download);
                        got = await github.DownloadAsync(gh.Spec, download, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                        or TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Could not download {gh.Spec}: {ex.Message}");
                    }
                    package = ReadPackage(got.ZipPath, got.Folder);
                    from = got.Description;
                    break;
                }
                default:
                    throw new InvalidOperationException();
            }
            var manifest = Validate(package.Manifest);

            Entry? current;
            lock (_gate) current = _plugins.GetValueOrDefault(manifest.Id);
            if (current?.Linked == true)
                throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Plugin '{manifest.Id}' is linked from {current.Folder}: uninstall it (removes only the link) before installing it");
            var preview = new PluginInstallPreview(manifest, from, current?.Manifest?.Version, false, package.Files, package.Bytes);
            if (!await _approver.ConfirmInstallAsync(preview, ct).ConfigureAwait(false))
                throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "The user did not install the plugin");
            return await InstallPackageAsync(package, manifest, from).ConfigureAwait(false);
        }
        finally
        {
            if (download is not null) TryDelete(download);
        }
    }

    private static PluginPackage ReadPackage(string zip, string? folder)
    {
        try
        {
            return PluginPackage.Read(zip, folder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Not a plugin .zip: {ex.Message}");
        }
    }

    private PluginManifest Validate(ManifestResult result)
    {
        if (result.Manifest is not { } manifest)
            throw ApiException.MyMouse(ApiErrorCodes.Failed, "plugin.json is not valid: " + string.Join("; ", result.Errors.Select(e => e.Message)));
        if (ManifestReader.Incompatibility(manifest, _host.MyMouseVersion) is { } why)
            throw ApiException.MyMouse(ApiErrorCodes.Failed, why);
        return manifest;
    }

    private async Task<ApiPluginInfo> InstallPackageAsync(PluginPackage package, PluginManifest manifest, string from)
    {
        var id = manifest.Id;
        Entry? old;
        lock (_gate) old = _plugins.GetValueOrDefault(id);
        var wasEnabled = old?.Enabled == true;
        if (old is not null)
        {
            Pages?.CloseAll(id);
            await StopAsync(old, "update").ConfigureAwait(false);
        }

        var target = _paths.Folder(id);
        var temp = Path.Combine(_paths.Root, $".{id}.new-{Guid.NewGuid():N}");
        var trash = Path.Combine(_paths.Root, $".{id}.old-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(_paths.Root);
            package.ExtractTo(temp);
            if (Directory.Exists(target)) Directory.Move(target, trash);
            Directory.Move(temp, target);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            if (!Directory.Exists(target) && Directory.Exists(trash)) Directory.Move(trash, target);
            if (old is not null && wasEnabled) Activate(old);
            throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Could not install: {ex.Message}");
        }
        TryDelete(trash);

        var entry = Replace(old, () => ReadFolder(id, target), wasEnabled);
        Write(entry, $"instalada la versión {manifest.Version} desde {from}");
        if (entry.Enabled) Activate(entry);
        Changed?.Invoke();
        lock (_gate) return Info(entry);
    }

    /// <summary>
    /// Pone la entrada nueva de un plugin en lugar de <paramref name="old"/> (que ya está parado): sigue su log y, si estaba activado,
    /// sigue activado salvo que pida permisos nuevos.
    /// </summary>
    private Entry Replace(Entry? old, Func<Entry> read, bool wasEnabled)
    {
        lock (_gate)
        {
            var entry = read();
            if (old is not null) entry.Log = old.Log;
            entry.Enabled = wasEnabled && entry.Manifest is not null && PendingPermissions(entry).Count == 0;
            if (wasEnabled && !entry.Enabled)
                entry.Error = entry.Manifest is null ? null : "Pide permisos nuevos: actívalo otra vez para verlos";
            _plugins[entry.Id] = entry;
            if (!entry.Enabled && _settings.TryGetValue(entry.Id, out var s)) _settings[entry.Id] = s with { Enabled = false };
            SaveSettings();
            return entry;
        }
    }

    /// <summary>
    /// <c>mymouse plugin link</c> (§9): usa el plugin desde <paramref name="folder"/> sin copiarlo, para desarrollarlo. Enseña la
    /// vista previa como al instalar. Con <paramref name="watch"/>, su servicio se reinicia cuando cambia algo en la carpeta (y, si
    /// cambia <c>plugin.json</c>, se vuelve a leer). Enlazarlo otra vez cambia la carpeta o el <c>watch</c>. <c>failed</c> si ya está
    /// instalado (no enlazado) con ese id.
    /// </summary>
    public async Task<ApiPluginInfo> LinkAsync(string folder, bool watch, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(folder)) throw ApiException.InvalidParams("folder: the full path of the plugin's folder");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var file = Path.Combine(folder, ManifestReader.FileName);
        if (!File.Exists(file)) throw ApiException.MyMouse(ApiErrorCodes.Failed, $"There is no plugin.json in {folder}");
        ManifestResult result;
        int files;
        long bytes;
        try
        {
            result = ManifestReader.Parse(File.ReadAllText(file));
            var all = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Take(PluginPackage.MaxFiles + 1).ToList();
            files = all.Count;
            bytes = all.Sum(f => new FileInfo(f).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Could not read {folder}: {ex.Message}");
        }
        var manifest = Validate(result);
        var id = manifest.Id;

        Entry? old;
        lock (_gate) old = _plugins.GetValueOrDefault(id);
        if (old is not null && !old.Linked)
            throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Plugin '{id}' is already installed: uninstall it before linking it");
        var preview = new PluginInstallPreview(manifest, folder, old?.Manifest?.Version, true, files, bytes);
        if (!await _approver.ConfirmInstallAsync(preview, ct).ConfigureAwait(false))
            throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "The user did not link the plugin");

        var wasEnabled = old?.Enabled == true;
        if (old is not null)
        {
            Pages?.CloseAll(id);
            StopWatching(old);
            await StopAsync(old, "update").ConfigureAwait(false);
        }
        var entry = Replace(old, () =>
        {
            var e = ReadFolder(id, folder, linked: true);
            e.Watch = watch;
            return e;
        }, wasEnabled);
        Write(entry, $"enlazada la versión {manifest.Version} desde {folder}{(watch ? ", vigilando sus cambios" : "")}");
        StartWatching(entry);
        if (entry.Enabled) Activate(entry);
        Changed?.Invoke();
        lock (_gate) return Info(entry);
    }

    /// <summary>Para todos los servicios (al cerrar MyMouse). Cada uno tiene sus 3 s, todos a la vez.</summary>
    public Task StopAllAsync()
    {
        List<Entry> all;
        lock (_gate) all = [.. _plugins.Values];
        foreach (var e in all) StopWatching(e);
        return Task.WhenAll(all.Select(e => StopAsync(e, "shutdown")));
    }

    // ---- Plugins enlazados con --watch ----

    private List<Entry> Linked()
    {
        lock (_gate) return [.. _plugins.Values.Where(e => e.Linked && e.Watch)];
    }

    private void StartWatching(Entry entry)
    {
        if (!entry.Linked || !entry.Watch || !Directory.Exists(entry.Folder)) return;
        try
        {
            var watching = Watcher(entry.Folder, path => OnFolderChanged(entry, path));
            lock (_gate) entry.Watching = watching;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Write(entry, $"no se puede vigilar {entry.Folder}: {ex.Message}");
        }
    }

    private void StopWatching(Entry entry)
    {
        IDisposable? watching;
        lock (_gate)
        {
            watching = entry.Watching;
            entry.Watching = null;
            entry.WatchChanges++; // lo que estuviera esperando ya no cuenta
        }
        watching?.Dispose();
    }

    /// <summary>
    /// Algo cambió en la carpeta de un plugin enlazado con <c>--watch</c>. Se esperan <see cref="WatchDelay"/> sin más cambios y se
    /// vuelve a cargar: se para, se lee otra vez <c>plugin.json</c> y, si sigue activado, arranca. No cuentan las carpetas ocultas ni
    /// <c>node_modules</c>.
    /// </summary>
    private void OnFolderChanged(Entry entry, string path)
    {
        var parts = path.Split('/', '\\');
        if (parts.Any(p => p.StartsWith('.') || p.Equals("node_modules", StringComparison.OrdinalIgnoreCase))) return;
        int mine;
        lock (_gate)
        {
            if (entry.Watching is null || _plugins.GetValueOrDefault(entry.Id) != entry) return;
            mine = ++entry.WatchChanges;
        }
        _ = ReloadLaterAsync(entry, mine);
    }

    private async Task ReloadLaterAsync(Entry entry, int change)
    {
        await Task.Delay(WatchDelay, _time).ConfigureAwait(false);
        lock (_gate)
        {
            if (entry.WatchChanges != change || entry.Watching is null || _plugins.GetValueOrDefault(entry.Id) != entry) return;
        }
        try
        {
            await ReloadAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Write(entry, $"no se pudo recargar: {ex.Message}");
        }
    }

    private async Task ReloadAsync(Entry old)
    {
        // Si un plugin.json roto lo dejó sin cargar, vuelve a estar activado en cuanto se arregla.
        var wasEnabled = old.Enabled || old.ResumeEnabled;
        Write(old, "cambió su carpeta: se recarga");
        StopWatching(old);
        await StopAsync(old, "reload").ConfigureAwait(false);
        var entry = Replace(old, () =>
        {
            var e = ReadFolder(old.Id, old.Folder, linked: true);
            e.Watch = true;
            e.ResumeEnabled = wasEnabled && e.Manifest is null;
            return e;
        }, wasEnabled);
        // La ventana de una página se queda y se ve con lo nuevo al recargarla; se cierra solo si ya no está activado.
        if (!entry.Enabled) Pages?.CloseAll(entry.Id);
        if (entry.Problems.Count > 0) Write(entry, "no se puede cargar: " + string.Join("; ", entry.Problems));
        else if (entry.Error is not null) Write(entry, entry.Error);
        StartWatching(entry);
        if (entry.Enabled) Activate(entry);
        Changed?.Invoke();
    }

    // ---- Servicio ----

    private void Activate(Entry entry)
    {
        lock (_gate)
        {
            if (!entry.Enabled || entry.Manifest is null) return;
            if (entry.Manifest.Service is null)
            {
                entry.State = "running"; // solo órdenes: no hay nada que arrancar
                return;
            }
        }
        StartService(entry);
    }

    private void StartService(Entry entry)
    {
        PluginLaunch launch;
        int generation;
        lock (_gate)
        {
            if (!entry.Enabled || entry.Manifest?.Service is not { } service || entry.Process is not null) return;
            var token = _host.Tokens.Issue(ClientIdentity.PluginService(entry.Id, entry.Manifest.Permissions));
            var port = _host.WebSocketPort();
            var args = service.Arguments.Skip(1).Concat(["--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--token", token]).ToList();
            var env = Environment(entry);
            env["MYMOUSE_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            env[ApiPipe.TokenVariable] = token;
            launch = new PluginLaunch(Resolve(entry.Folder, service.Program), args, entry.Folder, env);
            generation = ++entry.Generation;
            entry.State = "starting";
        }

        IPluginProcess process;
        try
        {
            process = _launcher.Start(launch, line => Write(entry, "› " + line));
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                entry.State = "error";
                entry.Error = $"No arranca: {ex.Message}";
            }
            Write(entry, $"no se pudo lanzar {launch.Program}: {ex.Message}");
            Warning?.Invoke(NameOf(entry), entry.Error);
            Changed?.Invoke();
            return;
        }
        lock (_gate) entry.Process = process;
        Write(entry, $"servicio lanzado ({Path.GetFileName(launch.Program)})");
        Changed?.Invoke();
        _ = WatchExitAsync(entry, process, generation);
        _ = WatchConnectAsync(entry, process, generation);
    }

    private async Task WatchConnectAsync(Entry entry, IPluginProcess process, int generation)
    {
        await Task.WhenAny(process.Exited, Task.Delay(ConnectTimeout, _time)).ConfigureAwait(false);
        lock (_gate)
        {
            if (entry.Generation != generation || entry.Peer is not null || process.Exited.IsCompleted || entry.Stopping) return;
            entry.Error = $"No se conectó en {ConnectTimeout.TotalSeconds:0} s";
        }
        Write(entry, $"el servicio no se conectó en {ConnectTimeout.TotalSeconds:0} s: se para");
        process.Kill();
    }

    private async Task WatchExitAsync(Entry entry, IPluginProcess process, int generation)
    {
        int code;
        try
        {
            code = await process.Exited.ConfigureAwait(false);
        }
        catch (Exception)
        {
            code = -1;
        }

        bool restart = false, disabled = false;
        IApiPeer? peer;
        lock (_gate)
        {
            // Si se está parando, de lo que pase se encarga StopAsync: no es una caída.
            if (entry.Generation != generation || entry.Process != process || entry.Stopping) return;
            entry.Process = null;
            peer = entry.Peer;
            entry.Peer = null;
            entry.Card = null;
            entry.Badge = 0;
            if (code == 0)
            {
                entry.State = "stopped";
            }
            else
            {
                var now = _time.GetUtcNow();
                if (entry.LastCrash is { } last && now - last < CrashWindow)
                {
                    entry.Enabled = false;
                    entry.State = "error";
                    entry.Error = "Se cayó dos veces en menos de un minuto: queda desactivado";
                    SaveSettings();
                    disabled = true;
                }
                else
                {
                    entry.LastCrash = now;
                    entry.State = "starting";
                    restart = true;
                }
            }
        }
        peer?.Close();
        Write(entry, code == 0 ? "el servicio terminó" : $"el servicio se cayó (código {code}){(restart ? ": se reintenta" : "")}");
        if (disabled)
        {
            Write(entry, "se cayó dos veces en menos de un minuto: queda desactivado");
            Warning?.Invoke(NameOf(entry), entry.Error!);
        }
        if (restart) StartService(entry);
        Changed?.Invoke();
    }

    /// <summary>Manda <c>plugin.stop {reason}</c>, espera 3 s y, si sigue vivo, lo mata.</summary>
    private async Task StopAsync(Entry entry, string reason)
    {
        IPluginProcess? process;
        IApiPeer? peer;
        lock (_gate)
        {
            process = entry.Process;
            peer = entry.Peer;
            entry.Stopping = true;
        }
        try
        {
            if (process is not null)
            {
                // Sin conexión no se le puede pedir que se cierre: se mata ya.
                if (peer is not null) await peer.NotifyAsync("plugin.stop", new JsonObject { ["reason"] = reason }).ConfigureAwait(false);
                var first = peer is null ? null : await Task.WhenAny(process.Exited, Task.Delay(StopTimeout, _time)).ConfigureAwait(false);
                if (first != process.Exited)
                {
                    Write(entry, peer is null ? "servicio sin conectar: se mata" : $"no se cerró en {StopTimeout.TotalSeconds:0} s: se mata");
                    process.Kill();
                    await Task.WhenAny(process.Exited, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
                }
                else Write(entry, "servicio parado");
            }
            peer?.Close();
        }
        finally
        {
            lock (_gate)
            {
                entry.Stopping = false;
                if (entry.Process == process)
                {
                    entry.Generation++; // lo que aún esté esperando a este proceso ya no cuenta
                    entry.Process = null;
                }
                entry.Peer = null;
                entry.Card = null;
                entry.Badge = 0;
                if (entry.Manifest is not null) entry.State = entry.Enabled ? "stopped" : "disabled";
            }
            Changed?.Invoke();
        }
    }

    // ---- Lo que llega por la API ----

    public void ServiceConnected(ClientIdentity plugin, IApiPeer peer)
    {
        Entry? entry;
        IApiPeer? old = null;
        lock (_gate)
        {
            entry = plugin.PluginId is { } id ? _plugins.GetValueOrDefault(id) : null;
            if (entry is not null && entry.Enabled && entry.Process is not null && !entry.Stopping)
            {
                old = entry.Peer;
                entry.Peer = peer;
                entry.State = "running";
                entry.Error = null;
            }
            else entry = null;
        }
        if (entry is null)
        {
            peer.Close(); // un servicio que MyMouse ya no espera
            return;
        }
        if (old is not null && old != peer) old.Close();
        Write(entry, "servicio conectado");
        Changed?.Invoke();
    }

    public void ServiceDisconnected(ClientIdentity plugin, IApiPeer peer)
    {
        Entry? entry;
        lock (_gate)
        {
            entry = plugin.PluginId is { } id ? _plugins.GetValueOrDefault(id) : null;
            if (entry is null || entry.Peer != peer) return;
            entry.Peer = null;
            entry.Card = null;
            entry.Badge = 0;
        }
        Write(entry, "servicio desconectado");
        Changed?.Invoke();
    }

    public void SetCard(ClientIdentity plugin, ApiCard card)
    {
        lock (_gate)
        {
            if (plugin.PluginId is not { } id || !_plugins.TryGetValue(id, out var entry) || !entry.Enabled) return;
            entry.Card = card;
        }
        Changed?.Invoke();
    }

    public void SetBadge(ClientIdentity plugin, int count)
    {
        lock (_gate)
        {
            if (plugin.PluginId is not { } id || !_plugins.TryGetValue(id, out var entry) || !entry.Enabled || entry.Badge == count) return;
            entry.Badge = count;
        }
        Changed?.Invoke();
    }

    public void ClearCard(ClientIdentity plugin)
    {
        lock (_gate)
        {
            if (plugin.PluginId is not { } id || !_plugins.TryGetValue(id, out var entry) || entry.Card is null) return;
            entry.Card = null;
        }
        Changed?.Invoke();
    }

    public void Send(ClientIdentity from, string plugin, string topic, JsonNode? data)
    {
        IApiPeer peer;
        lock (_gate)
        {
            if (!_plugins.TryGetValue(plugin, out var entry) || !entry.Enabled || entry.Peer is null)
                throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"Plugin '{plugin}' is not running");
            peer = entry.Peer;
        }
        var message = new JsonObject { ["from"] = from.Name, ["topic"] = topic };
        if (data is not null) message["data"] = data;
        _ = peer.NotifyAsync("plugin.message", message);
    }

    // ---- Acciones, tarjeta y bandeja ----

    public IReadOnlyList<ApiAction> ListActions()
    {
        var lang = _host.Lang();
        lock (_gate)
        {
            return [.. _plugins.Values.Where(e => e.Enabled && e.Manifest is not null).OrderBy(e => e.Id, StringComparer.Ordinal)
                .SelectMany(e => e.Manifest!.Actions.Select(a =>
                    new ApiAction($"plugin:{e.Id}/{a.Id}", $"{e.Manifest.Name.For(lang)}: {a.Name.For(lang)}", "plugin")))];
        }
    }

    public void RunAction(string pluginId, string actionId, string from, ApiEvent trigger)
    {
        Entry entry;
        ManifestAction action;
        IApiPeer? peer;
        lock (_gate)
        {
            if (!_plugins.TryGetValue(pluginId, out entry!) || !entry.Enabled || entry.Manifest is null)
                throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"Plugin '{pluginId}' is not enabled");
            action = entry.Manifest.Actions.FirstOrDefault(a => a.Id == actionId)
                ?? throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"Plugin '{pluginId}' has no action '{actionId}'");
            peer = entry.Peer;
        }

        if (action.Command is { } command)
        {
            RunOrder(entry, "action|" + actionId, command, trigger);
            return;
        }
        if (peer is null) throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Plugin '{pluginId}' is not running");
        _ = peer.NotifyAsync("plugin.action", new JsonObject { ["id"] = actionId, ["from"] = from });
    }

    /// <summary>Un botón de su tarjeta: el servicio recibe <c>plugin.action {id, from: "card"}</c>.</summary>
    public void PressCard(string pluginId, string buttonId)
    {
        IApiPeer? peer;
        lock (_gate) peer = _plugins.GetValueOrDefault(pluginId)?.Peer;
        if (peer is not null) _ = peer.NotifyAsync("plugin.action", new JsonObject { ["id"] = buttonId, ["from"] = "card" });
    }

    /// <summary>
    /// Su entrada de la bandeja: abre su página <c>panel</c> si tiene una para el PC y, si no, manda <c>plugin.open</c> a su servicio.
    /// False si no hay ni página ni servicio.
    /// </summary>
    public bool OpenFromTray(string pluginId)
    {
        if (Pages is not null && PageOf(pluginId, PanelPage) is { } panel)
        {
            Pages.Open(panel);
            return true;
        }
        IApiPeer? peer;
        lock (_gate) peer = _plugins.GetValueOrDefault(pluginId)?.Peer;
        if (peer is null) return false;
        _ = peer.NotifyAsync("plugin.open", new JsonObject());
        return true;
    }

    // ---- Páginas (§8) ----

    public const string PanelPage = "panel";
    public const string SettingsPage = "settings";

    /// <summary>La que se abre junto a la barra de tareas al pulsar el icono propio del plugin.</summary>
    public const string TrayPage = "tray";

    /// <summary>La página <paramref name="page"/> del plugin para el PC, si está activado y la tiene; si no, null.</summary>
    public PluginPageRequest? PageOf(string pluginId, string page)
    {
        lock (_gate)
        {
            if (!_plugins.TryGetValue(pluginId, out var e) || !e.Enabled || e.Manifest?.Page(page) is not { Pc: true } p) return null;
            return new PluginPageRequest(e.Id, NameOf(e), p.Name, e.Folder, p.Path);
        }
    }

    /// <summary>Abre una página del plugin en el PC (desde su tarjeta, la página «Plugins» o <c>page.open</c>).</summary>
    public void OpenPage(string pluginId, string page)
    {
        if (Pages is null) throw ApiException.MyMouse(ApiErrorCodes.Failed, "This MyMouse cannot show plugin pages");
        var request = PageOf(pluginId, page)
            ?? throw ApiException.MyMouse(ApiErrorCodes.NotFound, $"Plugin '{pluginId}' has no page '{page}' for the PC");
        Pages.Open(request);
    }

    void IPluginBackend.OpenPage(ClientIdentity plugin, string page) => OpenPage(OwnId(plugin), page);

    public int PostToPage(ClientIdentity plugin, string? page, string topic, JsonNode? data) =>
        Pages?.Post(OwnId(plugin), page, topic, data) ?? 0;

    /// <summary>Lo que manda una página con <c>mymouse.send</c>: le llega a su servicio como <c>page.event {page, topic, data}</c>.</summary>
    public void PageEvent(string pluginId, string page, PageMessage message)
    {
        IApiPeer? peer;
        lock (_gate) peer = _plugins.GetValueOrDefault(pluginId) is { Enabled: true } e ? e.Peer : null;
        if (peer is null) return;
        var o = new JsonObject { ["page"] = page, ["topic"] = message.Topic };
        if (message.Data is not null) o["data"] = message.Data.DeepClone();
        _ = peer.NotifyAsync("page.event", o);
    }

    private static string OwnId(ClientIdentity plugin) =>
        plugin.PluginId ?? throw ApiException.MyMouse(ApiErrorCodes.NotAllowed, "Only plugins have pages");

    // ---- Órdenes y eventos ----

    private void RunOrder(Entry entry, string key, ManifestCommand command, ApiEvent trigger)
    {
        IReadOnlyList<string> args;
        Dictionary<string, string> env;
        ClientIdentity who;
        lock (_gate)
        {
            args = [Resolve(entry.Folder, command.Program), .. command.Arguments.Skip(1)];
            env = Environment(entry);
            who = ClientIdentity.Plugin(entry.Id, entry.Manifest!.Permissions);
        }
        var hook = new HookCommand(args, entry.Folder);
        try
        {
            _ = _runner.Run($"plugin|{entry.Id}|{key}", "plugin " + entry.Id, hook, trigger, who, env);
        }
        catch (Exception ex)
        {
            throw ApiException.MyMouse(ApiErrorCodes.Failed, $"Could not start {command.Program}: {ex.Message}");
        }
    }

    private void OnEvent(ApiEvent e)
    {
        // El tema y el idioma les llegan a los servicios sin suscribirse.
        if (e.Name is ApiEventNames.ThemeChanged or ApiEventNames.LangChanged)
        {
            List<IApiPeer> peers;
            lock (_gate) peers = [.. _plugins.Values.Select(p => p.Peer).OfType<IApiPeer>()];
            foreach (var peer in peers) _ = peer.NotifyAsync(e.Name, e.Data.DeepClone());
        }

        List<(Entry Entry, ManifestEvent Hook, int Index)> hooks;
        lock (_gate)
        {
            hooks = [.. _plugins.Values.Where(p => p.Enabled && p.Manifest is not null)
                .SelectMany(p => p.Manifest!.Events.Select((h, i) => (p, h, i)))
                .Where(x => x.h.On == e.Name)];
        }
        foreach (var (entry, hook, index) in hooks)
        {
            var key = $"event|{index}|{hook.On}";
            if (!AllowedEventRun(entry.Id + "|" + key))
            {
                Write(entry, $"se salta el hook de {hook.On}: se ha lanzado {MaxEventRuns} veces en {EventWindow.TotalSeconds:0} s");
                continue;
            }
            if (e.Name == ApiEventNames.MyMouseStopping)
            {
                TryRunOrder(entry, key, hook.Command, e);
                continue;
            }
            _ = Task.Run(() => TryRunOrder(entry, key, hook.Command, e));
        }
    }

    private void TryRunOrder(Entry entry, string key, ManifestCommand command, ApiEvent e)
    {
        try
        {
            RunOrder(entry, key, command, e);
        }
        catch (ApiException ex)
        {
            Write(entry, ex.Message);
        }
    }

    private bool AllowedEventRun(string key)
    {
        var now = _time.GetUtcNow();
        var queue = _eventRuns.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= EventWindow) queue.Dequeue();
            if (queue.Count >= MaxEventRuns) return false;
            queue.Enqueue(now);
            return true;
        }
    }

    // ---- Ayudas ----

    /// <summary>
    /// El programa de un comando: un fichero de la carpeta del plugin si existe (con o sin <c>.exe</c>); <c>mymouse</c> es el CLI de
    /// esta MyMouse; si no, el nombre tal cual, para que Windows lo busque en el PATH.
    /// </summary>
    public static string Resolve(string folder, string program, string? cliPath = null)
    {
        var local = Path.Combine(folder, program.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
        if (File.Exists(local)) return local;
        if (Path.GetExtension(local).Length == 0 && File.Exists(local + ".exe")) return local + ".exe";
        if (cliPath is not null && (program.Equals("mymouse", StringComparison.OrdinalIgnoreCase) || program.Equals("mymouse.exe", StringComparison.OrdinalIgnoreCase)))
            return cliPath;
        return program;
    }

    private string Resolve(string folder, string program) => Resolve(folder, program, _host.CliPath);

    private Dictionary<string, string> Environment(Entry entry)
    {
        var config = _paths.Config(entry.Id);
        var state = _paths.State(entry.Id);
        try
        {
            Directory.CreateDirectory(config);
            Directory.CreateDirectory(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _host.Log($"Plugin {entry.Id}: no se pudieron crear sus carpetas: {ex.Message}");
        }
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ApiPipe.SocketVariable] = _host.Socket(),
            ["MYMOUSE_PLUGIN_ID"] = entry.Id,
            ["MYMOUSE_PLUGIN_DIR"] = entry.Folder,
            ["MYMOUSE_PLUGIN_CONFIG_DIR"] = config,
            ["MYMOUSE_PLUGIN_STATE_DIR"] = state,
            ["MYMOUSE_LANG"] = _host.Lang(),
            [HookRunner.CliVariable] = _host.CliPath,
        };
    }

    /// <summary>Los permisos del manifiesto que el usuario no ha aceptado (todos, si nunca lo activó).</summary>
    private static IReadOnlyList<string> PendingPermissions(Entry entry) =>
        entry.Manifest is null ? [] : PluginManifest.Added(entry.Approved ?? [], entry.Manifest.Permissions);

    private Entry Find(string id) => _plugins.GetValueOrDefault(id) ?? throw NotFound(id);

    private static ApiException NotFound(string id) => ApiException.MyMouse(ApiErrorCodes.NotFound, $"No plugin '{id}'");

    private void SaveSettings()
    {
        foreach (var e in _plugins.Values)
        {
            if (e.Approved is null && !e.Enabled && !e.Linked) _settings.Remove(e.Id);
            else _settings[e.Id] = new PluginSettings(e.Enabled, e.Approved ?? [], e.Linked ? e.Folder : null, e.Linked && e.Watch);
        }
        try
        {
            _settingsFile.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _host.Log($"No se pudo guardar plugins.json: {ex.Message}");
        }
    }

    private void Write(Entry entry, string line)
    {
        var stamped = $"{_time.GetLocalNow():HH:mm:ss} {line}";
        lock (_gate)
        {
            entry.Log.Enqueue(stamped);
            while (entry.Log.Count > LogLines) entry.Log.Dequeue();
        }
        _host.Log($"Plugin {entry.Id}: {line}");
    }

    private string NameOf(Entry e) => e.Manifest?.Name.For(_host.Lang()) ?? e.Id;

    private ApiPluginInfo Info(Entry e) => new(e.Id, NameOf(e), e.Manifest?.Version, e.Manifest?.Author, e.State, e.Enabled,
        e.Manifest?.Permissions ?? [], e.Folder, e.Problems.Count > 0 ? string.Join("; ", e.Problems) : e.Error, e.Linked, e.Linked && e.Watch);

    private PluginView View(Entry e) => new(Info(e), e.Manifest, e.Problems, e.Card);

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Un plugin instalado y lo que se sabe de él. Se lee y se cambia con <see cref="_gate"/>.</summary>
    private sealed class Entry(string id, string folder)
    {
        public string Id { get; } = id;
        public string Folder { get; } = folder;
        public PluginManifest? Manifest { get; set; }
        public IReadOnlyList<string> Problems { get; set; } = [];
        public bool Enabled { get; set; }
        public IReadOnlyList<string>? Approved { get; set; }
        public string State { get; set; } = "disabled";
        public string? Error { get; set; }
        public IPluginProcess? Process { get; set; }
        public int Generation { get; set; }
        public IApiPeer? Peer { get; set; }
        public ApiCard? Card { get; set; }
        public int Badge { get; set; }
        public DateTimeOffset? LastCrash { get; set; }
        public bool Stopping { get; set; }
        public Queue<string> Log { get; set; } = new();

        /// <summary>Enlazado con <c>mymouse plugin link</c>: <see cref="Folder"/> es la carpeta del desarrollador.</summary>
        public bool Linked { get; init; }
        public bool Watch { get; set; }
        public IDisposable? Watching { get; set; }
        public int WatchChanges { get; set; }

        /// <summary>Estaba activado, pero al recargarlo su <c>plugin.json</c> no valía: se activa otra vez cuando vuelva a valer.</summary>
        public bool ResumeEnabled { get; set; }
    }
}
