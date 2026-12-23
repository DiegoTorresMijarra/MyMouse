using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyMouse.Api;

namespace MyMouse.Plugins;

/// <summary>Un nombre en varios idiomas (<c>{"es": …, "en": …}</c>). Hace falta al menos uno de los dos.</summary>
public sealed class LocalizedName(IReadOnlyDictionary<string, string> values)
{
    public IReadOnlyDictionary<string, string> Values { get; } = values;

    /// <summary>El nombre en <paramref name="lang"/>; si no está, en inglés; si tampoco, en español; si no, el primero.</summary>
    public string For(string lang) =>
        Values.TryGetValue(lang, out var v) ? v
        : Values.TryGetValue("en", out var en) ? en
        : Values.TryGetValue("es", out var es) ? es
        : Values.Values.First();
}

/// <summary>
/// Un comando del manifiesto: una lista de argumentos sin shell. El programa (el primero) es una ruta dentro de la carpeta del plugin
/// o un programa del PATH (<c>node</c>, <c>powershell</c>); nunca una ruta absoluta.
/// </summary>
public sealed record ManifestCommand(IReadOnlyList<string> Arguments)
{
    public string Program => Arguments[0];

    public bool Equals(ManifestCommand? other) => other is not null && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode() => Arguments.Count == 0 ? 0 : Arguments[0].GetHashCode(StringComparison.Ordinal);

    public override string ToString() => string.Join(" ", Arguments);
}

/// <summary>Una acción del plugin. Con <see cref="Command"/> se lanza como orden; sin él, se manda al servicio como <c>plugin.action</c>.</summary>
public sealed record ManifestAction(string Id, LocalizedName Name, ManifestCommand? Command);

/// <summary>Un hook del plugin: al publicarse el evento <see cref="On"/>, MyMouse lanza el comando.</summary>
public sealed record ManifestEvent(string On, ManifestCommand Command);

/// <summary>Una página HTML del plugin (§8): dónde está y si se enseña en el PC, en el móvil o en los dos.</summary>
public sealed record ManifestPage(string Name, string Path, bool Pc, bool Phone);

/// <summary>El manifiesto ya comprobado: <c>plugin.json</c> (docs/spec-v8-plugins-aiverse.md §7.2).</summary>
public sealed record PluginManifest(
    string Id,
    LocalizedName Name,
    string Version,
    int Api,
    string? MinMyMouse,
    string Author,
    IReadOnlyList<string> Platforms,
    IReadOnlyList<string> Permissions,
    ManifestCommand? Service,
    bool Tray,
    IReadOnlyList<ManifestAction> Actions,
    IReadOnlyList<ManifestEvent> Events,
    IReadOnlyList<ManifestPage> Pages,
    string? Icon = null)
{
    public bool Has(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);

    public ManifestPage? Page(string name) => Pages.FirstOrDefault(p => p.Name == name);

    /// <summary>Los permisos de <paramref name="next"/> que no estaban en <paramref name="previous"/>: si hay alguno, se vuelve a preguntar.</summary>
    public static IReadOnlyList<string> Added(IEnumerable<string> previous, IEnumerable<string> next)
    {
        var old = previous.ToHashSet(StringComparer.Ordinal);
        return next.Where(p => !old.Contains(p)).Distinct(StringComparer.Ordinal).ToList();
    }
}

/// <summary>Un fallo del manifiesto: el campo (o <c>json</c> si no se pudo leer) y un texto para el log y la página «Plugins».</summary>
public sealed record ManifestError(string Field, string Message);

/// <summary>Resultado de leer un manifiesto: o el manifiesto, o la lista de fallos.</summary>
public sealed record ManifestResult(PluginManifest? Manifest, IReadOnlyList<ManifestError> Errors)
{
    public bool Ok => Manifest is not null;

    /// <summary>¿Es válido salvo por pedir una API que esta MyMouse no conoce? Se enseña como «necesita una MyMouse más nueva».</summary>
    public bool NeedsNewerHost => Errors.Count == 1 && Errors[0].Field == "api_unknown";
}

/// <summary>Lee y comprueba <c>plugin.json</c>. Lógica pura: no toca el disco.</summary>
public static partial class ManifestReader
{
    public const string FileName = "plugin.json";
    public const int MaxIdLength = 40;
    public const int MaxNameLength = 40;
    public const int MaxAuthorLength = 60;
    public const int MaxActions = 20;
    public const int MaxEvents = 20;
    public const int MaxPages = 10;
    public const int MaxArguments = 50;

    /// <summary>Plataformas que se pueden declarar. Esta MyMouse solo carga los de <c>windows</c>.</summary>
    public static readonly IReadOnlyList<string> KnownPlatforms = ["windows", "macos", "linux"];

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\d+\.\d+\.\d+$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^\d+\.\d+(\.\d+)?$")]
    private static partial Regex MinVersionPattern();

    /// <summary>¿Vale como id de plugin, de acción o de página? Minúsculas, números y guiones sueltos, hasta 40.</summary>
    public static bool IsValidId(string? id) => id is { Length: > 0 and <= MaxIdLength } && IdPattern().IsMatch(id);

    /// <summary>
    /// ¿Es una ruta relativa que se queda dentro de la carpeta del plugin? Sin unidad, sin raíz, sin <c>..</c> ni segmentos vacíos;
    /// vale <c>/</c> o <c>\</c>.
    /// </summary>
    public static bool IsInsideFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains(':') || path.StartsWith('/') || path.StartsWith('\\')) return false;
        var parts = path.Split('/', '\\');
        return parts.All(p => p.Length > 0 && p != "." && p != ".." && p.Trim() == p);
    }

    public static ManifestResult Parse(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("no es un objeto");
        }
        catch (JsonException e)
        {
            return new(null, [new("json", $"JSON no válido: {e.Message}")]);
        }

        var errors = new List<ManifestError>();
        void Fail(string field, string message) => errors.Add(new(field, message));

        var id = Str(root, "id");
        if (!IsValidId(id)) Fail("id", "id: minúsculas, números y guiones, de 1 a 40 caracteres");

        var name = Name(root["name"]);
        if (name is null) Fail("name", "name: un objeto con \"es\" o \"en\", de 1 a 40 caracteres");

        var version = Str(root, "version");
        if (version is null || !VersionPattern().IsMatch(version)) Fail("version", "version: tres números, como 1.0.0");

        var api = 0;
        if (root["api"] is JsonValue apiValue && apiValue.TryGetValue(out int a) && a >= 1) api = a;
        else Fail("api", "api: un número entero desde 1");

        var minMyMouse = Str(root, "minMyMouse");
        if (root["minMyMouse"] is not null && (minMyMouse is null || !MinVersionPattern().IsMatch(minMyMouse)))
            Fail("minMyMouse", "minMyMouse: una versión, como 8.1 o 8.1.0");

        var author = Str(root, "author")?.Trim();
        if (author is not { Length: > 0 and <= MaxAuthorLength }) Fail("author", "author: de 1 a 60 caracteres");

        var platforms = new List<string>();
        if (root["platforms"] is { } platNode)
        {
            if (platNode is JsonArray arr && arr.Count > 0 && arr.All(p => p is JsonValue v && v.TryGetValue(out string? s) && KnownPlatforms.Contains(s)))
                platforms.AddRange(arr.Select(p => p!.GetValue<string>()).Distinct());
            else Fail("platforms", "platforms: una lista con windows, macos o linux");
        }
        else platforms.Add("windows");

        var permissions = new List<string>();
        if (root["permissions"] is { } permNode)
        {
            if (permNode is JsonArray arr && arr.All(p => p is JsonValue v && v.TryGetValue(out string? _)))
            {
                foreach (var p in arr.Select(p => p!.GetValue<string>()))
                {
                    if (!ApiPermissions.IsKnown(p)) Fail("permissions", $"permissions: «{p}» no existe en la API 1");
                    else if (p == ApiPermissions.PluginsManage) Fail("permissions", "permissions: un plugin no puede gestionar plugins");
                    else if (!permissions.Contains(p)) permissions.Add(p);
                }
            }
            else Fail("permissions", "permissions: una lista de textos");
        }

        ManifestCommand? service = null;
        if (root["service"] is { } serviceNode)
        {
            service = serviceNode is JsonObject so ? Command(so["command"]) : null;
            if (service is null) Fail("service", "service: un objeto con command, una lista de argumentos que empieza por el programa");
        }

        var tray = Bool(root, "tray", errors);

        var actions = new List<ManifestAction>();
        if (root["actions"] is { } actNode)
        {
            if (actNode is not JsonArray arr || arr.Count > MaxActions)
                Fail("actions", $"actions: una lista de hasta {MaxActions}");
            else
            {
                foreach (var item in arr)
                {
                    var o = item as JsonObject;
                    var aid = o is null ? null : Str(o, "id");
                    var aname = o is null ? null : Name(o["name"]);
                    ManifestCommand? command = null;
                    if (o?["command"] is { } c && (command = Command(c)) is null)
                        Fail("actions", $"actions: el command de «{aid}» no es una lista de argumentos válida");
                    else if (!IsValidId(aid) || aname is null) Fail("actions", "actions: cada una con id válido y name");
                    else if (actions.Any(x => x.Id == aid)) Fail("actions", $"actions: «{aid}» está repetida");
                    else if (command is null && service is null) Fail("actions", $"actions: «{aid}» no tiene command y el plugin no tiene service");
                    else actions.Add(new(aid!, aname, command));
                }
            }
        }

        var events = new List<ManifestEvent>();
        if (root["events"] is { } evNode)
        {
            if (evNode is not JsonArray arr || arr.Count > MaxEvents)
                Fail("events", $"events: una lista de hasta {MaxEvents}");
            else
            {
                foreach (var item in arr)
                {
                    var o = item as JsonObject;
                    var on = o is null ? null : Str(o, "on");
                    var command = o is null ? null : Command(o["command"]);
                    if (on is null || command is null) Fail("events", "events: cada uno con on (un evento) y command");
                    else if (!ApiEventNames.All.TryGetValue(on, out var needs)) Fail("events", $"events: «{on}» no es un evento de la API 1");
                    else if (needs is not null && !permissions.Contains(needs)) Fail("events", $"events: «{on}» necesita el permiso {needs}");
                    else events.Add(new(on, command));
                }
            }
        }

        var pages = new List<ManifestPage>();
        if (root["pages"] is { } pagesNode)
        {
            if (pagesNode is not JsonObject po || po.Count > MaxPages)
                Fail("pages", $"pages: un objeto con hasta {MaxPages} páginas");
            else
            {
                foreach (var (pname, value) in po)
                {
                    var o = value as JsonObject;
                    var path = o is null ? null : Str(o, "path");
                    var pc = o is not null && o["pc"] is JsonValue pcv && pcv.TryGetValue(out bool pcb) && pcb;
                    var phone = o is not null && o["phone"] is JsonValue phv && phv.TryGetValue(out bool phb) && phb;
                    if (!IsValidId(pname)) Fail("pages", $"pages: «{pname}» no vale como nombre");
                    else if (!IsInsideFolder(path) || !path!.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                        Fail("pages", $"pages: la página «{pname}» tiene que ser un .html dentro de la carpeta del plugin");
                    else if (!pc && !phone) Fail("pages", $"pages: la página «{pname}» tiene que ir al PC, al móvil o a los dos");
                    else pages.Add(new(pname, path, pc, phone));
                }
            }
        }
        if ((pages.Count > 0) != permissions.Contains(ApiPermissions.Pages))
            Fail("pages", "pages y el permiso pages van juntos");

        string? icon = null;
        if (root["icon"] is not null)
        {
            icon = Str(root, "icon");
            if (!IsInsideFolder(icon) || !icon!.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                Fail("icon", "icon: un .ico dentro de la carpeta del plugin");
        }

        if (tray && service is null && pages.All(p => p.Name != "panel" || !p.Pc))
            Fail("tray", "tray: hace falta un service o una página panel para el PC");

        if (errors.Count == 0 && !ApiProtocol.SupportedVersions.Contains(api))
            Fail("api_unknown", $"api: esta MyMouse no conoce la versión {api}");

        if (errors.Count > 0) return new(null, errors);
        return new(new PluginManifest(id!, name!, version!, api, minMyMouse, author!, platforms, permissions, service, tray, actions, events, pages, icon), errors);
    }

    /// <summary>
    /// ¿Se puede cargar en esta MyMouse? Null si sí; si no, el porqué: otra plataforma o una MyMouse más vieja que <c>minMyMouse</c>.
    /// Las compilaciones de desarrollo (<c>0.0-dev</c>, <c>0.0-dev.N</c>) no llevan un número de versión real: no se comparan.
    /// </summary>
    public static string? Incompatibility(PluginManifest manifest, string myMouseVersion, string platform = "windows")
    {
        if (!manifest.Platforms.Contains(platform)) return $"Es para {string.Join(", ", manifest.Platforms)}, no para {platform}";
        if (!IsDevBuild(myMouseVersion) && manifest.MinMyMouse is { } min && Version.TryParse(Pad(min), out var needed) && Version.TryParse(Pad(Core(myMouseVersion)), out var have)
            && have < needed)
            return $"Necesita MyMouse {min} o más nueva";
        return null;
    }

    private static bool IsDevBuild(string version) => version == "0.0-dev" || version.StartsWith("0.0-dev.", StringComparison.Ordinal);

    private static string Core(string version)
    {
        var cut = version.IndexOfAny(['-', '+']);
        return cut < 0 ? version : version[..cut];
    }

    private static string Pad(string version) => version.Count(c => c == '.') == 1 ? version + ".0" : version;

    private static ManifestCommand? Command(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count is 0 or > MaxArguments) return null;
        var args = new List<string>();
        foreach (var item in arr)
        {
            if (item is not JsonValue v || !v.TryGetValue(out string? s) || s.Length > 2000) return null;
            args.Add(s);
        }
        var program = args[0];
        // El programa: una ruta dentro de la carpeta del plugin o un nombre del PATH, nunca una ruta absoluta.
        if (program.Length == 0 || !IsInsideFolder(program)) return null;
        return new ManifestCommand(args);
    }

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool Bool(JsonObject o, string key, List<ManifestError> errors)
    {
        if (o[key] is null) return false;
        if (o[key] is JsonValue v && v.TryGetValue(out bool b)) return b;
        errors.Add(new(key, $"{key}: true o false"));
        return false;
    }

    private static LocalizedName? Name(JsonNode? node)
    {
        if (node is not JsonObject o || o.Count == 0) return null;
        var values = new Dictionary<string, string>();
        foreach (var (lang, value) in o)
        {
            if (value is not JsonValue v || !v.TryGetValue(out string? text)) return null;
            text = text.Trim();
            if (text.Length is 0 or > MaxNameLength) return null;
            values[lang] = text;
        }
        return values.ContainsKey("es") || values.ContainsKey("en") ? new LocalizedName(values) : null;
    }
}
