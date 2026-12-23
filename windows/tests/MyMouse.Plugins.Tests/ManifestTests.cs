using MyMouse.Plugins;

namespace MyMouse.Plugins.Tests;

/// <summary>El manifiesto <c>plugin.json</c> (docs/spec-v8-plugins-aiverse.md §7.2).</summary>
public class ManifestTests
{
    /// <summary>El ejemplo de la spec, tal cual.</summary>
    private const string Aiverse = """
        {
          "id": "aiverse",
          "name": { "es": "AiVerse", "en": "AiVerse" },
          "version": "1.0.0",
          "api": 1,
          "minMyMouse": "8.1",
          "author": "TheCoop",
          "platforms": ["windows"],
          "permissions": ["notify", "toolbox", "pages", "agents.hooks", "files.read:%USERPROFILE%\\.claude"],
          "service": { "command": ["AiVerse.exe"] },
          "tray": true,
          "actions": [
            { "id": "open", "name": { "es": "Abrir AiVerse", "en": "Open AiVerse" } },
            { "id": "export", "name": { "es": "Exportar consumo", "en": "Export usage" }, "command": ["AiVerse.exe", "--export"] }
          ],
          "events": [{ "on": "phone.connected", "command": ["AiVerse.exe", "--refresh"] }],
          "pages": {
            "panel": { "path": "ui/index.html", "pc": true, "phone": true },
            "settings": { "path": "ui/settings.html", "pc": true }
          }
        }
        """;

    private const string Minimal = """{"id":"hola","name":{"es":"Hola"},"version":"0.1.0","api":1,"author":"Ana","actions":[{"id":"saludar","name":{"es":"Saludar"},"command":["mymouse","notify","Hola"]}]}""";

    [Fact]
    public void Reads_the_example_of_the_spec()
    {
        var r = ManifestReader.Parse(Aiverse);
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Message)));
        var m = r.Manifest!;
        Assert.Equal("aiverse", m.Id);
        Assert.Equal("1.0.0", m.Version);
        Assert.Equal("8.1", m.MinMyMouse);
        Assert.Equal(["windows"], m.Platforms);
        Assert.Equal(["AiVerse.exe"], m.Service!.Arguments);
        Assert.True(m.Tray);
        Assert.True(m.Has("pages"));
        Assert.Equal(2, m.Actions.Count);
        Assert.Null(m.Actions[0].Command);
        Assert.Equal(["AiVerse.exe", "--export"], m.Actions[1].Command!.Arguments);
        Assert.Equal("Export usage", m.Actions[1].Name.For("en"));
        var e = Assert.Single(m.Events);
        Assert.Equal("phone.connected", e.On);
        Assert.Equal(new ManifestPage("panel", "ui/index.html", true, true), m.Page("panel"));
        Assert.Equal(new ManifestPage("settings", "ui/settings.html", true, false), m.Page("settings"));
    }

    [Fact]
    public void Missing_options_default_to_off()
    {
        var m = ManifestReader.Parse(Minimal).Manifest!;
        Assert.False(m.Tray);
        Assert.Null(m.Service);
        Assert.Null(m.MinMyMouse);
        Assert.Equal(["windows"], m.Platforms);
        Assert.Empty(m.Permissions);
        Assert.Empty(m.Events);
        Assert.Empty(m.Pages);
        Assert.Equal("Hola", m.Name.For("en")); // Sin inglés, el español.
    }

    [Fact]
    public void A_future_api_is_reported_as_needing_a_newer_host()
    {
        var r = ManifestReader.Parse(Minimal.Replace("\"api\":1", "\"api\":7"));
        Assert.True(r.NeedsNewerHost);
        Assert.False(r.Ok);
    }

    [Theory]
    [InlineData("8.1", "8.1.0", null)]
    [InlineData("8.1", "8.0.0", "Necesita MyMouse 8.1 o más nueva")]
    [InlineData("8.1.2", "8.1.1", "Necesita MyMouse 8.1.2 o más nueva")]
    [InlineData("8.1", "8.2.0-beta", null)]
    [InlineData("9.0", "10.0.0", null)]
    [InlineData("8.2", "0.0-dev", null)]
    [InlineData("8.2", "0.0-dev.149", null)]
    [InlineData("8.2", "8.1.0-dev.3", "Necesita MyMouse 8.2 o más nueva")]
    public void MinMyMouse_is_compared_as_a_version(string min, string have, string? why)
    {
        var m = ManifestReader.Parse(Minimal.Replace("\"api\":1", $"\"api\":1,\"minMyMouse\":\"{min}\"")).Manifest!;
        Assert.Equal(why, ManifestReader.Incompatibility(m, have));
    }

    [Fact]
    public void A_plugin_for_other_platforms_does_not_load_here()
    {
        var m = ManifestReader.Parse(Minimal.Replace("\"api\":1", "\"api\":1,\"platforms\":[\"macos\",\"linux\"]")).Manifest!;
        Assert.Equal("Es para macos, linux, no para windows", ManifestReader.Incompatibility(m, "8.1.0"));
    }

    [Theory]
    [InlineData("\"service\":{\"command\":[\"C:\\\\Tools\\\\x.exe\"]}", "service")]
    [InlineData("\"service\":{\"command\":[]}", "service")]
    [InlineData("\"service\":{\"command\":[\"../x.exe\"]}", "service")]
    [InlineData("\"service\":[\"x.exe\"]", "service")]
    [InlineData("\"permissions\":[\"plugins.manage\"]", "permissions")]
    [InlineData("\"permissions\":[\"phone.views\"]", "permissions")]
    [InlineData("\"tray\":true", "tray")]
    [InlineData("\"tray\":\"sí\"", "tray")]
    [InlineData("\"platforms\":[\"android\"]", "platforms")]
    [InlineData("\"platforms\":[]", "platforms")]
    [InlineData("\"minMyMouse\":\"pronto\"", "minMyMouse")]
    [InlineData("\"events\":[{\"on\":\"shape.recognized\",\"command\":[\"x.exe\"]}]", "events")]
    [InlineData("\"events\":[{\"on\":\"algo.raro\",\"command\":[\"x.exe\"]}]", "events")]
    [InlineData("\"events\":[{\"on\":\"phone.connected\"}]", "events")]
    [InlineData("\"pages\":{\"panel\":{\"path\":\"ui/index.html\",\"pc\":true}}", "pages")]
    [InlineData("\"permissions\":[\"pages\"],\"pages\":{\"panel\":{\"path\":\"ui/index.html\"}}", "pages")]
    [InlineData("\"permissions\":[\"pages\"],\"pages\":{\"panel\":{\"path\":\"../index.html\",\"pc\":true}}", "pages")]
    [InlineData("\"permissions\":[\"pages\"],\"pages\":{\"Panel\":{\"path\":\"ui/index.html\",\"pc\":true}}", "pages")]
    [InlineData("\"permissions\":[\"pages\"]", "pages")]
    [InlineData("\"icon\":\"../x.ico\"", "icon")]
    [InlineData("\"icon\":\"ui/x.png\"", "icon")]
    public void Wrong_fields_are_reported(string extra, string field)
    {
        var r = ManifestReader.Parse(Minimal.Replace("\"api\":1", "\"api\":1," + extra));
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Field == field);
    }

    [Fact]
    public void An_action_without_command_needs_a_service()
    {
        var r = ManifestReader.Parse(Minimal.Replace(",\"command\":[\"mymouse\",\"notify\",\"Hola\"]", ""));
        Assert.Contains(r.Errors, e => e.Field == "actions" && e.Message.Contains("service"));
        Assert.True(ManifestReader.Parse(Minimal.Replace(",\"command\":[\"mymouse\",\"notify\",\"Hola\"]", "")
            .Replace("\"api\":1", "\"api\":1,\"service\":{\"command\":[\"Hola.exe\"]}")).Ok);
    }

    [Fact]
    public void Events_that_need_a_permission_load_with_it()
    {
        var r = ManifestReader.Parse(Minimal.Replace("\"api\":1",
            "\"api\":1,\"permissions\":[\"events\"],\"events\":[{\"on\":\"shape.recognized\",\"command\":[\"node\",\"hook.js\"]}]"));
        Assert.True(r.Ok);
        Assert.Equal("node", r.Manifest!.Events[0].Command.Program);
    }

    [Fact]
    public void A_tray_entry_with_a_pc_panel_page_needs_no_service() =>
        Assert.True(ManifestReader.Parse(Minimal.Replace("\"api\":1",
            "\"api\":1,\"tray\":true,\"permissions\":[\"pages\"],\"pages\":{\"panel\":{\"path\":\"ui/index.html\",\"pc\":true}}")).Ok);

    [Fact]
    public void Repeated_actions_are_an_error() =>
        Assert.Contains(ManifestReader.Parse(Minimal.Replace("]}]}", "]},{\"id\":\"saludar\",\"name\":{\"es\":\"Otra\"},\"command\":[\"x.exe\"]}]}")).Errors,
            e => e.Message.Contains("repetida"));

    [Theory]
    [InlineData("Hola.exe", true)]
    [InlineData("bin/Hola.exe", true)]
    [InlineData(@"bin\Hola.exe", true)]
    [InlineData("../Hola.exe", false)]
    [InlineData(@"bin\..\..\Hola.exe", false)]
    [InlineData("/Hola.exe", false)]
    [InlineData(@"\\server\share\Hola.exe", false)]
    [InlineData("C:Hola.exe", false)]
    [InlineData("bin//Hola.exe", false)]
    [InlineData("./Hola.exe", false)]
    [InlineData(" Hola.exe", false)]
    [InlineData("", false)]
    public void Paths_must_stay_inside_the_folder(string path, bool ok) => Assert.Equal(ok, ManifestReader.IsInsideFolder(path));

    [Fact]
    public void New_permissions_are_listed_to_ask_again()
    {
        Assert.Equal(["network"], PluginManifest.Added(["notify"], ["notify", "network"]));
        Assert.Empty(PluginManifest.Added(["notify", "network"], ["network"]));
    }

    [Fact]
    public void Broken_json_is_one_error() =>
        Assert.Equal("json", Assert.Single(ManifestReader.Parse("{ nope").Errors).Field);

    [Fact]
    public void The_example_plugin_Hola_is_valid()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "plugins", "examples", "hola", "plugin.json")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("No se encuentra plugins/examples/hola");
        var r = ManifestReader.Parse(File.ReadAllText(Path.Combine(dir, "plugins", "examples", "hola", "plugin.json")));
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void El_ejemplo_Hola_es_valido_y_compatible_con_la_8_1()
    {
        var result = ManifestReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "hola", "plugin.json")));
        Assert.True(result.Ok, string.Join("; ", result.Errors));
        var hola = result.Manifest!;
        Assert.Equal("hola", hola.Id);
        Assert.Null(ManifestReader.Incompatibility(hola, "8.1.0"));
        Assert.Equal(["saludar", "contar"], hola.Actions.Select(a => a.Id));
    }
}
