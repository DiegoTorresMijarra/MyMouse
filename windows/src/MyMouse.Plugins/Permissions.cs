namespace MyMouse.Plugins;

/// <summary>
/// Los permisos que puede declarar un plugin (plugins/PLUGINS.md §3). Unos los hace cumplir MyMouse (pantallas del móvil, avisos);
/// los demás solo informan al usuario de lo que hará el plugin por su cuenta.
/// </summary>
public static class Permissions
{
    /// <summary>Pantallas propias en el móvil, por cable. Lo controla MyMouse.</summary>
    public const string PhoneViews = "phone.views";

    /// <summary>Avisos de Windows con el nombre del plugin. Lo controla MyMouse.</summary>
    public const string Notify = "notify";

    /// <summary>Instalar hooks en los agentes de código (cambia su configuración). Solo informa.</summary>
    public const string AgentHooks = "agents.hooks";

    /// <summary>Conectarse a internet. Solo informa.</summary>
    public const string Network = "network";

    /// <summary>Leer ficheros de una carpeta: <c>files.read:&lt;ruta&gt;</c>. Solo informa.</summary>
    public const string FilesReadPrefix = "files.read:";

    /// <summary>Escribir ficheros en una carpeta: <c>files.write:&lt;ruta&gt;</c>. Solo informa.</summary>
    public const string FilesWritePrefix = "files.write:";

    private static readonly HashSet<string> Plain = [PhoneViews, Notify, AgentHooks, Network];

    /// <summary>¿Es un permiso que conoce la API 1? Los de ficheros necesitan una ruta detrás de los dos puntos.</summary>
    public static bool IsKnown(string permission)
    {
        if (Plain.Contains(permission)) return true;
        foreach (var prefix in new[] { FilesReadPrefix, FilesWritePrefix })
            if (permission.StartsWith(prefix, StringComparison.Ordinal))
                return permission.Length > prefix.Length && !string.IsNullOrWhiteSpace(permission[prefix.Length..]);
        return false;
    }

    /// <summary>Los permisos de <paramref name="next"/> que no estaban en <paramref name="previous"/>: si hay alguno, se vuelve a pedir confirmación.</summary>
    public static IReadOnlyList<string> Added(IEnumerable<string> previous, IEnumerable<string> next)
    {
        var old = previous.ToHashSet(StringComparer.Ordinal);
        return next.Where(p => !old.Contains(p)).Distinct(StringComparer.Ordinal).ToList();
    }
}
