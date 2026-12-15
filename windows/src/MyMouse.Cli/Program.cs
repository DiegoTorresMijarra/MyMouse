using System.Globalization;
using System.Reflection;
using System.Text;
using MyMouse.Api;
using MyMouse.Cli;

// El CLI mymouse (docs/spec-v8-plugins-aiverse.md §4, api/README.md): una orden, una conexión por la tubería del usuario y la salida.
// MyMouse lo reconoce como el propio usuario si es el mymouse.exe de su carpeta de instalación ({app}\bin). Si lo lanzó MyMouse (un hook
// o una orden de plugin), manda el token de MYMOUSE_TOKEN y MyMouse lo trata como ese hook o plugin.

var utf8 = new UTF8Encoding(false);
Console.OutputEncoding = utf8;
Console.InputEncoding = utf8;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // se sale con orden: "mymouse events" termina con 0
    cts.Cancel();
};

var version = typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0-dev";
var plus = version.IndexOf('+');
if (plus >= 0) version = version[..plus];

var app = new CliApp(Console.Out, Console.Error, Console.In,
    async ct => await ApiPipe.ConnectAsync(ApiPipe.ClientName(), TimeSpan.FromSeconds(2), ct),
    CliTexts.For(CultureInfo.CurrentUICulture), version, Environment.GetEnvironmentVariable(ApiPipe.TokenVariable));
return await app.RunAsync(args, cts.Token);
