using System.Text.Json.Nodes;
using MyMouse.Plugins;

namespace MyMouse.Plugins.Tests;

/// <summary>Los vectores de plugins/vectors.json: la parte del contrato que se puede comprobar sin un proceso.</summary>
public class VectorTests
{
    private static readonly JsonObject Vectors = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors.json")))!;

    private static IEnumerable<JsonObject> Section(string name) => Vectors[name]!.AsArray().Select(n => n!.AsObject());

    private static TheoryData<string> Names(string section)
    {
        var data = new TheoryData<string>();
        foreach (var v in Section(section)) data.Add(v["name"]!.GetValue<string>());
        return data;
    }

    private static JsonObject Get(string section, string name) => Section(section).Single(v => v["name"]!.GetValue<string>() == name);

    public static TheoryData<string> Canonical => Names("canonical");
    public static TheoryData<string> Accepted => Names("accepted");
    public static TheoryData<string> Rejected => Names("rejected");
    public static TheoryData<string> Manifests => Names("manifests");

    [Theory, MemberData(nameof(Canonical))]
    public void Canonical_lines_round_trip(string name)
    {
        var line = Get("canonical", name)["line"]!.GetValue<string>();
        var message = PluginCodec.Decode(line);
        Assert.IsNotType<UnknownMessage>(message);
        Assert.Equal(line, PluginCodec.Encode(message));
    }

    [Theory, MemberData(nameof(Accepted))]
    public void Accepted_lines_read_like_their_canonical_form(string name)
    {
        var v = Get("accepted", name);
        var canonical = Get("canonical", v["same_as"]!.GetValue<string>())["line"]!.GetValue<string>();
        Assert.Equal(canonical, PluginCodec.Encode(PluginCodec.Decode(v["line"]!.GetValue<string>())));
    }

    [Theory, MemberData(nameof(Rejected))]
    public void Rejected_lines_give_their_code(string name)
    {
        var v = Get("rejected", name);
        var e = Assert.Throws<PluginProtocolException>(() => PluginCodec.Decode(v["line"]!.GetValue<string>()));
        Assert.Equal(v["code"]!.GetValue<string>(), e.Code);
    }

    [Fact]
    public void Unknown_types_are_kept_to_be_ignored()
    {
        foreach (var v in Section("unknown"))
        {
            var m = Assert.IsType<UnknownMessage>(PluginCodec.Decode(v["line"]!.GetValue<string>()));
            Assert.Equal(v["type"]!.GetValue<string>(), m.RawType);
        }
    }

    [Theory, MemberData(nameof(Manifests))]
    public void Manifests_fail_on_the_listed_fields(string name)
    {
        var v = Get("manifests", name);
        var expected = v["errors"]!.AsArray().Select(e => e!.GetValue<string>()).ToList();
        var result = ManifestReader.Parse(v["manifest"]!.ToJsonString());
        Assert.Equal(expected, result.Errors.Select(e => e.Field).Distinct().ToList());
        Assert.Equal(expected.Count == 0, result.Ok);
    }
}
