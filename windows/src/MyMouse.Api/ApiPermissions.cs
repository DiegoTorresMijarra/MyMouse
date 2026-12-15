namespace MyMouse.Api;

/// <summary>
/// Los permisos (docs/spec-v8-plugins-aiverse.md §6). Los <see cref="Enforced"/> los comprueba MyMouse en cada método; los
/// informativos (<c>agents.hooks</c>, <c>network</c>, <c>files.read:…</c>, <c>files.write:…</c>) solo se enseñan al usuario.
/// </summary>
public static class ApiPermissions
{
    public const string Notify = "notify";
    public const string Actions = "actions";
    public const string Input = "input";
    public const string Events = "events";
    public const string Toolbox = "toolbox";
    public const string Pages = "pages";
    public const string PluginsManage = "plugins.manage";

    public const string AgentsHooks = "agents.hooks";
    public const string Network = "network";
    public const string FilesReadPrefix = "files.read:";
    public const string FilesWritePrefix = "files.write:";

    public static readonly IReadOnlySet<string> Enforced = new HashSet<string>(StringComparer.Ordinal)
    {
        Notify, Actions, Input, Events, Toolbox, Pages, PluginsManage,
    };

    /// <summary>Solo para plugins: una app externa o un hook no los reciben.</summary>
    public static readonly IReadOnlySet<string> PluginOnly = new HashSet<string>(StringComparer.Ordinal) { Toolbox, Pages };

    public static bool IsInformative(string permission) =>
        permission is AgentsHooks or Network
        || (permission.StartsWith(FilesReadPrefix, StringComparison.Ordinal) && permission.Length > FilesReadPrefix.Length)
        || (permission.StartsWith(FilesWritePrefix, StringComparison.Ordinal) && permission.Length > FilesWritePrefix.Length);

    public static bool IsKnown(string permission) => Enforced.Contains(permission) || IsInformative(permission);

    /// <summary>
    /// Lo que se concede a quien pide <paramref name="requested"/>, según quién es. Los permisos desconocidos se ignoran (los
    /// traerá una API más nueva) y los informativos se conceden tal cual: no dan acceso a nada de MyMouse.
    /// </summary>
    public static IReadOnlyList<string> Grant(ClientIdentity who, IEnumerable<string> requested)
    {
        var result = new List<string>();
        foreach (var p in requested.Distinct(StringComparer.Ordinal))
        {
            if (!IsKnown(p)) continue;
            if (IsInformative(p) || Allows(who, p)) result.Add(p);
        }
        return result;
    }

    private static bool Allows(ClientIdentity who, string permission) => who.Kind switch
    {
        // El CLI del usuario: todo, también gestionar plugins y apps.
        ClientKind.User => !PluginOnly.Contains(permission),
        // Un hook del usuario: lo mismo que el usuario salvo gestionar plugins.
        ClientKind.Hook => permission != PluginsManage && !PluginOnly.Contains(permission),
        // Un plugin: lo que declara su manifiesto, nunca gestionar plugins.
        ClientKind.Plugin => permission != PluginsManage && who.AllowedPermissions.Contains(permission),
        // Una app externa: lo que el usuario aprobó.
        ClientKind.App => permission != PluginsManage && !PluginOnly.Contains(permission) && who.AllowedPermissions.Contains(permission),
        _ => false,
    };
}
