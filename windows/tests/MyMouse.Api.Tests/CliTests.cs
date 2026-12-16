using System.Globalization;
using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.Cli;

namespace MyMouse.Api.Tests;

/// <summary>
/// El CLI <c>mymouse</c> (docs/spec-v8-plugins-aiverse.md §4) contra la MyMouse de prueba de los vectores, por una tubería de verdad.
/// Se conecta como el CLI del usuario, así que tiene todos los permisos que pide.
/// </summary>
public sealed class CliTests : IAsyncLifetime
{
    private static readonly JsonObject Fixture =
        JsonNode.Parse(File.ReadAllText(Path.Combine(ApiSchema.Directory, "vectors", "fixture.json")))!.AsObject();

    private readonly CancellationTokenSource _server = new();
    private readonly string _pipe = "mymouse-cli-test-" + Guid.NewGuid().ToString("N");
    private readonly FixtureBackend _backend = new(Fixture);
    private readonly ApiEventHub _events = new();
    private Task _serverTask = Task.CompletedTask;
    private ApiHost _host = null!;

    public Task InitializeAsync()
    {
        var time = new FixedTime(DateTimeOffset.FromUnixTimeMilliseconds((long)Fixture["time"]!));
        var userCli = (string)Fixture["userCli"]!;
        var host = new ApiHost(_backend, _events, new ApiTokens(time), new AppApprovals(null, time), new FakeApprover(_backend, false))
        {
            IsUserCli = path => path == userCli,
            Time = time,
        };
        host.Plugins = new FixturePlugins(Fixture, _backend);
        _host = host;
        var server = new ApiPipeServer(host, _pipe) { Identify = _ => new ClientProcess(4321, userCli) };
        _serverTask = Task.Run(() => server.RunAsync(_server.Token));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.CancelAsync();
        await _serverTask;
        _server.Dispose();
    }

    private sealed record Run(int Exit, string Out, string Err);

    private async Task<Run> RunAsync(string[] args, string stdin = "", CliTexts? texts = null, CancellationToken ct = default,
        StringWriter? output = null, string? token = null)
    {
        output ??= new StringWriter();
        var error = new StringWriter();
        var app = new CliApp(output, error, new StringReader(stdin),
            async c => await ApiPipe.ConnectAsync(_pipe, TimeSpan.FromSeconds(10), c), texts ?? CliTexts.Spanish, "8.0.0", token);
        var exit = await app.RunAsync(args, ct);
        return new Run(exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Status_lo_cuenta_y_con_json_da_la_respuesta_tal_cual()
    {
        var human = await RunAsync(["status"]);
        Assert.Equal(CliExit.Ok, human.Exit);
        Assert.Contains("MyMouse 8.0.0", human.Out);
        Assert.Contains("Móvil: conectado por cable (app 8.0.0)", human.Out);
        Assert.Contains("Modo: trackpad", human.Out);

        var json = await RunAsync(["status", "--json"]);
        Assert.Equal(CliExit.Ok, json.Exit);
        var result = JsonNode.Parse(json.Out)!;
        ApiSchema.AssertValid("status.get.result", result, "mymouse status --json");
        Assert.Equal("8.0.0", (string?)result["mymouse"]!["version"]);
    }

    [Fact]
    public async Task Notify_manda_el_aviso_con_el_nombre_del_cli()
    {
        var run = await RunAsync(["notify", "Build lista", "--title", "CI"]);
        Assert.Equal(CliExit.Ok, run.Exit);
        Assert.Equal("", run.Out);
        Assert.Equal(["notify mymouse | CI | Build lista"], _backend.TakeCalls());

        Assert.Equal(CliExit.Ok, (await RunAsync(["notify", "--", "-sin título-"])).Exit);
        Assert.Equal(["notify mymouse |  | -sin título-"], _backend.TakeCalls());
    }

    [Fact]
    public async Task Action_list_y_run()
    {
        var list = await RunAsync(["action", "list"]);
        Assert.Equal(CliExit.Ok, list.Exit);
        Assert.Contains("shape:circle", list.Out);
        Assert.Contains("Círculo: Abrir el navegador", list.Out);
        ApiSchema.AssertValid("action.list.result", JsonNode.Parse((await RunAsync(["action", "list", "--json"])).Out), "mymouse action list --json");

        Assert.Equal(CliExit.Ok, (await RunAsync(["action", "run", "shape:circle"])).Exit);
        Assert.Equal(["run shape:circle | mymouse"], _backend.TakeCalls());

        var missing = await RunAsync(["action", "run", "shape:nope"]);
        Assert.Equal(CliExit.Failed, missing.Exit);
        Assert.Contains("«shape:nope»", missing.Err);

        var failing = await RunAsync(["action", "run", "panel:0"]);
        Assert.Equal(CliExit.Failed, failing.Exit);
        Assert.StartsWith("No se pudo", failing.Err);
    }

    [Fact]
    public async Task Key_y_type_van_al_teclado()
    {
        Assert.Equal(CliExit.Ok, (await RunAsync(["key", "ctrl+shift+t"])).Exit);
        Assert.Equal(CliExit.Ok, (await RunAsync(["type", "hola ñ"])).Exit);
        Assert.Equal(["key ctrl+shift+t", "text hola ñ"], _backend.TakeCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Events_escribe_un_evento_por_linea_hasta_ctrl_c(bool json)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var output = new StringWriter();
        string[] args = json ? ["events", "--json", "shape.recognized"] : ["events", "shape.recognized"];
        var running = RunAsync(args, ct: stop.Token, output: output);

        // Hasta que la suscripción esté hecha no llega nada: se publica cada poco hasta que sale la primera línea.
        var data = new JsonObject { ["shape"] = "circle" };
        while (!output.ToString().Contains('\n') && !running.IsCompleted && !stop.IsCancellationRequested)
        {
            _events.Publish(new ApiEvent(ApiEventNames.ShapeRecognized, (long)Fixture["time"]!, data.DeepClone().AsObject()));
            _events.Publish(new ApiEvent(ApiEventNames.PanelPressed, (long)Fixture["time"]!, new JsonObject { ["id"] = 0 }));
            await Task.Delay(50);
        }
        await stop.CancelAsync();
        var run = await running;

        Assert.Equal(CliExit.Ok, run.Exit);
        var first = run.Out.Split('\n')[0].TrimEnd('\r');
        if (json)
        {
            var e = JsonNode.Parse(first)!;
            Assert.Equal("shape.recognized", (string?)e["event"]);
            Assert.Equal((long)Fixture["time"]!, (long)e["time"]!);
            Assert.Equal("circle", (string?)e["data"]!["shape"]);
        }
        else
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds((long)Fixture["time"]!).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            Assert.Equal($"{local} shape.recognized {{\"shape\":\"circle\"}}", first);
            Assert.Contains("Escuchando: shape.recognized", run.Err);
        }
        Assert.DoesNotContain("panel.pressed", run.Out);
    }

    [Fact]
    public async Task App_list_y_revoke()
    {
        var list = await RunAsync(["app", "list"]);
        Assert.Equal(CliExit.Ok, list.Exit);
        Assert.Contains("No hay apps aprobadas.", list.Out);

        var revoke = await RunAsync(["app", "revoke", "obs-helper"]);
        Assert.Equal(CliExit.Failed, revoke.Exit);
        Assert.Contains("«obs-helper»", revoke.Err);
    }

    [Fact]
    public async Task Send_lee_el_json_y_llega_al_plugin()
    {
        var ok = await RunAsync(["send", "hola", "session", "-"], stdin: "{\"id\":1}");
        Assert.Equal(CliExit.Ok, ok.Exit);
        Assert.Equal(["send hola | mymouse | session | {\"id\":1}"], _backend.TakeCalls());

        var run = await RunAsync(["send", "aiverse", "session", "-"], stdin: "{\"id\":1}");
        Assert.Equal(CliExit.Failed, run.Exit);
        Assert.Contains("«aiverse»", run.Err);

        var bad = await RunAsync(["send", "aiverse", "session", "{no"]);
        Assert.Equal(CliExit.Usage, bad.Exit);
    }

    [Fact]
    public async Task Plugin_list_enable_disable_uninstall()
    {
        var list = await RunAsync(["plugin", "list"]);
        Assert.Equal(CliExit.Ok, list.Exit);
        Assert.Contains("hola", list.Out);
        Assert.Contains("Reloj 0.2.0 · desactivado", list.Out);

        var json = await RunAsync(["plugin", "list", "--json"]);
        ApiSchema.AssertValid("plugin.list.result", JsonNode.Parse(json.Out), "mymouse plugin list --json");

        var enable = await RunAsync(["plugin", "enable", "reloj"]);
        Assert.Equal(CliExit.Ok, enable.Exit);
        Assert.Contains("Activado: Reloj (funcionando).", enable.Out);
        var disable = await RunAsync(["plugin", "disable", "hola"]);
        Assert.Contains("Desactivado: Hola.", disable.Out);
        var uninstall = await RunAsync(["plugin", "uninstall", "reloj"]);
        Assert.Equal(CliExit.Ok, uninstall.Exit);
        Assert.Equal(["enable reloj", "disable hola", "uninstall reloj"], _backend.TakeCalls());

        var missing = await RunAsync(["plugin", "enable", "nada"]);
        Assert.Equal(CliExit.Failed, missing.Exit);
        Assert.Contains("No hay ningún plugin «nada»", missing.Err);
    }

    [Fact]
    public async Task Plugin_install_manda_la_ruta_completa_del_zip()
    {
        var run = await RunAsync(["plugin", "install", "no-existe.zip"]);
        Assert.Equal(CliExit.Failed, run.Exit);
        Assert.Contains("Not a plugin .zip", run.Err);
        Assert.Empty(_backend.TakeCalls());

        // Lo que no es un .zip ni un fichero va tal cual: MyMouse lo lee como dueño/repo de GitHub.
        var github = await RunAsync(["plugin", "install", "ana/reloj@0.2.0"]);
        Assert.Equal(CliExit.Ok, github.Exit);
        Assert.Contains("Mira la vista previa en MyMouse", github.Err);
        Assert.Contains("Instalado: Reloj 0.2.0", github.Out);
        Assert.Equal(["install ana/reloj@0.2.0"], _backend.TakeCalls());
    }

    [Fact]
    public async Task Plugin_link_manda_la_carpeta_completa_y_watch()
    {
        var folder = Path.GetFullPath("reloj-dev");
        var run = await RunAsync(["plugin", "link", "reloj-dev", "--watch"]);
        Assert.Equal(CliExit.Failed, run.Exit); // la carpeta de prueba no está en los vectores
        Assert.Contains(folder, run.Err);
        Assert.Empty(_backend.TakeCalls());

        var json = await RunAsync(["plugin", "link", @"C:\dev\reloj", "--json"]);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(CliExit.Ok, json.Exit);
            ApiSchema.AssertValid("plugin.link.result", JsonNode.Parse(json.Out), "mymouse plugin link --json");
            Assert.Equal(["link C:\\dev\\reloj"], _backend.TakeCalls());
        }
    }

    [Fact]
    public async Task Con_token_es_el_plugin_y_si_ya_se_uso_es_el_usuario()
    {
        var token = _host.Tokens.Issue(ClientIdentity.Plugin("hola", ["notify"]));
        var first = await RunAsync(["notify", "Hola"], token: token);
        Assert.Equal(CliExit.Ok, first.Exit);
        var again = await RunAsync(["notify", "Otra vez"], token: token);
        Assert.Equal(CliExit.Ok, again.Exit);
        Assert.Equal(["notify hola |  | Hola", "notify mymouse |  | Otra vez"], _backend.TakeCalls());
    }

    [Fact]
    public async Task Api_schema_no_necesita_mymouse()
    {
        var output = new StringWriter();
        var app = new CliApp(output, new StringWriter(), new StringReader(""), _ => throw new TimeoutException(), CliTexts.Spanish, "8.0.0");
        Assert.Equal(CliExit.Ok, await app.RunAsync(["api", "schema", "--json"], CancellationToken.None));
        Assert.Equal(ApiSchemaText.Read().TrimEnd(), output.ToString().TrimEnd());

        output.GetStringBuilder().Clear();
        Assert.Equal(CliExit.Ok, await app.RunAsync(["api", "schema"], CancellationToken.None));
        Assert.Contains("action.run", output.ToString());
        Assert.Contains("shape.recognized", output.ToString());
    }

    [Fact]
    public async Task Sin_mymouse_abierta_sale_con_1()
    {
        var error = new StringWriter();
        var app = new CliApp(new StringWriter(), error, new StringReader(""), _ => throw new TimeoutException(), CliTexts.English, "8.0.0");
        Assert.Equal(CliExit.NotRunning, await app.RunAsync(["status"], CancellationToken.None));
        Assert.Contains("MyMouse is not running", error.ToString());
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("notify")]
    [InlineData("status", "extra")]
    [InlineData("status", "--title", "x")]
    [InlineData("status", "--nope")]
    [InlineData("action")]
    [InlineData("action", "delete", "x")]
    [InlineData("action", "run")]
    [InlineData("notify", "x", "--title")]
    [InlineData("plugin")]
    [InlineData("plugin", "link")]
    [InlineData("plugin", "install", "x", "--watch")]
    [InlineData("status", "--watch")]
    [InlineData("plugin", "enable")]
    [InlineData("mcp", "extra")]
    [InlineData("status", "--allow-input")]
    [InlineData]
    public async Task Las_ordenes_no_validas_salen_con_2_sin_conectar(params string[] args)
    {
        var error = new StringWriter();
        var app = new CliApp(new StringWriter(), error, new StringReader(""),
            _ => throw new InvalidOperationException("No debería conectar"), CliTexts.Spanish, "8.0.0");
        Assert.Equal(CliExit.Usage, await app.RunAsync(args, CancellationToken.None));
        Assert.NotEqual("", error.ToString());
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("status", "-h")]
    [InlineData("--version")]
    public async Task Ayuda_y_version(params string[] args)
    {
        var output = new StringWriter();
        var app = new CliApp(output, new StringWriter(), new StringReader(""),
            _ => throw new InvalidOperationException("No debería conectar"), CliTexts.Spanish, "8.0.0");
        Assert.Equal(CliExit.Ok, await app.RunAsync(args, CancellationToken.None));
        Assert.Contains(args[0] == "--version" ? "mymouse 8.0.0" : "mymouse status", output.ToString());
    }

    [Fact]
    public void Los_dos_idiomas_tienen_los_mismos_textos()
    {
        foreach (var (key, es, en) in CliTexts.Keys()) Assert.True(es && en, $"Falta «{key}» en {(es ? "inglés" : "español")}");
    }
}
