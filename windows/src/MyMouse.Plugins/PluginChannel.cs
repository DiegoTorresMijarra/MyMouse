using System.Text;

namespace MyMouse.Plugins;

/// <summary>
/// Un extremo de la conexión: mensajes JSON, uno por línea, en UTF-8 sin BOM y terminados en <c>\n</c> (se acepta <c>\r\n</c>).
/// Sirve sobre cualquier <see cref="Stream"/>: la tubería con nombre en Windows, o un flujo en memoria en los tests.
/// Lectura y escritura pueden ir en hilos distintos; dos escrituras a la vez se ordenan solas.
/// </summary>
public sealed class PluginChannel(Stream stream) : IAsyncDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _start;
    private int _end;

    /// <summary>Manda un mensaje.</summary>
    public async Task SendAsync(PluginMessage message, CancellationToken ct = default)
    {
        var bytes = Encoding.UTF8.GetBytes(PluginCodec.Encode(message) + "\n");
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// El siguiente mensaje, o <c>null</c> si el otro extremo cerró. Un mensaje que no cumple el contrato lanza
    /// <see cref="PluginProtocolException"/>, pero la conexión sigue y se puede seguir leyendo.
    /// </summary>
    public async Task<PluginMessage?> ReceiveAsync(CancellationToken ct = default)
    {
        var line = await ReadLineAsync(ct).ConfigureAwait(false);
        return line is null ? null : PluginCodec.Decode(line);
    }

    /// <summary>Lee una línea sin el salto. Si pasa del máximo, la descarta hasta el siguiente salto y lanza <c>too_long</c>.</summary>
    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        using var line = new MemoryStream();
        var tooLong = false;
        while (true)
        {
            if (_start == _end)
            {
                _start = 0;
                _end = await stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
                if (_end == 0)
                {
                    if (tooLong) throw new PluginProtocolException(ErrorMessage.TooLong, $"Línea de más de {PluginApi.MaxLineBytes} bytes");
                    return line.Length == 0 ? null : Finish(line); // Última línea sin salto: vale igual.
                }
            }

            var nl = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            var chunkEnd = nl >= 0 ? nl : _end;
            if (!tooLong)
            {
                line.Write(_buffer, _start, chunkEnd - _start);
                if (line.Length > PluginApi.MaxLineBytes + 1) { tooLong = true; line.SetLength(0); }
            }
            _start = nl >= 0 ? nl + 1 : _end;
            if (nl < 0) continue;

            if (tooLong) throw new PluginProtocolException(ErrorMessage.TooLong, $"Línea de más de {PluginApi.MaxLineBytes} bytes");
            return Finish(line);
        }
    }

    private static string Finish(MemoryStream line)
    {
        var bytes = line.GetBuffer().AsSpan(0, (int)line.Length);
        if (bytes.Length > 0 && bytes[^1] == (byte)'\r') bytes = bytes[..^1];
        if (bytes.Length > PluginApi.MaxLineBytes)
            throw new PluginProtocolException(ErrorMessage.TooLong, $"Línea de más de {PluginApi.MaxLineBytes} bytes");
        return Encoding.UTF8.GetString(bytes);
    }

    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync().ConfigureAwait(false);
        _writeLock.Dispose();
    }
}
