using System.Text.Json.Nodes;

namespace MyMouse.Api;

/// <summary>Un botón de la tarjeta de un plugin. Al pulsarlo, su servicio recibe <c>plugin.action {id, from: "card"}</c>.</summary>
public sealed record ApiCardButton(string Id, string Text);

/// <summary>La tarjeta de un plugin en la toolbox (<c>toolbox.setCard</c>).</summary>
public sealed record ApiCard(string Text, IReadOnlyList<ApiCardButton> Buttons)
{
    public const int MaxText = 120;
    public const int MaxButtons = 3;
    public const int MaxButtonText = 24;
    public const int MaxButtonId = 40;
}

/// <summary>
/// Un plugin instalado, como lo ven <c>plugin.list</c> y la página «Plugins». <see cref="State"/>: <c>disabled</c>, <c>starting</c>,
/// <c>running</c>, <c>stopped</c> (su servicio salió bien o no tiene), <c>error</c> o <c>invalid</c> (el manifiesto no vale).
/// </summary>
public sealed record ApiPluginInfo(
    string Id,
    string Name,
    string? Version,
    string? Author,
    string State,
    bool Enabled,
    IReadOnlyList<string> Permissions,
    string Folder,
    string? Error)
{
    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["id"] = Id,
            ["name"] = Name,
            ["state"] = State,
            ["enabled"] = Enabled,
            ["permissions"] = new JsonArray([.. Permissions.Select(p => (JsonNode)p)]),
            ["folder"] = Folder,
        };
        if (Version is not null) o["version"] = Version;
        if (Author is not null) o["author"] = Author;
        if (Error is not null) o["error"] = Error;
        return o;
    }
}

/// <summary>Una conexión a la que MyMouse puede mandar notificaciones: el servicio de un plugin.</summary>
public interface IApiPeer
{
    /// <summary>Manda una notificación JSON-RPC. Si la conexión ya se cerró, no hace nada.</summary>
    Task NotifyAsync(string method, JsonNode? parameters);

    /// <summary>Cierra la conexión.</summary>
    void Close();
}

/// <summary>
/// Lo que la API necesita de los plugins (docs/spec-v8-plugins-aiverse.md §7 y §9). Lo implementa el gestor de plugins de HostCore.
/// Sin él (<see cref="ApiHost.Plugins"/> null), los métodos de plugins responden <c>-32601</c>.
/// </summary>
public interface IPluginBackend
{
    /// <summary>El servicio de un plugin terminó <c>initialize</c>/<c>initialized</c> por el WebSocket.</summary>
    void ServiceConnected(ClientIdentity plugin, IApiPeer peer);

    /// <summary>Se cerró la conexión de un servicio.</summary>
    void ServiceDisconnected(ClientIdentity plugin, IApiPeer peer);

    void SetCard(ClientIdentity plugin, ApiCard card);

    void ClearCard(ClientIdentity plugin);

    /// <summary>Manda <c>plugin.message {from, topic, data}</c> al servicio de <paramref name="plugin"/>. <c>not_found</c> si no está activo.</summary>
    void Send(ClientIdentity from, string plugin, string topic, JsonNode? data);

    /// <summary>
    /// <c>page.post</c>: manda <paramref name="topic"/> y <paramref name="data"/> a las páginas abiertas del plugin (todas, o solo
    /// <paramref name="page"/>), que lo reciben con <c>mymouse.on</c>. Devuelve a cuántas llegó; 0 si no hay ninguna abierta.
    /// </summary>
    int PostToPage(ClientIdentity plugin, string? page, string topic, JsonNode? data);

    /// <summary><c>page.open</c>: abre una página del plugin en el PC. <c>not_found</c> si no tiene esa página para el PC.</summary>
    void OpenPage(ClientIdentity plugin, string page);

    IReadOnlyList<ApiPluginInfo> List();

    /// <summary>Instala desde <paramref name="source"/> (la ruta de un .zip). Queda desactivado.</summary>
    Task<ApiPluginInfo> InstallAsync(string source, CancellationToken ct);

    /// <summary>Lo activa. Si pide permisos que el usuario no ha visto, MyMouse le pregunta; si no los acepta, <c>not_allowed</c>.</summary>
    Task<ApiPluginInfo> EnableAsync(string id, CancellationToken ct);

    Task<ApiPluginInfo> DisableAsync(string id, CancellationToken ct);

    Task UninstallAsync(string id, CancellationToken ct);
}
