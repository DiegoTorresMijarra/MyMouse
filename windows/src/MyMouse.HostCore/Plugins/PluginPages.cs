using System.Text.Json;
using System.Text.Json.Nodes;
using MyMouse.Api;

namespace MyMouse.HostCore.Plugins;

/// <summary>Una página de un plugin para abrir en el PC: su plugin, su nombre en el manifiesto y el fichero, dentro de la carpeta.</summary>
public sealed record PluginPageRequest(string PluginId, string PluginName, string Page, string Folder, string Path)
{
    /// <summary>El origen de las páginas del plugin: <c>https://&lt;id&gt;.plugin.mymouse/</c>. No sale a la red: lo sirve MyMouse.</summary>
    public string Origin => PluginPageContent.Origin(PluginId);

    public string StartUri => Origin + string.Join('/', Path.Split('/').Select(Uri.EscapeDataString));
}

/// <summary>El icono propio de un plugin en la bandeja: su .ico (null: el de MyMouse), el número que lleva encima (0: ninguno) y el texto de su tarjeta.</summary>
public sealed record PluginTrayIcon(string Id, string Name, string? IconPath, int Badge, string? Card);

/// <summary>
/// Las ventanas de las páginas de los plugins (docs/spec-v8-plugins-aiverse.md §8). Lo implementa MyMouse para Windows con WebView2;
/// sin ellas (<see cref="PluginManager.Pages"/> null), la bandeja manda <c>plugin.open</c> y <c>page.open</c> falla.
/// </summary>
public interface IPluginPages
{
    /// <summary>Abre la página, o la trae al frente si ya está abierta. Puede llamarse desde cualquier hilo.</summary>
    void Open(PluginPageRequest page);

    /// <summary>Manda un mensaje a las páginas abiertas del plugin (todas o solo <paramref name="page"/>). Devuelve a cuántas.</summary>
    int Post(string pluginId, string? page, string topic, JsonNode? data);

    /// <summary>Cierra todas las páginas del plugin (al desactivarlo, actualizarlo o desinstalarlo).</summary>
    void CloseAll(string pluginId);
}

/// <summary>Un mensaje de una página a su servicio: <c>mymouse.send(topic, data)</c>.</summary>
public sealed record PageMessage(string Topic, JsonNode? Data);

/// <summary>
/// Lo que las páginas necesitan y no depende de WebView2: qué fichero sirve cada dirección, con qué cabeceras (la política de
/// contenido que impide cargar nada de fuera), el script que pone <c>window.mymouse</c> y los mensajes del puente.
/// </summary>
public static class PluginPageContent
{
    public const string HostSuffix = ".plugin.mymouse";

    /// <summary>Lo más que puede pesar un mensaje de una página (su JSON).</summary>
    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>
    /// La política de contenido de las páginas: solo lo de su carpeta (y <c>data:</c>/<c>blob:</c> para imágenes y fuentes). Se
    /// permiten los scripts y estilos en línea de la propia página, pero ningún script de fuera, ni marcos, ni formularios que salgan.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
        "font-src 'self' data:; media-src 'self' data: blob:; connect-src 'self'; worker-src 'self'; frame-src 'none'; " +
        "object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public static string Origin(string pluginId) => $"https://{pluginId}{HostSuffix}/";

    /// <summary>¿Es <paramref name="uri"/> del origen del plugin?</summary>
    public static bool IsOwn(string pluginId, string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        string.Equals(u.Host, pluginId + HostSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// El fichero de la carpeta del plugin que corresponde a <paramref name="uri"/>, o null si no es de su origen, se sale de la
    /// carpeta, apunta a algo oculto (un segmento que empieza por punto) o no existe.
    /// </summary>
    public static string? Resolve(string pluginId, string folder, string uri)
    {
        if (!IsOwn(pluginId, uri)) return null;
        var path = new Uri(uri).AbsolutePath;
        var segments = new List<string>();
        foreach (var raw in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            string segment;
            try
            {
                segment = Uri.UnescapeDataString(raw);
            }
            catch (UriFormatException)
            {
                return null;
            }
            if (segment.Length == 0 || segment.StartsWith('.') || segment.IndexOfAny(['/', '\\', ':', '\0']) >= 0) return null;
            segments.Add(segment);
        }
        if (segments.Count == 0) return null;

        var root = System.IO.Path.GetFullPath(folder);
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine([root, .. segments]));
        var prefix = root.EndsWith(System.IO.Path.DirectorySeparatorChar) ? root : root + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(full) ? full : null;
    }

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".map"] = "application/json; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".otf"] = "font/otf",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".mp4"] = "video/mp4",
        [".webm"] = "video/webm",
        [".wasm"] = "application/wasm",
    };

    public static string ContentType(string path) => Types.GetValueOrDefault(System.IO.Path.GetExtension(path), "application/octet-stream");

    /// <summary>Las cabeceras de un fichero servido (separadas por CRLF, como las quiere WebView2).</summary>
    public static string Headers(string path) => string.Join("\r\n",
        "Content-Type: " + ContentType(path),
        "Content-Security-Policy: " + ContentSecurityPolicy,
        "X-Content-Type-Options: nosniff",
        "Cache-Control: no-store");

    /// <summary>Un mensaje de la página (el JSON de <c>postMessage</c>): <c>{topic, data}</c>. Null si no vale.</summary>
    public static PageMessage? ParseMessage(string? json)
    {
        if (json is null || json.Length > MaxMessageBytes) return null;
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (node is not JsonObject o || o["topic"] is not JsonValue t || !t.TryGetValue<string>(out var topic)) return null;
        if (topic.Length is 0 or > ApiProtocol.MaxTopicLength) return null;
        var data = o["data"]?.DeepClone();
        return new PageMessage(topic, data);
    }

    /// <summary>
    /// Lo que el puente de una página <c>tray</c> le dice a su ventana, no al servicio: cuánto mide su contenido (en px de CSS) o que
    /// se cierre. Null si el mensaje es otro.
    /// </summary>
    public static (double? Height, bool Close)? ParseTray(string? json)
    {
        if (json is null || json.Length > 200) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["topic"] is not null || o["type"] is not JsonValue v || !v.TryGetValue(out string? type)) return null;
            return type switch
            {
                "close" => (null, true),
                "size" when o["height"] is JsonValue h && h.TryGetValue(out double height) && height is > 0 and < 10000 => (height, false),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Lo que el servicio manda con <c>page.post</c>, para la página.</summary>
    public static string MessageJson(string topic, JsonNode? data) =>
        new JsonObject { ["type"] = "message", ["topic"] = topic, ["data"] = data?.DeepClone() }.ToJsonString();

    public static string ThemeJson(ApiTheme theme) =>
        new JsonObject { ["type"] = "theme", ["theme"] = ApiSession.ThemeJson(theme) }.ToJsonString();

    public static string LangJson(string lang) => new JsonObject { ["type"] = "lang", ["lang"] = lang }.ToJsonString();

    /// <summary>
    /// El script que MyMouse pone en cada página antes que el suyo (docs/spec-v8-plugins-aiverse.md §8): <c>window.mymouse</c> con
    /// <c>theme</c>, <c>lang</c>, <c>plugin</c>, <c>page</c>, <c>on(topic, fn)</c>, <c>send(topic, data)</c> y los eventos
    /// <c>themechange</c> y <c>langchange</c>; y las variables CSS del tema (<c>--mm-bg</c>, <c>--mm-accent</c>…).
    /// </summary>
    public static string BridgeScript(PluginPageRequest page, ApiTheme theme, string lang)
    {
        var init = new JsonObject
        {
            ["plugin"] = page.PluginId,
            ["page"] = page.Page,
            ["theme"] = ApiSession.ThemeJson(theme),
            ["lang"] = lang,
        };
        return BridgeTemplate.Replace("__INIT__", init.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), StringComparison.Ordinal);
    }

    private const string BridgeTemplate = """
        (() => {
          'use strict';
          if (window.mymouse) return;
          const webview = window.chrome && window.chrome.webview;
          if (!webview) return;
          const init = __INIT__;
          let theme = init.theme;
          let lang = init.lang;
          const handlers = new Map();
          const api = new EventTarget();

          const applyTheme = () => {
            const root = document.documentElement;
            if (!root) return;
            const bg = theme.background;
            const css = {
              '--mm-bg': bg[0],
              '--mm-bg-2': bg[1] || bg[0],
              '--mm-bg-3': bg[2] || bg[1] || bg[0],
              '--mm-background': 'linear-gradient(160deg, ' + bg.join(', ') + ')',
              '--mm-surface': theme.surface,
              '--mm-accent': theme.accent,
              '--mm-text': theme.text,
              '--mm-dim': theme.dim,
            };
            for (const [name, value] of Object.entries(css)) root.style.setProperty(name, value);
            root.dataset.mmTheme = theme.id;
            root.lang = lang;
          };

          Object.defineProperties(api, {
            plugin: { value: init.plugin, enumerable: true },
            page: { value: init.page, enumerable: true },
            theme: { get: () => theme, enumerable: true },
            lang: { get: () => lang, enumerable: true },
            on: {
              value: (topic, fn) => {
                if (typeof fn !== 'function') throw new TypeError('mymouse.on(topic, fn)');
                const key = String(topic);
                if (!handlers.has(key)) handlers.set(key, new Set());
                handlers.get(key).add(fn);
                return () => handlers.get(key).delete(fn);
              },
            },
            send: {
              value: (topic, data) => {
                webview.postMessage({ topic: String(topic), data: data === undefined ? null : data });
              },
            },
          });
          Object.freeze(api);
          Object.defineProperty(window, 'mymouse', { value: api, enumerable: true });

          webview.addEventListener('message', (e) => {
            const m = e.data;
            if (!m || typeof m !== 'object') return;
            if (m.type === 'message') {
              for (const fn of [...(handlers.get(m.topic) || [])]) {
                try { fn(m.data); } catch (err) { console.error(err); }
              }
            } else if (m.type === 'theme') {
              theme = m.theme;
              applyTheme();
              api.dispatchEvent(new CustomEvent('themechange', { detail: theme }));
            } else if (m.type === 'lang') {
              lang = m.lang;
              applyTheme();
              api.dispatchEvent(new CustomEvent('langchange', { detail: lang }));
            }
          });

          applyTheme();
          document.addEventListener('DOMContentLoaded', applyTheme, { once: true });

          // La de la bandeja: su ventana mide lo que su contenido y se cierra con Esc.
          if (init.page === 'tray') {
            document.addEventListener('DOMContentLoaded', () => {
              const body = document.body;
              new ResizeObserver(() => {
                const style = getComputedStyle(body);
                const height = body.getBoundingClientRect().height + parseFloat(style.marginTop) + parseFloat(style.marginBottom);
                webview.postMessage({ type: 'size', height: Math.ceil(height) });
              }).observe(body);
            }, { once: true });
            document.addEventListener('keydown', (e) => {
              if (e.key === 'Escape' && !e.defaultPrevented) webview.postMessage({ type: 'close' });
            });
          }
        })();
        """;
}
