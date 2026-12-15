# MyMouse — v8: plugins y primer plugin, AiVerse

> Base: la [v7.8](spec-v7.8-paridad-bt-usb.md) y el [protocolo](../protocol/PROTOCOL.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-26.
>
> Estado: **revisada con Diego** (15-12-2026). Recoge lo que pide la tarea («Qué hay que definir») y da una respuesta para cada punto. Lo decidido por Diego, en la tarea o al revisar esta spec, se marca *(Diego)*; lo marcado con *(decisión)* se propuso sin él y queda como está mientras no diga lo contrario. Lo que falta comprobar está en §9.
>
> En la app se llaman **plugins**, en los dos idiomas *(Diego)*.

## 0. Objetivo
Que MyMouse para Windows pueda cargar **plugins**: piezas que añaden funciones sin tocar la app, que cualquiera puede escribir, incluso para uso propio. El primero es **AiVerse**: un panel con las sesiones de los agentes de código (sesiones, subagentes, contexto y consumo) para tener siempre a la vista.

*(Diego)* AiVerse incluye las dos partes: primero la pantalla en Windows, después la del móvil, con las vistas del concepto (Monitor, Totales, Historial y Perfil).

**Fuera de la v8:** tienda de plugins, actualizaciones automáticas de plugins, plugins que solo vivan en el móvil, plugins por Bluetooth (§5.3) y responder a las sesiones desde AiVerse (el concepto lo deja para más adelante).

## 1. Qué es un plugin
Una **carpeta** con un manifiesto `plugin.json` y un **ejecutable propio**. MyMouse lo arranca como un proceso aparte y habla con él por una tubería local (§3) *(decisión)*.

| Opción | A favor | En contra |
|---|---|---|
| **Proceso aparte** (propuesta) | Si el plugin se cuelga, MyMouse sigue. Se puede escribir en cualquier lenguaje. No ata el plugin a la versión de .NET de MyMouse. Se para matando el proceso | Un poco más de trabajo (tubería y mensajes). Cada plugin es un proceso más |
| DLL de .NET dentro de MyMouse | Más simple de llamar | Un fallo tumba MyMouse. Solo .NET y la misma versión. Imposible de parar del todo sin reiniciar |
| Scripts (Lua, JavaScript) dentro de MyMouse | Se podría limitar lo que hacen | Hay que meter un intérprete y una API. AiVerse necesita leer ficheros y dibujar ventanas propias, que un script limitado no da |

## 2. Dónde se engancha un plugin
| Punto | Qué puede hacer el plugin | Cómo |
|---|---|---|
| **Menú de la bandeja** | Una entrada con su nombre, que abre su ventana | Lo declara en el manifiesto |
| **Ventana propia** | Lo que quiera: es su proceso | La dibuja él. MyMouse le manda el **tema** (colores, acento, fondo) al arrancar y cada vez que cambia, para que encaje (§3.2) |
| **Toolbox** | Una tarjeta con un texto corto («2 sesiones te esperan») y botones | Manda la tarjeta y la actualiza; MyMouse le avisa cuando se pulsa un botón |
| **Acciones** | Acciones con nombre que se pueden asignar a formas, gestos y botones del panel, como «Abrir AiVerse» | Las declara; aparecen en el editor de acciones como «Acción de plugin» |
| **Móvil** | Pantallas propias en la app del móvil, solo por cable | §5 |
| **Ajustes** | Los suyos, en su ventana | MyMouse solo añade la página «Plugins» (§4) |

Lo que **no** puede un plugin en la v8: mover el ratón ni pulsar teclas a través de MyMouse, leer lo que se hace con el trackpad ni cambiar los ajustes de MyMouse *(decisión)*.

## 3. El contrato
Irá en un documento propio, `plugins/PLUGINS.md`, que será la **fuente de verdad** como lo es `PROTOCOL.md`, con vectores de ejemplo y tests en los dos lados. Aquí va el borrador.

> Hecho (15-12-2026): [`plugins/PLUGINS.md`](../plugins/PLUGINS.md), con sus vectores y la biblioteca `MyMouse.Plugins`, pendiente de revisar con Diego. Donde no coincida con este borrador, manda `PLUGINS.md` (sus cambios están en su §7).
>
> En espera (15-12-2026): antes de revisarlo se estudian otros protocolos, un CLI y hooks en [investigacion-plugins.md](investigacion-plugins.md). Esta spec y sus tareas se rehacen cuando se cierre.

### 3.1. Manifiesto (`plugin.json`)
```json
{
  "id": "aiverse",
  "name": { "es": "AiVerse", "en": "AiVerse" },
  "version": "1.0.0",
  "api": 1,
  "author": "TheCoop",
  "entry": "AiVerse.exe",
  "permissions": ["agents.hooks", "files.read:%USERPROFILE%\\.claude", "phone.views"],
  "tray": true,
  "toolbox": true,
  "actions": [{ "id": "open", "name": { "es": "Abrir AiVerse", "en": "Open AiVerse" } }],
  "phone": { "views": "phone/index.html" }
}
```
- `id`: letras minúsculas, números y guiones; único.
- `api`: la versión del contrato que usa. MyMouse se niega a cargar un plugin con una versión que no conoce y lo dice en la página «Plugins».
- `permissions`: lo que el plugin **declara** que hará (§6). Se enseña antes de activarlo.

### 3.2. Ciclo de vida
1. **Descubrir:** al arrancar, MyMouse lee `%LOCALAPPDATA%\MyMouse\plugins\*\plugin.json`.
2. **Comprobar:** manifiesto válido, `api` conocida, `entry` dentro de la carpeta.
3. **Activar:** solo si el usuario lo activó (§6). MyMouse arranca `entry` con la ruta de la tubería como argumento.
4. **Saludo:** el plugin manda `hello` con su `api`; MyMouse responde con el tema y el idioma.
5. **En marcha:** se cruzan mensajes (§3.3).
6. **Parar:** MyMouse manda `stop` y espera 3 s; si el proceso sigue, lo mata *(decisión)*. Pasa al desactivarlo, al desinstalarlo y al cerrar MyMouse.
7. **Si se cae:** se reintenta una vez; si vuelve a caer en menos de 1 minuto, queda desactivado con un aviso *(decisión)*.

### 3.3. Mensajes (API de plugins, versión 1)
Tubería con nombre de Windows, accesible solo para el usuario actual. Un mensaje JSON por línea *(decisión)*: es fácil de depurar y de escribir en cualquier lenguaje, y el volumen es pequeño.

| Sentido | Mensaje | Para qué |
|---|---|---|
| plugin → MyMouse | `hello {api}` | Saludo |
| MyMouse → plugin | `welcome {api, lang, theme}` | Respuesta, con el idioma y el tema |
| MyMouse → plugin | `theme {…}` | El tema ha cambiado |
| MyMouse → plugin | `open` | El usuario pulsó su entrada de la bandeja |
| MyMouse → plugin | `action {id}` | Se ejecutó una de sus acciones (forma, gesto, botón o toolbox) |
| plugin → MyMouse | `card {text, buttons}` | Pone o actualiza su tarjeta de la toolbox |
| plugin → MyMouse | `phone {topic, data}` | Datos para sus pantallas del móvil (§5) |
| MyMouse → plugin | `phone.event {topic, data}` | Algo pulsado en sus pantallas del móvil |
| plugin → MyMouse | `notify {text}` | Un aviso de Windows con el nombre del plugin |
| plugin → MyMouse | `log {level, text}` | Al log de MyMouse, con el id del plugin |
| MyMouse → plugin | `stop` | Debe cerrarse |

## 4. Instalar y gestionar
- **De dónde:** de un `.zip` con el plugin dentro. Bandeja → **Plugins…** → **Instalar desde un archivo** *(decisión)*. Sin tienda ni repositorio en la v8.
- **Dónde queda:** `%LOCALAPPDATA%\MyMouse\plugins\<id>\`. Una versión nueva se instala encima del mismo `id`, con la misma confirmación.
- **Página «Plugins»** (ventana nueva con el estilo de la toolbox): lista con nombre, versión, autor y estado (activo, desactivado, con error), y botones para activar o desactivar, ver los permisos, abrir la carpeta y desinstalar.
- **AiVerse** se publica como un `.zip` aparte en las releases, no dentro del instalador *(Diego)*: así el primer plugin prueba el camino que usará cualquier otro.

## 5. En el móvil
### 5.1. Por qué así
La app de Play **no puede descargar y ejecutar código** fuera de la tienda, así que el móvil no carga plugins: solo **muestra** lo que el plugin le manda desde el PC.

Dos formas de hacerlo:

| Opción | Cómo | A favor | En contra |
|---|---|---|---|
| **A. Piezas fijas** | La app trae un juego de piezas (lista, árbol, cifra, barra, gráfica) y el plugin manda qué piezas y con qué datos | Encaja con el tema sin esfuerzo. Sin dudas con Play | Las vistas de AiVerse (árbol de sesiones, donuts) obligarían a hacer muchas piezas, y cada plugin nuevo pediría más |
| **B. Página web del plugin** (elegida) | El plugin trae páginas HTML. La app las abre en un WebView aislado y les pasa los datos | El plugin dibuja lo que quiera. La app no cambia con cada plugin | Hay que **comprobar** que la política de Play lo permite: dice que la prohibición no aplica al JavaScript que corre en un WebView, pero hay que leerla en la fuente oficial antes de decidir |

Elegida: **B** *(Diego)*, pendiente de esa comprobación (§9); si Play no lo permite, **A**.

### 5.2. Cómo llega (opción B)
- MyMouse para Windows sirve las páginas de cada plugin y sus datos en `127.0.0.1:47801`, y `adb reverse` lleva ese puerto al móvil, como ya hace con el 47800 *(decisión)*.
- La página recibe los datos por un WebSocket con MyMouse, que reenvía los `phone {topic, data}` del plugin y devuelve los `phone.event`.
- El WebView no tiene acceso a nada del móvil: sin puente con Android, sin ficheros, y solo carga desde `127.0.0.1:47801`.
- El protocolo pasa a la **versión 2** con un mensaje nuevo, `PLUGIN_LIST` (host → cliente): por plugin con pantallas, su `id`, su nombre y su icono. La app enseña esa lista.

### 5.3. Solo por cable
Por Bluetooth no hay canal de datos con el PC (COOP-24 §4.4). Las pantallas de plugins solo funcionan **por cable** en la v8; por Bluetooth la app dice por qué no están. Si la investigación del canal Bluetooth (COOP-24 §4.4) sale bien, se podría usar después.

### 5.4. Dónde se ven en la app
- Una **pantalla de plugin** a pantalla completa, en horizontal, que se abre desde el panel de widgets (una tarjeta por plugin con pantallas) *(Diego)*. La pantalla no se apaga mientras está abierta y hay cable.
- Es lo que la tarea llama «widget personalizado en la pantalla del móvil» *(Diego)*. Un widget en la pantalla de inicio de Android queda fuera de la v8.

## 6. Seguridad
Un plugin es **un programa que se ejecuta en el PC con los permisos del usuario**. Separarlo en otro proceso evita que tumbe MyMouse, pero **no lo aísla**: puede leer ficheros o conectarse a internet como cualquier programa. Hay que decirlo claro y no prometer lo contrario.

Reglas de la v8 *(decisión)*:
1. Un plugin instalado **empieza desactivado**. Para activarlo, MyMouse enseña su autor, su versión y los permisos que declara, con el aviso: «Este plugin es un programa con acceso a tu PC. Actívalo solo si confías en quien lo hizo».
2. Los permisos declarados sirven para que el usuario sepa qué hará el plugin, y MyMouse los usa para lo que controla él (pantallas del móvil, tarjeta de la toolbox, avisos). Lo que el plugin haga por su cuenta en Windows no lo puede impedir.
3. Si una versión nueva pide permisos nuevos, se vuelve a pedir la confirmación.
4. Se conseguirá un certificado de firma de código *(Diego)*. Con él se firman MyMouse y los plugins de TheCoop, y la página «Plugins» lo enseña. Los demás salen como «Autor sin verificar». Mientras no esté, todos salen así y el anfitrión ya queda preparado para comprobar la firma.
5. Por investigar después: ejecutar los plugins en un contenedor de Windows (AppContainer) que sí limite ficheros y red.

## 7. AiVerse, el primer plugin
### 7.1. Alcance
- **Solo ver**, como dice el concepto: no controla ni responde a las sesiones.
- **Agentes:** **Claude Code, Codex CLI y Gemini CLI** desde el principio *(Diego)*, aunque al principio no se prueben todos. Cada uno tiene su propio **lector**, y todos dan lo mismo: proyecto, sesión, subagentes, estado, contexto y consumo. Añadir un agente es añadir un lector.
- **De dónde salen los datos:** de los **hooks** de cada agente *(Diego)*: AiVerse los instala y avisan en vivo cuando empieza o acaba una sesión, se usa una herramienta o se lanza un subagente. El contexto y los tokens se completan con los registros locales del agente (Claude Code: `%USERPROFILE%\.claude\projects\…\*.jsonl`).
  - Antes de implementar cada lector hay que comprobar en su documentación qué hooks tiene y qué registran (§9). Si un agente no tiene hooks, su lector se queda con los registros.
  - Instalar hooks cambia la configuración del agente del usuario: es un permiso más del plugin (§6), se pide al activarlo y se deshace al desactivarlo o desinstalarlo.
  - Los registros no tienen un formato documentado y pueden cambiar entre versiones: cada lector va con tests sobre ficheros de ejemplo y, si no entiende algo, lo dice en vez de mostrar datos malos.
- **herdr, como fuente aparte** *(Diego)*: herdr ya sabe el estado de los agentes que corren en el PC del usuario. Si lo tiene, AiVerse puede suscribirse a herdr como una fuente de datos más, junto a los hooks, sin tratarlo como un agente. Es opcional y va después de los lectores.
- **Qué muestra:** por proyecto, las sesiones y sus subagentes; por sesión, el agente, el modelo, el contexto usado, el estado (trabajando, esperando, inactiva, apagada) y lo último que hizo.
- **Consumo:** en **tokens y en cuota del plan** *(Diego)*: por sesión, por proyecto y por semana, y cuánto queda de las ventanas del plan (en Claude Code, la de 5 horas y la semanal). De dónde sale la cuota de cada agente está por comprobar (§9). Si un agente no la da, se ven solo sus tokens.

### 7.2. Fase 1: Windows (v8.0)
- **Ventana de AiVerse** (se abre desde la bandeja o con su acción): las cuatro vistas del concepto: **Monitor** (árbol proyecto → sesión → subagente), **Totales**, **Historial** y **Perfil** (aquí, ajustes: qué carpetas leer y cada cuánto).
- **Tarjeta en la toolbox:** «N sesiones trabajando · M te esperan» y un botón para abrir la ventana.
- **Aviso** opcional cuando una sesión pasa a «esperándote».
- Hecho en .NET, como un proceso aparte que solo usa el contrato de §3: es la prueba de que el contrato basta.

### 7.3. Fase 2: móvil (v8.1)
- Las mismas cuatro vistas, pensadas para un móvil en horizontal apoyado en la mesa, como en la demo del concepto, con las páginas de §5.
- Tocar una sesión abre su detalle. Nada más.

## 8. Tareas y versiones
| Versión | Tarea | Hecho cuando |
|---|---|---|
| v8.0 | **Contrato de plugins**: `plugins/PLUGINS.md` con manifiesto, ciclo de vida, mensajes y vectores de ejemplo | Revisado por Diego |
| v8.0 | **Anfitrión de plugins** en MyMouse para Windows: descubrir, activar, tubería, bandeja, toolbox, acciones, avisos y página «Plugins» | Un plugin de ejemplo mínimo («Hola») se instala, se activa, pone su tarjeta, recibe sus acciones y se desinstala |
| v8.0 | **AiVerse en Windows** (§7.2) | Con dos sesiones reales de Claude Code abiertas, la ventana y la tarjeta enseñan su estado en menos de 5 s |
| v8.1 | **Pantallas de plugins en el móvil** (§5): protocolo v2, servidor de páginas, WebView, `PLUGIN_LIST` | La página del plugin de ejemplo se ve en el móvil por cable y sus botones llegan al plugin |
| v8.1 | **AiVerse en el móvil** (§7.3) | Las cuatro vistas en el móvil, con los mismos datos que en el PC |
| v8.1 | **Guía para crear plugins** y el plugin de ejemplo publicado | Alguien que no es del proyecto puede hacer un plugin siguiendo la guía |

Las tareas se crean en Notion al cerrar esta spec, como dice COOP-26.

## 9. Por comprobar
Todo lo de esta lista se hace antes de la tarea a la que afecta:
1. **Política de Play** sobre JavaScript en un WebView (§5.1), en la fuente oficial. Antes de «Pantallas de plugins en el móvil».
2. **Hooks de cada agente** (Claude Code, Codex CLI y Gemini CLI): cuáles hay, qué datos dan y cómo se instalan y se quitan. Antes de cada lector de AiVerse.
3. **Cuota del plan** de cada agente: de dónde sale (statusline, ccusage, registros) y si se puede leer sin la cuenta del usuario. Antes de la vista Totales.
4. **herdr:** qué da su socket y con qué versión. Antes de la fuente herdr.
