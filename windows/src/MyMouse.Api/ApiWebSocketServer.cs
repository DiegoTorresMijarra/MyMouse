using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace MyMouse.Api;

/// <summary>Por dónde llegó una conexión a la API.</summary>
public enum ApiTransport
{
    /// <summary>La tubería del usuario (§2.2): CLI, hooks, órdenes de plugins y apps.</summary>
    Pipe,

    /// <summary>El WebSocket local de los servicios de plugins (§2.3): solo con el token del servicio.</summary>
    WebSocket,
}

/// <summary>Un mensaje por trama de texto (docs/spec-v8-plugins-aiverse.md §2.1). Una trama binaria cierra la conexión.</summary>
public sealed class WebSocketChannel(WebSocket socket, int maxBytes = ApiProtocol.MaxMessageBytes) : IMessageChannel, IAsyncDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _buffer = new byte[16 * 1024];

    public async Task SendAsync(string message, CancellationToken ct = default)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (socket.State != WebSocketState.Open) throw new IOException("The WebSocket is closed");
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
        }
        catch (WebSocketException ex)
        {
            throw new IOException(ex.Message, ex);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<string?> ReceiveAsync(CancellationToken ct = default)
    {
        using var message = new MemoryStream();
        var tooLong = false;
        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(_buffer, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(WebSocketCloseStatus.NormalClosure, "").ConfigureAwait(false);
                    return null;
                }
                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    await CloseAsync(WebSocketCloseStatus.InvalidMessageType, "Text frames only").ConfigureAwait(false);
                    return null;
                }
                if (!tooLong)
                {
                    message.Write(_buffer, 0, result.Count);
                    if (message.Length > maxBytes)
                    {
                        tooLong = true;
                        message.SetLength(0);
                    }
                }
                if (!result.EndOfMessage) continue;
                if (tooLong) throw new LineTooLongException();
                return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }
        }
        catch (WebSocketException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    private async Task CloseAsync(WebSocketCloseStatus status, string reason)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(status, reason, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync(WebSocketCloseStatus.NormalClosure, "").ConfigureAwait(false);
        socket.Dispose();
        _writeLock.Dispose();
    }
}

/// <summary>
/// El WebSocket de los servicios de plugins (docs/spec-v8-plugins-aiverse.md §2.3): escucha en <c>ws://127.0.0.1:&lt;puerto libre&gt;</c>
/// y atiende cada conexión con una <see cref="ApiSession"/> que exige el token del servicio. Rechaza las peticiones con cabecera
/// <c>Origin</c> (un plugin no es un navegador) y las que no van dirigidas a 127.0.0.1 o localhost, para que una página web no pueda
/// hablar con él, ni directamente ni con DNS rebinding.
/// </summary>
public sealed class ApiWebSocketServer(ApiHost host)
{
    private const int MaxHandshakeBytes = 8 * 1024;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    /// <summary>El puerto elegido (tras <see cref="Start"/>).</summary>
    public int Port { get; private set; }

    /// <summary>Abre el puerto. Se separa de <see cref="RunAsync"/> para saber el puerto antes de lanzar los servicios.</summary>
    public void Start()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        host.Write($"API: WebSocket de plugins en 127.0.0.1:{Port}");
    }

    public async Task RunAsync(CancellationToken ct)
    {
        if (Port == 0) Start();
        var sessions = new List<Task>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                sessions.RemoveAll(t => t.IsCompleted);
                sessions.Add(Task.Run(() => ServeAsync(client, ct), CancellationToken.None));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _listener.Stop();
        }
        await Task.WhenAll(sessions).ConfigureAwait(false);
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                WebSocket? socket;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(HandshakeTimeout);
                    socket = await HandshakeAsync(stream, Port, timeout.Token).ConfigureAwait(false);
                }
                if (socket is null) return;
                await using var channel = new WebSocketChannel(socket);
                await new ApiSession(host, channel, ClientProcess.Unknown, ApiTransport.WebSocket).RunAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                host.Write($"API: error en una conexión del WebSocket: {ex}");
            }
        }
    }

    /// <summary>
    /// Lee la petición HTTP de subida a WebSocket y responde. Devuelve el WebSocket, o null si la petición no vale (ya respondida con
    /// un error HTTP). Público para los tests.
    /// </summary>
    public static async Task<WebSocket?> HandshakeAsync(Stream stream, int port, CancellationToken ct)
    {
        var request = await ReadHeadAsync(stream, ct).ConfigureAwait(false);
        if (request is null) return null;
        var check = CheckRequest(request, port);
        if (check.Status != 101)
        {
            var body = Encoding.ASCII.GetBytes($"HTTP/1.1 {check.Status} {check.Reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
            return null;
        }
        var reply = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + $"Sec-WebSocket-Accept: {AcceptKey(check.Key!)}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), ct).ConfigureAwait(false);
        return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
        {
            IsServer = true,
            KeepAliveInterval = TimeSpan.FromSeconds(30),
        });
    }

    /// <summary>Qué se responde a una petición: 101 con la clave, o el error HTTP. Lógica pura, para los tests.</summary>
    public static (int Status, string Reason, string? Key) CheckRequest(string head, int port)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || first[0] != "GET" || !first[2].StartsWith("HTTP/1.1", StringComparison.Ordinal))
            return (400, "Bad Request", null);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            headers[name] = headers.TryGetValue(name, out var old) ? old + ", " + value : value;
        }

        // Un navegador siempre manda Origin: así ninguna página web puede hablar con este WebSocket.
        if (headers.ContainsKey("Origin")) return (403, "Forbidden", null);
        if (!headers.TryGetValue("Host", out var hostHeader) || !IsLocalHost(hostHeader, port)) return (403, "Forbidden", null);
        if (!headers.TryGetValue("Upgrade", out var upgrade) || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase)
            || !headers.TryGetValue("Connection", out var connection)
            || !connection.Split(',').Any(c => c.Trim().Equals("Upgrade", StringComparison.OrdinalIgnoreCase)))
            return (400, "Bad Request", null);
        if (!headers.TryGetValue("Sec-WebSocket-Version", out var version) || version != "13") return (426, "Upgrade Required", null);
        if (!headers.TryGetValue("Sec-WebSocket-Key", out var key) || key.Length == 0) return (400, "Bad Request", null);
        return (101, "Switching Protocols", key);
    }

    private static bool IsLocalHost(string host, int port) =>
        host.Equals($"127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) || host.Equals($"localhost:{port}", StringComparison.OrdinalIgnoreCase);

    /// <summary>La respuesta a <c>Sec-WebSocket-Key</c> (RFC 6455 §4.2.2).</summary>
    public static string AcceptKey(string key) =>
        Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));

    /// <summary>Lee hasta la línea en blanco, byte a byte para no comerse nada del WebSocket. Null si es demasiado larga o se cierra.</summary>
    private static async Task<string?> ReadHeadAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(512);
        var one = new byte[1];
        while (bytes.Count < MaxHandshakeBytes)
        {
            if (await stream.ReadAsync(one, ct).ConfigureAwait(false) == 0) return null;
            bytes.Add(one[0]);
            var n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n')
                return Encoding.ASCII.GetString([.. bytes], 0, n - 4);
        }
        return null;
    }
}
