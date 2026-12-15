namespace MyMouse.Plugins;

/// <summary>Constantes del contrato de plugins (plugins/PLUGINS.md). La versión de la API sube solo con cambios que rompen.</summary>
public static class PluginApi
{
    /// <summary>La versión del contrato que habla esta biblioteca.</summary>
    public const int Version = 1;

    /// <summary>Versiones que MyMouse sabe cargar.</summary>
    public static readonly IReadOnlyList<int> Supported = [1];

    /// <summary>Nombre del manifiesto dentro de la carpeta del plugin.</summary>
    public const string ManifestFile = "plugin.json";

    /// <summary>Argumento con el que MyMouse pasa la tubería al ejecutable: <c>--pipe &lt;nombre&gt;</c>.</summary>
    public const string PipeArgument = "--pipe";

    /// <summary>Tamaño máximo de una línea (un mensaje), en bytes UTF-8 sin el salto de línea.</summary>
    public const int MaxLineBytes = 1024 * 1024;

    public const int MaxIdLength = 40;
    public const int MaxNameLength = 40;
    public const int MaxAuthorLength = 60;
    public const int MaxActions = 20;
    public const int MaxCardText = 120;
    public const int MaxCardButtons = 3;
    public const int MaxButtonText = 24;
    public const int MaxNotifyText = 200;
    public const int MaxLogText = 2000;
    public const int MaxTopicLength = 64;

    /// <summary>Segundos que tiene el plugin para conectarse a la tubería y mandar <c>hello</c>.</summary>
    public const int HelloTimeoutSeconds = 10;

    /// <summary>Segundos que MyMouse espera tras <c>stop</c> antes de matar el proceso.</summary>
    public const int StopTimeoutSeconds = 3;

    /// <summary>Si el plugin se cae dos veces en menos de este tiempo, queda desactivado.</summary>
    public const int CrashWindowSeconds = 60;

    /// <summary>Idiomas que manda MyMouse en <c>welcome</c>.</summary>
    public static readonly IReadOnlyList<string> Languages = ["es", "en"];
}
