using System.Text;

namespace MyMouse.Api;

/// <summary>La línea pasa de <see cref="ApiProtocol.MaxMessageBytes"/>: se descartó entera y se puede seguir leyendo.</summary>
public sealed class LineTooLongException() : Exception($"Message longer than {ApiProtocol.MaxMessageBytes} bytes");

/// <summary>Un extremo de una conexión de la API: la tubería (<see cref="LineChannel"/>) o el WebSocket (<see cref="WebSocketChannel"/>).</summary>
public interface IMessageChannel
{
    Task SendAsync(string message, CancellationToken ct = default);

    /// <summary>El siguiente mensaje, o <c>null</c> si el otro extremo cerró. <see cref="LineTooLongException"/> si pasa del máximo.</summary>
    Task<string?> ReceiveAsync(CancellationToken ct = default);
}

/// <summary>
/// Un extremo de la conexión: un mensaje por línea, en UTF-8 sin BOM y terminado en <c>\n</c> (se acepta <c>\r\n</c>, y la última
/// línea sin salto). Sirve sobre cualquier <see cref="Stream"/>: la tubería con nombre o un flujo en memoria en los tests.
/// Lectura y escritura pueden ir en hilos distintos; dos escrituras a la vez se ordenan solas.
/// </summary>
public sealed class LineChannel(Stream stream, int maxBytes = ApiProtocol.MaxMessageBytes) : IMessageChannel, IAsyncDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _start;
    private int _end;

    /// <summary>Manda una línea (sin el salto: lo pone el canal). Una línea con saltos dentro no es un mensaje.</summary>
    public async Task SendAsync(string line, CancellationToken ct = default)
    {
        if (line.Contains('\n')) throw new ArgumentException("A message cannot contain line breaks", nameof(line));
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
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
    /// La siguiente línea sin el salto, o <c>null</c> si el otro extremo cerró. Una línea de más de <c>maxBytes</c> se descarta
    /// hasta el siguiente salto y lanza <see cref="LineTooLongException"/>; la conexión sigue.
    /// </summary>
    public async Task<string?> ReceiveAsync(CancellationToken ct = default)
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
                    if (tooLong) throw new LineTooLongException();
                    return line.Length == 0 ? null : Finish(line);
                }
            }

            var nl = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            var chunkEnd = nl >= 0 ? nl : _end;
            if (!tooLong)
            {
                line.Write(_buffer, _start, chunkEnd - _start);
                if (line.Length > maxBytes + 1)
                {
                    tooLong = true;
                    line.SetLength(0);
                }
            }
            _start = nl >= 0 ? nl + 1 : _end;
            if (nl < 0) continue;

            if (tooLong) throw new LineTooLongException();
            return Finish(line);
        }
    }

    private string Finish(MemoryStream line)
    {
        var bytes = line.GetBuffer().AsSpan(0, (int)line.Length);
        if (bytes.Length > 0 && bytes[^1] == (byte)'\r') bytes = bytes[..^1];
        if (bytes.Length > maxBytes) throw new LineTooLongException();
        return Encoding.UTF8.GetString(bytes);
    }

    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync().ConfigureAwait(false);
        _writeLock.Dispose();
    }
}
