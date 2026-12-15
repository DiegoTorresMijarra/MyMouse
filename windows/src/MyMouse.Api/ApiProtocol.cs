namespace MyMouse.Api;

/// <summary>Constantes de la API (api/README.md).</summary>
public static class ApiProtocol
{
    /// <summary>La versión de la API que habla esta MyMouse.</summary>
    public const int Version = 1;

    /// <summary>Las versiones que entiende; <c>unsupported_api</c> las devuelve en <c>error.data.supported</c>.</summary>
    public static readonly IReadOnlyList<int> SupportedVersions = [1];

    /// <summary>Tamaño máximo de un mensaje, sin el salto de línea.</summary>
    public const int MaxMessageBytes = 1024 * 1024;

    public const int MaxClientNameLength = 60;
    public const int MaxNotifyTitleLength = 60;
    public const int MaxNotifyTextLength = 200;
    public const int MaxLogTextLength = 2000;
    public const int MaxInputTextLength = 1000;
    public const int MaxMove = 10_000;
    public const int MaxScrollSteps = 50;
    public const int MaxTopicLength = 64;

    /// <summary>Avisos por conexión: como mucho <see cref="NotifyBurst"/> en <see cref="NotifyWindow"/>.</summary>
    public const int NotifyBurst = 5;
    public static readonly TimeSpan NotifyWindow = TimeSpan.FromSeconds(10);

    /// <summary>Eventos pendientes por suscriptor antes de mandarle <c>events.lost</c> y cerrarle la suscripción.</summary>
    public const int EventQueueCapacity = 1000;
}

/// <summary>Códigos de error de JSON-RPC 2.0 y el de MyMouse (<c>-32000</c>, con el código de texto en <c>error.data.code</c>).</summary>
public static class RpcErrorCodes
{
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;
    public const int MyMouse = -32000;
}

/// <summary>Los códigos de texto de <c>error.data.code</c> (api/README.md, «Errores»).</summary>
public static class ApiErrorCodes
{
    public const string NotInitialized = "not_initialized";
    public const string UnsupportedApi = "unsupported_api";
    public const string NotAllowed = "not_allowed";
    public const string NotFound = "not_found";
    public const string PhoneNotConnected = "phone_not_connected";
    public const string RateLimited = "rate_limited";
    public const string InvalidToken = "invalid_token";
    public const string Failed = "failed";
    public const string Paused = "paused";
}

/// <summary>Un error que acaba en la respuesta. <see cref="DataCode"/> solo con <see cref="RpcErrorCodes.MyMouse"/>.</summary>
public sealed class ApiException(int code, string message, string? dataCode = null) : Exception(message)
{
    public int Code { get; } = code;
    public string? DataCode { get; } = dataCode;

    /// <summary>Campos extra de <c>error.data</c> (p. ej. <c>supported</c> en <c>unsupported_api</c>).</summary>
    public IReadOnlyDictionary<string, object>? Extra { get; init; }

    public static ApiException MyMouse(string dataCode, string message) => new(RpcErrorCodes.MyMouse, message, dataCode);

    public static ApiException InvalidParams(string message) => new(RpcErrorCodes.InvalidParams, message);
}

/// <summary>El esquema de la API (api/mymouse-api.schema.json), dentro del ensamblado: lo publica <c>mymouse api schema</c>.</summary>
public static class ApiSchemaText
{
    public static string Read()
    {
        using var stream = typeof(ApiSchemaText).Assembly.GetManifestResourceStream("MyMouse.Api.schema.json")
            ?? throw new InvalidOperationException("Falta el esquema de la API en el ensamblado");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
