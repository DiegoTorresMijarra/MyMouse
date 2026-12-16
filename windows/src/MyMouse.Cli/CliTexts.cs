using System.Globalization;

namespace MyMouse.Cli;

/// <summary>
/// Los textos del CLI, en español o en inglés según el idioma de Windows (el CLI puede no llegar a hablar con MyMouse, así que no
/// usa el idioma de MyMouse). Los nombres de órdenes, métodos y eventos no se traducen.
/// </summary>
internal sealed class CliTexts
{
    private readonly IReadOnlyDictionary<string, string> _texts;

    private CliTexts(IReadOnlyDictionary<string, string> texts) => _texts = texts;

    // Perezosos: los diccionarios se declaran más abajo y los inicializadores estáticos van en orden.
    private static CliTexts? _spanish;
    private static CliTexts? _english;

    public static CliTexts Spanish => _spanish ??= new(Es);

    public static CliTexts English => _english ??= new(En);

    public static CliTexts For(CultureInfo culture) => culture.TwoLetterISOLanguageName == "es" ? Spanish : English;

    public string this[string key] => _texts[key];

    public string F(string key, params object?[] args) => string.Format(CultureInfo.InvariantCulture, _texts[key], args);

    public bool Has(string key) => _texts.ContainsKey(key);

    /// <summary>Todas las claves, para comprobar que los dos idiomas tienen las mismas.</summary>
    internal static IEnumerable<(string Key, bool InSpanish, bool InEnglish)> Keys() =>
        Es.Keys.Union(En.Keys).Select(k => (k, Es.ContainsKey(k), En.ContainsKey(k)));

    private static readonly Dictionary<string, string> Es = new()
    {
        ["help"] = """
            mymouse: habla con MyMouse para Windows, que tiene que estar abierta.

            Uso:
              mymouse status [--json]                   Versión de MyMouse, móvil y modo
              mymouse notify <texto> [--title <título>] Enseña un aviso de Windows
              mymouse action list [--json]              Las acciones que se pueden lanzar
              mymouse action run <id>                   Lanza una acción (por ejemplo shape:circle o panel:0)
              mymouse key <teclas>                      Pulsa un atajo (por ejemplo ctrl+shift+t)
              mymouse type <texto>                      Escribe un texto en la ventana activa
              mymouse send <plugin> <tema> [json | -]   Manda un mensaje a un plugin (con - lo lee de la entrada)
              mymouse events [--json] [evento...]       Escribe los eventos según llegan, hasta Ctrl+C
              mymouse api schema [--json]               Los métodos y eventos de la API
              mymouse app list [--json]                 Las apps que aprobaste
              mymouse app revoke <app>                  Quita una app aprobada, por nombre o ruta
              mymouse plugin list [--json]              Los plugins instalados y su estado
              mymouse plugin install <archivo.zip | dueño/repo[/carpeta][@versión]>
                                                        Instala o actualiza un plugin desde un .zip o GitHub
              mymouse plugin link <carpeta> [--watch]   Lo usa desde su carpeta, para desarrollarlo (--watch: lo
                                                        recarga al cambiar algo)
              mymouse plugin enable|disable <id>        Activa o desactiva un plugin
              mymouse plugin uninstall <id>             Desinstala un plugin
              mymouse mcp [--allow-input]               Servidor MCP para agentes de IA (Claude Code…), por la entrada
                                                        y la salida estándar. --allow-input: también ratón y teclado
              mymouse --version

            Sale con 0 si todo fue bien, 1 si MyMouse no está abierta, 2 si la orden no es válida y 3 si MyMouse respondió con un error.
            Con --json escribe la respuesta de MyMouse tal cual.
            """,
        ["not_running"] = "MyMouse no está abierta (o es anterior a la v8). Ábrela y vuelve a probar.",
        ["closed"] = "MyMouse cerró la conexión.",
        ["unknown_command"] = "Orden desconocida: {0}. Mira «mymouse --help».",
        ["missing"] = "Falta {0}. Mira «mymouse --help».",
        ["extra"] = "Sobra «{0}». Mira «mymouse --help».",
        ["unknown_option"] = "Opción desconocida: {0}.",
        ["option_value"] = "{0} necesita un valor.",
        ["bad_json"] = "Los datos no son JSON válido: {0}",
        ["arg_text"] = "el texto",
        ["arg_id"] = "el id de la acción",
        ["arg_keys"] = "las teclas",
        ["arg_plugin"] = "el plugin",
        ["arg_topic"] = "el tema",
        ["arg_app"] = "la app (nombre o ruta)",
        ["arg_subcommand"] = "qué hacer ({0})",
        ["status_version"] = "MyMouse {0}",
        ["status_phone_usb"] = "Móvil: conectado por cable (app {0})",
        ["status_phone_other"] = "Móvil: conectado ({0}, app {1})",
        ["status_phone_off"] = "Móvil: no conectado",
        ["status_mode"] = "Modo: {0}",
        ["status_paused"] = "En pausa",
        ["mode_trackpad"] = "trackpad",
        ["mode_keyboard"] = "teclado",
        ["no_actions"] = "No hay acciones.",
        ["no_apps"] = "No hay apps aprobadas.",
        ["app_line"] = "  permisos: {0} · aprobada el {1}",
        ["app_no_permissions"] = "ninguno",
        ["revoked"] = "Quitada ({0}). La próxima vez que se conecte, MyMouse volverá a preguntar.",
        ["schema_methods"] = "Métodos (permiso entre corchetes):",
        ["schema_events"] = "Eventos:",
        ["schema_more"] = "Con --json, el esquema completo (JSON Schema).",
        ["events_listening"] = "Escuchando: {0}. Ctrl+C para salir.",
        ["events_lost"] = "Se perdieron eventos porque no se leían a tiempo; MyMouse cerró la suscripción.",
        ["err_not_allowed"] = "MyMouse no lo permite: {0}",
        ["err_not_found_action"] = "No hay ninguna acción «{0}». Mira «mymouse action list».",
        ["err_not_found_app"] = "No hay ninguna app aprobada «{0}». Mira «mymouse app list».",
        ["err_not_found_plugin"] = "No hay ningún plugin «{0}». Mira «mymouse plugin list».",
        ["err_plugin_not_running"] = "El plugin «{0}» no está instalado o no está funcionando. Mira «mymouse plugin list».",
        ["arg_plugin_id"] = "el id del plugin",
        ["arg_source"] = "el .zip del plugin o dueño/repo de GitHub",
        ["arg_folder"] = "la carpeta del plugin",
        ["plugin_preview_wait"] = "Mira la vista previa en MyMouse…",
        ["err_install_cancelled"] = "No se instaló: se canceló en la vista previa.",
        ["plugin_linked"] = "Enlazado: {0} {1}. Actívalo con «mymouse plugin enable {2}».",
        ["plugin_linked_enabled"] = "Enlazado: {0} {1}, activado.",
        ["plugin_updated"] = "Actualizado: {0} {1}, activado.",
        ["no_plugins"] = "No hay plugins instalados.",
        ["plugin_installed"] = "Instalado: {0} {1}. Actívalo con «mymouse plugin enable {2}».",
        ["plugin_enabled"] = "Activado: {0} ({1}).",
        ["plugin_disabled"] = "Desactivado: {0}.",
        ["plugin_uninstalled"] = "Desinstalado: {0}. Su configuración se queda.",
        ["state_disabled"] = "desactivado",
        ["state_starting"] = "arrancando",
        ["state_running"] = "funcionando",
        ["state_stopped"] = "parado",
        ["state_error"] = "con error",
        ["state_invalid"] = "no válido",
        ["err_not_found"] = "No existe: {0}",
        ["err_phone_not_connected"] = "El móvil no está conectado.",
        ["err_paused"] = "MyMouse está en pausa.",
        ["err_failed"] = "No se pudo: {0}",
        ["err_rate_limited"] = "Demasiados avisos seguidos. Espera unos segundos.",
        ["err_unsupported_api"] = "Esta MyMouse no habla la versión {0} de la API. Actualiza MyMouse o el CLI.",
        ["err_method"] = "Esta MyMouse no conoce «{0}». ¿Está actualizada?",
        ["err_params"] = "Datos no válidos para {0}: {1}",
        ["err_other"] = "MyMouse respondió con un error en {0} ({1}): {2}",
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["help"] = """
            mymouse: talks to MyMouse for Windows, which must be running.

            Usage:
              mymouse status [--json]                   MyMouse version, phone and mode
              mymouse notify <text> [--title <title>]   Shows a Windows notification
              mymouse action list [--json]              The actions you can run
              mymouse action run <id>                   Runs an action (for example shape:circle or panel:0)
              mymouse key <keys>                        Presses a shortcut (for example ctrl+shift+t)
              mymouse type <text>                       Types text into the active window
              mymouse send <plugin> <topic> [json | -]  Sends a message to a plugin (with - it reads standard input)
              mymouse events [--json] [event...]        Prints events as they arrive, until Ctrl+C
              mymouse api schema [--json]               The API methods and events
              mymouse app list [--json]                 The apps you approved
              mymouse app revoke <app>                  Removes an approved app, by name or path
              mymouse plugin list [--json]              Installed plugins and their state
              mymouse plugin install <file.zip | owner/repo[/folder][@version]>
                                                        Installs or updates a plugin from a .zip or GitHub
              mymouse plugin link <folder> [--watch]    Uses it from its folder, for developing it (--watch:
                                                        reloads it when something changes)
              mymouse plugin enable|disable <id>        Enables or disables a plugin
              mymouse plugin uninstall <id>             Uninstalls a plugin
              mymouse mcp [--allow-input]               MCP server for AI agents (Claude Code…), on standard input
                                                        and output. --allow-input: mouse and keyboard too
              mymouse --version

            Exits with 0 if everything went well, 1 if MyMouse is not running, 2 if the command is not valid and 3 if MyMouse answered with an error.
            With --json it prints MyMouse's answer as is.
            """,
        ["not_running"] = "MyMouse is not running (or is older than v8). Open it and try again.",
        ["closed"] = "MyMouse closed the connection.",
        ["unknown_command"] = "Unknown command: {0}. See \"mymouse --help\".",
        ["missing"] = "Missing {0}. See \"mymouse --help\".",
        ["extra"] = "Unexpected \"{0}\". See \"mymouse --help\".",
        ["unknown_option"] = "Unknown option: {0}.",
        ["option_value"] = "{0} needs a value.",
        ["bad_json"] = "The data is not valid JSON: {0}",
        ["arg_text"] = "the text",
        ["arg_id"] = "the action id",
        ["arg_keys"] = "the keys",
        ["arg_plugin"] = "the plugin",
        ["arg_topic"] = "the topic",
        ["arg_app"] = "the app (name or path)",
        ["arg_subcommand"] = "what to do ({0})",
        ["status_version"] = "MyMouse {0}",
        ["status_phone_usb"] = "Phone: connected by cable (app {0})",
        ["status_phone_other"] = "Phone: connected ({0}, app {1})",
        ["status_phone_off"] = "Phone: not connected",
        ["status_mode"] = "Mode: {0}",
        ["status_paused"] = "Paused",
        ["mode_trackpad"] = "trackpad",
        ["mode_keyboard"] = "keyboard",
        ["no_actions"] = "There are no actions.",
        ["no_apps"] = "There are no approved apps.",
        ["app_line"] = "  permissions: {0} · approved on {1}",
        ["app_no_permissions"] = "none",
        ["revoked"] = "Removed ({0}). Next time it connects, MyMouse will ask again.",
        ["schema_methods"] = "Methods (permission in brackets):",
        ["schema_events"] = "Events:",
        ["schema_more"] = "With --json, the full schema (JSON Schema).",
        ["events_listening"] = "Listening: {0}. Ctrl+C to quit.",
        ["events_lost"] = "Events were lost because they were not read in time; MyMouse closed the subscription.",
        ["err_not_allowed"] = "MyMouse does not allow it: {0}",
        ["err_not_found_action"] = "There is no action \"{0}\". See \"mymouse action list\".",
        ["err_not_found_app"] = "There is no approved app \"{0}\". See \"mymouse app list\".",
        ["err_not_found_plugin"] = "There is no plugin \"{0}\". See \"mymouse plugin list\".",
        ["err_plugin_not_running"] = "The plugin \"{0}\" is not installed or not running. See \"mymouse plugin list\".",
        ["arg_plugin_id"] = "the plugin id",
        ["arg_source"] = "the plugin .zip or owner/repo on GitHub",
        ["arg_folder"] = "the plugin folder",
        ["plugin_preview_wait"] = "See the preview in MyMouse…",
        ["err_install_cancelled"] = "Not installed: it was cancelled in the preview.",
        ["plugin_linked"] = "Linked: {0} {1}. Enable it with \"mymouse plugin enable {2}\".",
        ["plugin_linked_enabled"] = "Linked: {0} {1}, enabled.",
        ["plugin_updated"] = "Updated: {0} {1}, enabled.",
        ["no_plugins"] = "There are no plugins installed.",
        ["plugin_installed"] = "Installed: {0} {1}. Enable it with \"mymouse plugin enable {2}\".",
        ["plugin_enabled"] = "Enabled: {0} ({1}).",
        ["plugin_disabled"] = "Disabled: {0}.",
        ["plugin_uninstalled"] = "Uninstalled: {0}. Its settings stay.",
        ["state_disabled"] = "disabled",
        ["state_starting"] = "starting",
        ["state_running"] = "running",
        ["state_stopped"] = "stopped",
        ["state_error"] = "error",
        ["state_invalid"] = "not valid",
        ["err_not_found"] = "Not found: {0}",
        ["err_phone_not_connected"] = "The phone is not connected.",
        ["err_paused"] = "MyMouse is paused.",
        ["err_failed"] = "It failed: {0}",
        ["err_rate_limited"] = "Too many notifications in a row. Wait a few seconds.",
        ["err_unsupported_api"] = "This MyMouse does not speak version {0} of the API. Update MyMouse or the CLI.",
        ["err_method"] = "This MyMouse does not know \"{0}\". Is it up to date?",
        ["err_params"] = "Invalid data for {0}: {1}",
        ["err_other"] = "MyMouse answered {0} with an error ({1}): {2}",
    };
}
