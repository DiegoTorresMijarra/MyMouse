using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;

namespace MyMouse.HostCore.Hooks;

/// <summary>Un comando asignado a un evento de la API en la página «Eventos» (docs/spec-v8-plugins-aiverse.md §5).</summary>
public sealed record EventHook(string Event, HookCommand Command, bool Enabled = true)
{
    /// <summary>Lo que identifica al hook para contar sus fallos: el evento y la línea de órdenes.</summary>
    public string Key => Event + "|" + Command.Text;
}

/// <summary>
/// <c>%APPDATA%\MyMouse\hooks.json</c>: <c>{ "hooks": [ { "event": "phone.connected", "command": ["programa", "arg"], "cwd": "…",
/// "timeout": 30, "enabled": true } ] }</c>. <c>cwd</c>, <c>timeout</c> y <c>enabled</c> son opcionales. Los hooks mal escritos o con
/// un evento que no existe se descartan y se avisan en <see cref="Warnings"/>.
/// </summary>
public sealed class HookConfig(IReadOnlyList<EventHook> hooks, IReadOnlyList<string>? warnings = null)
{
    public IReadOnlyList<EventHook> Hooks { get; } = hooks;

    public IReadOnlyList<string> Warnings { get; } = warnings ?? [];

    public static HookConfig Empty { get; } = new([]);

    public IEnumerable<EventHook> For(string eventName) => Hooks.Where(h => h.Enabled && h.Event == eventName);

    public HookConfig WithHooks(IEnumerable<EventHook> hooks) => new([.. hooks]);

    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Lanza <see cref="FormatException"/> si no es JSON o no tiene la lista <c>hooks</c>.</summary>
    public static HookConfig Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, ReadOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"hooks.json no es JSON válido (línea {ex.LineNumber + 1}): {ex.Message}");
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("hooks", out var list)
                || list.ValueKind != JsonValueKind.Array)
                throw new FormatException("hooks.json debe tener la forma { \"hooks\": [ ... ] }");
            var hooks = new List<EventHook>();
            var warnings = new List<string>();
            var index = 0;
            foreach (var item in list.EnumerateArray())
            {
                index++;
                try
                {
                    if (item.ValueKind != JsonValueKind.Object) throw new FormatException("no es un objeto");
                    var name = GestureConfig.RequiredString(item, "event");
                    if (!ApiEventNames.All.ContainsKey(name)) throw new FormatException($"evento desconocido: '{name}'");
                    var enabled = !item.TryGetProperty("enabled", out var e) || e.ValueKind != JsonValueKind.False;
                    hooks.Add(new EventHook(name, GestureConfig.ParseCommand(item), enabled));
                }
                catch (FormatException ex)
                {
                    warnings.Add($"Hook {index}: {ex.Message}");
                }
            }
            return new HookConfig(hooks, warnings);
        }
    }

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteStartArray("hooks");
            foreach (var h in Hooks)
            {
                w.WriteStartObject();
                w.WriteString("event", h.Event);
                GestureConfigWriter.WriteCommand(w, h.Command);
                if (!h.Enabled) w.WriteBoolean("enabled", false);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return new UTF8Encoding(false).GetString(stream.ToArray()) + Environment.NewLine;
    }
}

/// <summary>Lee y guarda <c>hooks.json</c>. Un fichero que no existe es una lista vacía; guardar no pisa un fichero con errores de sintaxis.</summary>
public sealed class HookConfigStorage(string path)
{
    public string Path { get; } = path;

    public HookConfig Load() => File.Exists(Path) ? HookConfig.Parse(File.ReadAllText(Path)) : HookConfig.Empty;

    public void Save(HookConfig config)
    {
        if (File.Exists(Path)) HookConfig.Parse(File.ReadAllText(Path)); // si tiene errores, lanza antes de tocar nada
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, config.ToJson(), new UTF8Encoding(false));
        File.Move(temp, Path, overwrite: true);
    }
}
