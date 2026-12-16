using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using MyMouse.Api;

namespace MyMouse.HostCore.Hooks;

/// <summary>Lo que hace falta para lanzar un hook: el comando, la entrada estándar y las variables de entorno que se añaden.</summary>
public sealed record HookStart(HookCommand Command, string StandardInput, IReadOnlyDictionary<string, string> Environment);

/// <summary>Cómo terminó: el código de salida (null si se cortó), si se cortó por tiempo y el final de lo que escribió.</summary>
public sealed record HookResult(int? ExitCode, bool TimedOut, string Output)
{
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

/// <summary>Lanza procesos. <see cref="Start"/> lanza una excepción si el programa no arranca; si arranca, devuelve cómo acaba.</summary>
public interface IHookLauncher
{
    Task<HookResult> Start(HookStart start);
}

/// <summary>
/// Lanza el comando como un proceso, sin shell ni ventana de consola (docs/spec-v8-plugins-aiverse.md §5). Le escribe la entrada y la
/// cierra, guarda el final de su salida para el log y, si pasa del tiempo, lo corta con todos sus hijos.
/// </summary>
public sealed class ProcessHookLauncher : IHookLauncher
{
    public const int OutputTail = 2000;

    public Task<HookResult> Start(HookStart start)
    {
        var command = start.Command;
        var info = new ProcessStartInfo(command.Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = command.WorkingDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var arg in command.Arguments.Skip(1)) info.ArgumentList.Add(arg);
        foreach (var (name, value) in start.Environment) info.Environment[name] = value;
        var process = Process.Start(info) ?? throw new InvalidOperationException($"No se pudo lanzar {command.Program}");
        return WaitAsync(process, start);
    }

    private static async Task<HookResult> WaitAsync(Process process, HookStart start)
    {
        using (process)
        {
            var output = new Tail(OutputTail);
            var readers = Task.WhenAll(output.ReadAsync(process.StandardOutput), output.ReadAsync(process.StandardError));
            try
            {
                await process.StandardInput.WriteAsync(start.StandardInput).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // El programa no lee la entrada y ya la cerró: no pasa nada.
            }

            var timedOut = false;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(start.Command.TimeoutSeconds)))
            {
                try
                {
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    timedOut = true;
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                    {
                    }
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
            // Un nieto que siga vivo puede tener la salida abierta: no se le espera más de 2 s.
            await Task.WhenAny(readers, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            return new HookResult(timedOut ? null : process.ExitCode, timedOut, output.ToString());
        }
    }

    /// <summary>Lo último que escribió el proceso, como mucho <c>max</c> caracteres.</summary>
    private sealed class Tail(int max)
    {
        private readonly StringBuilder _text = new();
        private readonly Lock _gate = new();

        public async Task ReadAsync(StreamReader reader)
        {
            var buffer = new char[1024];
            int read;
            while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                lock (_gate)
                {
                    _text.Append(buffer, 0, read);
                    if (_text.Length > max * 2) _text.Remove(0, _text.Length - max);
                }
            }
        }

        public override string ToString()
        {
            lock (_gate)
            {
                var s = _text.ToString();
                return (s.Length > max ? s[^max..] : s).Trim();
            }
        }
    }
}

/// <summary>
/// Ejecuta hooks (docs/spec-v8-plugins-aiverse.md §5): el JSON del evento (<c>{event, time, data}</c>) por la entrada estándar y en
/// <c>MYMOUSE_EVENT_JSON</c>, el nombre en <c>MYMOUSE_EVENT</c>, y <c>MYMOUSE_SOCKET</c> y <c>MYMOUSE_TOKEN</c> para que el comando
/// pueda volver a MyMouse por la API como «hook» (con <c>MYMOUSE_CLI</c>, la ruta del CLI, aunque no esté en el PATH). Solo avisan: el resultado se anota en el log y cuenta los fallos seguidos de cada
/// hook, para que la página «Eventos» avise a partir de <see cref="WarnAfter"/>.
/// </summary>
public sealed class HookRunner(IHookLauncher launcher, Func<ClientIdentity, string> issueToken, Func<string> socket, Action<string> log)
{
    public const int WarnAfter = 3;
    public const string CliVariable = "MYMOUSE_CLI";

    private readonly ConcurrentDictionary<string, int> _failures = new(StringComparer.Ordinal);

    /// <summary>Cambió la cuenta de fallos seguidos de un hook (su clave).</summary>
    public event Action<string>? FailuresChanged;

    /// <summary>La ruta del CLI <c>mymouse.exe</c>, que se pasa en <c>MYMOUSE_CLI</c>: un script la usa si el CLI no está en el PATH.</summary>
    public string? CliPath { get; init; }

    public int FailuresInARow(string key) => _failures.TryGetValue(key, out var n) ? n : 0;

    /// <summary>
    /// Lanza el hook. Si el programa no arranca, lo anota y lanza la excepción (así una forma con «Ejecutar comando» sale como error).
    /// Si arranca, devuelve cómo termina; el resultado ya queda anotado.
    /// </summary>
    /// <param name="who">Quién vuelve por la API con su token: un hook del usuario (por defecto) o una orden de un plugin.</param>
    /// <param name="extra">Variables de entorno de más (las carpetas de un plugin).</param>
    public Task<HookResult> Run(string key, string name, HookCommand command, ApiEvent e, ClientIdentity? who = null,
        IReadOnlyDictionary<string, string>? extra = null)
    {
        var json = RpcCodec.Compact(e.ToJson());
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MYMOUSE_EVENT"] = e.Name,
            ["MYMOUSE_EVENT_JSON"] = json,
            [ApiPipe.SocketVariable] = socket(),
            [ApiPipe.TokenVariable] = issueToken(who ?? ClientIdentity.Hook(name)),
        };
        if (CliPath is not null) environment[CliVariable] = CliPath;
        if (extra is not null)
            foreach (var (k, v) in extra) environment[k] = v;
        Task<HookResult> running;
        try
        {
            running = launcher.Start(new HookStart(command, json + "\n", environment));
        }
        catch (Exception ex)
        {
            log($"Hook {name}: no se pudo lanzar {command.Text}: {ex.Message}");
            Failed(key);
            throw;
        }
        return FinishAsync(key, name, command, running);
    }

    private async Task<HookResult> FinishAsync(string key, string name, HookCommand command, Task<HookResult> running)
    {
        HookResult result;
        try
        {
            result = await running.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log($"Hook {name}: {command.Text} falló: {ex.Message}");
            Failed(key);
            return new HookResult(null, false, ex.Message);
        }

        if (result.Succeeded)
        {
            if (_failures.TryRemove(key, out _)) FailuresChanged?.Invoke(key);
            log($"Hook {name}: {command.Program} terminó bien");
            return result;
        }

        var why = result.TimedOut ? $"se cortó a los {command.TimeoutSeconds} s" : $"salió con {result.ExitCode}";
        log($"Hook {name}: {command.Text} {why}{(result.Output.Length > 0 ? ": " + result.Output : "")}");
        Failed(key);
        return result;
    }

    private void Failed(string key)
    {
        _failures.AddOrUpdate(key, 1, (_, n) => n + 1);
        FailuresChanged?.Invoke(key);
    }
}
