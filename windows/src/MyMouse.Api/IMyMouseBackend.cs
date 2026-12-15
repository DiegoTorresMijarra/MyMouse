namespace MyMouse.Api;

/// <summary>El móvil: conectado o no, por dónde (<c>usb</c>) y la versión de su app.</summary>
public sealed record ApiPhone(bool Connected, string? Transport, string? AppVersion);

/// <summary>Lo que devuelve <c>status.get</c>. <see cref="Mode"/>: <c>trackpad</c> o <c>keyboard</c>.</summary>
public sealed record ApiStatus(string Version, ApiPhone Phone, string Mode, bool Paused);

/// <summary>El tema, en colores <c>#RRGGBB</c>: el mismo objeto que verán los plugins y sus páginas.</summary>
public sealed record ApiTheme(string Id, IReadOnlyList<string> Background, string Surface, string Accent, string Text, string Dim, bool Stars);

/// <summary>
/// Una acción que se puede lanzar con <c>action.run</c>. <see cref="Source"/>: <c>shape</c> (una forma con acción), <c>panel</c>
/// (un botón del panel de widgets), <c>mymouse</c> (las de la propia MyMouse) o <c>plugin</c>.
/// </summary>
public sealed record ApiAction(string Id, string Name, string Source);

/// <summary>Botones del ratón de <c>input.click</c>.</summary>
public enum ApiMouseButton { Left, Right, Middle }

/// <summary>
/// Lo que la API necesita de MyMouse. Lo implementa MyMouse para Windows (HostCore) y, en los tests, un doble.
/// Los métodos lanzan <see cref="ApiException"/> para los errores que ve el cliente (p. ej. <c>not_found</c>).
/// </summary>
public interface IMyMouseBackend
{
    ApiStatus GetStatus();

    ApiTheme GetTheme();

    /// <summary><c>es</c> o <c>en</c>.</summary>
    string GetLang();

    /// <summary>Aviso de Windows, con el nombre del cliente.</summary>
    void Notify(ClientIdentity who, string? title, string text);

    IReadOnlyList<ApiAction> ListActions();

    /// <summary>Lanza la acción. <c>not_found</c> si no existe; <c>failed</c> o <c>phone_not_connected</c> si no se pudo.</summary>
    void RunAction(string id, ClientIdentity who);

    void Move(int dx, int dy);

    void Click(ApiMouseButton button, bool doubleClick);

    /// <summary>Pasos de rueda. Vertical positivo = arriba; horizontal positivo = derecha.</summary>
    void Scroll(int vertical, int horizontal);

    /// <summary>Teclas con la sintaxis de las acciones de MyMouse (<c>ctrl+shift+t</c>). <c>-32602</c> si no se entienden.</summary>
    void Key(string keys);

    void Text(string text);

    /// <summary><paramref name="level"/>: <c>info</c>, <c>warn</c> o <c>error</c>.</summary>
    void Log(ClientIdentity who, string level, string text);
}
