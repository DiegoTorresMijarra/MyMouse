using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace MyMouse.Api;

/// <summary>Quién está al otro lado de una conexión (docs/spec-v8-plugins-aiverse.md §2.2).</summary>
public enum ClientKind
{
    /// <summary>El usuario: el CLI <c>mymouse.exe</c> de la carpeta de MyMouse.</summary>
    User,

    /// <summary>Un comando que MyMouse lanzó como hook del usuario («Ejecutar comando» o un evento).</summary>
    Hook,

    /// <summary>Una orden o el servicio de un plugin activado.</summary>
    Plugin,

    /// <summary>Otra aplicación, aprobada por el usuario.</summary>
    App,
}

/// <summary>
/// La identidad de un cliente. <see cref="Name"/> es el nombre con el que sale en el log y en los avisos. <see cref="AllowedPermissions"/>
/// solo cuenta para plugins (lo que declara su manifiesto) y apps (lo que aprobó el usuario).
/// </summary>
public sealed record ClientIdentity(ClientKind Kind, string Name, IReadOnlySet<string> AllowedPermissions)
{
    public string? PluginId { get; init; }
    public string? ExePath { get; init; }
    public string? Sha256 { get; init; }

    /// <summary>Es el servicio de un plugin (entra por el WebSocket, §2.3), no una orden suya.</summary>
    public bool IsService { get; init; }

    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    public static ClientIdentity User(string name = "mymouse") => new(ClientKind.User, name, None);

    public static ClientIdentity Hook(string name) => new(ClientKind.Hook, name, None);

    public static ClientIdentity Plugin(string pluginId, IEnumerable<string> manifestPermissions) =>
        new(ClientKind.Plugin, pluginId, new HashSet<string>(manifestPermissions, StringComparer.Ordinal)) { PluginId = pluginId };

    /// <summary>El servicio de un plugin: el único que puede entrar por el WebSocket y recibir lo que MyMouse le manda.</summary>
    public static ClientIdentity PluginService(string pluginId, IEnumerable<string> manifestPermissions) =>
        Plugin(pluginId, manifestPermissions) with { IsService = true };

    public static ClientIdentity App(string name, string exePath, string sha256, IEnumerable<string> approved) =>
        new(ClientKind.App, name, new HashSet<string>(approved, StringComparer.Ordinal)) { ExePath = exePath, Sha256 = sha256 };
}

/// <summary>
/// Los tokens de <c>MYMOUSE_TOKEN</c>: MyMouse da uno a cada proceso que lanza (hook u orden de plugin) y ese proceso lo manda en
/// <c>initialize</c>. Son de un solo uso y caducan a los <see cref="Lifetime"/> si nadie los usa.
/// </summary>
public sealed class ApiTokens(TimeProvider? time = null)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (ClientIdentity Who, DateTimeOffset Expires)> _tokens = new(StringComparer.Ordinal);

    /// <summary>Un token nuevo para <paramref name="who"/>. <paramref name="token"/> solo para los vectores de prueba.</summary>
    public string Issue(ClientIdentity who, string? token = null)
    {
        Sweep();
        token ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_');
        _tokens[token] = (who, _time.GetUtcNow() + Lifetime);
        return token;
    }

    /// <summary>La identidad del token, o null si no existe, ya se usó o caducó.</summary>
    public ClientIdentity? Redeem(string token)
    {
        if (!_tokens.TryRemove(token, out var entry)) return null;
        return entry.Expires > _time.GetUtcNow() ? entry.Who : null;
    }

    private void Sweep()
    {
        var now = _time.GetUtcNow();
        foreach (var (token, entry) in _tokens)
            if (entry.Expires <= now) _tokens.TryRemove(token, out _);
    }
}
