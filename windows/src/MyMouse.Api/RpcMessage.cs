using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyMouse.Api;

/// <summary>Un mensaje que llega por la conexión.</summary>
public abstract record RpcIncoming;

/// <summary>
/// Petición (con <c>id</c>) o notificación (sin él). <see cref="Id"/> es el <c>id</c> tal cual: texto, número o <c>null</c> de JSON
/// (que en .NET también es <c>null</c>); <see cref="HasId"/> dice si venía.
/// </summary>
public sealed record RpcRequest(bool HasId, JsonNode? Id, string Method, JsonNode? Params) : RpcIncoming
{
    public bool IsNotification => !HasId;
}

/// <summary>Una respuesta del cliente. MyMouse no le hace peticiones en la versión 1, así que se ignora.</summary>
public sealed record RpcResponse(JsonNode? Id) : RpcIncoming;

/// <summary>El mensaje no es JSON-RPC válido. <see cref="Id"/> es el de la petición si se pudo leer.</summary>
public sealed class RpcFormatException(int code, string message, JsonNode? id = null) : Exception(message)
{
    public int Code { get; } = code;
    public JsonNode? Id { get; } = id;
}

/// <summary>Lee y escribe los mensajes de JSON-RPC 2.0, uno por línea (api/README.md, «Formato»).</summary>
public static class RpcCodec
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // Las tildes y la ñ tal cual: los mensajes son para leerse en un log.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions NodeOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Lee un mensaje. Lanza <see cref="RpcFormatException"/> si no es JSON (<c>-32700</c>) o no es JSON-RPC (<c>-32600</c>).</summary>
    public static RpcIncoming Decode(string line)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(line, documentOptions: new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException ex)
        {
            throw new RpcFormatException(RpcErrorCodes.ParseError, "Parse error: " + ex.Message);
        }

        if (node is JsonArray)
            throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "Batches are not supported");
        if (node is not JsonObject obj)
            throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "A message must be a JSON object");

        var hasId = obj.TryGetPropertyValue("id", out var id);
        if (hasId && id is not null && !IsValidId(id))
            throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "id must be a string, a number or null");
        var safeId = hasId ? id?.DeepClone() : null;

        if (!obj.TryGetPropertyValue("jsonrpc", out var version) || version is not JsonValue v
            || !v.TryGetValue<string>(out var versionText) || versionText != "2.0")
            throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "jsonrpc must be \"2.0\"", safeId);

        if (obj.TryGetPropertyValue("method", out var method))
        {
            if (method is not JsonValue mv || !mv.TryGetValue<string>(out var methodName) || methodName.Length == 0)
                throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "method must be a non-empty string", safeId);
            obj.TryGetPropertyValue("params", out var parameters);
            if (parameters is not null and not JsonObject and not JsonArray)
                throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "params must be an object or an array", safeId);
            return new RpcRequest(hasId, safeId, methodName, parameters?.DeepClone());
        }

        if (hasId && (obj.ContainsKey("result") || obj.ContainsKey("error")))
            return new RpcResponse(safeId);

        throw new RpcFormatException(RpcErrorCodes.InvalidRequest, "A message needs a method, or a result or an error", safeId);
    }

    private static bool IsValidId(JsonNode id) =>
        id is JsonValue value && value.GetValueKind() is JsonValueKind.String or JsonValueKind.Number;

    /// <summary>Respuesta correcta: <c>{"jsonrpc":"2.0","id":…,"result":…}</c>.</summary>
    public static string Result(JsonNode? id, JsonNode? result) => Write(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        WriteNode(w, "id", id);
        WriteNode(w, "result", result);
    });

    /// <summary>Respuesta de error. <paramref name="data"/> va en <c>error.data</c> si no es null.</summary>
    public static string Error(JsonNode? id, int code, string message, JsonObject? data = null) => Write(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        WriteNode(w, "id", id);
        w.WriteStartObject("error");
        w.WriteNumber("code", code);
        w.WriteString("message", message);
        if (data is not null) WriteNode(w, "data", data);
        w.WriteEndObject();
    });

    /// <summary>Error a partir de una <see cref="ApiException"/>: <c>data</c> lleva <c>code</c> y los campos extra.</summary>
    public static string Error(JsonNode? id, ApiException ex)
    {
        JsonObject? data = null;
        if (ex.DataCode is not null || ex.Extra is not null)
        {
            data = [];
            if (ex.DataCode is not null) data["code"] = ex.DataCode;
            if (ex.Extra is not null)
                foreach (var (key, value) in ex.Extra)
                    data[key] = JsonSerializer.SerializeToNode(value);
        }
        return Error(id, ex.Code, ex.Message, data);
    }

    /// <summary>Notificación (sin <c>id</c>).</summary>
    public static string Notification(string method, JsonNode? parameters) => Write(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        w.WriteString("method", method);
        if (parameters is not null) WriteNode(w, "params", parameters);
    });

    /// <summary>Petición, para los clientes (CLI y tests).</summary>
    public static string Request(JsonNode id, string method, JsonNode? parameters) => Write(w =>
    {
        w.WriteString("jsonrpc", "2.0");
        WriteNode(w, "id", id);
        w.WriteString("method", method);
        if (parameters is not null) WriteNode(w, "params", parameters);
    });

    /// <summary>Un nodo en la misma forma compacta y con el mismo escape que los mensajes.</summary>
    public static string Compact(JsonNode? node) => node is null ? "null" : node.ToJsonString(NodeOptions);

    private static void WriteNode(Utf8JsonWriter w, string name, JsonNode? node)
    {
        w.WritePropertyName(name);
        if (node is null) w.WriteNullValue();
        else node.WriteTo(w, NodeOptions);
    }

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, WriterOptions))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }
}
