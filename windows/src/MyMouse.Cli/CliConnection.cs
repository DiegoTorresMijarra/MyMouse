using System.Text.Json.Nodes;
using MyMouse.Api;

namespace MyMouse.Cli;

/// <summary>MyMouse respondió con un error (api/README.md, «Errores»).</summary>
internal sealed class CliApiException(string method, int code, string? dataCode, string message) : Exception(message)
{
    public string Method { get; } = method;
    public int Code { get; } = code;
    public string? DataCode { get; } = dataCode;
}

/// <summary>MyMouse cerró la conexión antes de responder.</summary>
internal sealed class CliClosedException() : Exception("MyMouse closed the connection");

/// <summary>
/// Una conexión abierta con la API: <c>initialize</c> con los permisos que necesita la orden, <c>initialized</c>, y después llamadas.
/// Las notificaciones que llegan mientras se espera una respuesta se guardan para <see cref="NextNotificationAsync"/>.
/// </summary>
internal sealed class CliConnection : IAsyncDisposable
{
    private readonly LineChannel _channel;
    private readonly Queue<JsonObject> _notifications = new();
    private int _nextId;

    private CliConnection(Stream stream) => _channel = new LineChannel(stream);

    /// <summary>La respuesta de <c>initialize</c>: versión de MyMouse, idioma, tema y permisos concedidos.</summary>
    public JsonObject Init { get; private set; } = [];

    public static async Task<CliConnection> OpenAsync(Stream stream, string version, IEnumerable<string> permissions, string? token,
        CancellationToken ct, string clientName = "mymouse")
    {
        var connection = new CliConnection(stream);
        try
        {
            var parameters = new JsonObject
            {
                ["api"] = ApiProtocol.Version,
                ["client"] = new JsonObject { ["name"] = clientName, ["version"] = version },
                ["permissions"] = new JsonArray([.. permissions.Select(p => (JsonNode)p)]),
            };
            if (token is not null) parameters["token"] = token;
            var init = await connection.CallAsync("initialize", parameters, ct).ConfigureAwait(false);
            connection.Init = init as JsonObject ?? [];
            await connection._channel.SendAsync(RpcCodec.Notification("initialized", null), ct).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Llama a un método y devuelve su <c>result</c>. Lanza <see cref="CliApiException"/> si MyMouse responde con un error.</summary>
    public async Task<JsonNode?> CallAsync(string method, JsonNode? parameters, CancellationToken ct)
    {
        var id = ++_nextId;
        await _channel.SendAsync(RpcCodec.Request(id, method, parameters), ct).ConfigureAwait(false);
        while (true)
        {
            var message = await ReadAsync(ct).ConfigureAwait(false) ?? throw new CliClosedException();
            if (!message.ContainsKey("id"))
            {
                if (message.ContainsKey("method")) _notifications.Enqueue(message);
                continue;
            }
            if (message["id"] is not JsonValue v || !v.TryGetValue<int>(out var got) || got != id) continue;
            if (message["error"] is JsonObject error)
            {
                var code = error["code"] is JsonValue c && c.TryGetValue<int>(out var n) ? n : 0;
                var dataCode = error["data"]?["code"] is JsonValue d && d.TryGetValue<string>(out var s) ? s : null;
                var text = error["message"] is JsonValue m && m.TryGetValue<string>(out var t) ? t : "";
                throw new CliApiException(method, code, dataCode, text);
            }
            return message["result"];
        }
    }

    /// <summary>La siguiente notificación de MyMouse (<c>event</c>, <c>events.lost</c>…), o <c>null</c> si cerró la conexión.</summary>
    public async Task<JsonObject?> NextNotificationAsync(CancellationToken ct)
    {
        if (_notifications.TryDequeue(out var queued)) return queued;
        while (await ReadAsync(ct).ConfigureAwait(false) is { } message)
        {
            if (!message.ContainsKey("id") && message.ContainsKey("method")) return message;
        }
        return null;
    }

    private async Task<JsonObject?> ReadAsync(CancellationToken ct)
    {
        while (await _channel.ReceiveAsync(ct).ConfigureAwait(false) is { } line)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(line);
            }
            catch (System.Text.Json.JsonException)
            {
                continue;
            }
            if (node is JsonObject message) return message;
        }
        return null;
    }

    public ValueTask DisposeAsync() => _channel.DisposeAsync();
}
