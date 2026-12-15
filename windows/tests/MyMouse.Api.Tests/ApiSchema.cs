using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace MyMouse.Api.Tests;

/// <summary>El esquema de api/mymouse-api.schema.json, para validar mensajes contra sus definiciones.</summary>
internal static class ApiSchema
{
    public static readonly string Directory = Path.Combine(AppContext.BaseDirectory, "api");

    public static readonly JsonObject Root =
        JsonNode.Parse(File.ReadAllText(Path.Combine(Directory, "mymouse-api.schema.json")))!.AsObject();

    private static readonly BuildOptions Options = new() { SchemaRegistry = new SchemaRegistry() };

    private static readonly Lazy<JsonSchema> Main = new(() =>
        JsonSchema.FromText(Root.ToJsonString(), Options));

    private static readonly Dictionary<string, JsonSchema> Refs = [];
    private static readonly Lock Gate = new();

    public static JsonObject Methods => Root["x-methods"]!.AsObject();

    public static JsonObject Events => Root["x-events"]!.AsObject();

    /// <summary>Errores de <paramref name="instance"/> contra <c>$defs/<paramref name="def"/></c> (vacío si es válido).</summary>
    public static IReadOnlyList<string> Check(string def, JsonNode? instance)
    {
        JsonSchema schema;
        lock (Gate)
        {
            _ = Main.Value;
            if (!Refs.TryGetValue(def, out schema!))
            {
                Assert.True(Root["$defs"]!.AsObject().ContainsKey(def), $"El esquema no tiene $defs/{def}");
                schema = JsonSchema.FromText($$"""{"$ref":"urn:mymouse:api:1#/$defs/{{def.Replace("~", "~0").Replace("/", "~1")}}"}""", Options);
                Refs[def] = schema;
            }
        }
        using var doc = JsonDocument.Parse(instance?.ToJsonString() ?? "null");
        var results = schema.Evaluate(doc.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (results.IsValid) return [];
        var errors = new List<string>();
        Collect(results, errors);
        return errors.Count == 0 ? ["no válido"] : errors;
    }

    public static void AssertValid(string def, JsonNode? instance, string what)
    {
        var errors = Check(def, instance);
        Assert.True(errors.Count == 0, $"{what} no cumple $defs/{def}: {string.Join("; ", errors)}\n{instance?.ToJsonString()}");
    }

    /// <summary>El nombre de la definición a la que apunta <c>{"$ref": "#/$defs/x"}</c>.</summary>
    public static string DefOf(JsonNode? reference)
    {
        var text = (string)reference!["$ref"]!;
        const string prefix = "#/$defs/";
        Assert.StartsWith(prefix, text);
        return text[prefix.Length..];
    }

    private static void Collect(EvaluationResults r, List<string> errors)
    {
        if (r.Errors is not null)
            foreach (var (keyword, message) in r.Errors)
                errors.Add($"{r.InstanceLocation} {keyword}: {message}");
        if (r.Details is null) return;
        foreach (var d in r.Details) Collect(d, errors);
    }
}
