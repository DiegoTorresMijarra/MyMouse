# MyMouse — v8: API, CLI, hooks, plugins y AiVerse

> Base: la [v7.9](releases/v7.9.md), el [protocolo móvil ↔ PC](../protocol/PROTOCOL.md) y la [investigación](investigacion-plugins.md) con las decisiones de la entrevista (§8 de ese documento).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-26.
>
> Estado: **rehecha el 15-12-2026** con las decisiones de Diego en la entrevista. Sustituye a la primera versión de esta spec (revisada el mismo día) y al contrato provisional `plugins/PLUGINS.md`. Lo decidido por Diego se marca *(Diego)*. Lo marcado con *(decisión)* se propuso sin él y queda así mientras no diga lo contrario. Pendiente de que Diego revise los *(decisión)*. Lo que falta comprobar está en §14.

## 0. Objetivo
*(Diego)* «Ir a por todas desde el inicio»: dejar una **base sólida para que otras aplicaciones se integren con MyMouse**, no solo un sistema de plugins. El modelo es **Stream Deck**: plugins en procesos aparte, una API común y páginas HTML que pinta la app. De **herdr** se toman tres ideas: el CLI es la API, un esquema publicado y órdenes declaradas en el manifiesto.

El primer plugin sigue siendo **AiVerse**: un panel con las sesiones de los agentes de código (sesiones, subagentes, contexto y consumo), primero en Windows y después en el móvil.

**Fuera de la v8:**
- tienda de plugins y actualizaciones automáticas;
- SDK oficiales: quedan como idea sin versión *(Diego)*;
- plugins que solo vivan en el móvil, y plugins por Bluetooth;
- responder a las sesiones desde AiVerse;
- MyMouse para macOS o Linux. La API se diseña sin depender de Windows, pero solo se implementa Windows *(Diego)*.

## 1. Cómo encaja todo
Hay **una sola API** (§3), en JSON-RPC 2.0, y varias formas de usarla:

```
                ┌──────────────── MyMouse para Windows ────────────────┐
  CLI mymouse ─►│ tubería del usuario  ┐                               │
  hooks ───────►│                      ├─► API (JSON-RPC 2.0) ─► acciones, ratón, teclado,
  apps externas►│                      │                            toolbox, avisos, temas, eventos
  servidor MCP ►│ (mymouse mcp)        ┘                               │
  servicios de ►│ WebSocket local con token por plugin                 │
  plugins       │                                                      │
  páginas HTML ◄┤ WebView2 en el PC · 127.0.0.1:47801 en el móvil      │
                └──────────────────────────────────────────────────────┘
```

| Forma | Quién empieza | Transporte | Para qué | Versión |
|---|---|---|---|---|
| **CLI `mymouse`** | El usuario o un script | Tubería del usuario | Decirle algo a MyMouse o preguntarle | v8.0 |
| **Hooks** | MyMouse, cuando pasa algo | Lanza un comando; el comando vuelve por la tubería si quiere | Reaccionar a formas, gestos, botones y eventos | v8.0 |
| **Apps externas** | Otra aplicación | Tubería del usuario, aprobada una vez | Integrar otra app con MyMouse | v8.0 |
| **Plugins** | MyMouse (servicio) o una acción (órdenes) | WebSocket local (servicio) y tubería (órdenes) | Ventana, tarjeta, páginas, acciones propias | v8.1 |
| **Servidor MCP** | Un agente de código | stdio (`mymouse mcp`) → tubería | Que un agente use MyMouse | v8.2 |

## 2. Transporte e identidad
### 2.1. Formato
- **JSON-RPC 2.0** *(Diego)*: peticiones (`id`, `method`, `params`) con respuesta (`result` o `error`), y notificaciones sin `id`.
- **Un mensaje por línea**, en UTF-8 y terminado en `\n`, sin saltos dentro, como la entrada y salida de MCP *(Diego)*. En el WebSocket, **un mensaje por trama de texto**.
- Máximo **1 MiB** por mensaje *(decisión)*.
- Los campos que no se conocen se ignoran. Un método que no se conoce responde `-32601`.

### 2.2. La tubería del usuario
*(Diego)* Es para el CLI, los hooks, las apps externas y las órdenes de los plugins.
- **Nombre:** `\\.\pipe\mymouse-<SID del usuario>` *(decisión)*. Sus permisos de Windows (ACL) solo dejan entrar al usuario actual. En otros sistemas sería un socket Unix en el directorio de ejecución del usuario, con el mismo protocolo.
- **Variable de entorno:** MyMouse pone `MYMOUSE_SOCKET` a los procesos que lanza: hooks, órdenes de plugins y servicios. El CLI la usa si existe y, si no, calcula el nombre.
- **Quién llama:**
  - MyMouse lee el proceso que se conecta (en Windows, `GetNamedPipeClientProcessId`) y la ruta de su ejecutable.
  - Los procesos que lanza MyMouse (hooks y órdenes de plugins) reciben además `MYMOUSE_TOKEN`, un token de un solo uso que los identifica (hook del usuario o plugin X).
  - El ejecutable `mymouse.exe` de la carpeta de instalación de MyMouse (en su subcarpeta `bin`, §4) cuenta como **el propio usuario**.

### 2.3. El WebSocket de los servicios de plugins
*(Diego)* Como Stream Deck.
- MyMouse escucha en `ws://127.0.0.1:<puerto libre>`, elegido al arrancar *(decisión)*.
- Al lanzar el servicio de un plugin le pasa `--port <puerto> --token <token>` y también las variables `MYMOUSE_PORT` y `MYMOUSE_TOKEN`. El token es nuevo en cada arranque y solo vale para ese plugin.
- El primer mensaje tiene que ser `initialize` con ese token (§3.1). Sin él, MyMouse cierra la conexión.
- **Se rechaza cualquier conexión que traiga cabecera `Origin`**, porque un plugin no es un navegador. Así una página web no puede hablar con este WebSocket *(decisión, por el aviso de MCP sobre DNS rebinding)*.

### 2.4. Apps externas
*(Diego)* La primera vez que un ejecutable desconocido llama a `initialize` por la tubería, MyMouse enseña:

> «**<nombre del ejecutable>** quiere controlar MyMouse» · ruta · firma (si la tiene) · permisos que pide · **Permitir** / **Ahora no**

- La aprobación se guarda **por ruta y huella (SHA-256) del ejecutable** *(decisión)*. Si el ejecutable cambia o pide un permiso nuevo, se vuelve a preguntar.
- Se ve y se quita en la página «Plugins», en la sección **«Apps conectadas»**.
- **No preguntan:** el CLI `mymouse`, los hooks del usuario y las órdenes de plugins ya activados, que se identifican por su token *(Diego)*.

**Lo que esto protege y lo que no:** la aprobación evita que una app use la API **por su cuenta y sin que lo sepas**. No impide que un programa que ya corre con tu usuario lance `mymouse.exe`, porque eso lo puede hacer cualquier programa de tu usuario: es el mismo modelo que herdr. Se dice así en la guía y en la página «Plugins».

## 3. La API (versión 1)
### 3.1. Conexión
1. El cliente manda `initialize {api: 1, client: {name, version}, token?, permissions: [...]}`.
2. MyMouse responde `{api: 1, mymouse: {version}, lang, theme, granted: [...]}`.
   - `granted`: los permisos concedidos, que pueden ser menos que los pedidos.
   - `theme`: el objeto del contrato provisional, con `id`, `background`, `surface`, `accent`, `text`, `dim` y `stars`.
3. El cliente manda la notificación `initialized`.

Antes de eso, cualquier otro método responde `not_initialized`. Si MyMouse no conoce la versión de `api` que se pide, responde `unsupported_api` con las versiones que sí conoce.

### 3.2. Métodos
Los nombres llevan puntos, como en herdr *(decisión)*. La **fuente de verdad** es el JSON Schema de §3.5. Esta tabla es el primer borrador.

> **Al implementar la v8.0 (15-12-2026)** cambió esto *(decisión)*, y [`api/README.md`](../api/README.md) ya lo recoge:
> - `input.key {keys}` usa la sintaxis de las acciones (`ctrl+shift+t`, o varias con comas) y sustituye a `input.key {key, down?}` y a `input.shortcut`. Mantener teclas pulsadas no entra en la versión 1, para que ninguna se quede pulsada si el cliente se cae.
> - Hay `events.unsubscribe`.
> - Los ids de `action.list` son `shape:<forma>`, `panel:<n>`, `mymouse:pause|lock|keyboard` y, en la v8.1, `plugin:<id>/<acción>`.
> - En pausa, `input.*` y `action.run` dan `paused`, salvo `mymouse:pause`.
> - `toolbox.*`, `page.post`, `plugin.send` y `plugin.*` llegan con la plataforma de plugins (v8.1). Hasta entonces dan `-32601`.

| Método | Quién | Permiso | Qué hace |
|---|---|---|---|
| `ping` | todos | — | Responde `pong` |
| `status.get` | todos | — | Versión de MyMouse, móvil conectado (sí/no, cable o Bluetooth, versión de la app) y modo actual |
| `theme.get` · `lang.get` | todos | — | Tema e idioma actuales |
| `events.subscribe {events}` | todos | `events` para formas, gestos y botones | Recibir eventos (§3.3) como notificaciones `event` |
| `notify.show {title?, text}` | todos | `notify` | Aviso de Windows con el nombre del cliente |
| `action.list` | todos | `actions` | Acciones de MyMouse y de los plugins (formas, gestos, botones del panel) |
| `action.run {id}` | todos | `actions` | Ejecuta una acción |
| `input.move {dx, dy}` · `input.click {button}` · `input.scroll {v, h}` | todos | `input` | Ratón |
| `input.key {key, down?}` · `input.shortcut {keys}` · `input.text {text}` | todos | `input` | Teclado; las teclas con los mismos nombres que en las acciones de MyMouse |
| `toolbox.setCard {text, buttons}` · `toolbox.clearCard` | plugins | `toolbox` | Su tarjeta en la toolbox |
| `page.post {page, topic, data}` | plugins | `pages` | Datos para sus páginas HTML, en el PC y en el móvil (§8) |
| `plugin.send {plugin, topic, data}` | todos | `actions` | Manda un mensaje al servicio de un plugin (p. ej. los hooks de los agentes a AiVerse, §12) |
| `log.write {level, text}` | todos | — | Una línea en el log de MyMouse, con el nombre del cliente |
| `plugin.list` · `plugin.install` · `plugin.link` · `plugin.enable` · `plugin.disable` · `plugin.uninstall` | solo el usuario (CLI) | `plugins.manage` | Gestionar plugins (§9) |
| `app.list` · `app.revoke` | solo el usuario (CLI) | `plugins.manage` | Gestionar las apps aprobadas |

**MyMouse → servicio de un plugin** (notificaciones):
- `plugin.open`: el usuario pulsó su entrada de la bandeja.
- `plugin.action {id, from}`: se ejecutó una de sus acciones, desde una forma, un gesto, un botón o su tarjeta.
- `plugin.message {from, topic, data}`: llegó un `plugin.send`.
- `page.event {page, topic, data}`: algo pulsado en una de sus páginas.
- `theme.changed`, `lang.changed`, `event`.
- `plugin.stop`: debe cerrarse.

### 3.3. Eventos
Son los mismos para `events.subscribe` y para los hooks (§5) *(Diego: el mismo JSON)*:

| Evento | Datos | Permiso |
|---|---|---|
| `phone.connected` · `phone.disconnected` | transporte (`usb`/`bluetooth`), versión de la app | — |
| `mode.changed` | `trackpad`, `keyboard`, `gestures`… | — |
| `shape.recognized` | nombre de la forma | `events` |
| `gesture.triggered` | gesto | `events` |
| `panel.pressed` | botón del panel de widgets | `events` |
| `action.ran` | id de la acción y quién la lanzó | `events` |
| `theme.changed` · `lang.changed` | tema o idioma | — |
| `mymouse.started` · `mymouse.stopping` | — | — |

Los eventos llevan una marca de tiempo. Si un suscriptor se queda atrás (más de 1000 pendientes), recibe la notificación `events.lost` y se le cierra la suscripción, como en herdr *(decisión)*. Lo que lanza `action.run` sale solo como `action.ran`, no además como `shape.recognized` o `panel.pressed`.

### 3.4. Errores
Códigos de JSON-RPC (`-32700`, `-32600`, `-32601`, `-32602`, `-32603`) y, para los de MyMouse, `-32000` con un código de texto en `error.data.code` *(decisión, como herdr)*:
- `not_initialized` y `unsupported_api`;
- `not_allowed`: falta el permiso o el usuario no lo concedió;
- `not_found`: la acción, el plugin o la página no existen;
- `phone_not_connected`;
- `rate_limited`;
- `invalid_token`;
- `paused` y `failed` *(añadidos al implementar)*.

`events_lost` no es un error sino la notificación `events.lost` (§3.3).

### 3.5. Fuente de verdad
*(Diego)*
- Un **JSON Schema** de la API en `api/mymouse-api.schema.json`, con los métodos, los parámetros, las respuestas, los errores y los eventos. Se publica también con `mymouse api schema --json`.
- Una **guía** escrita con ejemplos: `api/README.md`.
- **Vectores de ejemplo** en `api/vectors/`. Los tests de Windows comprueban que el código acepta y produce lo que dice el esquema.

## 4. CLI `mymouse`
Un ejecutable pequeño que se instala con MyMouse y se añade al `PATH` *(decisión)*. Habla con la MyMouse que está abierta por la tubería. Si MyMouse no está abierta, lo dice y sale con código 1; no la arranca.

```bash
mymouse status [--json]
mymouse notify "Build lista" [--title "CI"]
mymouse action list
mymouse action run <id>
mymouse key ctrl+shift+t
mymouse type "texto"
mymouse send <plugin> <topic> [json | -]
mymouse events [--json] [evento...]
mymouse api schema [--json]
mymouse plugin list | install <zip|dueño/repo> | link <carpeta> | enable <id> | disable <id> | uninstall <id>
mymouse app list | revoke <app>
mymouse mcp
```

- `mymouse send … -` lee el JSON de la entrada estándar, para encadenarlo con los hooks de los agentes.
- `mymouse events` deja la suscripción abierta y escribe un evento por línea.
- `mymouse mcp` es el servidor MCP (§10).
- Sale con 0 si fue bien y con otro código si no. Con `--json` escribe la respuesta tal cual.

> **Al implementarlo (15-12-2026)** quedó así *(decisión)*, y [`api/README.md`](../api/README.md) §9 lo recoge:
> - Va en `{app}\bin\mymouse.exe` y no junto a `MyMouse.exe`, porque en Windows `mymouse.exe` y `MyMouse.exe` son el mismo nombre de fichero. El instalador añade `{app}\bin` al PATH del usuario (una opción marcada por defecto) y lo quita al desinstalar; así `adb.exe` no entra en el PATH. En el .zip va en `bin\`.
> - Códigos de salida: **0** bien, **1** MyMouse no está abierta (o cerró la conexión), **2** orden no válida, **3** MyMouse respondió con un error. Los errores van a la salida de errores, en el idioma de Windows (español o inglés).
> - Cada orden pide solo el permiso que necesita. `mymouse events` sin nombres se suscribe a todos; sin `--json` escribe `hora evento datos`, con `--json` el objeto `{event, time, data}`. Ctrl+C sale con 0; si MyMouse corta la suscripción (`events.lost`), sale con 3.
> - `mymouse api schema` sin `--json` enseña la lista de métodos y eventos con su permiso; no necesita a MyMouse abierta.
> - `mymouse send` ya existe, pero `plugin.send` llega en la v8.1: hasta entonces MyMouse responde que no conoce el método. `mymouse plugin` y `mymouse mcp` dicen en qué versión llegan y salen con 2.
> - Es un ejecutable autocontenido y recortado: no necesita .NET instalado.
>
> **En la v8.1 (15-12-2026)** *(decisión)*:
> - `mymouse plugin list | install <zip> | enable <id> | disable <id> | uninstall <id>` funcionan. `install` manda la ruta completa del `.zip`. Instalar desde GitHub y `plugin link` llegan con la tarea «Instalar plugins»: hasta entonces dicen que llegan más adelante y salen con 2.
> - `mymouse send` funciona; si el plugin no existe o no está funcionando, sale con 3.
> - Si existe `MYMOUSE_TOKEN` (lo lanzó MyMouse: un hook o una orden de un plugin), el CLI lo manda en `initialize` y cuenta como ese hook o plugin. Como el token es de un solo uso, si MyMouse responde `invalid_token` el CLI vuelve a conectarse sin token y cuenta como el usuario. No abre nada nuevo: cualquier programa del usuario ya puede lanzar el CLI (api/README.md §4).
>
> **Con «Instalar plugins» (15-12-2026)** *(decisión)*: `mymouse plugin install <zip | dueño/repo[/carpeta][@versión]>` y `mymouse plugin link <carpeta> [--watch]` funcionan. Lo que termina en `.zip` o es un fichero va con su ruta completa; lo demás se manda tal cual y MyMouse lo lee como GitHub. Las dos órdenes avisan de que la vista previa está en MyMouse y esperan la respuesta; si el usuario la cancela, salen con 3.

## 5. Hooks
*(Diego)* Los hay de dos tipos, y los dos reciben el mismo JSON.

**Del usuario:**
- Un tipo de acción nuevo, **«Ejecutar comando»**, que se puede asignar a formas, gestos y botones del panel, igual que un atajo o abrir una app. Es la idea «Scripts desde gestos» del roadmap.
- Una página **«Eventos»** en los ajustes de MyMouse, para asignar comandos a los eventos de §3.3.

**De los plugins:** se declaran en el manifiesto con `events` (§7).

Cómo se ejecutan *(decisión, como Claude Code y herdr)*:
- El comando es una **lista de argumentos, sin shell**. Quien quiera PowerShell lo pone como primer argumento.
- Carpeta de trabajo: la del plugin, o la que elija el usuario.
- Entrada estándar: el JSON del evento (`{event, time, data}`).
- Variables de entorno: `MYMOUSE_EVENT`, `MYMOUSE_EVENT_JSON`, `MYMOUSE_SOCKET` y `MYMOUSE_TOKEN`.
- **Solo avisan:** el código de salida se anota en el log y no cancela nada.
- Se ejecutan en paralelo, sin ventana de consola, y se cortan a los **30 s** (cambiable por hook).
- Si un hook falla tres veces seguidas, la página «Eventos» lo marca con un aviso.

> **Al implementarlo (15-12-2026)** quedó así *(decisión)*:
> - «Ejecutar comando» se puede poner en las **formas** (también en las reglas por app) y en los **botones del panel**. Los gestos de 3 dedos no tienen acciones que se puedan cambiar: para ellos está el evento `gesture.triggered` en la página «Eventos».
> - En `gestures.json` es `{ "type": "command", "command": ["programa", "arg"...], "cwd": "…", "timeout": 30 }`; `cwd` y `timeout` son opcionales. Una forma recibe `shape.recognized`, un botón `panel.pressed` y el botón Probar del editor un `action.ran` de prueba (`id: "test"`). Si el programa no arranca, la forma sale como error; si arranca, MyMouse no espera a que termine.
> - En el editor se escribe como una línea de órdenes con las reglas de comillas de Windows y se guarda como lista.
> - La página «Eventos» es la tercera pestaña del editor (Formas · Widgets · Eventos). Se guarda en `%APPDATA%\MyMouse\hooks.json` (`{ "hooks": [ { "event", "command", "cwd", "timeout", "enabled" } ] }`). Cada comando se puede desactivar y probar con un evento de ejemplo.
> - Sin carpeta de trabajo, los comandos usan la carpeta del usuario. La salida (los últimos 2000 caracteres) va al log si el comando falla.
> - Para que un hook que provoca su propio evento no entre en bucle, cada uno se lanza como mucho 10 veces cada 10 s.
> - Los de `mymouse.stopping` se lanzan antes de que MyMouse se cierre y siguen solos.
> - Los hooks de los plugins (`events` del manifiesto) llegan con la plataforma de plugins (v8.1).

## 6. Permisos
*(Diego)* **MyMouse los hace cumplir** en cada método de su API. Lo que un plugin o una app haga fuera de MyMouse (ficheros, red) no se puede impedir: esos permisos se declaran para que el usuario lo sepa.

| Permiso | Qué deja hacer | ¿Lo hace cumplir MyMouse? |
|---|---|---|
| `notify` | Avisos de Windows | Sí |
| `actions` | Ver y lanzar acciones, y mandar mensajes a plugins | Sí |
| `input` | Mover el ratón y pulsar teclas | Sí. Al aprobar se avisa en rojo: «Podrá controlar el ratón y el teclado» |
| `events` | Saber qué formas, gestos y botones se usan | Sí |
| `toolbox` | Su tarjeta en la toolbox (solo plugins) | Sí |
| `pages` | Páginas HTML en el PC y en el móvil (solo plugins) | Sí |
| `plugins.manage` | Instalar y gestionar plugins y apps (solo el CLI del usuario) | Sí |
| `agents.hooks` | Instala hooks en los agentes de código | No, solo informa |
| `network` | Se conecta a internet | No, solo informa |
| `files.read:<ruta>` · `files.write:<ruta>` | Lee o escribe en esa carpeta | No, solo informa |

## 7. Plugins
### 7.1. Qué es un plugin
*(Diego)* Una carpeta con `plugin.json` que declara **órdenes** y, si quiere, un **servicio**:
- **Órdenes:** comandos que MyMouse lanza cuando toca: al ejecutar una de sus acciones o cuando pasa un evento. Son de corta vida y hablan con MyMouse por la tubería (`MYMOUSE_SOCKET` y `MYMOUSE_TOKEN`), normalmente con el CLI.
- **Servicio:** un proceso que vive mientras el plugin está activo y habla con MyMouse por el WebSocket (§2.3). Lo necesita lo que tiene estado: una tarjeta viva, datos para las páginas o una ventana propia (AiVerse).

Un plugin puede tener solo órdenes (un atajo complejo, una integración sencilla), solo servicio, o las dos cosas.

### 7.2. Manifiesto
```json
{
  "id": "aiverse",
  "name": { "es": "AiVerse", "en": "AiVerse" },
  "version": "1.0.0",
  "api": 1,
  "minMyMouse": "8.1",
  "author": "TheCoop",
  "platforms": ["windows"],
  "permissions": ["notify", "toolbox", "pages", "agents.hooks", "files.read:%USERPROFILE%\\.claude"],
  "service": { "command": ["AiVerse.exe"] },
  "tray": true,
  "actions": [
    { "id": "open", "name": { "es": "Abrir AiVerse", "en": "Open AiVerse" } },
    { "id": "export", "name": { "es": "Exportar consumo", "en": "Export usage" }, "command": ["AiVerse.exe", "--export"] }
  ],
  "events": [{ "on": "phone.connected", "command": ["AiVerse.exe", "--refresh"] }],
  "pages": {
    "panel": { "path": "ui/index.html", "pc": true, "phone": true },
    "settings": { "path": "ui/settings.html", "pc": true }
  }
}
```
- Las reglas de `id`, `name`, `version`, `author` y las rutas dentro de la carpeta (sin `..`, sin unidad ni raíz) se toman del contrato provisional, que ya tiene tests *(decisión)*.
- **`api`** es la versión de la API. **`minMyMouse`** es la versión mínima de MyMouse: si la que está instalada es más vieja, no se carga y se dice por qué.
- **`platforms`**: `windows`, y en el futuro `macos` o `linux`.
- **`command`**: lista de argumentos, relativa a la carpeta del plugin. Sin shell.
- Una acción **con `command`** se lanza como orden. Una acción **sin `command`** se manda al servicio como `plugin.action`.
- **`tray: true`** añade su entrada al menú de la bandeja. Abre la página `panel` si la hay y, si no, manda `plugin.open` al servicio.

### 7.3. Ciclo del servicio
Se mantiene lo del contrato provisional *(decisión)*:
1. Arranca al activar el plugin y al abrir MyMouse.
2. Tiene **10 s** para conectarse y mandar `initialize`.
3. Para pararlo, MyMouse manda `plugin.stop` y, si sigue vivo a los **3 s**, lo mata.
4. Si se cae, se reintenta una vez. Si vuelve a caer en menos de **1 minuto**, queda desactivado con un aviso.
5. Salir con código 0 no cuenta como caída.

> **Al implementarlo (15-12-2026)** quedó así *(decisión)*, y [`api/README.md`](../api/README.md) §12 lo recoge:
> - **Dónde:** los plugins en `%LOCALAPPDATA%\MyMouse\plugins\<id>`, su configuración en `%APPDATA%\MyMouse\plugin-config\<id>` y su estado en `%LOCALAPPDATA%\MyMouse\plugin-state\<id>`. Qué está activado y qué permisos aceptó el usuario va en `%APPDATA%\MyMouse\plugins.json` (`{ "plugins": { "<id>": { "enabled", "approved": [...] } } }`).
> - **Permisos:** al activar un plugin, MyMouse pregunta por sus permisos la primera vez y cuando aparece alguno nuevo. Una actualización que pide permisos nuevos lo deja desactivado hasta que se vuelvan a aceptar.
> - **El servicio** recibe, además de `--port` y `--token`, `MYMOUSE_PORT`, `MYMOUSE_TOKEN`, `MYMOUSE_SOCKET`, `MYMOUSE_PLUGIN_ID`, `MYMOUSE_PLUGIN_DIR`, `MYMOUSE_PLUGIN_CONFIG_DIR`, `MYMOUSE_PLUGIN_STATE_DIR` y `MYMOUSE_LANG`. Su carpeta de trabajo es la del plugin. Entra con los permisos del manifiesto, nunca con `plugins.manage`. Su token no vale en la tubería.
> - **Lo que le llega:** `plugin.action {id, from}` (`from`: `shape`, `panel`, `card`, `tray`, `api` o `test`), `plugin.open`, `plugin.message {from, topic, data}`, `theme.changed`, `lang.changed` y `plugin.stop`.
> - **Pararlo:** si no llegó a conectarse, se mata enseguida; si está conectado, `plugin.stop` y 3 s. El log de cada plugin (sus últimas líneas de salida y lo que hace MyMouse) se ve en la página «Plugins».
> - **Tarjeta:** `toolbox.setCard {text, buttons}` (texto hasta 120, hasta 3 botones de 24) y `toolbox.clearCard`. Las tarjetas van en la toolbox después de los atajos de la disposición, solo si hay alguna. **Un botón de la tarjeta le llega al servicio como `plugin.action` con `from: "card"`** y el id del botón.
> - **Acciones:** salen en `action.list` como `plugin:<id>/<acción>` y en el editor como el tipo «Acción de plugin», que se puede poner en formas, reglas por app y botones del panel. En `gestures.json` es `{ "type": "plugin", "plugin": "<id>", "action": "<acción>" }`. Si el plugin está desactivado, la acción falla.
> - **Órdenes y `events`:** se lanzan como los hooks (§5), con la carpeta del plugin y su token. En una orden, `mymouse` es el CLI de MyMouse; otro programa se busca en la carpeta del plugin (con o sin `.exe`) y después en el PATH. El límite de 10 cada 10 s también vale para ellas.
> - **Bandeja:** los plugins activados con `tray: true` salen en el menú de la bandeja. Hasta que lleguen las páginas HTML, abrirlos manda `plugin.open`.
> - **Página «Plugins»:** se abre desde la bandeja y desde los ajustes de la toolbox. Lista los plugins con su estado, sus permisos y su log, con activar, desactivar, abrir la carpeta y desinstalar; instala desde `.zip` con vista previa; y tiene las «Apps conectadas» (con quitar) y un enlace a «Eventos».
> - El protocolo de plugins anterior (códec, canal y mensajes de `MyMouse.Plugins`) se quitó: el manifiesto usa ya `MyMouse.Api`.

### 7.4. Plugin de ejemplo «Hola»
Viene con la v8.1 en `plugins/examples/hola/`, en C# y sin SDK, usando solo el protocolo. Tiene:
- una orden («Saludar»), que llama a `mymouse notify`;
- un servicio con una tarjeta en la toolbox y un botón;
- una página `panel` que enseña un contador y lo devuelve al pulsarlo.

> **Al implementarlo (15-12-2026):** el servicio pone una tarjeta «¡Hola! Llevas N.» con los botones «+1» y «A cero»; la acción «Contar uno más» (sin `command`) también suma. Abrirlo desde la bandeja y los mensajes de `mymouse send hola …` enseñan un aviso. «Saludar» y el evento `phone.connected` son órdenes con `mymouse notify`. La página `panel` es por ahora un marcador: la página con el contador llega con las páginas HTML. El CI lo publica como `MyMouse-Plugin-Hola-<versión>.zip`.
>
> **Con «Instalar plugins» (15-12-2026):** se instala desde GitHub con `DiegoTorresMijarra/MyMouse/plugins/examples/hola`, que toma `MyMouse-Plugin-Hola-<versión>.zip` de la release (va en las releases desde la v8.1). Su código no sirve sin compilar, así que hasta que haya una release con él no se puede instalar desde GitHub. Para desarrollarlo, `mymouse plugin link out --watch` sobre la carpeta compilada.
>
> **Con las páginas HTML (15-12-2026):** la página `panel` enseña la cuenta con los botones «+1» y «A cero», que le llegan al servicio como `page.event`. Al cargar manda `ready` y el servicio le contesta con la cuenta (`page.post`); cada cambio va a la tarjeta y a la página. Abrirlo desde la bandeja abre la página.
>
> **Con la guía (16-12-2026)** *(decisión)*: la guía es [`plugins/README.md`](../plugins/README.md) (la que GitHub enseña al abrir `plugins/`). Para que no haga falta C# para empezar, hay dos ejemplos más, que no se compilan: **«Fecha»** (`plugins/examples/fecha`), solo órdenes con un script de PowerShell, y **«Pomodoro»** (`plugins/examples/pomodoro`), un servicio en Node.js 22 sin paquetes de npm, con tarjeta, acción, aviso y su `config.json` en la carpeta de configuración. El CI publica los tres como `MyMouse-Plugin-<Nombre>-<versión>.zip`. Un test (`GuideExampleTests`) arranca Pomodoro de verdad (MyMouse lanza `node`, el servicio se conecta al WebSocket, pone su tarjeta, recibe su acción y avisa) y otro comprueba los `plugin.json` de los ejemplos. Las órdenes, los servicios y los hooks reciben además `MYMOUSE_CLI`, la ruta del CLI, porque con el `.zip` de MyMouse (o sin la opción del instalador) `mymouse` no está en el PATH y un script no lo encontraría.

## 8. Páginas HTML
*(Diego)* Un plugin trae páginas HTML, y MyMouse las enseña con su tema:
- **En el PC:** en una ventana de MyMouse con **WebView2**, en la v8.1. La página `panel` se abre desde la bandeja y desde su tarjeta. La página `settings` se abre desde la página «Plugins». Es como el *property inspector* de Stream Deck.
- **En el móvil:** las mismas páginas, solo por cable, en la v8.3 (§11).

Las páginas usan siempre la misma pequeña API de JavaScript, que MyMouse inyecta como `window.mymouse` *(decisión)*:
- `mymouse.theme` y `mymouse.lang`, y el evento `themechange`;
- `mymouse.on(topic, fn)`: recibe lo que el servicio manda con `page.post`;
- `mymouse.send(topic, data)`: le llega al servicio como `page.event`.

Por debajo, en el PC va por el puente de mensajes de WebView2 y en el móvil por un WebSocket. La página no lo nota.

Las páginas no tienen acceso al disco ni a la API completa: solo hablan con su propio servicio. Se cargan solo de la carpeta del plugin, con una política de contenido que impide cargar scripts de fuera *(decisión)*.

> **Al implementarlo en el PC (15-12-2026)** quedó así *(decisión)*, y [`api/README.md`](../api/README.md) §13 lo recoge:
> - **Desde el servicio:** `page.post {page?, topic, data?}` → `{delivered}` manda a las páginas abiertas (todas o una) y `page.open {page}` abre una. Lo que manda la página le llega como la notificación `page.event {page, topic, data}`. Las dos llamadas piden el permiso `pages` y solo valen para plugins.
> - **`window.mymouse`** tiene además `plugin`, `page` y el evento `langchange`; `on(topic, fn)` devuelve una función para dejar de escuchar. El tema también va en variables CSS (`--mm-bg`, `--mm-surface`, `--mm-accent`, `--mm-text`, `--mm-dim`…), que cambian solas.
> - **Dónde se abren:** `panel` desde la bandeja (en vez de `plugin.open`, que queda para los plugins sin página), desde un botón «Abrir» en su tarjeta y en la página «Plugins»; `settings` desde «Ajustes» en la página «Plugins». Solo con el plugin activado; se cierran al desactivarlo, actualizarlo o desinstalarlo. Una ventana por página: si ya está abierta, se trae al frente.
> - **Seguridad:** cada plugin tiene su origen, `https://<id>.plugin.mymouse/`, que MyMouse contesta con los ficheros de su carpeta (nada fuera de ella ni ocultos). Cualquier otra petición se bloquea; además cada fichero lleva la política `default-src 'self'`, que permite los scripts y estilos en línea de la propia página pero no los de fuera, ni marcos, ni formularios. Sin descargas, cámara, micrófono ni objetos del host. Los enlaces a webs se abren en el navegador. Un mensaje de la página pesa como mucho 64 KB.
> - **WebView2:** sus datos van en `%LOCALAPPDATA%\MyMouse\WebView2` (nunca junto al `.exe`). Si falta el runtime, MyMouse avisa con el enlace de descarga (§14.5).

> **Icono propio en la bandeja, en la v8.3 (23-12-2026)** *(decisión, para el resumen de AiVerse que aprobó Diego en los mocks)*: un plugin con `tray: true` y una página `tray` tiene su icono, que abre esa página junto a la barra de tareas. El dibujo es el `icon` del manifiesto y `tray.setBadge {count}` le pone un número. Su entrada en el menú de MyMouse sigue estando. Va con el permiso `pages`, sin uno nuevo, y las MyMouse anteriores lo ignoran. Seguimiento: tarea COOP-42.

## 9. Instalar y gestionar
*(Diego)* Tres caminos, desde la página «Plugins» y desde el CLI:
- **Desde un `.zip`:** el plugin ya compilado. AiVerse se publica así en las releases *(Diego)*.
- **Desde GitHub:** `mymouse plugin install dueño/repo[/carpeta][@versión]`. Descarga el `.zip` de la última release (o de la indicada) si el repositorio lo publica y, si no, el código de esa versión. **No compila nada:** el repositorio tiene que traer el plugin listo *(decisión, para no necesitar herramientas de compilación ni ejecutar órdenes al instalar)*.
- **Para desarrollar:** `mymouse plugin link <carpeta>` lo usa desde esa carpeta sin copiarlo. `mymouse plugin link --watch` reinicia el servicio cuando cambia algo *(decisión)*.

Al instalar, una **vista previa** enseña:
- nombre, autor, versión y firma;
- los permisos, con los de `input` en rojo;
- las órdenes y el servicio que se ejecutarán.

El plugin queda **desactivado** hasta que el usuario lo activa *(spec anterior, sigue)*. Una versión nueva que pide permisos nuevos vuelve a pedir la confirmación.

Se instalan en `%LOCALAPPDATA%\MyMouse\plugins\<id>\`. Su configuración y su estado van a carpetas aparte, que no se borran al actualizar, como en herdr. Se avisa con `MYMOUSE_PLUGIN_CONFIG_DIR` y `MYMOUSE_PLUGIN_STATE_DIR`.

**Página «Plugins»** (ventana con el estilo de la toolbox):
- plugins instalados, con su estado (activo, desactivado o con error), sus permisos, su log y los botones para activar, desactivar, ver la carpeta y desinstalar;
- **Apps conectadas** (§2.4);
- **Eventos** (§5).

> **Al implementarlo (15-12-2026)** *(decisión)*: en la v8.1 de la plataforma se instala desde `.zip` (página «Plugins» y `mymouse plugin install`). El `.zip` trae el plugin en la raíz o en una sola carpeta; como mucho 5000 ficheros y 500 MB descomprimido, y ninguna ruta puede salirse de la carpeta. Si ya estaba instalado, se para, se sustituye y vuelve a arrancar si estaba activado y no pide permisos nuevos. Desinstalar borra su carpeta, pero no su configuración ni su estado. GitHub y `link` llegan con la tarea «Instalar plugins».
>
> **Con «Instalar plugins» (15-12-2026)** quedó así *(decisión)*, y [`api/README.md`](../api/README.md) §12 lo recoge:
> - **La vista previa la enseña MyMouse** para las tres formas y venga de donde venga (página «Plugins», CLI o cualquier app con `plugins.manage`): nombre, versión, autor (siempre «autor sin verificar», §14.7), de dónde viene, qué versión sustituye si es una actualización, los permisos (`input` en rojo) y lo que ejecutará. Si el usuario la cancela, no se instala nada y la API responde `not_allowed`.
> - **GitHub:** `dueño/repo[/carpeta][@versión]`, también con `https://github.com/` delante. MyMouse busca la release de `@versión` (tal cual o con `v` delante) o, sin versión, la última **aunque sea una prerelease** (las de MyMouse lo son, y `releases/latest` no las da). Si la release trae un `.zip` con el plugin, usa ese: con `/carpeta`, solo los `.zip` que llevan el nombre de la carpeta (`MyMouse-Plugin-Hola-8.1.zip` para `…/plugins/examples/hola`); sin ella, primero los que dicen `plugin`; como mucho 3, de hasta 200 MB. Si no, descarga el código de esa versión (o de la rama principal) y toma el plugin de `/carpeta`; los límites de 5000 ficheros y 500 MB cuentan solo lo del plugin. Solo descarga de `github.com` y `api.github.com` por HTTPS, sin cuenta. La descarga va a una carpeta temporal dentro de la de plugins y se borra siempre.
> - **`link`:** el plugin se usa desde su carpeta y se apunta en `plugins.json` (`"link"` y `"watch"`), así que sigue enlazado al volver a abrir MyMouse. `MYMOUSE_PLUGIN_DIR` y la carpeta de trabajo son la del desarrollador; la configuración y el estado van a las carpetas de siempre. Desinstalarlo quita solo el enlace. Un id no puede estar instalado y enlazado a la vez: hay que desinstalar uno antes del otro. Si la carpeta desaparece, sale «No se puede cargar».
> - **`--watch`:** MyMouse vigila la carpeta. Tras un cambio espera 1 s sin más cambios y lo recarga: para el servicio, vuelve a leer `plugin.json` y lo arranca si sigue activado. No cuentan las carpetas ocultas ni `node_modules`. Si el `plugin.json` nuevo pide permisos nuevos, queda desactivado hasta aceptarlos; si no vale, se para y vuelve a arrancar solo cuando vale otra vez. Las páginas abiertas se quedan.
> - **Página «Plugins»:** «Instalar desde .zip…», «Desde GitHub…» (pide `dueño/repo`) y «Enlazar carpeta…» (sin `watch`; el `watch` es del CLI). Los enlazados dicen «Enlazado desde <carpeta>».

## 10. Servidor MCP
*(Diego: dentro de la v8)*
- `mymouse mcp` es un servidor MCP por stdio que un agente arranca, por ejemplo con `claude mcp add mymouse -- mymouse mcp`. Por dentro habla con MyMouse por la tubería, así que funciona con la misma API.
- **Herramientas** *(decisión)*:
  - `notify`: aviso en el PC y, si hay cable, en el móvil;
  - `status`;
  - `list_actions` y `run_action`;
  - `send_to_plugin`.
- **El control del ratón y el teclado no se ofrece por defecto.** Se activa con `mymouse mcp --allow-input`, que pide el permiso `input` como cualquier app. Así un agente no controla el PC sin que el usuario lo haya decidido.
- Lo identifica como «MyMouse MCP (<agente>)» en el log y en «Apps conectadas».

> **Al implementarlo (16-12-2026)** quedó así *(decisión)*, y [`api/README.md`](../api/README.md) §14 lo recoge:
> - Va dentro del CLI, sin paquetes nuevos. Habla las dos épocas de MCP: la actual, **2026-07-28** (sin estado: la versión va en el `_meta` de cada petición y existe `server/discover`), y las anteriores con `initialize` (**2025-11-25**, 2025-06-18, 2025-03-26 y 2024-11-05). Una versión moderna desconocida da el error `-32022` con las que hay. Probado de punta a punta con los SDK oficiales de TypeScript 1.32 y 2.5 contra la API de verdad.
> - **Herramientas:** `notify`, `status`, `list_actions`, `run_action` y `send_to_plugin`; con `--allow-input`, además `press_keys`, `type_text`, `click`, `move_mouse` y `scroll`. Sin `--allow-input` ni se pide el permiso `input` ni salen esas herramientas. Las descripciones y los errores van en inglés, pensados para el agente; los errores de MyMouse vuelven como resultado con `isError`.
> - **Identidad:** es el CLI del usuario, así que MyMouse no pregunta y no sale en «Apps conectadas»: el usuario ya lo decidió al añadirlo al agente (y al poner o no `--allow-input`). Para que se distinga, el CLI del usuario sale ahora en el log, en `action.ran` (`by`) y en los avisos con el nombre que manda: «MyMouse MCP (<agente>)», con el `clientInfo.name` del agente.
> - La conexión con MyMouse se abre con la primera herramienta y se reabre si MyMouse se cierra. Si no está abierta, la herramienta lo dice y el servidor sigue.
> - **El aviso solo llega al PC:** al móvil, cuando el protocolo del móvil lo permita (v8.3, §11).

## 11. En el móvil (v8.3)
Lo de la spec anterior sigue en pie *(Diego)*:
- El móvil **no ejecuta código de plugins**. Solo **muestra sus páginas** en un WebView aislado, si la política de Play lo permite (§14). Si no lo permite, se usan piezas fijas.
- MyMouse para Windows sirve las páginas y la API de §8 en `127.0.0.1:47801`, con `adb reverse`. **Solo por cable.**
  - Comprueba la cabecera `Origin`.
  - El WebView solo carga desde ahí, sin puente con Android y sin ficheros.
- El protocolo móvil ↔ PC pasa a la **versión 2**, con `PLUGIN_LIST`: los plugins que tienen páginas para el móvil, con su id, nombre e icono.
- La app enseña una **tarjeta por plugin** en el panel de widgets. Al tocarla, la página se abre a pantalla completa, en horizontal, y la pantalla no se apaga mientras hay cable.

## 12. AiVerse
### 12.1. Alcance
Lo de la spec anterior sigue en pie *(Diego)*:
- **Solo ver.**
- Agentes: **Claude Code, Codex CLI y Gemini CLI**, cada uno con su lector.
- Datos: los **hooks** de cada agente, completados con sus registros locales.
- **herdr** como fuente opcional.
- Consumo en **tokens y cuota del plan**.
- Las vistas **Monitor, Totales, Historial y Perfil**.
- Una tarjeta en la toolbox («N trabajando · M te esperan») y un aviso opcional cuando una sesión te espera.
- Se publica como **.zip** aparte.

### 12.2. Qué cambia con la API
- **Los hooks de los agentes llaman al CLI**, como hace herdr con su socket:

  ```json
  { "hooks": { "SessionStart": [{ "hooks": [{ "type": "command", "command": "mymouse send aiverse agent.event -" }] }] } }
  ```

  El hook recibe el JSON del agente por su entrada estándar y `mymouse send … -` lo reenvía al servicio de AiVerse como `plugin.message`. AiVerse no abre ningún puerto propio.
- AiVerse instala y quita esos hooks al activarse y al desactivarse. Lo declara con el permiso `agents.hooks`.
- **La interfaz son páginas HTML** (§8): las cuatro vistas son la página `panel`, y la misma sirve en el PC (v8.2) y en el móvil (v8.3). El servicio en .NET lee los datos y los manda con `page.post`.

### 12.3. Hecho cuando
- **v8.2:** con dos sesiones reales de Claude Code abiertas, la página y la tarjeta enseñan su estado en menos de 5 s.
- **v8.3:** las cuatro vistas se ven en el móvil, con los mismos datos que en el PC.

> **Al implementarlo para Claude Code (16-12-2026)** *(decisión)*: el plugin está en [`plugins/aiverse`](../plugins/aiverse/README.md).
> - **Hooks:** en los ajustes de usuario de Claude Code, con la ruta completa del CLI (`MYMOUSE_CLI`), sin shell (`args`) y con `async`, para no frenar al agente ni enseñarle errores si MyMouse está cerrada. No llevan el `mymouse` a secas del ejemplo de §12.2.
> - **Sesiones ya abiertas:** se descubren en `~/.claude/sessions` (no documentado: solo complementa a los hooks).
> - **Contexto y tokens:** de las transcripciones de `~/.claude/projects`, contando cada respuesta una vez y guardando lo contado. El contexto va en tokens, sin porcentaje.
> - **«Te esperan»:** las sesiones que piden permiso o hacen una pregunta. Las que acabaron su turno salen como paradas.
> - **`plugin.stop`** lleva ahora `reason`, para quitar los hooks solo al desactivar o desinstalar.
> - **Pendiente:** Codex CLI, Gemini CLI, herdr y la cuota del plan.
>
> **Cuota del plan, en AiVerse v2 (16-12-2026)** *(decisión de Diego)*: AiVerse **envuelve** la línea de estado de Claude Code. Al activarse, `statusLine.command` pasa a ser `…/AiVerse.exe statusline <carpeta de estado> | <el comando de antes>`: el envoltorio le pasa el JSON tal cual al comando de antes y guarda, por sesión, el modelo, el contexto en % y la cuota (`five_hour` y `seven_day`), y nada más. Si no había línea de estado, pone una suya corta. Al desactivarlo o desinstalarlo, deja el comando de antes. Si el comando de antes lleva varios comandos seguidos (`;`, `&&`…), no lo envuelve y lo dice en la página. La cuota sale en Monitor y en Totales; el contexto, también en %. Seguimiento: tarea COOP-40.
>
> **Fuente herdr, en AiVerse v2 (16-12-2026)** *(decisión)*: AiVerse lanza `herdr api snapshot` cada 3 s si herdr está en el PATH y su servidor en marcha (cada 30 s si no), sin depender del nombre de su tubería. En herdr 0.9.4 la respuesta es `{id, result: {type: "session_snapshot", snapshot}}`, y cada agente trae `agent_session` con el id de su sesión. Las sesiones de Claude Code que ya se conocen solo se marcan como «herdr»: su estado sigue saliendo de los hooks. Los demás agentes salen como sesiones propias (`working` → trabajando, `blocked` → te espera, `idle` y `done` → parada). Se enciende solo y se puede apagar en la página. Seguimiento: tarea COOP-40.

> **Lector de Codex CLI, en AiVerse v2 (16-12-2026)** *(decisión de Diego: escribirlo sin probar, porque Codex no está instalado en el PC de pruebas)*: sale del código fuente de Codex (`openai/codex`). Si existe `~/.codex` (o `CODEX_HOME`), AiVerse añade a `~/.codex/hooks.json` un hook `async` por evento (`SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `PermissionRequest`, `SubagentStart`, `SubagentStop`, `PreCompact`, `Stop`, `Interrupt`, `SessionEnd`) que lanza `mymouse send aiverse codex.event -`. En Windows, Codex lanza los hooks con PowerShell (`-NoProfile -Command`): si la ruta tiene espacios, el comando va con `& '…'`. Su JSON trae los mismos campos que el de Claude Code, así que las sesiones se llevan igual (`Interrupt` → parada). Codex no ejecuta hooks nuevos hasta que el usuario los aprueba con `/hooks`: la página lo recuerda hasta que llega el primer evento. El consumo, el contexto (en %, con `model_context_window`) y la cuota (`rate_limits.primary` y `secondary`, con la duración de cada ventana) se leen de `~/.codex/sessions/**/rollout-*.jsonl`: `session_meta` da la sesión y su carpeta, `turn_context` el modelo, y cada `token_count` los tokens acumulados de la sesión (se cuentan una vez, por sesión). `input_tokens` de OpenAI incluye lo leído de la caché: AiVerse lo separa. Seguimiento: tarea COOP-40.

> **Abrir sesiones, en AiVerse 1.4 (23-12-2026)** *(decisión de Diego)*: el Historial enseña el primer y el último mensaje de cada sesión y la vuelve a abrir en PowerShell o en un workspace de herdr. Cambia el «solo ver» de §12.1: AiVerse sigue sin escribir a las sesiones, pero lanza el agente cuando el usuario pulsa el botón. La página solo manda el id; la carpeta y el agente salen de la transcripción. Seguimiento: tarea COOP-42.

## 13. Versiones y tareas
*(Diego: este orden)*

| Versión | Tarea | Hecho cuando |
|---|---|---|
| **v8.0** | **API de MyMouse**: esquema, guía y vectores; la tubería del usuario con identidad; `initialize`, permisos y aprobación de apps; métodos y eventos de §3 | Una app de prueba se aprueba, lanza una acción y recibe eventos; las llamadas sin permiso dan `not_allowed` |
| v8.0 | **CLI `mymouse`** (§4, sin `plugin` ni `mcp`) | `mymouse notify`, `action run`, `key` y `events` funcionan contra una MyMouse abierta |
| v8.0 | **Hooks y «Ejecutar comando»** (§5) | Dibujar una forma ejecuta un comando que recibe el JSON del evento; un comando asignado a `phone.connected` se ejecuta al conectar el móvil |
| **v8.1** | **Plataforma de plugins**: manifiesto, órdenes, servicio por WebSocket, tarjeta, acciones, bandeja y página «Plugins» | «Hola» se instala, se activa, pone su tarjeta, recibe sus acciones y se desinstala |
| v8.1 | **Páginas HTML en el PC** (§8, WebView2) | La página de «Hola» se abre con el tema y su botón llega al servicio |
| v8.1 | **Instalar plugins**: `.zip`, GitHub y `link` (§9) | «Hola» se instala de las tres formas, con su vista previa |
| v8.1 | **Guía para integrar apps y crear plugins**, con «Hola» publicado | Alguien de fuera del proyecto hace un plugin o una integración siguiendo la guía |
| **v8.2** | **Servidor MCP** (§10) | Claude Code manda un aviso y lanza una acción de MyMouse con `mymouse mcp` |
| v8.2 | **AiVerse en Windows** (§12) | Lo de §12.3 para la v8.2 |
| **v8.3** | **Páginas de plugins en el móvil** (§11): protocolo v2, servidor 47801, WebView, `PLUGIN_LIST` | La página de «Hola» se ve en el móvil por cable y su botón llega al servicio |
| v8.3 | **AiVerse en el móvil** | Lo de §12.3 para la v8.3 |

## 14. Por comprobar
Cada punto se comprueba antes de la tarea a la que afecta:
1. **Política de Play** sobre JavaScript en un WebView, en la fuente oficial. Antes de la v8.3.
2. **Hooks de cada agente** (Claude Code, Codex CLI y Gemini CLI): cuáles hay, qué datos dan y cómo se instalan. Antes de AiVerse. Los de Claude Code ya están leídos (investigación, §1.5). *(16-12-2026, documentación oficial: Codex CLI tiene hooks parecidos a los de Claude Code, en `~/.codex/hooks.json`, con `session_id`, `cwd` y `transcript_path`; hay que darles confianza con `/hooks`, no tiene `Notification` (la espera es `PermissionRequest`) y no dice qué shell usa en Windows. Gemini CLI tiene los suyos en `~/.gemini/settings.json` (`BeforeAgent`, `AfterAgent`, `Notification` con `ToolPermission`…), pero su documentación avisa de que Antigravity CLI lo sustituyó el 18-06-2026. Ninguno de los dos está instalado en el PC de pruebas: sin probar.)*
3. **Cuota del plan** de cada agente: de dónde sale. Antes de la vista Totales. *(16-12-2026: en Claude Code, la única vía documentada es el JSON de la línea de estado (`rate_limits.five_hour` y `seven_day`), solo en planes de pago de claude.ai. Para leerla, AiVerse tendría que ponerse en medio de la línea de estado del usuario: sin decidir, y la vista Totales va por ahora sin cuota. De Codex y Gemini no se ha encontrado de dónde sacarla.)* *(16-12-2026: decidido, AiVerse envuelve la línea de estado; ver §12.3.)*
4. **herdr**: qué eventos da su socket para el estado de los agentes. Antes de la fuente herdr. El socket API ya está leído (investigación, §1.7). *(16-12-2026: `pane.agent_status_changed` por `events.subscribe`, o `agent.list`, con los estados `idle`, `working`, `blocked`, `done` y `unknown`. La suscripción al evento pide el panel. La documentación no da el nombre de la tubería en Windows y recomienda usar su CLI (`herdr api snapshot`).)* *(16-12-2026: hecho con `herdr api snapshot`; ver §12.3.)*
5. **WebView2**: que el runtime esté en Windows 10 y 11 sin instalar nada, y cómo se distribuye si falta. Antes de las páginas en el PC. *(15-12-2026, documentación de Microsoft: el runtime Evergreen viene con Windows 11 y Microsoft lo instaló en los Windows 10 que pueden tenerlo; recomienda cubrir los pocos que no lo tienen. MyMouse lo comprueba al abrir una página y, si falta, avisa con el enlace a la descarga oficial. El instalador de MyMouse no lo incluye.)*
6. **Identidad en la tubería**: `GetNamedPipeClientProcessId` y la ACL por SID, probadas en Windows. Antes de la API. *(15-12-2026: la tubería se crea con `PipeOptions.CurrentUserOnly`, que pone la ACL del usuario actual. Un test que solo comprueba algo en Windows mira que `GetNamedPipeClientProcessId` dé el proceso y el ejecutable del cliente; corre en el CI de Windows. Falta probarlo con la app abierta.)*
7. **Firma de código**: el certificado de TheCoop *(Diego)*. Mientras no esté, todo sale como «Autor sin verificar».

## 15. Qué pasa con lo ya hecho
- `plugins/PLUGINS.md` y `plugins/vectors.json` quedan **sustituidos** por `api/` (§3.5) en la tarea de la API.
- De la biblioteca `MyMouse.Plugins` se reutilizan la lectura y la validación del manifiesto (reglas de `id`, nombres y rutas) y el tema. El códec y el canal se rehacen para JSON-RPC.
- *(15-12-2026)* La API está en la biblioteca nueva `MyMouse.Api` (JSON-RPC, canal por líneas, permisos, tokens, aprobaciones y eventos), con su propio objeto de tema. El códec, el canal y los mensajes antiguos de `MyMouse.Plugins` se quitan en la v8.1, cuando el manifiesto pase a usar `MyMouse.Api`.
- *(15-12-2026, v8.1)* Hecho: `MyMouse.Plugins` se queda solo con el manifiesto nuevo (§7.2) y su lectura. `plugins/PLUGINS.md` es ahora un puntero a `api/` y a esta spec, y `plugins/vectors.json` se quitó.
