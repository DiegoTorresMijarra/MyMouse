using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MyMouse.Api;

/// <summary>El nombre de la tubería del usuario (docs/spec-v8-plugins-aiverse.md §2.2).</summary>
public static class ApiPipe
{
    /// <summary>La variable de entorno que MyMouse pone a los procesos que lanza.</summary>
    public const string SocketVariable = "MYMOUSE_SOCKET";

    /// <summary>La variable con el token de un solo uso.</summary>
    public const string TokenVariable = "MYMOUSE_TOKEN";

    /// <summary>
    /// <c>mymouse-&lt;SID del usuario&gt;</c> en Windows (en <c>\\.\pipe\</c>) y <c>mymouse-&lt;usuario&gt;</c> en los demás, donde .NET la
    /// hace socket Unix. El CLI usa <see cref="SocketVariable"/> si existe.
    /// </summary>
    public static string DefaultName()
    {
        if (OperatingSystem.IsWindows())
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            if (sid is not null) return "mymouse-" + sid;
        }
        return "mymouse-" + Environment.UserName;
    }

    /// <summary>El nombre que debe usar un cliente: <see cref="SocketVariable"/> o <see cref="DefaultName"/>.</summary>
    public static string ClientName()
    {
        var fromEnv = Environment.GetEnvironmentVariable(SocketVariable);
        if (string.IsNullOrWhiteSpace(fromEnv)) return DefaultName();
        const string prefix = @"\\.\pipe\";
        return fromEnv.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? fromEnv[prefix.Length..] : fromEnv;
    }

    /// <summary>Lo que se pone en <see cref="SocketVariable"/>: la ruta completa en Windows y el nombre en los demás.</summary>
    public static string SocketValue(string name) => OperatingSystem.IsWindows() ? @"\\.\pipe\" + name : name;

    /// <summary>Conecta como cliente. <c>CurrentUserOnly</c>: solo vale una tubería creada por el mismo usuario.</summary>
    public static async Task<NamedPipeClientStream> ConnectAsync(string name, TimeSpan timeout, CancellationToken ct = default)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout, ct).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>
/// Escucha en la tubería del usuario y atiende cada conexión con una <see cref="ApiSession"/>. La tubería se crea con
/// <c>CurrentUserOnly</c>: en Windows su ACL solo deja entrar al usuario actual; en los demás, el socket es solo suyo.
/// </summary>
public sealed class ApiPipeServer(ApiHost host, string pipeName)
{
    /// <summary>Cómo saber qué proceso se conectó. Por defecto, <see cref="IdentifyClient"/>; los tests lo cambian.</summary>
    public Func<NamedPipeServerStream, ClientProcess> Identify { get; init; } = IdentifyClient;

    public string PipeName { get; } = pipeName;

    public async Task RunAsync(CancellationToken ct)
    {
        var sessions = new List<Task>();
        host.Write($"API: escuchando en la tubería {PipeName}");
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                ClientProcess process;
                try
                {
                    process = Identify(pipe);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
                {
                    process = ClientProcess.Unknown;
                }
                sessions.RemoveAll(t => t.IsCompleted);
                sessions.Add(Task.Run(() => ServeAsync(pipe, process, ct), CancellationToken.None));
            }
        }
        catch (OperationCanceledException)
        {
        }
        await Task.WhenAll(sessions).ConfigureAwait(false);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, ClientProcess process, CancellationToken ct)
    {
        await using var channel = new LineChannel(pipe);
        try
        {
            await new ApiSession(host, channel, process).RunAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            host.Write($"API: error en una conexión: {ex}");
        }
    }

    /// <summary>El proceso del otro extremo. Solo en Windows (<c>GetNamedPipeClientProcessId</c>); en los demás, desconocido.</summary>
    public static ClientProcess IdentifyClient(NamedPipeServerStream pipe)
    {
        if (!OperatingSystem.IsWindows()) return ClientProcess.Unknown;
        return IdentifyWindows(pipe);
    }

    [SupportedOSPlatform("windows")]
    private static ClientProcess IdentifyWindows(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)) return ClientProcess.Unknown;
        return new ClientProcess((int)pid, ProcessPath((int)pid));
    }

    /// <summary>La ruta del ejecutable de un proceso, o null si no se puede leer (p. ej. si ya terminó).</summary>
    [SupportedOSPlatform("windows")]
    public static string? ProcessPath(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);
}
