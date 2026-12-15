using MyMouse.Plugins;

namespace MyMouse.Plugins.Tests;

public class ManifestTests
{
    private const string Aiverse = """
        {"id":"aiverse","name":{"es":"AiVerse","en":"AiVerse"},"version":"1.0.0","api":1,"author":"TheCoop","entry":"AiVerse.exe",
         "permissions":["agents.hooks","files.read:%USERPROFILE%\\.claude","notify","phone.views","notify"],"tray":true,"toolbox":true,
         "actions":[{"id":"open","name":{"es":"Abrir AiVerse","en":"Open AiVerse"}}],"phone":{"views":"phone/index.html"}}
        """;

    [Fact]
    public void Reads_every_field()
    {
        var m = ManifestReader.Parse(Aiverse).Manifest!;
        Assert.Equal("aiverse", m.Id);
        Assert.Equal("1.0.0", m.Version);
        Assert.Equal("AiVerse.exe", m.Entry);
        Assert.True(m.Tray);
        Assert.True(m.Toolbox);
        Assert.Equal(["agents.hooks", @"files.read:%USERPROFILE%\.claude", "notify", "phone.views"], m.Permissions);
        Assert.True(m.Has(Permissions.Notify));
        Assert.Equal("Abrir AiVerse", Assert.Single(m.Actions).Name.For("es"));
        Assert.Equal("phone/index.html", m.PhoneViews);
    }

    [Fact]
    public void Missing_options_default_to_off()
    {
        var m = ManifestReader.Parse("""{"id":"hola","name":{"es":"Hola"},"version":"0.1.0","api":1,"author":"Ana","entry":"Hola.exe"}""").Manifest!;
        Assert.False(m.Tray);
        Assert.False(m.Toolbox);
        Assert.Empty(m.Actions);
        Assert.Empty(m.Permissions);
        Assert.Null(m.PhoneViews);
        Assert.Equal("Hola", m.Name.For("en")); // Sin inglés, el español.
    }

    [Fact]
    public void A_future_api_is_reported_as_needing_a_newer_host()
    {
        var r = ManifestReader.Parse("""{"id":"hola","name":{"en":"Hi"},"version":"0.1.0","api":7,"author":"Ana","entry":"Hola.exe"}""");
        Assert.True(r.NeedsNewerHost);
        Assert.False(r.Ok);
    }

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

    [Theory]
    [InlineData("files.read:C:\\Datos", true)]
    [InlineData("files.write:%APPDATA%\\x", true)]
    [InlineData("files.read:", false)]
    [InlineData("files.read: ", false)]
    [InlineData("network", true)]
    [InlineData("Network", false)]
    public void Known_permissions(string p, bool ok) => Assert.Equal(ok, Permissions.IsKnown(p));

    [Fact]
    public void New_permissions_are_listed_to_ask_again()
    {
        Assert.Equal(["network"], Permissions.Added(["notify"], ["notify", "network"]));
        Assert.Empty(Permissions.Added(["notify", "network"], ["network"]));
    }

    [Fact]
    public void Broken_json_is_one_error() =>
        Assert.Equal("json", Assert.Single(ManifestReader.Parse("{ nope").Errors).Field);
}
