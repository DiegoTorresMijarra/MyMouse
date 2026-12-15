using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyMouse.Api;

/// <summary>Una app que el usuario aprobó: por ruta y huella del ejecutable, con los permisos que concedió.</summary>
public sealed record ApprovedApp(string Name, string Path, string Sha256, IReadOnlyList<string> Permissions, DateTimeOffset ApprovedAt);

/// <summary>Lo que se enseña al usuario la primera vez que una app llama (docs/spec-v8-plugins-aiverse.md §2.4).</summary>
public sealed record AppApprovalRequest(string Name, string ClientName, string Path, string Sha256, IReadOnlyList<string> Permissions);

/// <summary>Pregunta al usuario si una app puede usar MyMouse. En Windows es un diálogo; en los tests, una función.</summary>
public interface IAppApprover
{
    Task<bool> ApproveAsync(AppApprovalRequest request, CancellationToken ct);
}

/// <summary>
/// Las apps aprobadas, en un fichero JSON (<c>apps.json</c> en la carpeta de MyMouse). Una aprobación vale para una ruta y una huella
/// (SHA-256) concretas: si el ejecutable cambia o pide un permiso que no tenía, se vuelve a preguntar.
/// </summary>
public sealed class AppApprovals(string? filePath, TimeProvider? time = null)
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private List<ApprovedApp>? _apps;

    /// <summary>Si no se pudo leer o guardar el fichero.</summary>
    public event Action<string>? Problem;

    public IReadOnlyList<ApprovedApp> List()
    {
        lock (_gate) return [.. Apps];
    }

    /// <summary>La aprobación de esa ruta y huella, si cubre todos los permisos <paramref name="requested"/> que se hacen cumplir.</summary>
    public ApprovedApp? Find(string path, string sha256, IEnumerable<string> requested)
    {
        lock (_gate)
        {
            var app = Apps.FirstOrDefault(a => SamePath(a.Path, path) && string.Equals(a.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
            if (app is null) return null;
            var needed = requested.Where(ApiPermissions.Enforced.Contains);
            return needed.All(p => app.Permissions.Contains(p)) ? app : null;
        }
    }

    /// <summary>Guarda la aprobación; sustituye la que hubiera para esa ruta.</summary>
    public ApprovedApp Approve(AppApprovalRequest request)
    {
        var app = new ApprovedApp(request.Name, request.Path, request.Sha256,
            [.. request.Permissions.Where(ApiPermissions.Enforced.Contains).Distinct(StringComparer.Ordinal)], _time.GetUtcNow());
        lock (_gate)
        {
            Apps.RemoveAll(a => SamePath(a.Path, request.Path));
            Apps.Add(app);
            Save();
        }
        return app;
    }

    /// <summary>Quita las aprobaciones cuya ruta o nombre es <paramref name="app"/>. Devuelve cuántas quitó.</summary>
    public int Revoke(string app)
    {
        lock (_gate)
        {
            var removed = Apps.RemoveAll(a => SamePath(a.Path, app) || string.Equals(a.Name, app, StringComparison.OrdinalIgnoreCase));
            if (removed > 0) Save();
            return removed;
        }
    }

    /// <summary>La huella SHA-256 de un fichero, en hexadecimal en minúsculas.</summary>
    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private List<ApprovedApp> Apps => _apps ??= Load();

    private List<ApprovedApp> Load()
    {
        if (filePath is null || !File.Exists(filePath)) return [];
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(filePath))?["apps"] as JsonArray ?? [];
            var list = new List<ApprovedApp>();
            foreach (var item in root)
            {
                if (item is not JsonObject o) continue;
                var name = (string?)o["name"];
                var path = (string?)o["path"];
                var sha = (string?)o["sha256"];
                if (name is null || path is null || sha is null) continue;
                var perms = (o["permissions"] as JsonArray)?.Select(p => (string?)p).OfType<string>().ToList() ?? [];
                var at = DateTimeOffset.TryParse((string?)o["approvedAt"], out var parsed) ? parsed : DateTimeOffset.MinValue;
                list.Add(new ApprovedApp(name, path, sha, perms, at));
            }
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            Problem?.Invoke($"No se pudo leer {filePath}: {ex.Message}");
            return [];
        }
    }

    private void Save()
    {
        if (filePath is null) return;
        var apps = new JsonArray();
        foreach (var a in Apps)
        {
            apps.Add(new JsonObject
            {
                ["name"] = a.Name,
                ["path"] = a.Path,
                ["sha256"] = a.Sha256,
                ["permissions"] = new JsonArray([.. a.Permissions.Select(p => (JsonNode)p)]),
                ["approvedAt"] = a.ApprovedAt.ToString("O"),
            });
        }
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(filePath))!);
            var json = new JsonObject { ["apps"] = apps }.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            var temp = filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem?.Invoke($"No se pudo guardar {filePath}: {ex.Message}");
        }
    }
}
