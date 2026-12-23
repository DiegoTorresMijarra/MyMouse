# Guía: integrar apps y crear plugins para MyMouse

> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-32.
>
> Para MyMouse para Windows **8.1** o más nueva. La referencia completa es la [API](../api/README.md) y su
> [esquema](../api/mymouse-api.schema.json); esta guía es el camino para empezar.

MyMouse convierte el móvil en un trackpad y un teclado para el PC. Desde fuera, puedes:
- **mandarle cosas**: avisos, acciones (las mismas que una forma o un botón del panel), ratón y teclado;
- **enterarte de lo que pasa**: formas dibujadas, gestos, botones, el móvil que se conecta;
- **añadirle cosas**: acciones nuevas para las formas y el panel, una tarjeta en la caja de herramientas y páginas propias.

No hay SDK que instalar: todo es JSON por una tubería o un WebSocket, y sirve cualquier lenguaje.

## 1. ¿Qué camino?

| Quiero… | Usa | Dónde |
|---|---|---|
| Un aviso o una acción desde un script, un `.bat` o el CI | El CLI `mymouse` | §2 |
| Que pase algo al dibujar una forma o al conectar el móvil | Un hook: un comando que MyMouse lanza | §2 |
| Que mi app (ya hecha) hable con MyMouse | La API por la tubería | §5 |
| Que un agente de IA (Claude Code, Codex…) me avise o lance acciones | El servidor MCP `mymouse mcp` | §2 |
| Algo que se instala, sale en el editor y en la bandeja, y se comparte | Un plugin | §3 y §4 |

## 2. Lo más rápido: el CLI y los hooks

El CLI `mymouse` viene con MyMouse (en la carpeta `bin` de MyMouse; el instalador la pone en el PATH). MyMouse lo reconoce como el
propio usuario y no pregunta nada:

```bash
mymouse notify "Build lista" --title CI
mymouse action list                 # las acciones que hay, con su id
mymouse action run shape:circle     # la que tenga el círculo
mymouse events shape.recognized     # un evento por línea, hasta Ctrl+C
```

Sale con **0** si fue bien, **1** si MyMouse no está abierta, **2** si la orden no es válida y **3** si MyMouse dijo que no.

**Un hook** es un comando que MyMouse lanza cuando pasa algo. Se pone en el editor de MyMouse: en una forma o un botón del panel con la
acción «Ejecutar comando», o en la pestaña «Eventos» para `phone.connected`, `gesture.triggered` y los demás eventos. El comando
recibe el evento `{event, time, data}` por la entrada estándar y en `MYMOUSE_EVENT_JSON`:

```powershell
# powershell -NoProfile -File conectado.ps1, en «Eventos» → phone.connected
$e = [Console]::In.ReadToEnd() | ConvertFrom-Json
& $env:MYMOUSE_CLI notify "Móvil conectado (app $($e.data.appVersion))"
```

`MYMOUSE_CLI` es la ruta del CLI, por si no está en el PATH. Todo en la [API](../api/README.md) §9.

**Un agente de IA** (v8.2) puede usar MyMouse con su servidor MCP: avisarte cuando acaba algo, mirar el estado y lanzar tus acciones.

```bash
claude mcp add mymouse -- mymouse mcp                  # sin ratón ni teclado
claude mcp add mymouse -- mymouse mcp --allow-input    # también ratón y teclado
```

Las herramientas, en la [API](../api/README.md) §14.

## 3. Tu primer plugin, solo con órdenes

Un plugin es **una carpeta con un `plugin.json`**. El más sencillo no tiene servicio: declara acciones y, para cada una, el comando que
MyMouse lanza (una «orden»). El ejemplo [`examples/fecha`](examples/fecha/) escribe la fecha con un script de PowerShell, sin
compilar nada.

**1. La carpeta** `fecha/`, con `plugin.json`:

```json
{
  "id": "fecha",
  "name": { "es": "Fecha", "en": "Date" },
  "version": "1.0.0",
  "api": 1,
  "minMyMouse": "8.1",
  "author": "Tu nombre",
  "permissions": ["notify", "input"],
  "actions": [
    { "id": "escribir", "name": { "es": "Escribir la fecha", "en": "Type the date" },
      "command": ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "fecha.ps1", "escribir"] }
  ]
}
```

y `fecha.ps1`:

```powershell
param([string] $Que = "escribir")
$mymouse = if ($env:MYMOUSE_CLI) { $env:MYMOUSE_CLI } else { "mymouse" }
& $mymouse type (Get-Date -Format "dd/MM/yyyy")   # input.text: necesita el permiso input
```

**2. Enlázala** con MyMouse abierta. MyMouse enseña la vista previa (quién es, qué permisos pide, qué va a ejecutar); acéptala:

```bash
mymouse plugin link fecha --watch
mymouse plugin enable fecha         # pregunta por los permisos la primera vez
mymouse action run plugin:fecha/escribir
```

Con `link`, MyMouse usa el plugin desde tu carpeta, sin copiarlo, y con `--watch` lo vuelve a leer cada vez que guardas algo. En la
página «Plugins…» (en la bandeja) también está «Enlazar carpeta…».

**3. Úsalo.** En el editor de MyMouse, ponle a una forma o a un botón del panel la acción de tipo «Acción de plugin» → «Fecha:
Escribir la fecha». Ya está.

Cómo se lanza una orden:
- `command` es una **lista de argumentos, sin shell**. Para PowerShell, `powershell` como primer argumento; para un `.cmd`,
  `["cmd", "/c", "algo.cmd"]`.
- El programa se busca **en la carpeta del plugin** (con o sin `.exe`) y si no, en el PATH. `mymouse` es siempre el CLI de MyMouse.
- La carpeta de trabajo es la del plugin. Por la entrada estándar llega el evento que la lanzó, como en los hooks: para una acción,
  `{"event":"action.ran","time":…,"data":{"id":"plugin:fecha/escribir","by":…}}`.
- En el entorno van `MYMOUSE_CLI`, `MYMOUSE_SOCKET`, `MYMOUSE_TOKEN`, `MYMOUSE_PLUGIN_ID`, `MYMOUSE_PLUGIN_DIR`,
  `MYMOUSE_PLUGIN_CONFIG_DIR`, `MYMOUSE_PLUGIN_STATE_DIR` y `MYMOUSE_LANG`.
- **La primera llamada** al CLI (o a la API con `MYMOUSE_TOKEN`) cuenta como tu plugin: solo puede lo que pide tu `plugin.json`. El
  token es de un solo uso.
- Se corta a los 30 s y no abre ventana. Si falla, el log del día de MyMouse (`%APPDATA%\MyMouse\logs`) lo anota con lo último
  que escribió.

**Eventos:** con `events` una orden se lanza también cuando pasa algo, por ejemplo al conectar el móvil:
`"events": [{ "on": "phone.connected", "command": ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "fecha.ps1", "copiar"] }]`. Los eventos de formas, gestos, botones y acciones
(`shape.recognized`, `gesture.triggered`, `panel.pressed`, `action.ran`) necesitan el permiso `events`.

## 4. Un plugin con servicio

Para lo que tiene estado (una tarjeta que cambia, un temporizador, datos para una página) hace falta un **servicio**: un proceso que
MyMouse arranca al activar el plugin y para al desactivarlo. El ejemplo [`examples/pomodoro`](examples/pomodoro/) es un servicio en
Node.js sin paquetes de npm; [`examples/hola`](examples/hola/) es lo mismo en C#.

```json
"service": { "command": ["node", "service.js"] },
"actions": [{ "id": "empezar", "name": { "es": "Empezar o parar", "en": "Start or stop" } }]
```

Una acción **sin** `command` no lanza nada: se le manda al servicio.

**El ciclo:**
1. MyMouse lanza `node service.js --port <puerto> --token <token>` (también en `MYMOUSE_PORT` y `MYMOUSE_TOKEN`).
2. El servicio tiene **10 s** para conectarse por WebSocket a `ws://127.0.0.1:<puerto>/`: un mensaje JSON-RPC 2.0 por trama de texto.
3. Lo primero que manda es `initialize` con el token, y luego la notificación `initialized`:
   ```json
   {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"api":1,"client":{"name":"pomodoro","version":"1.0.0"},"permissions":["notify","toolbox"],"token":"<token>"}}
   {"jsonrpc":"2.0","method":"initialized"}
   ```
   Recibe los permisos de su `plugin.json`, no los que pida aquí.
4. Ya puede llamar a la API: `notify.show`, `toolbox.setCard`, `action.run`…
5. Para pararlo, MyMouse le manda `plugin.stop`: tiene **3 s** para cerrar y salir. Salir con 0 no cuenta como caída.
6. Si se cae, MyMouse lo vuelve a lanzar una vez; si se vuelve a caer en menos de un minuto, lo desactiva y avisa.

**Lo que le llega** (notificaciones, sin `id`):

| Notificación | `params` | Cuándo |
|---|---|---|
| `plugin.action` | `{id, from}` | Usaron una acción suya sin `command`, o un botón de su tarjeta (`from: "card"`, `id` del botón) |
| `plugin.message` | `{from, topic, data?}` | Alguien llamó a `plugin.send`, por ejemplo `mymouse send pomodoro hola` |
| `plugin.open` | `{}` | Lo abren desde la bandeja (`tray: true`) y no tiene página `panel` |
| `page.event` | `{page, topic, data?}` | Una de sus páginas llamó a `mymouse.send` (§6) |
| `theme.changed` · `lang.changed` | `{theme}` · `{lang}` | Cambió el tema o el idioma |
| `plugin.stop` | `{reason?}` | Se va a parar. `reason` (8.2): `disable`, `uninstall`, `update`, `reload` o `shutdown` |

Ignora las que no conozcas: las traerá una versión más nueva.

**La tarjeta** de la caja de herramientas (permiso `toolbox`): un texto de hasta 120 caracteres y hasta 3 botones de 24.

```json
{"jsonrpc":"2.0","id":2,"method":"toolbox.setCard","params":{"text":"Pomodoro de 25 min","buttons":[{"id":"empezar","text":"Empezar"}]}}
```

`toolbox.clearCard` la quita. Un botón le llega al servicio como `plugin.action` con el `id` del botón.

**Lo esencial de [`service.js`](examples/pomodoro/service.js)** (Node.js 22 o más nueva):

```js
const socket = new WebSocket(`ws://127.0.0.1:${port}/`);
const pending = new Map();
let nextId = 0;
function call(method, params) {
  const id = ++nextId;
  socket.send(JSON.stringify({ jsonrpc: '2.0', id, method, params }));
  return new Promise((resolve, reject) => pending.set(id, { resolve, reject }));
}
socket.addEventListener('open', async () => {
  await call('initialize', { api: 1, client: { name: 'pomodoro' }, permissions: ['notify', 'toolbox'], token });
  socket.send(JSON.stringify({ jsonrpc: '2.0', method: 'initialized' }));
  await call('toolbox.setCard', { text: 'Pomodoro de 25 min', buttons: [{ id: 'empezar', text: 'Empezar' }] });
});
socket.addEventListener('message', (e) => {
  const m = JSON.parse(e.data);
  if (pending.has(m.id)) { /* una respuesta: resolve(m.result) o reject(m.error) */ return; }
  if (m.method === 'plugin.action' && m.params.id === 'empezar') toggle();
  if (m.method === 'plugin.stop') socket.close();
});
socket.addEventListener('close', () => process.exit(0));
```

Lo que escribe en la salida estándar o en la de errores va a «Plugins… → Log».

**Sus carpetas:** `MYMOUSE_PLUGIN_DIR` es la del plugin, que se sustituye al actualizarlo: no escribas ahí. Usa
`MYMOUSE_PLUGIN_CONFIG_DIR` para la configuración (Pomodoro lee ahí su `config.json`) y `MYMOUSE_PLUGIN_STATE_DIR` para sus datos:
no se borran al actualizar ni al desinstalar.

**En otro lenguaje:** sirve cualquiera con WebSocket y JSON. En Python, con el paquete `websockets`:

```python
import asyncio, json, os, sys, websockets

async def main():
    port, token = os.environ["MYMOUSE_PORT"], os.environ["MYMOUSE_TOKEN"]
    async with websockets.connect(f"ws://127.0.0.1:{port}/") as ws:
        await ws.send(json.dumps({"jsonrpc": "2.0", "id": 1, "method": "initialize",
            "params": {"api": 1, "client": {"name": "mi-plugin"}, "permissions": ["toolbox"], "token": token}}))
        print(await ws.recv(), file=sys.stderr)
        await ws.send(json.dumps({"jsonrpc": "2.0", "method": "initialized"}))
        await ws.send(json.dumps({"jsonrpc": "2.0", "id": 2, "method": "toolbox.setCard", "params": {"text": "Hola desde Python"}}))
        async for raw in ws:
            m = json.loads(raw)
            if m.get("method") == "plugin.stop":
                return

asyncio.run(main())
```

con `"service": { "command": ["python", "service.py"] }`. Ojo: el plugin depende entonces de que el PC tenga Python y ese paquete.
Para repartirlo a cualquiera, mejor un `.exe` en la carpeta del plugin, como Hola.

## 5. Integrar tu app con la API

Si tu app ya existe y solo quiere hablar con MyMouse (sin instalarse como plugin), se conecta a la **tubería del usuario**:
`\\.\pipe\mymouse-<SID del usuario>`, con un mensaje JSON por línea.

1. `initialize` con los permisos que quiere: `notify`, `actions`, `input` y `events`.
2. **La primera vez, MyMouse pregunta al usuario** si deja entrar a tu app, con su ruta y lo que pide (`input` en rojo). Si dice que
   sí, se guarda con la huella del ejecutable: si cambia el `.exe` o pides más permisos, vuelve a preguntar. Si dice que no, lo que
   llames da `not_allowed`.
3. `initialized`, y a trabajar: `action.run`, `notify.show`, `events.subscribe`…

Hay ejemplos completos en [PowerShell y Python](../api/README.md#9-ejemplos), y la lista de métodos y eventos en la API (§6 y §7).
Consejos:
- **Ten un ejecutable propio.** MyMouse aprueba por ejecutable: si tu app corre con `python app.py`, aprobarla aprueba a Python.
- **Mira `data.code`, no `message`**: `not_allowed`, `not_found`, `paused`, `phone_not_connected`… (API §8).
- **Ignora lo que no conozcas** (campos, eventos, permisos): la API crece sin cambiar de versión.
- **MyMouse puede no estar abierta**, o cerrarse: si no puedes conectar, reintenta más tarde sin molestar.
- Para scripts sencillos, el CLI (§2) es más cómodo: no pregunta nada porque cuenta como el usuario.

## 6. Páginas HTML

Un plugin con el permiso `pages` puede traer páginas HTML, que MyMouse abre en una ventana suya (WebView2) con su tema:

```json
"permissions": ["toolbox", "pages"],
"tray": true,
"pages": {
  "panel": { "path": "ui/index.html", "pc": true },
  "settings": { "path": "ui/settings.html", "pc": true }
}
```

- `panel` se abre desde la bandeja (con `tray: true`), desde el botón «Abrir» de su tarjeta y desde la página «Plugins».
- `settings` se abre desde «Ajustes» en la página «Plugins».
- `tray` da al plugin **su propio icono junto al reloj** (con `tray: true`): al pulsarlo, la página sale junto a la barra de tareas, y se cierra
  al pulsar fuera o con Esc. Mide 390 px de ancho y lo que mida su `<body>` de alto, así que no le pongas `height: 100%` ni `100vh`. El dibujo es el
  `icon` del manifiesto, y el servicio puede ponerle un número encima con `tray.setBadge {count}`. En las MyMouse anteriores a la 8.3 se ignora.
- El servicio puede abrir cualquiera con `page.open {page}`.

La página habla **solo con su servicio**, con el objeto `window.mymouse` que pone MyMouse:

```html
<script>
  mymouse.on('count', n => document.getElementById('count').textContent = n);  // lo que manda el servicio con page.post
  document.getElementById('plus').onclick = () => mymouse.send('plus');        // le llega al servicio como page.event
  mymouse.send('ready');                                                         // «ya estoy»: el servicio contesta con su estado
</script>
```

Y desde el servicio: `{"jsonrpc":"2.0","id":5,"method":"page.post","params":{"topic":"count","data":3}}`.

Usa los colores del tema con las variables CSS `--mm-background`, `--mm-surface`, `--mm-accent`, `--mm-text` y `--mm-dim`, que
cambian solas. `mymouse.lang` es `es` o `en`, con el evento `langchange`.

Lo que **no** puede: cargar nada de fuera de la carpeta del plugin (ni scripts, ni imágenes, ni `fetch`), abrir marcos, descargar,
usar la cámara o el micrófono. Los enlaces a webs se abren en el navegador. Si necesitas datos de internet, que los pida el servicio
y se los mande a la página. El ejemplo completo es la página de [Hola](examples/hola/ui/index.html); los detalles, en la API §13.

## 7. El `plugin.json`

| Campo | Obligatorio | Qué es |
|---|---|---|
| `id` | Sí | Minúsculas, números y guiones, hasta 40: `mi-plugin`. Es su nombre para siempre: no lo cambies |
| `name` | Sí | `{ "es": "…", "en": "…" }`, al menos uno, hasta 40 caracteres |
| `version` | Sí | Tres números: `1.0.0` |
| `api` | Sí | La versión de la API: `1` |
| `author` | Sí | Hasta 60 caracteres. MyMouse lo enseña como «autor sin verificar» |
| `minMyMouse` | No | La MyMouse mínima, como `8.1`. Con una más vieja no se carga y dice por qué |
| `platforms` | No | `["windows"]` (lo que vale si no lo pones); en el futuro `macos` y `linux` |
| `permissions` | No | Lo que podrá hacer (abajo) |
| `service` | No | `{ "command": [programa, args…] }` (§4) |
| `tray` | No | `true` para salir en el menú de la bandeja. Necesita `service` o una página `panel` para el PC |
| `icon` | No | Un `.ico` del plugin (con 16, 20, 24 y 32 px) para su icono propio de la bandeja. Sin él, sale el de MyMouse |
| `actions` | No | Hasta 20: `{ id, name, command? }`. Sin `command`, hace falta `service` |
| `events` | No | Hasta 20: `{ on, command }`, con un evento de la API |
| `pages` | No | Hasta 10: `{ "<nombre>": { path, pc?, phone? } }`, cada una un `.html` del plugin. Van con el permiso `pages` |

Las rutas (`command[0]`, `path`) van dentro de la carpeta del plugin: sin `..`, sin unidad y sin `/` al principio. Un `command` es una
lista de hasta 50 argumentos, y el programa no puede ser una ruta absoluta.

**Permisos:**

| Permiso | Qué deja hacer | ¿Lo controla MyMouse? |
|---|---|---|
| `notify` | Avisos de Windows (`notify.show`, `mymouse notify`) | Sí |
| `actions` | Ver y lanzar acciones, y mandar mensajes a otros plugins | Sí |
| `input` | Mover el ratón, hacer clic, pulsar teclas y escribir | Sí, y se avisa en rojo |
| `events` | Enterarse de las formas, gestos, botones y acciones | Sí |
| `toolbox` | Su tarjeta en la caja de herramientas | Sí |
| `pages` | Sus páginas HTML | Sí |
| `network` · `agents.hooks` · `files.read:<ruta>` · `files.write:<ruta>` | Lo que hace por su cuenta fuera de MyMouse | No: solo se declara para que el usuario lo sepa |

Pide solo lo que uses: es lo que el usuario lee antes de activarlo. Si una versión nueva pide más, MyMouse lo deja desactivado hasta
que el usuario los acepte.

Si el `plugin.json` no vale, la página «Plugins» dice qué campo falla («version: tres números, como 1.0.0»).

## 8. Probar y depurar

- **`mymouse plugin link <carpeta> --watch`** mientras lo desarrollas: cada vez que guardas, MyMouse espera 1 s, para el servicio,
  vuelve a leer `plugin.json` y lo arranca. No cuentan las carpetas ocultas ni `node_modules`.
- **`mymouse plugin list`** dice el estado de cada uno (`running`, `stopped`, `error`, `invalid`…) y por qué falla.
- **«Plugins… → Log»**: lo que escribe tu servicio y lo que hace MyMouse con él (arranque, conexión, caídas). Lo de las órdenes que
  fallan va al log del día de MyMouse (`%APPDATA%\MyMouse\logs`).
- **`mymouse action run plugin:<id>/<acción>`** lanza una acción como si dibujaras la forma.
- **`mymouse send <id> <topic> '{"x":1}'`** le manda un `plugin.message` a tu servicio.
- **`mymouse events`** enseña todo lo que pasa en MyMouse.
- **`mymouse api schema --json`** da el esquema de la API, para generar tipos o validar mensajes.

Errores frecuentes:

| Lo que ves | Por qué |
|---|---|
| «No se puede cargar» al enlazar o instalar | El `plugin.json` no vale; el mensaje dice el campo |
| El servicio arranca y MyMouse lo mata a los 10 s | No se conectó o no mandó `initialize` con el token a tiempo |
| `invalid_token` | El token ya se usó o pasaron 5 minutos: se usa una vez, nada más arrancar |
| `not_allowed` al llamar a algo | Falta ese permiso en `plugin.json` |
| `not_found` en `mymouse action run plugin:…` | El plugin está desactivado, o no tiene esa acción |
| `failed` en `mymouse action run plugin:…` | Su servicio no está conectado (aún arranca, o se cayó) |
| La orden no hace nada | Mira el log del día de MyMouse: el programa no está en la carpeta ni en el PATH, o falló |

## 9. Publicarlo

**Un `.zip`** con el plugin en la raíz o dentro de una sola carpeta: `plugin.json` y todo lo que necesita, ya compilado. Como mucho
5000 ficheros y 500 MB descomprimido. Se instala con «Plugins… → Instalar desde .zip» o `mymouse plugin install mi-plugin.zip`.

**Desde GitHub**, sin que nadie descargue nada a mano:

```bash
mymouse plugin install dueño/repo                    # la última release (aunque sea una prerelease)
mymouse plugin install dueño/repo@1.2.0              # una versión (la etiqueta 1.2.0 o v1.2.0)
mymouse plugin install dueño/repo/plugins/mi-plugin  # un plugin dentro de una carpeta del repo
```

1. MyMouse busca la release. Si tiene un `.zip` con el plugin, usa ese: con `/carpeta`, los `.zip` cuyo nombre lleva el de la carpeta
   (`MiPlugin-1.2.0.zip` para `…/mi-plugin`); sin carpeta, primero los que llevan `plugin` en el nombre.
2. Si no, descarga el código de esa versión y toma el plugin de la carpeta (o de la raíz).

**MyMouse no compila nada.** Si tu plugin es un script (PowerShell, Node.js…), basta con el código, como Fecha y Pomodoro. Si se
compila, publica el `.zip` en cada release, como Hola: el [CI de MyMouse](../.github/workflows/build.yml) lo hace con
`dotnet publish` y `Compress-Archive`.

**Antes de publicar:**
- [ ] `id` definitivo y `version` subida (tres números).
- [ ] `minMyMouse` con la versión que necesitas (`8.1` para todo lo de esta guía).
- [ ] Solo los permisos que usas.
- [ ] El servicio sale solo al recibir `plugin.stop` o al cerrarse el WebSocket.
- [ ] Nada escribe en la carpeta del plugin: la configuración y los datos, en sus carpetas.
- [ ] Probado instalándolo de verdad (no solo enlazado) desde el `.zip` o desde GitHub.
- [ ] Un README que diga qué hace, qué permisos pide y por qué, y qué necesita en el PC (Node, Python…).

## 10. Los ejemplos

| Ejemplo | Qué enseña | Lenguaje |
|---|---|---|
| [`fecha`](examples/fecha/) | Solo órdenes: dos acciones que lanzan un script | PowerShell |
| [`pomodoro`](examples/pomodoro/) | Un servicio con tarjeta, acción, aviso y configuración | Node.js, sin paquetes |
| [`hola`](examples/hola/) | Todo junto: órdenes, evento, servicio, tarjeta, bandeja y una página HTML | C# (.NET 10), sin SDK |

Los tres van en cada release de MyMouse desde la v8.1 (`MyMouse-Plugin-<Nombre>-<versión>.zip`). Un test arranca Pomodoro de verdad
contra MyMouse en cada cambio, y otro comprueba que los `plugin.json` de los tres valen.
