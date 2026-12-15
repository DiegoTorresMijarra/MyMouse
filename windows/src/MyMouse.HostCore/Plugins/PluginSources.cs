using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyMouse.Plugins;

namespace MyMouse.HostCore.Plugins;

/// <summary>
/// De dónde se instala un plugin (docs/spec-v8-plugins-aiverse.md §9): la ruta completa de un <c>.zip</c>, o
/// <c>dueño/repo[/carpeta][@versión]</c> de GitHub (también con <c>https://github.com/</c> delante).
/// </summary>
public abstract record PluginSource
{
    public sealed record Zip(string Path) : PluginSource;

    public sealed record GitHub(GitHubPluginSpec Spec) : PluginSource;

    /// <summary>Lo que sea <paramref name="source"/>, o null si no es ni un .zip con ruta completa ni algo de GitHub.</summary>
    public static PluginSource? Parse(string source)
    {
        var s = source.Trim();
        if (s.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && System.IO.Path.IsPathFullyQualified(s)) return new Zip(s);
        return GitHubPluginSpec.TryParse(s) is { } spec ? new GitHub(spec) : null;
    }
}

/// <summary><c>dueño/repo[/carpeta][@versión]</c>. <see cref="Folder"/> va con <c>/</c>; <see cref="Version"/> es una etiqueta.</summary>
public sealed partial record GitHubPluginSpec(string Owner, string Repo, string? Folder, string? Version)
{
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$")]
    private static partial Regex OwnerPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RepoPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+-]{0,63}$")]
    private static partial Regex VersionPattern();

    public static GitHubPluginSpec? TryParse(string text)
    {
        var s = text.Trim();
        foreach (var prefix in new[] { "https://github.com/", "http://github.com/", "github.com/" })
        {
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                s = s[prefix.Length..];
                break;
            }
        }
        string? version = null;
        var at = s.LastIndexOf('@');
        if (at >= 0)
        {
            version = s[(at + 1)..];
            s = s[..at];
            if (!VersionPattern().IsMatch(version) || version.Contains("..", StringComparison.Ordinal)) return null;
        }
        var parts = s.TrimEnd('/').Split('/');
        if (parts.Length < 2) return null;
        var owner = parts[0];
        var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (!OwnerPattern().IsMatch(owner) || !RepoPattern().IsMatch(repo) || repo is "." or "..") return null;
        string? folder = null;
        if (parts.Length > 2)
        {
            folder = string.Join('/', parts.Skip(2));
            if (!ManifestReader.IsInsideFolder(folder) || folder.Contains('\\')) return null;
        }
        return new GitHubPluginSpec(owner, repo, folder, version);
    }

    public override string ToString() =>
        $"{Owner}/{Repo}{(Folder is null ? "" : "/" + Folder)}{(Version is null ? "" : "@" + Version)}";
}

/// <summary>Un .zip descargado de GitHub: dónde quedó, qué carpeta de dentro es el plugin y de dónde salió (para la vista previa).</summary>
public sealed record GitHubDownload(string ZipPath, string? Folder, string Description);

/// <summary>Lo que enseña la vista previa antes de instalar o enlazar (§9).</summary>
/// <param name="Source">De dónde viene, para leerlo: el nombre del .zip, «GitHub dueño/repo@v1 (fichero.zip)» o la carpeta enlazada.</param>
/// <param name="OldVersion">La versión instalada ahora, si es una actualización.</param>
/// <param name="Linked">Se usa desde su carpeta, sin copiarlo (<c>mymouse plugin link</c>).</param>
public sealed record PluginInstallPreview(PluginManifest Manifest, string Source, string? OldVersion, bool Linked, int Files, long Bytes);

/// <summary>
/// Descarga un plugin de GitHub sin compilar nada (§9): el .zip de la release (la indicada o la última, también si es una
/// prerelease) si trae uno con el plugin y, si no, el código de esa versión (o de la rama principal). La API de GitHub se usa sin
/// cuenta; el <see cref="HttpClient"/> se inyecta para poder probarlo.
/// </summary>
public sealed class GitHubPluginSource(HttpClient http)
{
    public const string Api = "https://api.github.com";
    public const long MaxDownload = 200L * 1024 * 1024;
    public const int MaxAssetTries = 3;

    public static HttpClient CreateClient(string myMouseVersion)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MyMouse", myMouseVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>
    /// Descarga a <paramref name="folder"/> (que debe existir) y devuelve el .zip listo para <see cref="PluginPackage.Read"/>. Lanza
    /// <see cref="InvalidDataException"/> si no se encuentra el plugin, y <see cref="HttpRequestException"/> si GitHub falla.
    /// </summary>
    public async Task<GitHubDownload> DownloadAsync(GitHubPluginSpec spec, string folder, CancellationToken ct)
    {
        var repo = $"{Api}/repos/{spec.Owner}/{spec.Repo}";
        var release = spec.Version is { } v
            ? await GetJsonAsync($"{repo}/releases/tags/{Uri.EscapeDataString(v)}", ct).ConfigureAwait(false)
              ?? (v.StartsWith('v') ? null : await GetJsonAsync($"{repo}/releases/tags/v{Uri.EscapeDataString(v)}", ct).ConfigureAwait(false))
            : await LatestReleaseAsync(repo, ct).ConfigureAwait(false);
        var tag = release?["tag_name"]?.GetValue<string>();

        if (release is not null)
        {
            var i = 0;
            foreach (var (name, url, _) in Candidates(release, spec.Folder))
            {
                var zip = Path.Combine(folder, $"asset-{i++}.zip");
                await DownloadFileAsync(url, zip, ct).ConfigureAwait(false);
                try
                {
                    if (PluginPackage.Read(zip).Manifest.Manifest is not null)
                        return new GitHubDownload(zip, null, $"GitHub {spec.Owner}/{spec.Repo}@{tag} ({name})");
                }
                catch (InvalidDataException)
                {
                    // No es el .zip de un plugin (el del programa, por ejemplo): se prueba el siguiente.
                }
                File.Delete(zip);
            }
        }

        // Sin release con el plugin: el código de esa versión, de la etiqueta de la release o de la rama principal.
        var source = Path.Combine(folder, "source.zip");
        string[] refs = tag is not null ? [tag]
            : spec.Version is not { } version ? [""]
            : version.StartsWith('v') ? [version] : [version, "v" + version];
        foreach (var r in refs)
        {
            var url = r.Length == 0 ? $"{repo}/zipball" : $"{repo}/zipball/{Uri.EscapeDataString(r)}";
            if (await DownloadFileAsync(url, source, ct, notFoundIsNull: true).ConfigureAwait(false))
            {
                var what = r.Length == 0 ? "" : "@" + r;
                return new GitHubDownload(source, spec.Folder, $"GitHub {spec.Owner}/{spec.Repo}{what}{(spec.Folder is null ? "" : " /" + spec.Folder)} (código)");
            }
        }
        throw new InvalidDataException(spec.Version is null
            ? $"No se encontró {spec.Owner}/{spec.Repo} en GitHub"
            : $"No se encontró la versión {spec.Version} de {spec.Owner}/{spec.Repo} en GitHub");
    }

    /// <summary>
    /// Los .zip de la release que pueden ser el plugin, en orden. Con carpeta, solo los que llevan su nombre (p. ej.
    /// <c>MyMouse-Plugin-Hola-8.1.zip</c> para <c>plugins/examples/hola</c>); sin ella, primero los que dicen «plugin».
    /// </summary>
    public static IEnumerable<(string Name, string Url, long Size)> Candidates(JsonNode release, string? folder)
    {
        var assets = (release["assets"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(a => (Name: (string?)a["name"] ?? "", Url: (string?)a["browser_download_url"] ?? "", Size: a["size"]?.GetValue<long>() ?? 0))
            .Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && IsTrusted(a.Url) && a.Size <= MaxDownload)
            .ToList();
        if (folder is not null)
        {
            var last = Simple(folder.Split('/')[^1]);
            return assets.Where(a => Simple(a.Name).Contains(last, StringComparison.Ordinal)).Take(MaxAssetTries);
        }
        return assets.OrderBy(a => a.Name.Contains("plugin", StringComparison.OrdinalIgnoreCase) ? 0 : 1).Take(MaxAssetTries);
    }

    private static string Simple(string s) => new([.. s.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>Solo se descarga de GitHub por HTTPS (las redirecciones a sus servidores de ficheros las sigue el cliente).</summary>
    public static bool IsTrusted(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>La última release, aunque sea una prerelease (<c>releases/latest</c> no las da): la primera que no es un borrador.</summary>
    private async Task<JsonNode?> LatestReleaseAsync(string repo, CancellationToken ct)
    {
        if (await GetJsonAsync($"{repo}/releases/latest", ct).ConfigureAwait(false) is { } latest) return latest;
        var list = await GetJsonAsync($"{repo}/releases?per_page=5", ct).ConfigureAwait(false) as JsonArray;
        return list?.OfType<JsonObject>().FirstOrDefault(r => r["draft"]?.GetValue<bool>() != true);
    }

    private async Task<JsonNode?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        Check(response);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"GitHub respondió algo que no se entiende: {ex.Message}");
        }
    }

    private async Task<bool> DownloadFileAsync(string url, string file, CancellationToken ct, bool notFoundIsNull = false)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound) return false;
        Check(response);
        if (response.Content.Headers.ContentLength > MaxDownload) throw new InvalidDataException($"La descarga pesa más de {MaxDownload / 1024 / 1024} MB");
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            done += read;
            if (done > MaxDownload) throw new InvalidDataException($"La descarga pesa más de {MaxDownload / 1024 / 1024} MB");
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        return true;
    }

    private static void Check(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("GitHub no deja hacer más peticiones ahora (límite sin cuenta): prueba dentro de un rato", null, response.StatusCode);
        throw new HttpRequestException($"GitHub respondió {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
    }
}

/// <summary>Vigila una carpeta y sus subcarpetas con <see cref="FileSystemWatcher"/> y avisa con la ruta relativa de lo que cambió.</summary>
public static class FolderWatcher
{
    public static IDisposable Start(string folder, Action<string> changed)
    {
        var watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        void On(string path) => changed(Path.GetRelativePath(folder, path));
        watcher.Changed += (_, e) => On(e.FullPath);
        watcher.Created += (_, e) => On(e.FullPath);
        watcher.Deleted += (_, e) => On(e.FullPath);
        watcher.Renamed += (_, e) => On(e.FullPath);
        watcher.Error += (_, _) => changed(ManifestReader.FileName); // se perdieron avisos: mejor recargar
        watcher.EnableRaisingEvents = true;
        return watcher;
    }
}
