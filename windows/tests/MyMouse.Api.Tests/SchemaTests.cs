using System.Reflection;
using System.Text.Json.Nodes;

namespace MyMouse.Api.Tests;

/// <summary>El esquema y el código dicen lo mismo: métodos, eventos, permisos y códigos de error.</summary>
public sealed class SchemaTests
{
    [Fact]
    public void The_schema_validates_for_real()
    {
        Assert.Empty(ApiSchema.Check("ping.result", "pong"));
        Assert.NotEmpty(ApiSchema.Check("ping.result", "pang"));
        Assert.NotEmpty(ApiSchema.Check("Theme", new JsonObject()));
        Assert.NotEmpty(ApiSchema.Check("input.scroll.params", new JsonObject()));
        Assert.Empty(ApiSchema.Check("input.scroll.params", new JsonObject { ["h"] = 2 }));
        Assert.NotEmpty(ApiSchema.Check("Permission", "inventado"));
        Assert.Empty(ApiSchema.Check("Permission", @"files.read:%USERPROFILE%\.claude"));
    }

    [Fact]
    public void The_embedded_schema_is_the_file()
    {
        var file = File.ReadAllText(Path.Combine(ApiSchema.Directory, "mymouse-api.schema.json"));
        Assert.Equal(file.ReplaceLineEndings(), ApiSchemaText.Read().ReplaceLineEndings());
    }

    [Fact]
    public void Every_method_has_its_params_and_result_definitions()
    {
        foreach (var (name, spec) in ApiSchema.Methods)
        {
            ApiSchema.Check(ApiSchema.DefOf(spec!["params"]), new JsonObject()); // falla si la definición no existe
            Assert.NotNull(ApiSchema.Root["$defs"]![ApiSchema.DefOf(spec["result"])]);
            foreach (var e in spec["errors"]!.AsArray())
                Assert.Empty(ApiSchema.Check("ErrorCode", e!.DeepClone()));
            Assert.Equal(ApiProtocol.Version, (int)ApiSchema.Root["x-api"]!);
            _ = name;
        }
    }

    [Fact]
    public async Task Every_method_in_the_schema_exists_and_nothing_else()
    {
        var session = await OpenUserSessionAsync();
        foreach (var (name, _) in ApiSchema.Methods)
        {
            if (name == "initialize") continue;
            var reply = JsonNode.Parse((await session.HandleAsync(RpcCodec.Request(1, name, new JsonObject())))!)!;
            Assert.NotEqual(RpcErrorCodes.MethodNotFound, (int?)reply["error"]?["code"]);
        }
        var unknown = JsonNode.Parse((await session.HandleAsync(RpcCodec.Request(1, "page.nada", null)))!)!;
        Assert.Equal(RpcErrorCodes.MethodNotFound, (int)unknown["error"]!["code"]!);
    }

    [Fact]
    public void The_events_are_the_same()
    {
        Assert.Equal(ApiEventNames.All.Keys.Order(), ApiSchema.Events.Select(e => e.Key).Order());
        foreach (var (name, permission) in ApiEventNames.All)
            Assert.Equal(permission, (string?)ApiSchema.Events[name]!["permission"]);
        var enumNames = ApiSchema.Root["$defs"]!["EventName"]!["enum"]!.AsArray().Select(x => (string)x!).Order();
        Assert.Equal(ApiEventNames.All.Keys.Order(), enumNames);
    }

    [Fact]
    public void The_error_codes_are_the_same()
    {
        var inCode = typeof(ApiErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetValue(null)!).Order();
        var inSchema = ApiSchema.Root["$defs"]!["ErrorCode"]!["enum"]!.AsArray().Select(x => (string)x!).Order();
        Assert.Equal(inCode, inSchema);
        var described = ApiSchema.Root["x-errors"]!["mymouse"]!["data.code"]!.AsObject().Select(x => x.Key).Order();
        Assert.Equal(inCode, described);
    }

    [Fact]
    public void The_permissions_are_the_same()
    {
        var inSchema = ApiSchema.Root["$defs"]!["Permission"]!["anyOf"]![0]!["enum"]!.AsArray().Select(x => (string)x!).ToHashSet();
        Assert.Subset(inSchema, ApiPermissions.Enforced.ToHashSet());
        Assert.Equal(ApiPermissions.Enforced.Order(), inSchema.Where(p => !ApiPermissions.IsInformative(p)).Order());
        foreach (var p in inSchema) Assert.True(ApiPermissions.IsKnown(p), p);
    }

    internal static async Task<ApiSession> OpenUserSessionAsync(IMyMouseBackend? backend = null)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", "fixture.json")))!.AsObject();
        var fixtureBackend = new FixtureBackend(fixture);
        var host = new ApiHost(backend ?? fixtureBackend, new ApiEventHub(), new ApiTokens(), new AppApprovals(null),
            new FakeApprover(fixtureBackend, false)) { IsUserCli = _ => true, Plugins = new FixturePlugins(fixture, fixtureBackend) };
        var session = new ApiSession(host, new LineChannel(new MemoryStream()), new ClientProcess(1, "mymouse.exe"));
        var init = new JsonObject
        {
            ["api"] = 1,
            ["client"] = new JsonObject { ["name"] = "test" },
            ["permissions"] = new JsonArray("notify", "actions", "input", "events", "plugins.manage"),
        };
        var reply = JsonNode.Parse((await session.HandleAsync(RpcCodec.Request(0, "initialize", init)))!)!;
        Assert.NotNull(reply["result"]);
        Assert.Null(await session.HandleAsync(RpcCodec.Notification("initialized", null)));
        return session;
    }
}
