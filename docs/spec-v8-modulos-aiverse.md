# MyMouse — v8: módulos (plugins) y primer módulo, AiVerse

> Base: la [v7.8](spec-v7.8-paridad-bt-usb.md) y el [protocolo](../protocol/PROTOCOL.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-26.
>
> Estado: **borrador para revisar** (15-12-2026). Recoge lo que pide la tarea («Qué hay que definir») y propone una respuesta para cada punto. Las decisiones de Diego que ya estaban en la tarea se marcan *(Diego)*; las marcadas con *(decisión)* se tomaron sin él y están para revisar. Las preguntas que faltan están en §9.

## 0. Objetivo
Que MyMouse para Windows pueda cargar **módulos**: piezas que añaden funciones sin tocar la app, que cualquiera puede escribir, incluso para uso propio. El primero es **AiVerse**: un panel con las sesiones de los agentes de código (sesiones, subagentes, contexto y consumo) para tener siempre a la vista.

*(Diego)* AiVerse incluye las dos partes: primero la pantalla en Windows, después la del móvil, con las vistas del concepto (Monitor, Totales, Historial y Perfil).

**Fuera de la v8:** tienda de módulos, actualizaciones automáticas de módulos, módulos que solo vivan en el móvil, módulos por Bluetooth (§5.3) y responder a las sesiones desde AiVerse (el concepto lo deja para más adelante).

## 1. Qué es un módulo
Una **carpeta** con un manifiesto `module.json` y un **ejecutable propio**. MyMouse lo arranca como un proceso aparte y habla con él por una tubería local (§3) *(decisión)*.

| Opción | A favor | En contra |
|---|---|---|
| **Proceso aparte** (propuesta) | Si el módulo se cuelga, MyMouse sigue. Se puede escribir en cualquier lenguaje. No ata el módulo a la versión de .NET de MyMouse. Se para matando el proceso | Un poco más de trabajo (tubería y mensajes). Cada módulo es un proceso más |
| DLL de .NET dentro de MyMouse | Más simple de llamar | Un fallo tumba MyMouse. Solo .NET y la misma versión. Imposible de parar del todo sin reiniciar |
| Scripts (Lua, JavaScript) dentro de MyMouse | Se podría limitar lo que hacen | Hay que meter un intérprete y una API. AiVerse necesita leer ficheros y dibujar ventanas propias, que un script limitado no da |

## 2. Dónde se engancha un módulo
| Punto | Qué puede hacer el módulo | Cómo |
|---|---|---|
| **Menú de la bandeja** | Una entrada con su nombre, que abre su ventana | Lo declara en el manifiesto |
| **Ventana propia** | Lo que quiera: es su proceso | La dibuja él. MyMouse le manda el **tema** (colores, acento, fondo) al arrancar y cada vez que cambia, para que encaje (§3.2) |
| **Toolbox** | Una tarjeta con un texto corto («2 sesiones te esperan») y botones | Manda la tarjeta y la actualiza; MyMouse le avisa cuando se pulsa un botón |
| **Acciones** | Acciones con nombre que se pueden asignar a formas, gestos y botones del panel, como «Abrir AiVerse» | Las declara; aparecen en el editor de acciones como «Acción de módulo» |
| **Móvil** | Pantallas propias en la app del móvil, solo por cable | §5 |
| **Ajustes** | Los suyos, en su ventana | MyMouse solo añade la página «Módulos» (§4) |

Lo que **no** puede un módulo en la v8: mover el ratón ni pulsar teclas a través de MyMouse, leer lo que se hace con el trackpad ni cambiar los ajustes de MyMouse *(decisión)*.

## 3. El contrato
Irá en un documento propio, `modules/MODULES.md`, que será la **fuente de verdad** como lo es `PROTOCOL.md`, con vectores de ejemplo y tests en los dos lados. Aquí va el borrador.

### 3.1. Manifiesto (`module.json`)
```json
{
  "id": "aiverse",
  "name": { "es": "AiVerse", "en": "AiVerse" },
  "version": "1.0.0",
  "api": 1,
  "author": "TheCoop",
  "entry": "AiVerse.exe",
  "permissions": ["files.read:%USERPROFILE%\\.claude", "phone.views"],
  "tray": true,
  "toolbox": true,
  "actions": [{ "id": "open", "name": { "es": "Abrir AiVerse", "en": "Open AiVerse" } }],
  "phone": { "views": "phone/index.html" }
}
```
- `id`: letras minúsculas, números y guiones; único.
- `api`: la versión del contrato que usa. MyMouse se niega a cargar un módulo con una versión que no conoce y lo dice en la página «Módulos».
- `permissions`: lo que el módulo **declara** que hará (§6). Se enseña antes de activarlo.

### 3.2. Ciclo de vida
1. **Descubrir:** al arrancar, MyMouse lee `%LOCALAPPDATA%\MyMouse\modules\*\module.json`.
2. **Comprobar:** manifiesto válido, `api` conocida, `entry` dentro de la carpeta.
3. **Activar:** solo si el usuario lo activó (§6). MyMouse arranca `entry` con la ruta de la tubería como argumento.
4. **Saludo:** el módulo manda `hello` con su `api`; MyMouse responde con el tema y el idioma.
5. **En marcha:** se cruzan mensajes (§3.3).
6. **Parar:** MyMouse manda `stop` y espera 3 s; si el proceso sigue, lo mata *(decisión)*. Pasa al desactivarlo, al desinstalarlo y al cerrar MyMouse.
7. **Si se cae:** se reintenta una vez; si vuelve a caer en menos de 1 minuto, queda desactivado con un aviso *(decisión)*.

### 3.3. Mensajes (API de módulos, versión 1)
Tubería con nombre de Windows, accesible solo para el usuario actual. Un mensaje JSON por línea *(decisión)*: es fácil de depurar y de escribir en cualquier lenguaje, y el volumen es pequeño.

| Sentido | Mensaje | Para qué |
|---|---|---|
| módulo → MyMouse | `hello {api}` | Saludo |
| MyMouse → módulo | `welcome {api, lang, theme}` | Respuesta, con el idioma y el tema |
| MyMouse → módulo | `theme {…}` | El tema ha cambiado |
| MyMouse → módulo | `open` | El usuario pulsó su entrada de la bandeja |
| MyMouse → módulo | `action {id}` | Se ejecutó una de sus acciones (forma, gesto, botón o toolbox) |
| módulo → MyMouse | `card {text, buttons}` | Pone o actualiza su tarjeta de la toolbox |
| módulo → MyMouse | `phone {topic, data}` | Datos para sus pantallas del móvil (§5) |
| MyMouse → módulo | `phone.event {topic, data}` | Algo pulsado en sus pantallas del móvil |
| módulo → MyMouse | `notify {text}` | Un aviso de Windows con el nombre del módulo |
| módulo → MyMouse | `log {level, text}` | Al log de MyMouse, con el id del módulo |
| MyMouse → módulo | `stop` | Debe cerrarse |

## 4. Instalar y gestionar
- **De dónde:** de un `.zip` con el módulo dentro. Bandeja → **Módulos…** → **Instalar desde un archivo** *(decisión)*. Sin tienda ni repositorio en la v8.
- **Dónde queda:** `%LOCALAPPDATA%\MyMouse\modules\<id>\`. Una versión nueva se instala encima del mismo `id`, con la misma confirmación.
- **Página «Módulos»** (ventana nueva con el estilo de la toolbox): lista con nombre, versión, autor y estado (activo, desactivado, con error), y botones para activar o desactivar, ver los permisos, abrir la carpeta y desinstalar.
- **AiVerse** se publica como un `.zip` aparte en las releases, no dentro del instalador *(decisión)*: así el primer módulo prueba el camino que usará cualquier otro.

## 5. En el móvil
### 5.1. Por qué así
La app de Play **no puede descargar y ejecutar código** fuera de la tienda, así que el móvil no carga módulos: solo **muestra** lo que el módulo le manda desde el PC.

Dos formas de hacerlo:

| Opción | Cómo | A favor | En contra |
|---|---|---|---|
| **A. Piezas fijas** | La app trae un juego de piezas (lista, árbol, cifra, barra, gráfica) y el módulo manda qué piezas y con qué datos | Encaja con el tema sin esfuerzo. Sin dudas con Play | Las vistas de AiVerse (árbol de sesiones, donuts) obligarían a hacer muchas piezas, y cada módulo nuevo pediría más |
| **B. Página web del módulo** (propuesta) | El módulo trae páginas HTML. La app las abre en un WebView aislado y les pasa los datos | El módulo dibuja lo que quiera. La app no cambia con cada módulo | Hay que **comprobar** que la política de Play lo permite: dice que la prohibición no aplica al JavaScript que corre en un WebView, pero hay que leerla en la fuente oficial antes de decidir |

Propuesta: **B** *(decisión)*, pendiente de esa comprobación; si Play no lo permite, **A**.

### 5.2. Cómo llega (opción B)
- MyMouse para Windows sirve las páginas de cada módulo y sus datos en `127.0.0.1:47801`, y `adb reverse` lleva ese puerto al móvil, como ya hace con el 47800 *(decisión)*.
- La página recibe los datos por un WebSocket con MyMouse, que reenvía los `phone {topic, data}` del módulo y devuelve los `phone.event`.
- El WebView no tiene acceso a nada del móvil: sin puente con Android, sin ficheros, y solo carga desde `127.0.0.1:47801`.
- El protocolo pasa a la **versión 2** con un mensaje nuevo, `MODULE_LIST` (host → cliente): por módulo con pantallas, su `id`, su nombre y su icono. La app enseña esa lista.

### 5.3. Solo por cable
Por Bluetooth no hay canal de datos con el PC (COOP-24 §4.4). Las pantallas de módulos solo funcionan **por cable** en la v8; por Bluetooth la app dice por qué no están. Si la investigación del canal Bluetooth (COOP-24 §4.4) sale bien, se podría usar después.

### 5.4. Dónde se ven en la app
- Una **pantalla de módulo** a pantalla completa, en horizontal, que se abre desde el panel de widgets (una tarjeta por módulo con pantallas) *(decisión)*. La pantalla no se apaga mientras está abierta y hay cable.
- Un widget en la pantalla de inicio de Android queda para después: ver §9.

## 6. Seguridad
Un módulo es **un programa que se ejecuta en el PC con los permisos del usuario**. Separarlo en otro proceso evita que tumbe MyMouse, pero **no lo aísla**: puede leer ficheros o conectarse a internet como cualquier programa. Hay que decirlo claro y no prometer lo contrario.

Reglas de la v8 *(decisión)*:
1. Un módulo instalado **empieza desactivado**. Para activarlo, MyMouse enseña su autor, su versión y los permisos que declara, con el aviso: «Este módulo es un programa con acceso a tu PC. Actívalo solo si confías en quien lo hizo».
2. Los permisos declarados sirven para que el usuario sepa qué hará el módulo, y MyMouse los usa para lo que controla él (pantallas del móvil, tarjeta de la toolbox, avisos). Lo que el módulo haga por su cuenta en Windows no lo puede impedir.
3. Si una versión nueva pide permisos nuevos, se vuelve a pedir la confirmación.
4. Los módulos de TheCoop se firman con el mismo certificado que MyMouse (si lo hay) y la página «Módulos» lo enseña. Los demás salen como «Autor sin verificar».
5. Por investigar después: ejecutar los módulos en un contenedor de Windows (AppContainer) que sí limite ficheros y red.

## 7. AiVerse, el primer módulo
### 7.1. Alcance
- **Solo ver**, como dice el concepto: no controla ni responde a las sesiones.
- **Agentes:** solo **Claude Code** en la v8 *(decisión)*. Codex, Gemini y los demás, después.
- **De dónde salen los datos:** de los registros locales de Claude Code (`%USERPROFILE%\.claude\projects\…\*.jsonl`), según el estudio de fuentes del concepto *(decisión)*. Su formato no está documentado y puede cambiar entre versiones: el lector va aparte, con tests sobre ficheros de ejemplo, y si no entiende un fichero lo dice en vez de mostrar datos malos.
- **Qué muestra:** por proyecto, las sesiones y sus subagentes; por sesión, el modelo, el contexto usado, el estado (trabajando, esperando, inactiva, apagada) y lo último que hizo; el consumo por sesión, por proyecto y por semana.
- **Consumo:** en tokens. Pasarlo a euros o a la cuota del plan depende de datos que los registros quizá no tengan: queda en §9.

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
| v8.0 | **Contrato de módulos**: `modules/MODULES.md` con manifiesto, ciclo de vida, mensajes y vectores de ejemplo | Revisado por Diego |
| v8.0 | **Anfitrión de módulos** en MyMouse para Windows: descubrir, activar, tubería, bandeja, toolbox, acciones, avisos y página «Módulos» | Un módulo de ejemplo mínimo («Hola») se instala, se activa, pone su tarjeta, recibe sus acciones y se desinstala |
| v8.0 | **AiVerse en Windows** (§7.2) | Con dos sesiones reales de Claude Code abiertas, la ventana y la tarjeta enseñan su estado en menos de 5 s |
| v8.1 | **Pantallas de módulos en el móvil** (§5): protocolo v2, servidor de páginas, WebView, `MODULE_LIST` | La página del módulo de ejemplo se ve en el móvil por cable y sus botones llegan al módulo |
| v8.1 | **AiVerse en el móvil** (§7.3) | Las cuatro vistas en el móvil, con los mismos datos que en el PC |
| v8.1 | **Guía para crear módulos** y el módulo de ejemplo publicado | Alguien que no es del proyecto puede hacer un módulo siguiendo la guía |

Las tareas se crean en Notion al cerrar esta spec, como dice COOP-26.

## 9. Dudas abiertas
1. **Widget en el móvil:** «widget personalizado en la pantalla del móvil» (tarea), ¿es la pantalla de módulo dentro de la app (§5.4) o un widget de la pantalla de inicio de Android? La propuesta es empezar por la primera.
2. **Página web (B) o piezas fijas (A)** en el móvil (§5.1), una vez comprobada la política de Play.
3. **Consumo:** ¿basta con tokens, o hace falta el coste o la cuota del plan? En ese caso, ¿de dónde sale (ccusage, statusline)?
4. **Otros agentes:** ¿cuál va después de Claude Code?
5. **herdr:** el concepto lo apunta como fuente del estado de las sesiones. ¿Se usa, o basta con leer los registros?
6. **Distribución de AiVerse:** ¿`.zip` aparte (§4) o dentro del instalador, desactivado?
7. **Firma:** ¿hay certificado de firma de código para MyMouse y sus módulos?
8. ¿Se llama «módulos» o «plugins» en la app?
