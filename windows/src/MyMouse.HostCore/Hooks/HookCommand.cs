using System.Text;

namespace MyMouse.HostCore.Hooks;

/// <summary>
/// Un comando de hook (docs/spec-v8-plugins-aiverse.md §5): una lista de argumentos que se ejecuta <b>sin shell</b> (el primero es el
/// programa), la carpeta de trabajo (null: la carpeta del usuario) y el tiempo máximo.
/// </summary>
public sealed record HookCommand(IReadOnlyList<string> Arguments, string? WorkingDirectory = null, int TimeoutSeconds = HookCommand.DefaultTimeoutSeconds)
{
    public const int DefaultTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 3600;

    /// <summary>El programa: el primer argumento.</summary>
    public string Program => Arguments.Count > 0 ? Arguments[0] : "";

    /// <summary>La línea de órdenes para enseñarla y editarla (<see cref="CommandLine.Join"/>).</summary>
    public string Text => CommandLine.Join(Arguments);

    // Igualdad por contenido (los records comparan listas por referencia).
    public bool Equals(HookCommand? other) =>
        other is not null && Arguments.SequenceEqual(other.Arguments) && WorkingDirectory == other.WorkingDirectory && TimeoutSeconds == other.TimeoutSeconds;

    public override int GetHashCode() => HashCode.Combine(Program, WorkingDirectory, TimeoutSeconds);

    /// <summary>Lanza <see cref="FormatException"/> si no hay programa o el tiempo no vale.</summary>
    public static HookCommand Create(IReadOnlyList<string> arguments, string? workingDirectory, int timeoutSeconds)
    {
        if (arguments.Count == 0 || string.IsNullOrWhiteSpace(arguments[0])) throw new FormatException(CoreLoc.T("hook_err_no_program"));
        if (timeoutSeconds is < 1 or > MaxTimeoutSeconds) throw new FormatException(CoreLoc.F("hook_err_timeout", MaxTimeoutSeconds));
        return new HookCommand(arguments, string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim(), timeoutSeconds);
    }
}

/// <summary>
/// Pasa de una línea de órdenes a la lista de argumentos y al revés, con las reglas de Windows (las de <c>CommandLineToArgvW</c>):
/// los espacios separan, las comillas dobles agrupan, <c>\"</c> es una comilla y las barras solo cuentan delante de una comilla.
/// Así <c>"C:\Mis scripts\hola.ps1"</c> es un solo argumento.
/// </summary>
public static class CommandLine
{
    public static IReadOnlyList<string> Split(string line)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        var inArg = false;
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\')
            {
                var start = i;
                while (i < line.Length && line[i] == '\\') i++;
                var count = i - start;
                if (i < line.Length && line[i] == '"')
                {
                    current.Append('\\', count / 2);
                    if (count % 2 == 1) current.Append('"');
                    else quoted = !quoted;
                }
                else
                {
                    current.Append('\\', count);
                    i--;
                }
                inArg = true;
            }
            else if (c == '"')
            {
                // "" dentro de comillas es una comilla (como en Windows).
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
                inArg = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (inArg) args.Add(current.ToString());
                current.Clear();
                inArg = false;
            }
            else
            {
                current.Append(c);
                inArg = true;
            }
        }
        if (inArg) args.Add(current.ToString());
        return args;
    }

    public static string Join(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) return arg;
        var b = new StringBuilder("\"");
        for (var i = 0; i < arg.Length; i++)
        {
            var slashes = 0;
            while (i < arg.Length && arg[i] == '\\')
            {
                slashes++;
                i++;
            }
            if (i == arg.Length)
            {
                b.Append('\\', slashes * 2); // antes de la comilla final
                break;
            }
            if (arg[i] == '"') b.Append('\\', slashes * 2 + 1).Append('"');
            else b.Append('\\', slashes).Append(arg[i]);
        }
        return b.Append('"').ToString();
    }
}
