using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyMouse.Plugins;

/// <summary>Un nombre en varios idiomas (<c>{"es": …, "en": …}</c>). Hace falta al menos uno.</summary>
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

/// <summary>Una acción con nombre que se puede asignar a formas, gestos y botones (plugins/PLUGINS.md §2).</summary>
public sealed record PluginAction(string Id, LocalizedName Name);

/// <summary>El manifiesto ya comprobado: <c>plugin.json</c> (plugins/PLUGINS.md §3).</summary>
public sealed record PluginManifest(
    string Id,
    LocalizedName Name,
    string Version,
    int Api,
    string Author,
    string Entry,
    IReadOnlyList<string> Permissions,
    bool Tray,
    bool Toolbox,
    IReadOnlyList<PluginAction> Actions,
    string? PhoneViews)
{
    public bool Has(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);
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
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\d+\.\d+\.\d+$")]
    private static partial Regex VersionPattern();

    /// <summary>¿Vale como id de plugin o de acción? Minúsculas, números y guiones sueltos, hasta 40.</summary>
    public static bool IsValidId(string? id) => id is { Length: > 0 and <= PluginApi.MaxIdLength } && IdPattern().IsMatch(id);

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

        int api = 0;
        if (root["api"] is JsonValue apiValue && apiValue.TryGetValue(out int a) && a >= 1) api = a;
        else Fail("api", "api: un número entero desde 1");

        var author = Str(root, "author")?.Trim();
        if (author is not { Length: > 0 and <= PluginApi.MaxAuthorLength }) Fail("author", "author: de 1 a 60 caracteres");

        var entry = Str(root, "entry");
        if (!IsInsideFolder(entry) || !entry!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            Fail("entry", "entry: un .exe dentro de la carpeta del plugin");

        var permissions = new List<string>();
        if (root["permissions"] is { } permNode)
        {
            if (permNode is JsonArray arr && arr.All(p => p is JsonValue v && v.TryGetValue(out string? _)))
            {
                foreach (var p in arr.Select(p => p!.GetValue<string>()))
                {
                    if (!Permissions.IsKnown(p)) Fail("permissions", $"permissions: «{p}» no existe en la API 1");
                    else if (!permissions.Contains(p)) permissions.Add(p);
                }
            }
            else Fail("permissions", "permissions: una lista de textos");
        }

        var tray = Bool(root, "tray", errors);
        var toolbox = Bool(root, "toolbox", errors);

        var actions = new List<PluginAction>();
        if (root["actions"] is { } actNode)
        {
            if (actNode is not JsonArray arr || arr.Count > PluginApi.MaxActions)
                Fail("actions", $"actions: una lista de hasta {PluginApi.MaxActions}");
            else
                foreach (var item in arr)
                {
                    var aid = item is JsonObject o ? Str(o, "id") : null;
                    var aname = item is JsonObject o2 ? Name(o2["name"]) : null;
                    if (!IsValidId(aid) || aname is null) Fail("actions", "actions: cada una con id válido y name");
                    else if (actions.Any(x => x.Id == aid)) Fail("actions", $"actions: «{aid}» está repetida");
                    else actions.Add(new(aid!, aname));
                }
        }

        string? phoneViews = null;
        if (root["phone"] is { } phoneNode)
        {
            phoneViews = phoneNode is JsonObject po ? Str(po, "views") : null;
            if (!IsInsideFolder(phoneViews) || !phoneViews!.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                Fail("phone", "phone.views: una página .html dentro de la carpeta del plugin");
        }
        if ((phoneViews is not null) != permissions.Contains(Permissions.PhoneViews))
            Fail("phone", "phone.views y el permiso phone.views van juntos");

        if (errors.Count == 0 && !PluginApi.Supported.Contains(api))
            Fail("api_unknown", $"api: esta MyMouse no conoce la versión {api}");

        if (errors.Count > 0) return new(null, errors);
        return new(new PluginManifest(id!, name!, version!, api, author!, entry!, permissions, tray, toolbox, actions, phoneViews), errors);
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
            if (text.Length is 0 or > PluginApi.MaxNameLength) return null;
            values[lang] = text;
        }
        return values.ContainsKey("es") || values.ContainsKey("en") ? new LocalizedName(values) : null;
    }
}
