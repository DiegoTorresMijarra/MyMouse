# API de MyMouse (versión 1)

> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-27.
>
> Estado: **v8.0, implementada en MyMouse para Windows, con el CLI `mymouse`; pendiente de probar en Windows** (la tubería y su identidad solo se prueban en el CI de Windows). Spec: [docs/spec-v8-plugins-aiverse.md](../docs/spec-v8-plugins-aiverse.md) §2–§3.
>
> **v8.1 (COOP-28), implementada y pendiente de probar en Windows:** el WebSocket de los servicios de plugins, la tarjeta, los mensajes entre plugins y la gestión de plugins (§12), y `mymouse plugin` en el CLI.
>
> **v8.1, páginas HTML en el PC, implementadas y pendientes de probar en Windows:** `page.post`, `page.open`, `page.event` y `window.mymouse` (§13).
>
> **v8.1, instalar plugins, implementado y pendiente de probar en Windows:** `plugin.install` desde GitHub, `plugin.link` (con `watch`) y la vista previa al instalar o enlazar (§12).
>
> **v8.2, servidor MCP, implementado y pendiente de probar en Windows:** `mymouse mcp`, para que un agente de IA avise y lance acciones (§14).
>
> **Para empezar**, la [guía para integrar apps y crear plugins](../plugins/README.md), con tres plugins de ejemplo.

Con esta API otra aplicación, un script o un hook pueden hablar con la MyMouse que está abierta: preguntarle el estado, mandar avisos, lanzar acciones, mover el ratón y enterarse de lo que pasa (formas, gestos, botones del panel, el móvil).

**La fuente de verdad es el esquema** [`mymouse-api.schema.json`](mymouse-api.schema.json) (JSON Schema 2020-12). Esta guía lo explica con ejemplos. Los [vectores](vectors/) son conversaciones completas que los tests de Windows reproducen: si el código y el esquema no dicen lo mismo, los tests fallan.

## 1. Formato
- **JSON-RPC 2.0**: peticiones con `id` y respuesta (`result` o `error`), y notificaciones sin `id` y sin respuesta.
- **Un mensaje por línea**: JSON en UTF-8, terminado en `\n` (se acepta `\r\n`), sin saltos dentro. Máximo **1 MiB**.
- Los campos que no se conocen se ignoran. No hay lotes (un array da `-32600`).

## 2. Dónde está
| Sistema | Dónde |
|---|---|
| Windows | Tubería con nombre `\\.\pipe\mymouse-<SID del usuario>`. Solo puede entrar el usuario que abrió MyMouse. |
| Otros (futuro) | Socket Unix con el mismo protocolo. |

MyMouse pone `MYMOUSE_SOCKET` (la ruta de la tubería) a los procesos que lanza. Si no está, calcula el nombre con el SID del usuario actual (PowerShell: `[Security.Principal.WindowsIdentity]::GetCurrent().User.Value`).

## 3. Conexión
1. Mandas `initialize`:
   ```json
   {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"api":1,"client":{"name":"Mi app","version":"1.0"},"permissions":["notify","actions","events"]}}
   ```
2. MyMouse responde con su versión, el idioma, el tema y los permisos **concedidos** (pueden ser menos que los pedidos):
   ```json
   {"jsonrpc":"2.0","id":1,"result":{"api":1,"mymouse":{"version":"8.0"},"lang":"es","theme":{"id":"universe","background":["#0B0D2E","#1B1446","#2A0F3D"],"surface":"#22233F","accent":"#7C8CFF","text":"#F4F5FA","dim":"#B9BDD0","stars":true},"granted":["actions","events","notify"]}}
   ```
3. Mandas la notificación `{"jsonrpc":"2.0","method":"initialized"}`.

Hasta el paso 3, cualquier otro método da `not_initialized`. Si pides una versión de `api` que MyMouse no conoce, da `unsupported_api` con `data.supported`.

## 4. Quién eres
MyMouse mira qué programa se conectó (en Windows, con `GetNamedPipeClientProcessId`):

| Quién | Cómo se reconoce | Qué recibe |
|---|---|---|
| **El usuario** | Es el CLI `mymouse.exe` de la subcarpeta `bin` de MyMouse. En el log sale con el nombre que manda en `client.name` (`mymouse`, o `MyMouse MCP (<agente>)` con `mymouse mcp`) | Todo lo que pida, también `plugins.manage` |
| **Un hook** | Manda en `initialize` el `token` que MyMouse le dio en `MYMOUSE_TOKEN` | Lo mismo salvo `plugins.manage` |
| **Un plugin** (v8.1) | Igual, con su token. Su servicio entra por el WebSocket (§12) | Lo que declara su manifiesto |
| **Otra app** | Cualquier otro programa | Lo que el usuario apruebe |

Los tokens son de **un solo uso** y caducan a los 5 minutos.

**La primera vez que una app llama**, MyMouse pregunta: «*<app>* quiere controlar MyMouse», con la ruta y los permisos que pide (`input`, en rojo). La aprobación se guarda por **ruta y huella SHA-256** del ejecutable en `%APPDATA%\MyMouse\apps.json`. Si el ejecutable cambia o pide un permiso que no tenía, se vuelve a preguntar. Se ve y se quita con `mymouse app list` y `mymouse app revoke <app>` (y en la página «Plugins», en la v8.1).

**Lo que esto protege y lo que no:** evita que una app use MyMouse por su cuenta sin que lo sepas. No impide que un programa que ya corre con tu usuario lance `mymouse.exe`: cualquier programa tuyo puede hacerlo. Una app que corre con `dotnet app.dll`, `python` o `node` se identifica como ese intérprete, así que aprobarla aprueba al intérprete; para integraciones serias, usa un ejecutable propio.

## 5. Permisos
| Permiso | Qué deja hacer | ¿Lo hace cumplir MyMouse? |
|---|---|---|
| `notify` | `notify.show` | Sí |
| `actions` | `action.list` y `action.run` | Sí |
| `input` | `input.*`: ratón y teclado | Sí. Se avisa en rojo al aprobar |
| `events` | Los eventos de formas, gestos, botones y acciones | Sí |
| `toolbox` · `pages` | Tarjeta y páginas (solo plugins, v8.1) | Sí |
| `plugins.manage` | `app.*` y, en la v8.1, `plugin.*` (solo el usuario) | Sí |
| `agents.hooks` · `network` · `files.read:<ruta>` · `files.write:<ruta>` | Lo que la app hace por su cuenta | No: solo se declara para que el usuario lo sepa |

Los permisos desconocidos se ignoran: los traerá una versión más nueva de la API.

## 6. Métodos
| Método | Permiso | Parámetros → resultado |
|---|---|---|
| `ping` | — | → `"pong"` |
| `status.get` | — | → `{mymouse:{version}, phone:{connected, transport?, appVersion?}, mode, paused}` |
| `theme.get` | — | → el tema (como en `initialize`) |
| `lang.get` | — | → `{lang}`: `es` o `en` |
| `events.subscribe` | `events` para algunos (§7) | `{events:[…]}` → `{events:[todos a los que estás suscrito]}` |
| `events.unsubscribe` | — | `{events?:[…]}` (sin `events`, todos) → `{events:[…]}` |
| `notify.show` | `notify` | `{title?, text}` → `{}`. Como mucho 5 cada 10 s |
| `action.list` | `actions` | → `{actions:[{id, name, source}]}` |
| `action.run` | `actions` | `{id}` → `{}` |
| `input.move` | `input` | `{dx, dy}` en píxeles → `{}` |
| `input.click` | `input` | `{button?: left·right·middle, double?}` → `{}` |
| `input.scroll` | `input` | `{v?, h?}` en pasos de rueda (v positivo = arriba) → `{}` |
| `input.key` | `input` | `{keys}` con la sintaxis de las acciones: `ctrl+shift+t`, o varias con comas → `{}` |
| `input.text` | `input` | `{text}` → `{}` |
| `log.write` | — | `{level?: info·warn·error, text}` → `{}` |
| `app.list` | `plugins.manage` | → `{apps:[{name, path, sha256, permissions, approvedAt}]}` |
| `app.revoke` | `plugins.manage` | `{app}` (ruta o nombre) → `{removed}` |
| `toolbox.setCard` · `toolbox.clearCard` | `toolbox` | Solo el servicio de un plugin (§12) |
| `page.post` · `page.open` · `tray.setBadge` | `pages` | Solo los plugins: sus páginas HTML (§13) |
| `plugin.send` | `actions` | `{plugin, topic, data?}` → `{}`: le llega al servicio del plugin como `plugin.message` |
| `plugin.list` · `plugin.install` · `plugin.link` · `plugin.enable` · `plugin.disable` · `plugin.uninstall` | `plugins.manage` | La gestión de plugins (§12) |

**Ids de las acciones** (`action.list`):
- `shape:<forma>`: una forma con acción. Se aplica la regla de la app activa, como si la dibujaras.
- `panel:<n>`: el botón n del panel de widgets.
- `mymouse:pause`, `mymouse:lock`, `mymouse:keyboard`: pausar o reanudar, bloquear el PC y abrir el teclado del móvil.
- `plugin:<id>/<acción>`: las de los plugins (v8.1). Si el plugin está desactivado, da `not_found`; si su servicio no está conectado, `failed`.

En pausa, `input.*` y `action.run` dan `paused`, salvo `mymouse:pause`, que la quita.

## 7. Eventos
Tras `events.subscribe`, cada evento llega como notificación:
```json
{"jsonrpc":"2.0","method":"event","params":{"event":"shape.recognized","time":1797336000000,"data":{"shape":"circle","status":"executed","action":"shape:circle","help":"Abrir el navegador"}}}
```
`params` es el mismo objeto que reciben los hooks por su entrada estándar. `time` va en milisegundos desde 1970, en UTC.

| Evento | `data` | Permiso |
|---|---|---|
| `phone.connected` | `{transport: "usb", appVersion?}` | — |
| `phone.disconnected` | `{transport}` | — |
| `mode.changed` | `{mode: trackpad·keyboard}` | — |
| `shape.recognized` | `{shape, status: executed·unassigned·error, action?, help?}` | `events` |
| `gesture.triggered` | `{gesture: task_view·show_desktop·app_switch}` | `events` |
| `panel.pressed` | `{id, label, status}` | `events` |
| `action.ran` | `{id, by}`: quién la lanzó con `action.run` | `events` |
| `theme.changed` | `{theme}` | — |
| `lang.changed` | `{lang}` | — |
| `mymouse.started` · `mymouse.stopping` | `{version}` · `{}` | — |

Lo que lanza `action.run` sale solo como `action.ran`, no además como forma reconocida o botón pulsado.

Si no lees los eventos y se acumulan más de 1000, MyMouse te manda `{"jsonrpc":"2.0","method":"events.lost","params":{}}` y te cierra la suscripción. Vuelve a suscribirte.

## 8. Errores
Los de JSON-RPC: `-32700` (no es JSON), `-32600` (no es JSON-RPC, pasa de 1 MiB o repites `initialize`), `-32601` (el método no existe), `-32602` (parámetros que faltan o están mal; `message` dice cuál) y `-32603` (error interno).

Los de MyMouse van con `code: -32000` y el motivo en `data.code`:
```json
{"jsonrpc":"2.0","id":4,"error":{"code":-32000,"message":"This needs the 'input' permission","data":{"code":"not_allowed"}}}
```
| `data.code` | Cuándo |
|---|---|
| `not_initialized` | Falta `initialize` o `initialized` |
| `unsupported_api` | Versión de la API desconocida (`data.supported` dice las que hay) |
| `not_allowed` | Falta el permiso, o el usuario no aprobó la app |
| `not_found` | La acción o la app no existen |
| `phone_not_connected` | Hace falta el móvil por cable |
| `paused` | MyMouse está en pausa |
| `rate_limited` | Demasiados avisos seguidos |
| `invalid_token` | El token no existe, ya se usó o caducó |
| `failed` | La acción falló; `message` dice por qué |

`message` está en inglés y es para personas: los programas deben mirar `code` y `data.code`.

## 9. Ejemplos
**CLI `mymouse`** (v8.0). Es lo más sencillo para scripts: MyMouse lo reconoce como el propio usuario y no pregunta nada. El instalador lo pone en la subcarpeta `bin` de MyMouse y la añade al PATH del usuario (en el .zip va en `bin\mymouse.exe`).
```bash
mymouse status                          # versión, móvil y modo (--json para la respuesta tal cual)
mymouse notify "Build lista" --title CI # aviso de Windows
mymouse action list                     # ids y nombres de las acciones
mymouse action run shape:circle         # lanza una acción
mymouse key ctrl+shift+t                # pulsa un atajo
mymouse type "hola"                     # escribe un texto
mymouse events shape.recognized         # un evento por línea hasta Ctrl+C (--json: {event, time, data})
mymouse api schema --json               # este esquema
mymouse app list                        # apps aprobadas; "app revoke <nombre o ruta>" quita una
mymouse plugin list                     # plugins instalados y su estado (v8.1)
mymouse plugin install hola.zip         # instala o actualiza; queda desactivado
mymouse plugin install dueño/repo@1.0   # desde GitHub: el .zip de la release o su código (también /carpeta)
mymouse plugin link . --watch           # lo usa desde esta carpeta y lo recarga al cambiar algo
mymouse plugin enable hola              # lo activa (MyMouse pregunta por los permisos); también disable y uninstall
mymouse send hola saludo '{"de":"ci"}'  # mensaje al servicio de un plugin (con - lo lee de la entrada)
mymouse mcp                             # servidor MCP para agentes de IA (v8.2, §14)
```
Sale con **0** si fue bien, **1** si MyMouse no está abierta (no la arranca), **2** si la orden no es válida y **3** si MyMouse respondió con un error (el mensaje va a la salida de errores). Los textos salen en el idioma de Windows. `mymouse send` y `mymouse plugin` funcionan desde la v8.1, y `mymouse mcp` desde la v8.2 (§14). `plugin install` y `plugin link` esperan a que el usuario conteste la vista previa en MyMouse; si la cancela, salen con 3. Si MyMouse lanzó el CLI (un hook o una orden de un plugin), manda el token de `MYMOUSE_TOKEN` y cuenta como ese hook o plugin; como el token es de un solo uso, a partir de la segunda llamada cuenta como el usuario.

**Hooks** (v8.0). En la pestaña «Eventos» del editor de MyMouse, o con «Ejecutar comando» en una forma o un botón del panel, MyMouse lanza un programa (sin shell ni ventana) cuando pasa algo. El programa recibe el evento `{event, time, data}` por la entrada estándar y en `MYMOUSE_EVENT_JSON`, y además `MYMOUSE_EVENT`, `MYMOUSE_SOCKET` y `MYMOUSE_TOKEN` para volver a MyMouse por la API como «hook», y `MYMOUSE_CLI`, la ruta del CLI, por si no está en el PATH. Por ejemplo, un script de PowerShell asignado a `phone.connected`:
```powershell
# powershell -File conectado.ps1
$e = [Console]::In.ReadToEnd() | ConvertFrom-Json
mymouse notify "Móvil conectado (app $($e.data.appVersion))"
```

**PowerShell** (un aviso):
```powershell
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$pipe = New-Object IO.Pipes.NamedPipeClientStream '.', "mymouse-$sid", 'InOut'
$pipe.Connect(3000)
$w = New-Object IO.StreamWriter $pipe; $w.AutoFlush = $true
$r = New-Object IO.StreamReader $pipe
$w.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"api":1,"client":{"name":"Mi script"},"permissions":["notify"]}}')
$r.ReadLine()
$w.WriteLine('{"jsonrpc":"2.0","method":"initialized"}')
$w.WriteLine('{"jsonrpc":"2.0","id":2,"method":"notify.show","params":{"title":"CI","text":"Build lista"}}')
$r.ReadLine()
$pipe.Dispose()
```
Como `powershell.exe` es un programa más, MyMouse preguntará la primera vez si lo dejas entrar. Para scripts, es más sencillo el CLI `mymouse`, que cuenta como el propio usuario.

**Python** (escuchar formas):
```python
import json, os
sid = os.popen('powershell -NoProfile -c "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"').read().strip()
pipe = open(rf"\\.\pipe\mymouse-{sid}", "r+b", buffering=0)
def send(m): pipe.write((json.dumps(m) + "\n").encode())
def read(): return json.loads(pipe.readline())
send({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"api": 1, "client": {"name": "Formas"}, "permissions": ["events"]}})
print(read())
send({"jsonrpc": "2.0", "method": "initialized"})
send({"jsonrpc": "2.0", "id": 2, "method": "events.subscribe", "params": {"events": ["shape.recognized"]}})
while True:
    print(read())
```

**App de prueba:** `MyMouse.TestClient api [id de acción]` (viene en el .zip de cada release) se conecta como una app, pide `notify`, `actions` y `events`, lanza la acción si se la das y enseña los eventos durante 60 s.

## 10. Vectores
[`vectors/`](vectors/) tiene conversaciones completas contra una MyMouse de prueba ([`fixture.json`](vectors/fixture.json)). Cada caso dice qué programa se conecta (`client`: el usuario, una app o uno desconocido) y una lista de pasos:

| Paso | Qué hace |
|---|---|
| `send` · `sendRaw` | Manda un mensaje (o una línea tal cual) |
| `expect` | El siguiente mensaje de MyMouse tiene que ser este. Si un error no trae `message`, el texto no se compara |
| `expectAny` | El siguiente mensaje tiene al menos estos campos |
| `publish` | Ocurre un evento en la MyMouse de prueba |
| `calls` | Lo que la MyMouse de prueba recibió desde el último `calls` (avisos, acciones, teclas, aprobaciones) |
| `toService` | MyMouse manda una notificación al servicio de un plugin conectado ([`plugins.json`](vectors/plugins.json)) |
| `closed` | MyMouse cerró la conexión |

Un caso con `"transport": "websocket"` va por el WebSocket de los servicios en vez de por la tubería.

`"open": true` abre la sesión antes de los pasos. Los tests (`windows/tests/MyMouse.Api.Tests`) reproducen cada caso por una tubería de verdad y validan además cada mensaje contra el esquema.

## 11. Versiones
- `api` sube solo si algo deja de ser compatible: quitar o cambiar un método, un campo obligatorio o un evento.
- Añadir métodos, campos opcionales, eventos o permisos no sube la versión. Por eso los clientes deben ignorar lo que no conocen.
- `x-methods.<método>.since` dice en qué versión de MyMouse apareció cada método.

## 12. Plugins (v8.1)
Un plugin es una carpeta con `plugin.json` ([spec §7](../docs/spec-v8-plugins-aiverse.md)). Lo que hace con esta API:

**Su servicio**, si lo tiene, se conecta por **WebSocket** a `ws://127.0.0.1:<puerto>/`, con un mensaje JSON-RPC por trama de texto. MyMouse lo arranca con `--port <puerto> --token <token>` y estas variables de entorno:

| Variable | Qué es |
|---|---|
| `MYMOUSE_PORT` · `MYMOUSE_TOKEN` | Lo mismo que `--port` y `--token` |
| `MYMOUSE_SOCKET` | La tubería, para sus órdenes |
| `MYMOUSE_PLUGIN_ID` · `MYMOUSE_PLUGIN_DIR` | Su id y su carpeta (también es su carpeta de trabajo) |
| `MYMOUSE_PLUGIN_CONFIG_DIR` · `MYMOUSE_PLUGIN_STATE_DIR` | Carpetas para su configuración y su estado: no se borran al actualizar ni al desinstalar |
| `MYMOUSE_LANG` | `es` o `en` |
| `MYMOUSE_CLI` | La ruta del CLI `mymouse.exe`, por si no está en el PATH (también en sus órdenes y en los hooks) |

- El primer mensaje es `initialize` con ese `token`; recibe los permisos de su manifiesto. Sin token válido, MyMouse responde `invalid_token` y cierra. Tiene 10 s para conectarse.
- Se rechaza toda conexión con cabecera `Origin` (un navegador) o con un `Host` que no sea `127.0.0.1:<puerto>` o `localhost:<puerto>`. Las tramas binarias cierran la conexión.
- El token del servicio solo vale en el WebSocket, y el WebSocket solo admite servicios.

Lo que puede llamar, además de lo de §6:

| Método | Permiso | Parámetros → resultado |
|---|---|---|
| `toolbox.setCard` | `toolbox` | `{text, buttons?:[{id, text}]}` → `{}`. Texto hasta 120 caracteres; hasta 3 botones de 24 |
| `toolbox.clearCard` | `toolbox` | → `{}` |
| `page.post` · `page.open` · `tray.setBadge` | `pages` | Sus páginas HTML (§13) |

Lo que MyMouse le manda (notificaciones):

| Notificación | `params` | Cuándo |
|---|---|---|
| `plugin.action` | `{id, from: shape·panel·card·tray·api·test}` | Una acción suya sin `command`, o un botón de su tarjeta (`id` es el del botón) |
| `plugin.open` | `{}` | Lo abren desde la bandeja y no tiene página `panel` |
| `plugin.message` | `{from, topic, data?}` | Alguien llamó a `plugin.send` (por ejemplo `mymouse send`) |
| `page.event` | `{page, topic, data?}` | Una de sus páginas llamó a `mymouse.send(topic, data)` (§13) |
| `theme.changed` · `lang.changed` | `{theme}` · `{lang}` | Cambia el tema o el idioma |
| `plugin.stop` | `{reason?}`: `disable`, `uninstall`, `update`, `reload` o `shutdown` (se cierra MyMouse) | Se va a parar: tiene 3 s para salir. `reason` llega desde la 8.2 y sirve para deshacer lo que el plugin puso fuera solo al desactivarlo o desinstalarlo |

**Sus órdenes** (acciones con `command` y `events`) se lanzan como los hooks, con la carpeta del plugin como carpeta de trabajo y su token en `MYMOUSE_TOKEN`. En una orden, `mymouse` es el CLI de MyMouse; otro programa se busca en la carpeta del plugin (con o sin `.exe`) y después en el PATH.

**Gestionarlos** (solo el usuario, con `plugins.manage`):

| Método | Parámetros → resultado |
|---|---|
| `plugin.list` | → `{plugins:[{id, name, version?, author?, state, enabled, permissions, folder, error?, linked?, watch?}]}`. `state`: `disabled`, `starting`, `running`, `stopped`, `error` o `invalid` |
| `plugin.install` | `{source}` → `{plugin}`. `source` es la ruta completa de un `.zip` o `dueño/repo[/carpeta][@versión]` de GitHub (abajo). Antes, MyMouse enseña la vista previa y espera; si el usuario no quiere, `not_allowed`. Queda desactivado. Si ya estaba, lo actualiza y, si pide permisos nuevos, lo desactiva |
| `plugin.link` | `{folder, watch?}` → `{plugin}`. Usa el plugin desde `folder` (ruta completa) sin copiarlo, para desarrollarlo, con la misma vista previa. Con `watch`, MyMouse lo recarga cuando cambia algo en la carpeta. Enlazarlo otra vez cambia la carpeta o `watch`. `failed` si ya está instalado con ese id |
| `plugin.enable` · `plugin.disable` | `{id}` → `{plugin}`. Al activar, MyMouse pregunta por los permisos la primera vez y cuando hay alguno nuevo |
| `plugin.uninstall` | `{id}` → `{}`. Lo para y borra su carpeta. Si está enlazado, solo quita el enlace: su carpeta no se toca |

**Desde GitHub**, MyMouse no compila nada: el repositorio tiene que traer el plugin listo.
1. Busca la release: la de `@versión` (la etiqueta tal cual o con `v` delante) o, sin versión, la última, aunque sea una prerelease.
2. Si la release tiene un `.zip` con el plugin, usa ese. Con `/carpeta`, solo mira los `.zip` que llevan el nombre de la carpeta (para `DiegoTorresMijarra/MyMouse/plugins/examples/hola`, `MyMouse-Plugin-Hola-8.1.zip`); sin carpeta, primero los que dicen `plugin`. Prueba como mucho 3, de hasta 200 MB.
3. Si no, descarga el código de esa versión (o de la rama principal si no hay ninguna) y toma el plugin de `/carpeta`, o de la raíz.

Usa la API de GitHub sin cuenta, que admite unas 60 peticiones por hora. La vista previa dice de dónde salió.

**Enlazado con `watch`**: tras un cambio, MyMouse espera 1 s sin más cambios, para el servicio, vuelve a leer `plugin.json` y, si sigue activado, lo arranca. No cuentan las carpetas ocultas ni `node_modules`; el plugin debe escribir sus datos en `MYMOUSE_PLUGIN_STATE_DIR`, no en su carpeta. Si el `plugin.json` nuevo pide permisos nuevos, queda desactivado hasta que se acepten; si no vale, se para y arranca solo cuando vuelva a valer. Sus páginas abiertas se quedan: se ven los cambios al recargarlas.

La [guía](../plugins/README.md) lo explica paso a paso, con los ejemplos [`fecha`](../plugins/examples/fecha/) (solo órdenes, PowerShell), [`pomodoro`](../plugins/examples/pomodoro/) (servicio en Node.js) y [`hola`](../plugins/examples/hola/) (todo, en C#).

## 13. Páginas HTML (v8.1)
Un plugin con el permiso `pages` declara sus páginas en `pages` ([spec §8](../docs/spec-v8-plugins-aiverse.md)). En el PC, las que tienen `pc: true` se abren en una ventana de MyMouse con WebView2:
- **`panel`** se abre desde la bandeja (si el plugin tiene `tray: true`), desde el botón «Abrir» de su tarjeta y desde la página «Plugins».
- **`settings`** se abre desde el botón «Ajustes» de la página «Plugins».
- **`tray`** (v8.3), con `tray: true`, da al plugin un icono propio en la bandeja, con el `icon` de su manifiesto (un `.ico`; sin él, el de MyMouse). Al pulsarlo, la página se abre sin marco junto a la barra de tareas, con 390 px de ancho y el alto de su `<body>` (como mucho, el 85 % de la pantalla), y se cierra al perder el foco o con Esc.
- Cualquiera, desde su servicio con `page.open`.

Solo se abren con el plugin activado, y se cierran al desactivarlo, actualizarlo o desinstalarlo.

**Lo que puede cargar.** La página se sirve desde `https://<id>.plugin.mymouse/<ruta>`, una dirección que no sale a la red: MyMouse la contesta con los ficheros de la carpeta del plugin. Todo lo demás se bloquea:
- no se carga nada de fuera (ni scripts, ni imágenes, ni `fetch`), ni hay marcos, descargas, cámara o micrófono;
- cada fichero lleva la política de contenido `default-src 'self'` (con los scripts y estilos en línea de la propia página permitidos);
- un enlace a una web (`http`/`https`) se abre en el navegador.

**`window.mymouse`.** MyMouse lo pone antes de que cargue la página:

| | Qué es |
|---|---|
| `mymouse.plugin` · `mymouse.page` | El id del plugin y el nombre de la página (`panel`, `settings`…) |
| `mymouse.theme` | El tema, como en `theme.get`: `{id, background:[…], surface, accent, text, dim, stars}` |
| `mymouse.lang` | `es` o `en` |
| `mymouse.on(topic, fn)` | Llama a `fn(data)` cuando el servicio manda ese `topic` con `page.post`. Devuelve una función para dejar de escuchar |
| `mymouse.send(topic, data?)` | Le llega al servicio como `page.event {page, topic, data}`. Si el servicio no está conectado, se pierde |
| Eventos `themechange` · `langchange` | `mymouse.addEventListener('themechange', e => …)`; `e.detail` es el tema o el idioma nuevos |

El tema también está en variables CSS en `<html>`: `--mm-bg`, `--mm-bg-2`, `--mm-bg-3`, `--mm-background` (el degradado), `--mm-surface`, `--mm-accent`, `--mm-text` y `--mm-dim`. Cambian solas con el tema.

**Desde el servicio:**

| Método | Parámetros → resultado |
|---|---|
| `page.post` | `{page?, topic, data?}` → `{delivered}`: a sus páginas abiertas (todas, o solo `page`). `delivered` es a cuántas llegó; 0 si no hay ninguna |
| `page.open` | `{page}` → `{}`. `not_found` si no tiene esa página para el PC o el plugin está desactivado |
| `tray.setBadge` | `{count}` → `{}` (v8.3): el número sobre su icono de la bandeja, de 0 a 999; 0 lo quita. De 10 en adelante sale «+». Se quita solo si el servicio se para |

Un mensaje de la página pesa como mucho 64 KB y su `topic`, como en `plugin.send`, hasta 64 caracteres. Una convención útil, la que sigue «Hola»: la página manda `ready` al cargar y el servicio le contesta con su estado.

```html
<script>
  mymouse.on('count', n => document.getElementById('count').textContent = n);
  document.getElementById('plus').onclick = () => mymouse.send('plus');
  mymouse.send('ready');
</script>
```

Si falta el runtime de WebView2 (viene con Windows 11 y con Windows 10 al día), MyMouse avisa con un enlace para descargarlo y la página no se abre.

## 14. Servidor MCP (v8.2)
`mymouse mcp` es un servidor [MCP](https://modelcontextprotocol.io) por la entrada y la salida estándar: un agente de IA (Claude Code, Codex, Cursor…) lo arranca y puede avisar al usuario, mirar el estado y lanzar acciones de MyMouse. Por dentro usa esta API por la tubería, como el resto del CLI.

```bash
claude mcp add mymouse -- mymouse mcp
```

Si `mymouse` no está en el PATH, con la ruta completa: `%LOCALAPPDATA%\Programs\MyMouse\bin\mymouse.exe` con el instalador. En otros agentes, el servidor es el comando `mymouse` con el argumento `mcp`.

| Herramienta | Qué hace | Por debajo |
|---|---|---|
| `notify` | `{text, title?}`: un aviso de Windows | `notify.show` |
| `status` | La versión, el móvil, el modo y si está en pausa | `status.get` |
| `list_actions` | Las acciones, con su id y lo que hacen | `action.list` |
| `run_action` | `{id}`: lanza una, como si dibujaras la forma | `action.run` |
| `send_to_plugin` | `{plugin, topic, data?}`: un mensaje al servicio de un plugin | `plugin.send` |
| `press_keys` · `type_text` · `click` · `move_mouse` · `scroll` | El ratón y el teclado. **Solo con `mymouse mcp --allow-input`** | `input.*` |

- **El ratón y el teclado no se ofrecen por defecto**: sin `--allow-input`, MyMouse ni siquiera le da el permiso `input`, y esas herramientas no salen en la lista. Ponerlo es decisión del usuario, al configurar el agente.
- Como es el CLI del usuario, MyMouse no pregunta: el usuario lo decidió al añadirlo al agente. En el log y en los avisos sale como **«MyMouse MCP (<agente>)»**, con el nombre que da el agente. No sale en «Apps conectadas», que es para las apps que hay que aprobar.
- Los errores de MyMouse (una acción que no existe, la pausa, MyMouse cerrada…) vuelven como resultado con `isError`, en inglés y pensados para el agente, para que pueda contárselo al usuario o corregirse. Si MyMouse no está abierta, el servidor sigue en marcha y lo intenta otra vez en la siguiente llamada.
- **Versiones de MCP:** la actual (2026-07-28, sin estado, con `server/discover`) y las anteriores con `initialize` (2025-11-25, 2025-06-18, 2025-03-26 y 2024-11-05). Probado con los SDK oficiales de TypeScript 1.32 (2025-11-25) y 2.5 (las dos).
- El aviso llega solo al PC. Al móvil, cuando el protocolo del móvil lo permita (v8.3).

