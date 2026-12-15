using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MyMouse.Plugins;

/// <summary>Un mensaje que no cumple el contrato. <see cref="Code"/> es el de <see cref="ErrorMessage"/>.</summary>
public sealed class PluginProtocolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Pasa mensajes a líneas JSON y al revés (plugins/PLUGINS.md §4). Al escribir, el orden de los campos es fijo (<c>type</c> primero) y
/// sin espacios: es la forma canónica de los vectores. Al leer, acepta cualquier orden y campos de más, que se ignoran.
/// </summary>
public static partial class PluginCodec
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions NodeOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex("^#[0-9A-F]{6}$")]
    private static partial Regex HexPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex TopicPattern();

    // ---------- Escribir ----------

    /// <summary>La línea del mensaje, sin el salto de línea final.</summary>
    public static string Encode(PluginMessage message)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("type", message.Type);
            switch (message)
            {
                case HelloMessage m: w.WriteNumber("api", m.Api); break;
                case WelcomeMessage m:
                    w.WriteNumber("api", m.Api);
                    w.WriteString("lang", m.Lang);
                    w.WritePropertyName("theme");
                    WriteTheme(w, m.Theme);
                    w.WriteString("host", m.Host);
                    break;
                case ThemeMessage m: w.WritePropertyName("theme"); WriteTheme(w, m.Theme); break;
                case LangMessage m: w.WriteString("lang", m.Lang); break;
                case ActionMessage m: w.WriteString("id", m.Id); w.WriteString("from", m.From); break;
                case CardMessage m:
                    w.WriteString("text", m.Text);
                    w.WriteStartArray("buttons");
                    foreach (var b in m.Buttons)
                    {
                        w.WriteStartObject();
                        w.WriteString("id", b.Id);
                        w.WriteString("text", b.Text);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    break;
                case PhoneMessage m: w.WriteString("topic", m.Topic); w.WritePropertyName("data"); w.WriteRawValue(m.Data); break;
                case PhoneEventMessage m: w.WriteString("topic", m.Topic); w.WritePropertyName("data"); w.WriteRawValue(m.Data); break;
                case NotifyMessage m: w.WriteString("text", m.Text); break;
                case LogMessage m: w.WriteString("level", m.Level); w.WriteString("text", m.Text); break;
                case ErrorMessage m: w.WriteString("code", m.Code); w.WriteString("text", m.Text); break;
                case OpenMessage or StopMessage: break;
                default: throw new ArgumentException($"No se puede escribir «{message.Type}»", nameof(message));
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteTheme(Utf8JsonWriter w, PluginTheme t)
    {
        w.WriteStartObject();
        w.WriteString("id", t.Id);
        w.WriteStartArray("background");
        foreach (var c in t.Background) w.WriteStringValue(c);
        w.WriteEndArray();
        w.WriteString("surface", t.Surface);
        w.WriteString("accent", t.Accent);
        w.WriteString("text", t.Text);
        w.WriteString("dim", t.Dim);
        w.WriteBoolean("stars", t.Stars);
        w.WriteEndObject();
    }

    // ---------- Leer ----------

    /// <summary>Lee una línea. Lanza <see cref="PluginProtocolException"/> si no cumple el contrato.</summary>
    public static PluginMessage Decode(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) > PluginApi.MaxLineBytes)
            throw new PluginProtocolException(ErrorMessage.TooLong, $"Línea de más de {PluginApi.MaxLineBytes} bytes");

        JsonObject o;
        try
        {
            o = JsonNode.Parse(line) as JsonObject ?? throw Bad("La línea no es un objeto JSON");
        }
        catch (JsonException e)
        {
            throw Bad($"JSON no válido: {e.Message}");
        }

        var type = Str(o, "type") ?? throw Bad("Falta «type»");
        return type switch
        {
            "hello" => new HelloMessage(Int(o, "api")),
            "welcome" => new WelcomeMessage(Int(o, "api"), Lang(o), Theme(o["theme"]), Str(o, "host") ?? throw Bad("Falta «host»")),
            "theme" => new ThemeMessage(Theme(o["theme"])),
            "lang" => new LangMessage(Lang(o)),
            "open" => new OpenMessage(),
            "action" => new ActionMessage(Id(o, "id"), OneOf(o, "from", [ActionMessage.FromBinding, ActionMessage.FromCard])),
            "card" => Card(o),
            "phone" => new PhoneMessage(Topic(o), Data(o)),
            "phone.event" => new PhoneEventMessage(Topic(o), Data(o)),
            "notify" => new NotifyMessage(Text(o, "text", PluginApi.MaxNotifyText, allowEmpty: false)),
            "log" => new LogMessage(OneOf(o, "level", LogMessage.Levels), Text(o, "text", PluginApi.MaxLogText, allowEmpty: true)),
            "stop" => new StopMessage(),
            "error" => new ErrorMessage(Str(o, "code") ?? throw Bad("Falta «code»"), Str(o, "text") ?? ""),
            _ => new UnknownMessage(type),
        };
    }

    private static PluginProtocolException Bad(string message) => new(ErrorMessage.BadMessage, message);

    private static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static int Int(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue(out int i) ? i : throw Bad($"«{key}» debe ser un entero");

    private static string Lang(JsonObject o) => OneOf(o, "lang", PluginApi.Languages);

    private static string OneOf(JsonObject o, string key, IReadOnlyList<string> allowed)
    {
        var s = Str(o, key);
        return s is not null && allowed.Contains(s) ? s : throw Bad($"«{key}» debe ser uno de: {string.Join(", ", allowed)}");
    }

    private static string Id(JsonObject o, string key)
    {
        var s = Str(o, key);
        return ManifestReader.IsValidId(s) ? s! : throw Bad($"«{key}» no es un id válido");
    }

    private static string Text(JsonObject o, string key, int max, bool allowEmpty)
    {
        var s = Str(o, key) ?? throw Bad($"Falta «{key}»");
        if (!allowEmpty && s.Length == 0) throw Bad($"«{key}» está vacío");
        if (s.Length > max) throw Bad($"«{key}» pasa de {max} caracteres");
        return s;
    }

    private static string Topic(JsonObject o)
    {
        var s = Str(o, "topic");
        return s is { Length: > 0 and <= PluginApi.MaxTopicLength } && TopicPattern().IsMatch(s)
            ? s
            : throw Bad("«topic»: minúsculas, números, puntos, guiones y guiones bajos, hasta 64");
    }

    private static string Data(JsonObject o) => o.ContainsKey("data") ? (o["data"]?.ToJsonString(NodeOptions) ?? "null") : throw Bad("Falta «data»");

    private static CardMessage Card(JsonObject o)
    {
        var text = Text(o, "text", PluginApi.MaxCardText, allowEmpty: true);
        var buttons = new List<CardButton>();
        if (o["buttons"] is { } node)
        {
            if (node is not JsonArray arr || arr.Count > PluginApi.MaxCardButtons)
                throw Bad($"«buttons»: una lista de hasta {PluginApi.MaxCardButtons}");
            foreach (var item in arr)
            {
                if (item is not JsonObject b) throw Bad("Cada botón es un objeto con id y text");
                var id = Id(b, "id");
                if (buttons.Any(x => x.Id == id)) throw Bad($"Botón «{id}» repetido");
                buttons.Add(new(id, Text(b, "text", PluginApi.MaxButtonText, allowEmpty: false)));
            }
        }
        return new CardMessage(text, buttons);
    }

    private static PluginTheme Theme(JsonNode? node)
    {
        if (node is not JsonObject t) throw Bad("Falta «theme»");
        string Hex(string key) => Str(t, key) is { } s && HexPattern().IsMatch(s) ? s : throw Bad($"theme.{key}: un color #RRGGBB en mayúsculas");
        if (t["background"] is not JsonArray bg || bg.Count is < 1 or > 3)
            throw Bad("theme.background: de 1 a 3 colores");
        var background = bg.Select(c => c is JsonValue v && v.TryGetValue(out string? s) && HexPattern().IsMatch(s)
            ? s : throw Bad("theme.background: colores #RRGGBB")).ToList();
        var stars = t["stars"] is JsonValue sv && sv.TryGetValue(out bool b) ? b : throw Bad("theme.stars: true o false");
        return new PluginTheme(Str(t, "id") ?? throw Bad("Falta theme.id"), background, Hex("surface"), Hex("accent"), Hex("text"), Hex("dim"), stars);
    }
}
