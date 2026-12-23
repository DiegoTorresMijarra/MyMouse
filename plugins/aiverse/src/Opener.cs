using System.Diagnostics;

namespace AiVerse;

/// <summary>
/// Vuelve a abrir una sesión del Historial en una ventana de PowerShell o en un workspace nuevo de herdr. Lanza el agente en la
/// carpeta de la sesión para que la retome (<c>claude --resume</c>, <c>codex resume</c>), y nada más: no le escribe nada.
/// </summary>
public static class Opener
{
    /// <summary>
    /// El comando que retoma la sesión. El id sale de un fichero y acaba en una línea de comandos: si lleva algo que no sea letras,
    /// cifras, guiones o guiones bajos, no se usa.
    /// </summary>
    public static string? Command(string id, bool codex) =>
        id.Length is > 0 and <= 128 && char.IsAsciiLetterOrDigit(id[0]) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? (codex ? "codex resume " : "claude --resume ") + id
            : null;

    public static bool CanOpen(string id, string? cwd) => Command(id, codex: false) is not null && cwd is not null && Directory.Exists(cwd);

    /// <summary>La ventana de PowerShell: la 7 si está instalada y, si no, la de Windows. Se queda abierta al salir del agente.</summary>
    public static ProcessStartInfo PowerShell(string command, string cwd)
    {
        // Con el shell de Windows tiene su propia ventana, en la terminal que el usuario tenga por defecto.
        var start = new ProcessStartInfo(Herdr.Find("pwsh") ?? "powershell.exe") { UseShellExecute = true, WorkingDirectory = cwd };
        foreach (var a in new[] { "-NoLogo", "-NoExit", "-Command", command }) start.ArgumentList.Add(a);
        return start;
    }

    /// <summary>
    /// Un workspace nuevo de herdr en la carpeta, con el comando en su panel. Devuelve si herdr aceptó las dos órdenes: con su servidor
    /// parado, no.
    /// </summary>
    public static async Task<bool> InHerdrAsync(Func<string[], Task<string?>> herdr, string command, string cwd, string label)
    {
        string[] create = ["workspace", "create", "--cwd", cwd, "--focus"];
        if (!label.StartsWith('-')) create = [.. create, "--label", label];
        var answer = await herdr(create) is { } text ? Json.Object(text) : null;
        return answer?["result"]?["root_pane"].Text("pane_id") is { Length: > 0 } pane && await herdr(["pane", "run", pane, command]) is not null;
    }
}
