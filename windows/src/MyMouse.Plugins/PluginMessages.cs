namespace MyMouse.Plugins;

/// <summary>
/// El tema de MyMouse tal como lo recibe un plugin (plugins/PLUGINS.md §4.3): colores <c>#RRGGBB</c> para que su ventana encaje.
/// </summary>
/// <param name="Id">Id del tema (<c>universe</c>, <c>graphite</c>…). Solo informa: los colores ya vienen resueltos.</param>
/// <param name="Background">De 1 a 3 colores del degradado del fondo, de arriba a la izquierda a abajo a la derecha.</param>
/// <param name="Surface">Fondo sólido de tarjetas, menús y diálogos.</param>
/// <param name="Accent">Acento: botones principales, selección.</param>
/// <param name="Text">Texto normal.</param>
/// <param name="Dim">Texto secundario.</param>
/// <param name="Stars">¿Dibuja MyMouse estrellas en el fondo?</param>
public sealed record PluginTheme(string Id, IReadOnlyList<string> Background, string Surface, string Accent, string Text, string Dim, bool Stars)
{
    public bool Equals(PluginTheme? other) =>
        other is not null && Id == other.Id && Background.SequenceEqual(other.Background) && Surface == other.Surface
        && Accent == other.Accent && Text == other.Text && Dim == other.Dim && Stars == other.Stars;

    public override int GetHashCode() => HashCode.Combine(Id, Surface, Accent, Stars);
}

/// <summary>Un botón de la tarjeta de la toolbox. Al pulsarlo, MyMouse manda <c>action {id, from: "card"}</c>.</summary>
public sealed record CardButton(string Id, string Text);

/// <summary>Quién manda un mensaje.</summary>
public enum PluginSender { Plugin, Host }

/// <summary>Un mensaje del contrato de plugins (API 1). Cada uno es una línea JSON con <c>type</c>.</summary>
public abstract record PluginMessage
{
    public abstract string Type { get; }
    public abstract PluginSender Sender { get; }
}

/// <summary>plugin → MyMouse. Primer mensaje: la versión de la API que habla.</summary>
public sealed record HelloMessage(int Api) : PluginMessage
{
    public override string Type => "hello";
    public override PluginSender Sender => PluginSender.Plugin;
}

/// <summary>MyMouse → plugin. Respuesta a <c>hello</c>: API, idioma (<c>es</c>/<c>en</c>), tema y versión de MyMouse.</summary>
public sealed record WelcomeMessage(int Api, string Lang, PluginTheme Theme, string Host) : PluginMessage
{
    public override string Type => "welcome";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>MyMouse → plugin. El usuario cambió el tema.</summary>
public sealed record ThemeMessage(PluginTheme Theme) : PluginMessage
{
    public override string Type => "theme";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>MyMouse → plugin. El usuario cambió el idioma de MyMouse.</summary>
public sealed record LangMessage(string Lang) : PluginMessage
{
    public override string Type => "lang";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>MyMouse → plugin. El usuario pulsó su entrada del menú de la bandeja: debe abrir (o traer al frente) su ventana.</summary>
public sealed record OpenMessage : PluginMessage
{
    public override string Type => "open";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>
/// MyMouse → plugin. Se ejecutó una acción: <c>from</c> es <c>binding</c> (una de sus acciones asignada a una forma, un gesto o un
/// botón del panel) o <c>card</c> (un botón de su tarjeta).
/// </summary>
public sealed record ActionMessage(string Id, string From) : PluginMessage
{
    public const string FromBinding = "binding";
    public const string FromCard = "card";
    public override string Type => "action";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>plugin → MyMouse. Pone o actualiza su tarjeta de la toolbox. Texto vacío y sin botones la quita.</summary>
public sealed record CardMessage(string Text, IReadOnlyList<CardButton> Buttons) : PluginMessage
{
    public override string Type => "card";
    public override PluginSender Sender => PluginSender.Plugin;
    public bool Clears => Text.Length == 0 && Buttons.Count == 0;
    public bool Equals(CardMessage? other) => other is not null && Text == other.Text && Buttons.SequenceEqual(other.Buttons);
    public override int GetHashCode() => HashCode.Combine(Text, Buttons.Count);
}

/// <summary>plugin → MyMouse. Datos para sus pantallas del móvil. <c>Data</c> es JSON compacto (cualquier valor).</summary>
public sealed record PhoneMessage(string Topic, string Data) : PluginMessage
{
    public override string Type => "phone";
    public override PluginSender Sender => PluginSender.Plugin;
}

/// <summary>MyMouse → plugin. Algo pulsado en sus pantallas del móvil. <c>Data</c> es JSON compacto.</summary>
public sealed record PhoneEventMessage(string Topic, string Data) : PluginMessage
{
    public override string Type => "phone.event";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>plugin → MyMouse. Un aviso de Windows con el nombre del plugin. Necesita el permiso <c>notify</c>.</summary>
public sealed record NotifyMessage(string Text) : PluginMessage
{
    public override string Type => "notify";
    public override PluginSender Sender => PluginSender.Plugin;
}

/// <summary>plugin → MyMouse. Una línea para el log de MyMouse, con el id del plugin. <c>Level</c>: info, warn o error.</summary>
public sealed record LogMessage(string Level, string Text) : PluginMessage
{
    public static readonly IReadOnlyList<string> Levels = ["info", "warn", "error"];
    public override string Type => "log";
    public override PluginSender Sender => PluginSender.Plugin;
}

/// <summary>MyMouse → plugin. Debe cerrarse; tiene 3 s antes de que MyMouse mate el proceso.</summary>
public sealed record StopMessage : PluginMessage
{
    public override string Type => "stop";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>
/// MyMouse → plugin. Un mensaje del plugin no se aceptó. <c>Code</c>: <c>bad_message</c>, <c>too_long</c>, <c>not_allowed</c>
/// (falta el permiso o la opción en el manifiesto) o <c>unknown_action</c>. No cierra la conexión.
/// </summary>
public sealed record ErrorMessage(string Code, string Text) : PluginMessage
{
    public const string BadMessage = "bad_message";
    public const string TooLong = "too_long";
    public const string NotAllowed = "not_allowed";
    public const string UnknownAction = "unknown_action";
    public override string Type => "error";
    public override PluginSender Sender => PluginSender.Host;
}

/// <summary>Un <c>type</c> que esta versión no conoce. Quien lo recibe lo ignora: así se pueden añadir mensajes sin romper la API.</summary>
public sealed record UnknownMessage(string RawType) : PluginMessage
{
    public override string Type => RawType;
    public override PluginSender Sender => PluginSender.Plugin;
}
