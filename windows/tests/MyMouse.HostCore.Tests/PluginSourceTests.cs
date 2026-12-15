using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MyMouse.HostCore.Plugins;

namespace MyMouse.HostCore.Tests;

/// <summary>Un GitHub de mentira: cada URL contesta lo que se le diga; lo demás, 404. Guarda las URL pedidas.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<string> Requests { get; } = [];

    public FakeGitHub Json(string url, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes[url] = () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return this;
    }

    public FakeGitHub Bytes(string url, byte[] bytes)
    {
        _routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        return this;
    }

    public FakeGitHub Status(string url, HttpStatusCode status)
    {
        _routes[url] = () => new HttpResponseMessage(status);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        lock (Requests) Requests.Add(url);
        return Task.FromResult(_routes.TryGetValue(url, out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public GitHubPluginSource Source() => new(new HttpClient(this));

    /// <summary>Un .zip en memoria con estos ficheros (ruta → texto).</summary>
    public static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        }
        return memory.ToArray();
    }

    public static string Release(string tag, params (string Name, long Size)[] assets) => new JsonObject
    {
        ["tag_name"] = tag,
        ["draft"] = false,
        ["assets"] = new JsonArray([.. assets.Select(a => (JsonNode)new JsonObject
        {
            ["name"] = a.Name,
            ["size"] = a.Size,
            ["browser_download_url"] = $"https://github.com/ana/repo/releases/download/{tag}/{a.Name}",
        })]),
    }.ToJsonString();
}

/// <summary>Instalar desde GitHub (docs/spec-v8-plugins-aiverse.md §9): qué se acepta, qué se descarga y de dónde sale el plugin.</summary>
public sealed class PluginSourceTests : IDisposable
{
    internal const string Manifest = """{ "id": "hola", "name": { "es": "Hola" }, "version": "1.0.0", "api": 1, "author": "TheCoop" }""";
    private const string Repo = "https://api.github.com/repos/ana/repo";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mymouse-github-" + Guid.NewGuid().ToString("N"));

    public PluginSourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    [Theory]
    [InlineData("ana/repo", "ana", "repo", null, null)]
    [InlineData("ana/repo@1.2.0", "ana", "repo", null, "1.2.0")]
    [InlineData("DiegoTorresMijarra/MyMouse/plugins/examples/hola", "DiegoTorresMijarra", "MyMouse", "plugins/examples/hola", null)]
    [InlineData("https://github.com/ana/my.repo/hola@v2", "ana", "my.repo", "hola", "v2")]
    [InlineData("github.com/ana/repo.git", "ana", "repo", null, null)]
    [InlineData("ana/repo/", "ana", "repo", null, null)]
    public void GitHub_sources_are_owner_repo_folder_and_version(string text, string owner, string repo, string? folder, string? version)
    {
        Assert.Equal(new GitHubPluginSpec(owner, repo, folder, version), GitHubPluginSpec.TryParse(text));
        Assert.IsType<PluginSource.GitHub>(PluginSource.Parse(text));
    }

    [Theory]
    [InlineData("ana")]
    [InlineData("-ana/repo")]
    [InlineData("ana/..")]
    [InlineData("ana/repo/../otro")]
    [InlineData("ana/repo/c:/x")]
    [InlineData("ana/repo@")]
    [InlineData("ana/repo@../x")]
    [InlineData("ana/re po")]
    [InlineData("https://gitlab.com/ana/repo")]
    [InlineData("dueño/repo")]
    public void Anything_else_is_not_github(string text) => Assert.Null(GitHubPluginSpec.TryParse(text));

    [Fact]
    public void A_full_zip_path_is_a_zip()
    {
        var path = Path.Combine(_dir, "hola.zip");
        Assert.Equal(new PluginSource.Zip(path), PluginSource.Parse(path));
        Assert.Null(PluginSource.Parse("hola.zip"));
    }

    [Fact]
    public void A_repo_zip_is_read_from_its_folder_and_limits_count_only_the_plugin()
    {
        var zip = Path.Combine(_dir, "source.zip");
        var files = new List<(string, string)> { ("ana-repo-1a2b/README.md", "x"), ("ana-repo-1a2b/plugins/hola/plugin.json", Manifest), ("ana-repo-1a2b/plugins/hola/ui/index.html", "<p>") };
        for (var i = 0; i < PluginPackage.MaxFiles + 5; i++) files.Add(($"ana-repo-1a2b/docs/{i}.md", "x"));
        File.WriteAllBytes(zip, FakeGitHub.Zip([.. files]));

        var package = PluginPackage.Read(zip, "plugins/hola");
        Assert.Equal("hola", package.Manifest.Manifest!.Id);
        Assert.Equal("ana-repo-1a2b/plugins/hola/", package.Prefix);
        Assert.Equal(2, package.Files);

        var target = Path.Combine(_dir, "out");
        package.ExtractTo(target);
        Assert.True(File.Exists(Path.Combine(target, "ui", "index.html")));
        Assert.False(File.Exists(Path.Combine(target, "README.md")));

        Assert.Contains("plugins/otro", Assert.Throws<InvalidDataException>(() => PluginPackage.Read(zip, "plugins/otro")).Message);
        // Sin carpeta, el repositorio entero no es un plugin.
        Assert.Throws<InvalidDataException>(() => PluginPackage.Read(zip));
    }

    [Fact]
    public async Task With_a_folder_the_release_zip_named_like_it_is_the_plugin()
    {
        var github = new FakeGitHub()
            .Json($"{Repo}/releases/latest", FakeGitHub.Release("v8.1", ("MyMouse-8.1-win-x64.zip", 1000), ("MyMouse-Plugin-Hola-8.1.zip", 10), ("notas.txt", 1)))
            .Bytes("https://github.com/ana/repo/releases/download/v8.1/MyMouse-Plugin-Hola-8.1.zip", FakeGitHub.Zip(("plugin.json", Manifest)));

        var got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", "plugins/examples/hola", null), _dir, default);
        Assert.Null(got.Folder);
        Assert.Equal("GitHub ana/repo@v8.1 (MyMouse-Plugin-Hola-8.1.zip)", got.Description);
        Assert.Equal("hola", PluginPackage.Read(got.ZipPath).Manifest.Manifest!.Id);
        // El .zip del programa no se descarga.
        Assert.DoesNotContain(github.Requests, r => r.Contains("win-x64", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Prereleases_count_as_the_latest()
    {
        var github = new FakeGitHub()
            .Json($"{Repo}/releases?per_page=5", $"[{{\"tag_name\":\"v2-borrador\",\"draft\":true,\"assets\":[]}}, {FakeGitHub.Release("v1", ("hola-plugin.zip", 10))}]")
            .Bytes("https://github.com/ana/repo/releases/download/v1/hola-plugin.zip", FakeGitHub.Zip(("hola/plugin.json", Manifest)));

        var got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", null, null), _dir, default);
        Assert.Equal("GitHub ana/repo@v1 (hola-plugin.zip)", got.Description);
    }

    [Fact]
    public async Task A_release_zip_that_is_not_a_plugin_is_skipped()
    {
        var github = new FakeGitHub()
            .Json($"{Repo}/releases/tags/1.0.0", FakeGitHub.Release("1.0.0", ("app.zip", 10), ("hola-plugin.zip", 10)))
            .Bytes("https://github.com/ana/repo/releases/download/1.0.0/app.zip", FakeGitHub.Zip(("app.exe", "MZ")))
            .Bytes("https://github.com/ana/repo/releases/download/1.0.0/hola-plugin.zip", FakeGitHub.Zip(("plugin.json", Manifest)));

        var got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", null, "1.0.0"), _dir, default);
        Assert.EndsWith("(hola-plugin.zip)", got.Description);
    }

    [Fact]
    public async Task Without_a_release_it_takes_the_code_of_the_version_or_the_main_branch()
    {
        var source = FakeGitHub.Zip(("ana-repo-abc/hola/plugin.json", Manifest));
        // @1.0 no es una release, pero la etiqueta v1.0 existe.
        var github = new FakeGitHub().Bytes($"{Repo}/zipball/v1.0", source).Bytes($"{Repo}/zipball", source);

        var got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", "hola", "1.0"), _dir, default);
        Assert.Equal("hola", got.Folder);
        Assert.Equal("GitHub ana/repo@v1.0 /hola (código)", got.Description);
        Assert.Equal("hola", PluginPackage.Read(got.ZipPath, got.Folder).Manifest.Manifest!.Id);

        got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", "hola", null), _dir, default);
        Assert.Equal("GitHub ana/repo /hola (código)", got.Description);
    }

    [Fact]
    public async Task A_release_without_the_plugin_uses_the_code_of_its_tag()
    {
        var github = new FakeGitHub()
            .Json($"{Repo}/releases/latest", FakeGitHub.Release("v3", ("app.zip", 10)))
            .Bytes($"{Repo}/zipball/v3", FakeGitHub.Zip(("ana-repo-abc/plugin.json", Manifest)));

        var got = await github.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", "hola", null), _dir, default);
        Assert.Equal("GitHub ana/repo@v3 /hola (código)", got.Description);
        Assert.DoesNotContain(github.Requests, r => r.EndsWith("app.zip", StringComparison.Ordinal)); // con carpeta, app.zip no se llama como ella
    }

    [Fact]
    public async Task What_does_not_exist_or_is_refused_says_why()
    {
        var missing = await Assert.ThrowsAsync<InvalidDataException>(() => new FakeGitHub().Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", null, "9.9"), _dir, default));
        Assert.Contains("9.9", missing.Message);

        var limited = new FakeGitHub().Status($"{Repo}/releases/latest", HttpStatusCode.Forbidden);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => limited.Source().DownloadAsync(new GitHubPluginSpec("ana", "repo", null, null), _dir, default));
        Assert.Contains("límite", ex.Message);
    }

    [Fact]
    public void Only_zips_from_github_are_candidates()
    {
        var release = JsonNode.Parse("""
            { "tag_name": "v1", "assets": [
              { "name": "plugin.zip", "size": 10, "browser_download_url": "https://evil.example/plugin.zip" },
              { "name": "big-plugin.zip", "size": 999999999999, "browser_download_url": "https://github.com/a/b/big-plugin.zip" },
              { "name": "hola-plugin.zip", "size": 10, "browser_download_url": "https://github.com/a/b/hola-plugin.zip" } ] }
            """)!;
        Assert.Equal(["hola-plugin.zip"], GitHubPluginSource.Candidates(release, null).Select(c => c.Name));
    }

    [Fact]
    public async Task The_folder_watcher_reports_changes_with_their_relative_path()
    {
        var changes = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using (FolderWatcher.Start(_dir, changes.Enqueue))
        {
            Directory.CreateDirectory(Path.Combine(_dir, "ui"));
            await Task.Delay(100);
            await File.WriteAllTextAsync(Path.Combine(_dir, "ui", "index.html"), "<p>");
            for (var i = 0; i < 100 && !changes.Contains(Path.Combine("ui", "index.html")); i++) await Task.Delay(50);
        }
        Assert.Contains(Path.Combine("ui", "index.html"), changes);
    }
}
