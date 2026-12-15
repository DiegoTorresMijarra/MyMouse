using System.Diagnostics;
using System.Text;

namespace MyMouse.HostCore.Plugins;

/// <summary>Lo que hace falta para lanzar el servicio de un plugin: el programa ya resuelto, sus argumentos, la carpeta y las variables.</summary>
public sealed record PluginLaunch(string Program, IReadOnlyList<string> Arguments, string WorkingDirectory, IReadOnlyDictionary<string, string> Environment);

/// <summary>Un servicio en marcha. <see cref="Exited"/> acaba con el código de salida.</summary>
public interface IPluginProcess
{
    Task<int> Exited { get; }

    /// <summary>Lo mata con todos sus hijos. Si ya terminó, no hace nada.</summary>
    void Kill();
}

/// <summary>Lanza servicios de plugins. Lanza una excepción si el programa no arranca.</summary>
public interface IPluginLauncher
{
    /// <param name="output">Cada línea que el servicio escribe en su salida estándar o de errores, para su log.</param>
    IPluginProcess Start(PluginLaunch launch, Action<string> output);
}

/// <summary>Lanza el servicio como un proceso aparte, sin shell ni ventana de consola, con su salida al log del plugin.</summary>
public sealed class ProcessPluginLauncher : IPluginLauncher
{
    public IPluginProcess Start(PluginLaunch launch, Action<string> output)
    {
        var info = new ProcessStartInfo(launch.Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = launch.WorkingDirectory,
        };
        foreach (var arg in launch.Arguments) info.ArgumentList.Add(arg);
        foreach (var (name, value) in launch.Environment) info.Environment[name] = value;
        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } line) output(line);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } line) output(line);
        };
        if (!process.Start()) throw new InvalidOperationException($"No se pudo lanzar {launch.Program}");
        process.StandardInput.Close(); // el servicio habla por el WebSocket, no por la entrada
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new Running(process);
    }

    private sealed class Running : IPluginProcess
    {
        private readonly Process _process;

        public Running(Process process)
        {
            _process = process;
            Exited = WaitAsync();
        }

        public Task<int> Exited { get; }

        private async Task<int> WaitAsync()
        {
            using (_process)
            {
                await _process.WaitForExitAsync().ConfigureAwait(false);
                return _process.ExitCode;
            }
        }

        public void Kill()
        {
            try
            {
                if (!Exited.IsCompleted) _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }
        }
    }
}
