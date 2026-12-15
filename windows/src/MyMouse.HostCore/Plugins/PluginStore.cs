using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyMouse.Plugins;

namespace MyMouse.HostCore.Plugins;

/// <summary>
/// Dónde viven los plugins (docs/spec-v8-plugins-aiverse.md §9): cada uno en <c>%LOCALAPPDATA%\MyMouse\plugins\&lt;id&gt;\</c>, y su
/// configuración y su estado en carpetas aparte, que no se borran al actualizar ni al desinstalar.
/// </summary>
public sealed record PluginPaths(string Root, string ConfigRoot, string StateRoot, string StateFile)
{
    public static PluginPaths ForCurrentUser()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyMouse");
        var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyMouse");
        return new PluginPaths(Path.Combine(local, "plugins"), Path.Combine(roaming, "plugin-config"), Path.Combine(local, "plugin-state"),
            Path.Combine(roaming, "plugins.json"));
    }

    public string Folder(string id) => Path.Combine(Root, id);

    public string Config(string id) => Path.Combine(ConfigRoot, id);

    public string State(string id) => Path.Combine(StateRoot, id);
}

/// <summary>Lo que se recuerda de un plugin: si está activado y qué permisos aceptó el usuario.</summary>
public sealed record PluginSettings(bool Enabled, IReadOnlyList<string> Approved);

/// <summary>
/// <c>plugins.json</c>: <c>{ "plugins": { "&lt;id&gt;": { "enabled": true, "approved": ["notify"] } } }</c>. Un fichero que no existe o
/// no se puede leer es una lista vacía (todo desactivado): así nunca se arranca nada que el usuario no haya aceptado.
/// </summary>
public sealed class PluginSettingsFile(string path)
{
    public Dictionary<string, PluginSettings> Load()
    {
        var result = new Dictionary<string, PluginSettings>(StringComparer.Ordinal);
        if (!File.Exists(path)) return result;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path))?["plugins"] is not JsonObject plugins) return result;
            foreach (var (id, node) in plugins)
            {
                if (node is not JsonObject o || !ManifestReader.IsValidId(id)) continue;
                var enabled = o["enabled"] is JsonValue v && v.TryGetValue(out bool b) && b;
                var approved = o["approved"] is JsonArray arr
                    ? arr.Select(x => x is JsonValue xv && xv.TryGetValue(out string? s) ? s : null).OfType<string>().ToList()
                    : [];
                result[id] = new PluginSettings(enabled, approved);
            }
        }
        catch (JsonException)
        {
        }
        return result;
    }

    public void Save(IReadOnlyDictionary<string, PluginSettings> settings)
    {
        var plugins = new JsonObject();
        foreach (var (id, s) in settings.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            plugins[id] = new JsonObject
            {
                ["enabled"] = s.Enabled,
                ["approved"] = new JsonArray([.. s.Approved.Select(p => (JsonNode)p)]),
            };
        }
        var text = new JsonObject { ["plugins"] = plugins }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text + Environment.NewLine, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Un .zip de plugin ya leído: su manifiesto (o los fallos) y la carpeta de dentro donde está <c>plugin.json</c>.</summary>
public sealed record PluginPackage(string ZipPath, ManifestResult Manifest, string Prefix, int Files, long Bytes)
{
    public const int MaxFiles = 5000;
    public const long MaxBytes = 500L * 1024 * 1024;

    /// <summary>
    /// Lee el .zip sin extraer nada. <c>plugin.json</c> puede ir en la raíz o dentro de una sola carpeta (como lo deja GitHub). Lanza
    /// <see cref="InvalidDataException"/> si no es un .zip de plugin o tiene rutas que se salen de la carpeta.
    /// </summary>
    public static PluginPackage Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = zip.Entries.Where(e => !IsDirectory(e)).ToList();
        if (files.Count > MaxFiles) throw new InvalidDataException($"El .zip tiene más de {MaxFiles} ficheros");
        var bytes = files.Sum(e => e.Length);
        if (bytes > MaxBytes) throw new InvalidDataException($"El .zip ocupa más de {MaxBytes / 1024 / 1024} MB descomprimido");
        foreach (var e in zip.Entries)
        {
            if (!ManifestReader.IsInsideFolder(e.FullName.TrimEnd('/', '\\')))
                throw new InvalidDataException($"El .zip tiene una ruta que no vale: {e.FullName}");
        }

        var manifestEntry = files.FirstOrDefault(e => Normal(e.FullName) == ManifestReader.FileName);
        var prefix = "";
        if (manifestEntry is null)
        {
            var tops = files.Select(e => Normal(e.FullName).Split('/')[0]).Distinct().ToList();
            if (tops.Count == 1)
            {
                prefix = tops[0] + "/";
                manifestEntry = files.FirstOrDefault(e => Normal(e.FullName) == prefix + ManifestReader.FileName);
            }
        }
        if (manifestEntry is null) throw new InvalidDataException("El .zip no tiene plugin.json (ni en la raíz ni en su única carpeta)");
        if (manifestEntry.Length > 256 * 1024) throw new InvalidDataException("plugin.json es demasiado grande");
        using var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8);
        var manifest = ManifestReader.Parse(reader.ReadToEnd());
        return new PluginPackage(zipPath, manifest, prefix, files.Count, bytes);
    }

    /// <summary>Extrae lo que hay bajo <see cref="Prefix"/> en <paramref name="target"/>, que no debe existir.</summary>
    public void ExtractTo(string target)
    {
        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(ZipPath);
        foreach (var e in zip.Entries)
        {
            if (IsDirectory(e)) continue;
            var name = Normal(e.FullName);
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var relative = name[Prefix.Length..];
            if (!ManifestReader.IsInsideFolder(relative)) throw new InvalidDataException($"Ruta que no vale: {e.FullName}");
            var destination = Path.GetFullPath(Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Ruta que no vale: {e.FullName}");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            e.ExtractToFile(destination, overwrite: false);
        }
    }

    private static string Normal(string name) => name.Replace('\\', '/');

    private static bool IsDirectory(ZipArchiveEntry e) => e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
}
