using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AiVerse;

/// <summary>
/// La línea de estado de Claude Code, que es la única vía documentada para la cuota del plan (<c>rate_limits</c>) y el contexto en %.
/// AiVerse no la sustituye: la envuelve. <c>statusLine.command</c> pasa a ser «<c>AiVerse.exe statusline &lt;estado&gt; | &lt;el de
/// antes&gt;</c>»: el envoltorio le pasa el JSON tal cual al comando de antes y guarda lo suyo en su carpeta de estado, y el servicio lo
/// lee. Si no había línea de estado, pone una suya corta (<c>--line</c>). Al desactivarlo, deja el comando de antes.
/// </summary>
public static partial class StatusLine
{
    public const string Verb = "statusline";
    private const string Line = "--line";

    // El comando de AiVerse, venga de donde venga el exe (enlazado o instalado), y lo que lleva detrás de la tubería.
    [GeneratedRegex("""^(?:"[^"]*AiVerse\.exe"|\S*AiVerse\.exe) statusline (?:"[^"]*"|\S+)(?: --line| \| (?<original>.+))$""",
        RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Ours();

    /// <summary>
    /// Copia el exe en <paramref name="folder"/> (la carpeta de estado) y devuelve la copia: la línea de estado lo lanza en cada
    /// refresco, y desde la carpeta del plugin le impediría a MyMouse cambiarla al actualizarlo. Si la copia está en uso, se queda la
    /// que hay (también sirve); si no se puede copiar, se usa el original.
    /// </summary>
    public static string Deploy(string exe, string folder)
    {
        var target = Path.Combine(folder, Path.GetFileName(exe));
        try
        {
            var source = new FileInfo(exe);
            var copy = new FileInfo(target);
            if (copy.Exists && copy.Length == source.Length && copy.LastWriteTimeUtc == source.LastWriteTimeUtc) return target;
            Directory.CreateDirectory(folder);
            var temp = target + ".aiverse-tmp";
            File.Copy(exe, temp, overwrite: true);
            File.SetLastWriteTimeUtc(temp, source.LastWriteTimeUtc);
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return File.Exists(target) ? target : exe;
        }
    }

    /// <summary>La parte del comando que lanza el envoltorio. Con barras normales, que van bien en Git Bash y en PowerShell.</summary>
    public static string Command(string exe, string stateDir) => $"{Quote(exe)} {Verb} {Quote(stateDir)}";

    private static string Quote(string path)
    {
        path = path.Replace('\\', '/');
        return path.Contains(' ') ? $"\"{path}\"" : path;
    }

    /// <summary>
    /// Envuelve la línea de estado de <paramref name="root"/> (los ajustes de Claude Code) con <paramref name="command"/>. Devuelve el
    /// motivo si no se puede, sin tocar nada.
    /// </summary>
    public static string? Wrap(JsonObject root, string command)
    {
        if (root["statusLine"] is null)
        {
            root["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = $"{command} {Line}" };
            return null;
        }
        if (root["statusLine"] is not JsonObject status || status.Text("type") != "command" || status.Text("command") is not { Length: > 0 } current)
            return "«statusLine» no es un comando";
        var original = Original(current, out var ours);
        if (!ours) original = current;
        // Lo que va detrás de «|» solo recibe la entrada si es un único comando o una tubería.
        if (original is not null && (original.Contains(';') || original.Contains("&&") || original.Contains("||") || original.Contains('\n')
            || Regex.IsMatch(original, @"(^|[^&>])&($|[^&>])")))
            return "la línea de estado tiene varios comandos seguidos; ponlos en un script para que AiVerse pueda leerla";
        status["command"] = original is null ? $"{command} {Line}" : $"{command} | {original}";
        return null;
    }

    /// <summary>Deja la línea de estado como estaba antes de AiVerse: el comando de antes, o ninguna si era la suya.</summary>
    public static void Unwrap(JsonObject root)
    {
        if (root["statusLine"] is not JsonObject status || status.Text("command") is not { } current) return;
        var original = Original(current, out var ours);
        if (!ours) return;
        if (original is null) root.Remove("statusLine");
        else status["command"] = original;
    }

    private static string? Original(string command, out bool ours)
    {
        var match = Ours().Match(command.Trim());
        ours = match.Success;
        return match.Success && match.Groups["original"].Success ? match.Groups["original"].Value : null;
    }

    /// <summary>
    /// El envoltorio, que lanza Claude Code en cada refresco. Pasa la entrada tal cual al comando de detrás (y cierra su salida enseguida
    /// para no hacerlo esperar), o escribe una línea propia con <c>--line</c>. Luego guarda lo que AiVerse necesita. Nunca falla:
    /// un error aquí rompería la línea de estado del usuario.
    /// </summary>
    public static int Run(string[] args)
    {
        var stateDir = args.Length > 1 ? args[1] : null;
        var line = args.Contains(Line);
        byte[] input;
        using (var stdin = Console.OpenStandardInput())
        using (var buffer = new MemoryStream())
        {
            stdin.CopyTo(buffer);
            input = buffer.ToArray();
        }
        var data = Json.Object(Encoding.UTF8.GetString(input));
        using (var stdout = Console.OpenStandardOutput())
        {
            var output = line ? Encoding.UTF8.GetBytes(Text(data) + "\n") : input;
            try
            {
                stdout.Write(output);
                stdout.Flush();
            }
            catch (IOException)
            {
                // El comando de detrás ya no lee: no importa.
            }
        }
        if (stateDir is not null && data is not null)
        {
            try
            {
                Save(Path.Combine(stateDir, Verb), data, DateTimeOffset.UtcNow);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sin la cuota de esta vez; la siguiente lo intenta otra vez.
            }
        }
        return 0;
    }

    /// <summary>La línea propia, si el usuario no tenía: «modelo · ctx 23% · 5h 12% · 7d 40%».</summary>
    public static string Text(JsonObject? data)
    {
        if (data is null) return "AiVerse";
        var parts = new List<string> { data["model"].Text("display_name") ?? "Claude" };
        void Add(string name, double? value)
        {
            if (value is { } v) parts.Add($"{name} {Math.Round(v).ToString(CultureInfo.InvariantCulture)}%");
        }
        Add("ctx", Percent(data["context_window"]));
        Add("5h", Percent(data["rate_limits"]?["five_hour"]));
        Add("7d", Percent(data["rate_limits"]?["seven_day"]));
        return string.Join(" · ", parts);
    }

    /// <summary>Guarda de una sesión solo lo que AiVerse usa: modelo, contexto en % y la cuota. Un fichero por sesión.</summary>
    public static void Save(string folder, JsonObject data, DateTimeOffset now)
    {
        if (data.Text("session_id") is not { Length: > 0 } id || !SafeId().IsMatch(id)) return;
        JsonObject? Window(JsonNode? w) => Percent(w) is { } used
            ? new JsonObject { ["used"] = used, ["resetsAt"] = w.Decimal("resets_at") }
            : null;
        Json.WriteFile(Path.Combine(folder, id + ".json"), new JsonObject
        {
            ["at"] = now.ToUnixTimeMilliseconds(),
            ["model"] = data["model"].Text("display_name"),
            ["context"] = Percent(data["context_window"]),
            ["fiveHour"] = Window(data["rate_limits"]?["five_hour"]),
            ["sevenDay"] = Window(data["rate_limits"]?["seven_day"]),
        });
    }

    private static double? Percent(JsonNode? node) => node.Decimal("used_percentage");

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")]
    private static partial Regex SafeId();

}

/// <summary>Una ventana de la cuota: el % gastado y cuándo se renueva.</summary>
public sealed record QuotaWindow(double Used, DateTimeOffset? ResetsAt);

/// <summary>Lo último que dijo la línea de estado: el contexto en % de cada sesión y la cuota de la cuenta.</summary>
public sealed record StatusLines(IReadOnlyDictionary<string, double> Context, QuotaWindow? FiveHour, QuotaWindow? SevenDay, DateTimeOffset? QuotaAt)
{
    public static readonly StatusLines Empty = new(new Dictionary<string, double>(), null, null, null);

    // Los ficheros de sesiones que ya no refrescan se borran pasado este tiempo.
    private static readonly TimeSpan Keep = TimeSpan.FromDays(2);

    /// <summary>Lee lo que guardó el envoltorio. La cuota es de la cuenta: sale del fichero más nuevo que la tenga.</summary>
    public static StatusLines Read(string folder, DateTimeOffset now)
    {
        if (!Directory.Exists(folder)) return Empty;
        var context = new Dictionary<string, double>();
        (QuotaWindow? Five, QuotaWindow? Seven, DateTimeOffset At)? quota = null;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            JsonObject? data;
            try
            {
                if (now - File.GetLastWriteTimeUtc(file) > Keep)
                {
                    File.Delete(file);
                    continue;
                }
                data = Json.Object(File.ReadAllText(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (data is null) continue;
            var at = DateTimeOffset.FromUnixTimeMilliseconds(data.Number("at"));
            if (data.Decimal("context") is { } percent) context[Path.GetFileNameWithoutExtension(file)] = percent;
            var five = Window(data["fiveHour"], now);
            var seven = Window(data["sevenDay"], now);
            if ((five ?? seven) is not null && (quota is null || at > quota.Value.At)) quota = (five, seven, at);
        }
        return new StatusLines(context, quota?.Five, quota?.Seven, quota?.At);
    }

    // Una ventana que ya se renovó no vale: hasta el siguiente refresco no se sabe cuánto lleva.
    private static QuotaWindow? Window(JsonNode? node, DateTimeOffset now)
    {
        if (node.Decimal("used") is not { } used) return null;
        DateTimeOffset? resets = node.Decimal("resetsAt") is { } s ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null;
        return resets is { } r && r <= now ? null : new QuotaWindow(used, resets);
    }
}
