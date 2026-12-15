using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Plugins;

namespace MyMouse.HostCore.Tests;

/// <summary>Las ventanas de las páginas, sin WebView2: apunta lo que se abre, lo que se manda y lo que se cierra.</summary>
internal sealed class FakePages : IPluginPages
{
    public List<PluginPageRequest> Opened { get; } = [];
    public List<(string Plugin, string? Page, string Topic, string Data)> Posted { get; } = [];
    public List<string> Closed { get; } = [];

    public void Open(PluginPageRequest page) => Opened.Add(page);

    public int Post(string pluginId, string? page, string topic, JsonNode? data)
    {
        Posted.Add((pluginId, page, topic, RpcCodec.Compact(data)));
        return Opened.Count(p => p.PluginId == pluginId && (page is null || p.Page == page));
    }

    public void CloseAll(string pluginId) => Closed.Add(pluginId);
}

/// <summary>Las páginas HTML de los plugins en el PC (docs/spec-v8-plugins-aiverse.md §8): lo que no depende de WebView2.</summary>
public sealed class PluginPageContentTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mymouse-page-" + Guid.NewGuid().ToString("N"), "hola");

    public PluginPageContentTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "ui", "img"));
        File.WriteAllText(Path.Combine(_folder, "ui", "index.html"), "<p>hola</p>");
        File.WriteAllText(Path.Combine(_folder, "ui", "img", "logo de hola.png"), "png");
        File.WriteAllText(Path.Combine(_folder, ".secreto"), "x");
        File.WriteAllText(Path.Combine(_folder, "..", "fuera.html"), "x");
    }

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_folder)!, recursive: true);

    [Fact]
    public void The_origin_is_per_plugin_and_never_leaves_the_pc()
    {
        Assert.Equal("https://hola.plugin.mymouse/", PluginPageContent.Origin("hola"));
        var page = new PluginPageRequest("hola", "Hola", "panel", _folder, "ui/img/logo de hola.png");
        Assert.Equal("https://hola.plugin.mymouse/ui/img/logo%20de%20hola.png", page.StartUri);
        Assert.True(PluginPageContent.IsOwn("hola", "https://hola.plugin.mymouse/ui/index.html?x=1#y"));
        Assert.True(PluginPageContent.IsOwn("hola", "https://HOLA.plugin.mymouse/"));
        Assert.False(PluginPageContent.IsOwn("hola", "https://reloj.plugin.mymouse/ui/index.html"));
        Assert.False(PluginPageContent.IsOwn("hola", "http://hola.plugin.mymouse/ui/index.html"));
        Assert.False(PluginPageContent.IsOwn("hola", "https://hola.plugin.mymouse:8443/ui/index.html"));
        Assert.False(PluginPageContent.IsOwn("hola", "https://hola.plugin.mymouse.evil.com/"));
        Assert.False(PluginPageContent.IsOwn("hola", "https://example.com/"));
        Assert.False(PluginPageContent.IsOwn("hola", null));
    }

    [Fact]
    public void Files_are_served_only_from_the_plugin_folder()
    {
        string? Resolve(string uri) => PluginPageContent.Resolve("hola", _folder, uri);
        Assert.Equal(Path.Combine(_folder, "ui", "index.html"), Resolve("https://hola.plugin.mymouse/ui/index.html?v=2"));
        Assert.Equal(Path.Combine(_folder, "ui", "img", "logo de hola.png"), Resolve("https://hola.plugin.mymouse/ui/img/logo%20de%20hola.png"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/ui/nada.html"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/.secreto"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/ui/%2e%2e/%2e%2e/fuera.html"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/ui/..%2F..%2Ffuera.html"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/ui%5C..%5C..%5Cfuera.html"));
        Assert.Null(Resolve("https://hola.plugin.mymouse/C:%2FWindows%2Fwin.ini"));
        Assert.Null(Resolve("https://reloj.plugin.mymouse/ui/index.html"));
    }

    [Fact]
    public void Every_file_carries_the_content_policy()
    {
        Assert.Equal("text/html; charset=utf-8", PluginPageContent.ContentType("ui/index.HTML"));
        Assert.Equal("text/javascript; charset=utf-8", PluginPageContent.ContentType("app.js"));
        Assert.Equal("image/svg+xml", PluginPageContent.ContentType("logo.svg"));
        Assert.Equal("application/octet-stream", PluginPageContent.ContentType("datos.bin"));
        var headers = PluginPageContent.Headers("ui/index.html").Split("\r\n");
        Assert.Contains("Content-Type: text/html; charset=utf-8", headers);
        Assert.Contains("X-Content-Type-Options: nosniff", headers);
        var csp = Assert.Single(headers, h => h.StartsWith("Content-Security-Policy: ", StringComparison.Ordinal));
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("script-src 'self' 'unsafe-inline';", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.Contains("frame-src 'none'", csp);
        Assert.DoesNotContain("http", csp);
        Assert.DoesNotContain("*", csp);
    }

    [Theory]
    [InlineData("""{"topic":"plus","data":{"n":1}}""", "plus", """{"n":1}""")]
    [InlineData("""{"topic":"ready","data":null}""", "ready", "null")]
    [InlineData("""{"topic":"ready"}""", "ready", "null")]
    public void A_page_message_has_a_topic_and_optional_data(string json, string topic, string data)
    {
        var m = PluginPageContent.ParseMessage(json)!;
        Assert.Equal(topic, m.Topic);
        Assert.Equal(data, RpcCodec.Compact(m.Data));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nada")]
    [InlineData("\"plus\"")]
    [InlineData("""{"data":1}""")]
    [InlineData("""{"topic":""}""")]
    [InlineData("""{"topic":5}""")]
    public void A_wrong_page_message_is_ignored(string? json) => Assert.Null(PluginPageContent.ParseMessage(json));

    [Fact]
    public void Page_messages_have_limits()
    {
        Assert.Null(PluginPageContent.ParseMessage($$"""{"topic":"{{new string('t', ApiProtocol.MaxTopicLength + 1)}}"}"""));
        Assert.Null(PluginPageContent.ParseMessage($$"""{"topic":"x","data":"{{new string('d', PluginPageContent.MaxMessageBytes)}}"}"""));
    }

    [Fact]
    public void The_bridge_script_carries_the_theme_lang_and_page_safely()
    {
        var theme = new ApiTheme("universe", ["#0B0D2E", "#1B1446"], "#22233F", "#7C8CFF", "#F4F5FA", "#B9BDD0", true);
        var script = PluginPageContent.BridgeScript(new PluginPageRequest("hola", "</script><b>", "panel", _folder, "ui/index.html"), theme, "es");
        Assert.Contains("\"plugin\":\"hola\"", script);
        Assert.Contains("\"page\":\"panel\"", script);
        Assert.Contains("\"accent\":\"#7C8CFF\"", script);
        Assert.Contains("\"lang\":\"es\"", script);
        Assert.Contains("themechange", script);
        Assert.Contains("--mm-accent", script);
        Assert.DoesNotContain("__INIT__", script);
        Assert.DoesNotContain("</script>", script); // el nombre del plugin no va en el script
    }

    [Fact]
    public void Messages_to_the_page_say_what_they_are()
    {
        Assert.Equal("""{"type":"message","topic":"count","data":3}""", PluginPageContent.MessageJson("count", 3));
        Assert.Equal("""{"type":"message","topic":"count","data":null}""", PluginPageContent.MessageJson("count", null));
        Assert.Equal("""{"type":"lang","lang":"en"}""", PluginPageContent.LangJson("en"));
        var theme = new ApiTheme("claro", ["#FFFFFF"], "#EEEEEE", "#3355FF", "#111111", "#666666", false);
        Assert.StartsWith("""{"type":"theme","theme":{"id":"claro",""", PluginPageContent.ThemeJson(theme));
    }
}
