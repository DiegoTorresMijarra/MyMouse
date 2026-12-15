# Investigación: cómo extender MyMouse (plugins, CLI y hooks)

> Base: la [spec de la v8](spec-v8-plugins-aiverse.md) y el contrato provisional [`plugins/PLUGINS.md`](../plugins/PLUGINS.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-26.
>
> Estado: **decidido con Diego** (15-12-2026, entrevista en §8). Diego pidió darle una vuelta al contrato antes de seguir: mirar otros protocolos, una línea de comandos y hooks como los de otras aplicaciones. Objetivo *(Diego)*: «ir a por todas desde el inicio» y dejar una buena base para que otras aplicaciones se integren con MyMouse. Lo que manda son las decisiones de §8; §2 a §5 son la propuesta previa y se dejan como contexto.

## 0. Qué se busca
Decidir **cómo se extiende MyMouse para Windows** antes de rehacer la spec y las tareas de la v8. En concreto:
1. Qué **protocolo** hablan MyMouse y lo que lo extiende: formato de los mensajes y transporte.
2. Si debe haber una **línea de comandos** (`mymouse …`) para que cualquier script hable con MyMouse.
3. Si debe haber **hooks**: comandos que MyMouse ejecuta cuando pasa algo.
4. Cómo encajan los tres con los **plugins** y con **AiVerse**.

Lo que la spec ya pide y sigue en pie: acciones asignables a formas, gestos y botones del panel; una tarjeta en la toolbox; una ventana propia; pantallas en el móvil por cable; avisos; el tema de MyMouse; y un AiVerse que vive en marcha y recibe los hooks de los agentes.

## 1. Cómo lo hacen otros
Lo leído está en §7. Donde la documentación oficial no se pudo abrir desde aquí, se usó el código o el repositorio oficial del proyecto, y se dice.

### 1.1. Stream Deck (Elgato): el caso más parecido
Un aparato con botones que lanza acciones de plugins en el PC, con páginas HTML para configurarlas. Es casi el problema de MyMouse.
- **Proceso aparte.** La app de Stream Deck arranca el plugin (`CodePath`: un `.js` que se ejecuta con Node.js, o un ejecutable; con `CodePathWin` para Windows) y le pasa `-port`, `-pluginUUID`, `-registerEvent` e `-info` (un JSON con la versión de la app, el sistema y los aparatos).
- **Transporte:** el plugin abre un **WebSocket** a `ws://127.0.0.1:<port>` y lo primero que manda es `{"event": <registerEvent>, "uuid": <pluginUUID>}`. Después, mensajes JSON con `event`.
- **Mensajes:** la app avisa (`keyDown`, `keyUp`, `willAppear`, `willDisappear`, `didReceiveSettings`, `deviceDidConnect`, `applicationDidLaunch`, `systemDidWakeUp`…) y el plugin ordena (`setTitle`, `setImage`, `setState`, `showAlert`, `showOk`, `setSettings`, `openUrl`, `switchToProfile`, `sendToPropertyInspector`…). Son eventos sueltos, sin respuesta con id.
- **Configuración con HTML:** cada acción puede tener un *property inspector*, una página HTML de la carpeta del plugin (`PropertyInspectorPath`) que la app enseña en su ventana y que habla con el plugin a través de la app (`sendToPropertyInspector`, `sendToPlugin`).
- **Manifiesto:** `manifest.json` con `SDKVersion` (2 o 3), `CodePath`, `Actions` y más.
- **Herramientas:** un SDK oficial para Node.js y un CLI (`streamdeck create` y otros) para crear, probar y empaquetar plugins.

Para MyMouse: confirma el modelo de proceso aparte con una página HTML que pinta la app (como nuestras pantallas del móvil) y muestra que un **SDK y un CLI para desarrolladores** pesan tanto como el protocolo.

### 1.2. JSON-RPC 2.0 sobre la entrada y salida estándar: MCP y LSP
Es el estándar de hecho para «una app arranca un proceso y habla con él».
- **JSON-RPC 2.0:** mensajes con `"jsonrpc": "2.0"`. Una **petición** lleva `id`, `method` y `params`, y espera una **respuesta** con el mismo `id` y `result` o `error {code, message, data}`. Una **notificación** no lleva `id` ni tiene respuesta. Tiene códigos de error fijos, como `-32700` (JSON no válido), `-32600` (petición no válida) o `-32601` (método desconocido).
- **MCP** (Model Context Protocol, versión 2025-11-25), el de las herramientas de los agentes de IA:
  - **stdio:** el cliente arranca el servidor como subproceso y le escribe en su entrada; el servidor contesta por su salida. **Un mensaje por línea, sin saltos dentro.** La salida de errores es para logs y no indica un fallo. En la salida no puede ir nada que no sea un mensaje.
  - **Ciclo:** `initialize` (petición con la versión del protocolo, las capacidades y los datos del cliente) → respuesta con las del servidor → notificación `initialized`. Se negocian la versión y las capacidades. Para cerrar, el cliente cierra la entrada y termina el proceso.
  - **HTTP** (Streamable HTTP) para servidores que corren por su cuenta, con un aviso de seguridad: comprobar la cabecera `Origin` contra el *DNS rebinding*, escuchar solo en `127.0.0.1` en local y autenticar.
- **LSP** (Language Server Protocol, el de los lenguajes en VS Code): JSON-RPC con cabecera `Content-Length` delante de cada mensaje, en lugar de líneas. Tiene `initialize`/`initialized`/`shutdown`/`exit`, y los mensajes que empiezan por `$/` se pueden ignorar (como `$/cancelRequest`).

Para MyMouse: ya teníamos JSON por líneas, que es justo lo que hace MCP. Si se adopta JSON-RPC encima, se ganan **peticiones con respuesta**, errores estándar, librerías en todos los lenguajes y un modelo que conoce cualquiera que haya escrito un servidor MCP.

### 1.3. OBS WebSocket: una API local para cualquiera
OBS no carga plugins por WebSocket: deja que **cualquier programa** lo controle (Stream Deck, bots, scripts).
- Mensajes `{"op": n, "d": {…}}`. Al conectar: `Hello` (versión de OBS, versión del protocolo `rpcVersion` y un reto si hay contraseña), `Identify` (versión pedida, autenticación, eventos a los que se suscribe) e `Identified` (versión negociada).
- Peticiones con `requestId` y respuesta con `requestStatus {result, code, comment}`; lotes de peticiones; **suscripción a eventos** por máscara de bits, con los eventos de mucho volumen solo si se piden.
- **Contraseña** con reto (SHA-256 con sal y reto) y códigos de cierre claros (`4009` autenticación fallida, `4010` versión no soportada…).

Para MyMouse: es el modelo para un **CLI y para programas externos**: conectarse, negociar la versión, suscribirse a lo que interesa, y autenticarse. Un puerto TCP local lo puede abrir cualquier proceso, también una web en el navegador; OBS lo resuelve con contraseña.

### 1.4. Flow Launcher: un ejecutable por llamada
Un lanzador para Windows con plugins en C#, Python, JavaScript o un ejecutable cualquiera.
- `plugin.json` con `ID`, `ActionKeyword`, `Name`, `Author`, `Version`, `Language` (`csharp`, `python`, `javascript`, `executable`…) y `ExecuteFileName`.
- Un plugin **ejecutable** se arranca **en cada llamada**: recibe la petición JSON-RPC como primer argumento (`{"method": "query", "parameters": [...]}`), escribe la respuesta en su salida y termina. La salida de errores se trata como error.
- El plugin puede pedir cosas a Flow con el mismo formato (`Flow.Launcher.ShowMsg`, `ChangeQuery`, `ShellRun`…).

Para MyMouse: un plugin no tiene por qué estar siempre en marcha. Para «al dibujar la Z, haz X» basta un proceso por llamada, que es lo que hacen los hooks.

### 1.5. Hooks de Claude Code
- **Configuración** en ficheros JSON de ajustes, por usuario, proyecto o plugin: evento → grupos con un `matcher` (nombre exacto, lista con `|` o expresión regular) → lista de manejadores.
- **36 eventos**, entre ellos `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `Notification`, `SubagentStart`, `SubagentStop`, `Stop` y `SessionEnd`.
- **Entrada:** el comando recibe un **JSON por su entrada estándar** con campos comunes (`session_id`, `cwd`, `hook_event_name`, `transcript_path`…) y los del evento.
- **Salida:** `exit 0` = bien (y si la salida es un JSON, se lee); `exit 2` = **bloquea** la acción en los eventos que se pueden bloquear, con la salida de errores como motivo; otro código = error que no bloquea. En JSON se puede decidir (`"decision": "block"`, o `permissionDecision` en `PreToolUse`) o añadir contexto.
- **Tipos de manejador:** `command`, `http` (POST con el mismo JSON), `mcp_tool`, `prompt` y `agent`.
- **Tiempos:** cada hook tiene un `timeout` (600 s por defecto en los comandos); los que coinciden se ejecutan **en paralelo**; `async: true` los deja en segundo plano.
- **Seguridad:** los hooks de un proyecto solo corren si se confía en la carpeta; una organización puede limitar cuáles se permiten.

Para MyMouse, dos cosas: el **formato de un hook** (JSON por la entrada, código de salida, JSON opcional de vuelta, tiempo máximo y en paralelo) está probado y es fácil de escribir en cualquier lenguaje. Y es exactamente **lo que AiVerse va a instalar en los agentes** (spec §7.1).

### 1.6. Hooks de git
- Ejecutables en `.git/hooks` o en la carpeta de `core.hooksPath`; si no tienen permiso de ejecución, se ignoran.
- Datos por **argumentos, variables de entorno y entrada estándar**, según el hook.
- **Dos clases:** los `pre-*`, cuyo código distinto de 0 **cancela** la operación, y los `post-*`, que **solo avisan** y no cambian nada.

Para MyMouse: separar desde el principio los hooks que avisan de los que deciden. Casi todo lo de MyMouse sería de aviso.

### 1.7. herdr
Multiplexor de terminal para agentes de código, para Linux, macOS y Windows. Diego lo propuso como referencia.
- **Un único punto de entrada:** un socket local con **JSON por líneas**. En Windows es una **tubería con nombre**, y en Linux y macOS un socket Unix. Lo usan el CLI, los plugins, los hooks de los agentes y cualquier herramienta, sin contraseña.
- **El CLI es la API:** cada orden (`herdr workspace create`, `herdr pane read`…) envuelve un método del socket. Los métodos usan puntos (`pane.split`, `plugin.action.invoke`, `events.subscribe`). Una petición lleva `id`, `method` y `params`, y la respuesta trae `result` o `error {code, message}` con códigos de texto (`not_found`…). Hay suscripciones a eventos que dejan la conexión abierta, y si el suscriptor se queda atrás recibe `events_lost`.
- **Esquema publicado:** `herdr api schema --json` saca un JSON Schema con las peticiones, las respuestas, los errores y los eventos.
- **Plugins sin SDK:** «el CLI entero es la API de plugins». Un plugin es una carpeta con `herdr-plugin.toml`, con estos campos:
  - `id`, `name`, `version`, `min_herdr_version` y `platforms`;
  - **órdenes declaradas**: `[[startup]]`, `[[actions]]`, `[[events]]` (con `on = "worktree.created"`), `[[panes]]` y `[[link_handlers]]`, cada una como lista de argumentos y sin shell.

  herdr las lanza con variables de entorno: `HERDR_SOCKET_PATH`, `HERDR_BIN_PATH`, `HERDR_PLUGIN_ID`, `HERDR_PLUGIN_CONFIG_DIR`, `HERDR_PLUGIN_STATE_DIR` y `HERDR_PLUGIN_EVENT_JSON`. Las órdenes vuelven a herdr llamando a su CLI.
- **Instalación:** `herdr plugin install dueño/repo/carpeta` clona, enseña una vista previa de lo que ejecutará, compila con sus `[[build]]` y registra el plugin. Para desarrollar, `herdr plugin link <carpeta>`. Un plugin es código normal con los permisos del usuario, y herdr no lo aísla.
- **Hooks de agentes:** `herdr integration install claude` escribe un script de hook en `~/.claude` y lo añade a `settings.json`. Ese hook informa al socket de herdr cuando empieza una sesión. `uninstall` lo quita. Hace lo mismo con Codex, Copilot y otros.

Para MyMouse: es casi exactamente el modelo de «una API y tres formas de usarla». Además confirma que los hooks de AiVerse en los agentes pueden hablar con MyMouse por el mismo punto de entrada.

### 1.8. PowerToys (sin verificar)
No se pudo leer su documentación oficial desde aquí. Por lo que se sabe sin comprobar: PowerToys Run cargaba plugins .NET dentro del proceso, y la Paleta de comandos los hace fuera de proceso con COM/WinRT y paquetes MSIX. Si interesa, hay que leerlo en la fuente antes de usarlo como argumento.

## 2. Las decisiones
### 2.1. Formato de los mensajes: **JSON-RPC 2.0** (propuesta)
| Opción | A favor | En contra |
|---|---|---|
| JSON propio con `type` (el contrato actual) | Simple. Ya escrito | Sin peticiones con respuesta: para «¿qué tema hay?» o «¿se ha instalado?» habría que inventarlo. Errores a nuestra manera |
| **JSON-RPC 2.0** | Estándar, con librerías en todos los lenguajes. Peticiones, respuestas y notificaciones. Códigos de error fijos. Es lo que usan MCP, LSP y Flow Launcher | Un poco más largo en cada mensaje (`"jsonrpc": "2.0"`, `id`) |
| Eventos tipo Stream Deck (`event` + datos) | Muy directo para «pasó X» | Igual que el propio: sin respuestas |

Con JSON-RPC, los mensajes actuales se traducen casi solos: `welcome` pasa a ser la respuesta de `initialize`; `open`, `action`, `theme` y `stop` pasan a ser notificaciones de MyMouse; `card`, `notify` y `phone` pasan a ser peticiones del plugin que MyMouse contesta (bien, o un error como «falta el permiso»). Ya no hace falta un mensaje `error` aparte.

**Enmarcado:** una línea por mensaje, como MCP. Es lo que ya teníamos, y más fácil que las cabeceras de LSP.

### 2.2. Transporte
Hay dos clases de cliente, y no tienen por qué ir por el mismo sitio:

| Quién | Propuesta | Por qué |
|---|---|---|
| **Plugins que arranca MyMouse** | **Entrada y salida estándar** (stdio), como MCP | No hace falta nombre de tubería ni puerto. Solo habla quien MyMouse arrancó. Funciona igual en cualquier lenguaje (leer líneas de la entrada). Si MyMouse muere, el plugin lo nota porque se cierra su entrada |
| **CLI y programas externos** (scripts, hooks de agentes, otras apps) | Una **tubería con nombre fija** del usuario, p. ej. `\\.\pipe\mymouse-<usuario>` | Solo el usuario actual puede abrirla (la tubería tiene permisos de Windows), así que no hace falta contraseña, al revés que un puerto TCP |
| Páginas de los plugins en el móvil (v8.1) | El servidor local de `127.0.0.1:47801` con WebSocket, como ya dice la spec §5.2 | El WebView necesita HTTP. Hay que comprobar el `Origin` como pide MCP |

Se descarta abrir un WebSocket local para programas externos (lo que hace OBS): cualquier programa, o una página web en el navegador, podría intentar conectarse, y habría que poner contraseña. La tubería con permisos del usuario da lo mismo sin eso.

### 2.3. Línea de comandos `mymouse` (propuesta: sí)
Un ejecutable pequeño que se instala con MyMouse, se pone en el `PATH` y habla con la MyMouse en marcha por la tubería de §2.2, con **los mismos métodos** que un plugin:

```bash
mymouse notify "La build ha terminado"
mymouse status --json
mymouse action run aiverse/open
mymouse plugin list
mymouse plugin install AiVerse.zip
mymouse plugin dev ./mi-plugin
```

- `mymouse plugin dev <carpeta>` carga un plugin desde su carpeta, sin instalarlo, y lo reinicia al cambiar. Es lo que da el CLI de Stream Deck, y abarata mucho hacer plugins.
- Sale con código 0 si fue bien y otro si no, y con `--json` escribe la respuesta tal cual: sirve para scripts.
- Si MyMouse no está abierta, lo dice y sale con error. No la arranca.

### 2.4. Hooks de MyMouse (propuesta: sí, de aviso)
MyMouse ejecuta un comando cuando pasa algo, con el formato de Claude Code: JSON por la entrada, tiempo máximo, en paralelo y sin esperar a que termine.

| Evento | Cuándo | Datos |
|---|---|---|
| `shape` | Se reconoce una forma | nombre de la forma |
| `gesture` | Un gesto con acción asignada | gesto |
| `panel` | Se pulsa un botón del panel de widgets | botón |
| `phone.connect` / `phone.disconnect` | El móvil se conecta o se desconecta | modo (cable o Bluetooth), versión de la app |
| `mode` | Cambia el modo (trackpad, teclado, formas) | modo |

- Se configuran en la ventana de acciones, con un nuevo tipo de acción **«Ejecutar comando»** (es la idea «Scripts desde gestos» del roadmap) y, para los eventos sin acción, en un fichero de ajustes.
- En la v8 **solo avisan**: no pueden cancelar nada. Un hook que decide (como `exit 2` en Claude Code) se deja para cuando haya un caso real.
- Seguridad: como lo configura el propio usuario, no se pide confirmación, pero la ventana enseña el comando completo.

### 2.5. Plugins (siguen, encima de lo anterior)
Lo que no se puede hacer con un hook ni con el CLI: estar siempre en marcha, tener ventana propia, una tarjeta viva en la toolbox y pantallas en el móvil. El manifiesto, los permisos, la página «Plugins», la activación y la seguridad de la spec siguen como están. Cambian el transporte (stdio) y el formato (JSON-RPC).

### 2.6. ¿Y MCP?
Dos ideas, **fuera de la v8**, para decidir más adelante:
- **Plugins como servidores MCP:** no encaja. MCP está pensado para dar herramientas a un modelo, no tarjetas, ventanas ni pantallas del móvil.
- **MyMouse como servidor MCP:** que un agente (Claude Code, Codex…) pueda pedir a MyMouse «avisa en el móvil» o «pon esta tarjeta». Sería otra puerta a los mismos métodos del CLI, y casi gratis una vez existan.

## 3. La propuesta en una frase
**Una sola API** (métodos JSON-RPC) con **tres formas de usarla**: hooks (MyMouse llama a un comando), CLI y programas externos (por la tubería del usuario) y plugins (proceso que MyMouse arranca y con el que habla por stdio). Lo más sencillo no necesita escribir un plugin.

| Nivel | Quién empieza | Vive | Para qué | Ejemplo |
|---|---|---|---|---|
| Hook | MyMouse | Lo que dura el comando | Reaccionar a algo | Al dibujar la «B», lanzar la build |
| CLI | El script | Lo que dura la orden | Decirle algo a MyMouse | Aviso al terminar la build |
| Plugin | MyMouse, al arrancar | Siempre en marcha | Ventana, tarjeta, pantallas del móvil | AiVerse |

### 3.1. Qué cambia para AiVerse
Los hooks de los agentes que instala AiVerse (spec §7.1) pueden ser simplemente una llamada al CLI:

```json
{ "hooks": { "SessionStart": [{ "hooks": [{ "type": "command", "command": "mymouse plugin send aiverse agent.event" }] }] } }
```

MyMouse pasa el JSON que recibe el hook al plugin AiVerse. Así AiVerse no necesita abrir su propio puerto ni tubería, y todo pasa por un único sitio con permisos del usuario. (El nombre exacto de la orden queda para la spec.)

### 3.2. Qué cambia en el contrato escrito
- `plugins/PLUGINS.md` se reescribe con JSON-RPC sobre stdio para los plugins, y con la tubería del usuario para el CLI.
- El manifiesto, los permisos, la seguridad, el tema y las reglas de rutas siguen igual.
- La biblioteca `MyMouse.Plugins` cambia el códec y el canal; el manifiesto se reutiliza tal cual.
- Hacen falta vectores nuevos (los de JSON-RPC) y tests del CLI.

## 4. Orden propuesto
1. **API y CLI** (sin plugins todavía): la tubería del usuario, los métodos básicos (`notify`, `status`, `action.run`), el ejecutable `mymouse` y la acción «Ejecutar comando». Ya da valor sola y prueba la API.
2. **Hooks de eventos** de MyMouse (§2.4).
3. **Plugins** sobre stdio con la misma API: anfitrión, página «Plugins» y `mymouse plugin dev`.
4. **AiVerse** (Windows y luego móvil), con sus hooks de agentes pasando por el CLI.

## 5. Preguntas para Diego
1. ¿Vale **JSON-RPC 2.0** como formato, en lugar del JSON propio?
2. ¿Vale **stdio para los plugins** y **una tubería del usuario para el CLI**, en lugar de una tubería por plugin?
3. ¿Entra el **CLI `mymouse`** en la v8, y antes que los plugins (orden de §4)?
4. ¿Entran los **hooks de eventos** en la v8, o solo la acción «Ejecutar comando»?
5. ¿Los hooks solo **avisan** en la v8, o quieres alguno que pueda cancelar?
6. ¿Apuntamos **MyMouse como servidor MCP** como idea sin versión?

## 6. Lo que no se comprobó
- La documentación oficial de Stream Deck (docs.elgato.com), MCP (modelcontextprotocol.io), JSON-RPC (jsonrpc.org), PowerToys (learn.microsoft.com) y git (git-scm.com) no se pudo abrir desde este entorno. Se usaron sus fuentes oficiales en GitHub o npm (§7). Lo de JSON-RPC sale de cómo lo citan y usan las especificaciones de MCP y LSP.
- PowerToys (§1.7) no está verificado.
- Lo de la política de Play sobre el WebView (spec §9.1) sigue pendiente; esta investigación no lo toca.

## 7. Fuentes leídas (15-12-2026)
- Claude Code, hooks: https://code.claude.com/docs/en/hooks y https://code.claude.com/docs/en/hooks-guide (leídas en parte).
- Stream Deck: el SDK oficial `@elgato/streamdeck` 3.0.8 y el esquema `@elgato/schemas` 0.7.0 (npm), y https://github.com/elgatosf/streamdeck (README).
- MCP, versión 2025-11-25: `docs/specification/2025-11-25/basic/transports.mdx`, `lifecycle.mdx` e `index.mdx` de https://github.com/modelcontextprotocol/modelcontextprotocol.
- LSP 3.17: `_specifications/lsp/3.17/specification.md` de https://github.com/microsoft/language-server-protocol (rama `gh-pages`).
- OBS WebSocket 5: https://github.com/obsproject/obs-websocket/blob/master/docs/generated/protocol.md (primera parte).
- Flow Launcher: https://github.com/Flow-Launcher/docs (`plugin.json.md`, `json-rpc.md`, `develop-executable-plugins.md`, `plugins.md`).
- git: https://github.com/git/git/blob/master/Documentation/githooks.adoc.
- herdr: https://herdr.dev/docs/socket-api/, https://herdr.dev/docs/plugins/, https://herdr.dev/docs/integrations/ y el README de https://github.com/ogulcancelik/herdr.

## 8. Decisiones (entrevista con Diego, 15-12-2026)
Lo que manda para rehacer la spec de la v8. Todo *(Diego)*.

| Tema | Decisión |
|---|---|
| Objetivo | Una base completa desde el principio, para que otras aplicaciones se integren con MyMouse. Modelo de referencia: Stream Deck, con ideas de herdr |
| Formato | **JSON-RPC 2.0**, un mensaje por línea |
| Plugins que arranca MyMouse | **WebSocket local**, como Stream Deck: MyMouse pasa el puerto y un token propio del plugin al arrancarlo |
| CLI, hooks y apps externas | **Tubería con nombre del usuario**, como herdr |
| SDK | **Ninguno**: solo el protocolo, su esquema, la guía y ejemplos |
| Qué es un plugin | **Las dos cosas**: órdenes declaradas para acciones y eventos, que se lanzan cuando toca (como herdr), y un **servicio** opcional siempre en marcha (como Stream Deck, para AiVerse) |
| Hooks | **Del usuario y de los plugins**: «Ejecutar comando» en formas, gestos, botones y eventos; y eventos declarados en el manifiesto. Los dos reciben el mismo JSON |
| Instalación | **.zip y GitHub** (`mymouse plugin install dueño/repo`, con vista previa), más `mymouse plugin link <carpeta>` para desarrollar |
| Alcance de la API | Puede **mover el ratón, pulsar teclas y lanzar cualquier acción** de MyMouse, **con permiso** |
| Permisos | **MyMouse los hace cumplir** en cada método de su API (cada plugin se identifica por su token). Lo que el plugin haga fuera de MyMouse sigue siendo solo informativo |
| Apps externas | **Se aprueba cada app** la primera vez que se conecta, con los permisos que pide; se recuerda por ejecutable y se puede quitar. El CLI `mymouse` y los hooks propios no preguntan |
| Interfaz en el PC | **Páginas HTML del plugin** que MyMouse enseña en su ventana con el tema (como el property inspector de Stream Deck), las mismas que en el móvil; el plugin puede tener además su ventana |
| MCP | **MyMouse como servidor MCP dentro de la v8**, con métodos de la misma API |
| Fuente de verdad | **JSON Schema** de la API (también con `mymouse api schema --json`) más una guía con ejemplos; los tests comprueban el código contra el esquema |
| Sistemas | **API neutral**: nada depende de Windows (en otros sistemas la tubería sería un socket Unix). Solo se implementa Windows |
| Orden | **v8.0** API, tubería, CLI y hooks · **v8.1** plugins (servicio, órdenes, WebSocket, páginas HTML en el PC, instalación) · **v8.2** servidor MCP y AiVerse en Windows · **v8.3** páginas en el móvil y AiVerse en el móvil |

Siguiente paso: rehacer `docs/spec-v8-plugins-aiverse.md` y las tareas de Notion con estas decisiones, y sustituir el contrato provisional `plugins/PLUGINS.md`.
