namespace MyMouse.Cli;

/// <summary>
/// La orden ya leída: la orden, sus argumentos y las opciones <c>--json</c> y <c>--title</c>. Después de <c>--</c> todo es argumento,
/// para textos que empiezan por guion. Un <c>-</c> solo es un argumento (la entrada estándar en <c>mymouse send</c>).
/// </summary>
internal sealed class CliArgs
{
    private readonly CliTexts _texts;

    private CliArgs(CliTexts texts) => _texts = texts;

    public string? Command { get; private set; }

    public List<string> Args { get; } = [];

    public bool Json { get; private set; }

    public string? Title { get; private set; }

    /// <summary><c>--watch</c>, solo en <c>mymouse plugin link</c>.</summary>
    public bool Watch { get; private set; }

    /// <summary><c>--allow-input</c>, solo en <c>mymouse mcp</c>: el agente también puede usar el ratón y el teclado.</summary>
    public bool AllowInput { get; private set; }

    public static CliArgs Parse(IReadOnlyList<string> args, CliTexts texts)
    {
        var a = new CliArgs(texts);
        var positional = new List<string>();
        var onlyPositional = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (onlyPositional || arg == "-" || !arg.StartsWith('-'))
            {
                positional.Add(arg);
                continue;
            }
            switch (arg)
            {
                case "--":
                    onlyPositional = true;
                    break;
                case "--help" or "-h":
                    a.Command = "help";
                    return a;
                case "--version" when positional.Count == 0:
                    a.Command = "--version";
                    return a;
                case "--json":
                    a.Json = true;
                    break;
                case "--watch":
                    a.Watch = true;
                    break;
                case "--allow-input":
                    a.AllowInput = true;
                    break;
                case "--title":
                    if (i + 1 >= args.Count) throw new CliUsageException(texts.F("option_value", arg));
                    a.Title = args[++i];
                    break;
                default:
                    if (arg.StartsWith("--title=", StringComparison.Ordinal))
                    {
                        a.Title = arg["--title=".Length..];
                        break;
                    }
                    throw new CliUsageException(texts.F("unknown_option", arg));
            }
        }

        if (positional.Count > 0)
        {
            a.Command = positional[0];
            a.Args.AddRange(positional.Skip(1));
        }
        if (a.Title is not null && a.Command != "notify") throw new CliUsageException(texts.F("unknown_option", "--title"));
        if (a.AllowInput && a.Command != "mcp") throw new CliUsageException(texts.F("unknown_option", "--allow-input"));
        if (a.Watch && (a.Command != "plugin" || a.Args.FirstOrDefault() != "link")) throw new CliUsageException(texts.F("unknown_option", "--watch"));
        return a;
    }

    /// <summary>El primer argumento, que tiene que ser uno de <paramref name="options"/> (<c>action list</c>, <c>app revoke</c>…).</summary>
    public string Sub(params string[] options)
    {
        if (Args.Count == 0) throw Missing("arg_subcommand", string.Join(" | ", options));
        if (!options.Contains(Args[0])) throw new CliUsageException(_texts.F("unknown_command", $"{Command} {Args[0]}"));
        return Args[0];
    }

    /// <summary>Exactamente <paramref name="count"/> argumentos; si falta el último, el error lo nombra con <paramref name="missingKey"/>.</summary>
    public void Expect(int count, string? missingKey = null)
    {
        if (Args.Count < count) throw Missing(missingKey ?? "arg_text");
        if (Args.Count > count) throw new CliUsageException(_texts.F("extra", Args[count]));
    }

    public CliUsageException Missing(string key, params object?[] args) =>
        new(_texts.F("missing", args.Length == 0 ? _texts[key] : _texts.F(key, args)));
}
