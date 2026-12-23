# AiVerse

> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-29. Spec: [v8 §12](../../docs/spec-v8-plugins-aiverse.md).

Plugin de MyMouse para ver las sesiones de tus agentes de código: cuáles trabajan, cuáles te esperan y cuánto consumen. Hoy lee **Claude Code**, **Codex CLI** (sin probar todavía con un Codex real) y, si usas [herdr](https://herdr.dev), los agentes de sus paneles. No responde a las sesiones ni cambia nada en ellas; si se lo pides, vuelve a abrir una del Historial.

- **Tarjeta** en la caja de herramientas: «N trabajando · M te esperan».
- **Icono propio junto al reloj**, con el número de sesiones que te esperan. Al pulsarlo sale un **resumen**: tus sesiones (primero las que te esperan), la cuota y los tokens de hoy; al pulsar una sesión, se abre en el Monitor. Necesita una MyMouse posterior a la 8.2.1; en las anteriores, AiVerse solo está en el menú de la bandeja.
- **Página** (desde la bandeja o el botón «Abrir»), con el diseño y los colores propios de AiVerse:
  - **Monitor:** el árbol de proyectos, sesiones y subagentes, con el contexto de cada sesión. En una ventana estrecha, tarjetas.
  - **Detalle de sesión** (al pulsar una): contexto, tokens, rama, subagentes y las últimas 30 cosas que ha hecho.
  - **Totales** por periodo, **Historial** con buscador, el primer y el último mensaje de cada sesión y botones para **volver a abrirla**, y **Perfil** con tu actividad, los agentes conectados y los ajustes.
- **Aviso** opcional cuando una sesión pide permiso o te pregunta (se activa en Perfil).
- **Cuota del plan** (5 horas y 7 días) y el contexto de cada sesión en %, de la línea de estado de Claude Code. Solo con planes Pro, Max y Ultra, y desde la primera respuesta de la sesión.
- **Codex CLI** (sin probar): sus sesiones en Monitor, sus tokens en Totales, Historial y Perfil, y su cuota (con la duración de cada ventana que da Codex). Para que salgan sus sesiones, aprueba los hooks de AiVerse en Codex con `/hooks`: Codex no ejecuta hooks nuevos sin tu permiso.
- **herdr** (opcional): si está instalado y abierto, los agentes de sus paneles salen también en Monitor (Codex, Gemini, opencode…, con el estado que les da herdr). Las sesiones de Claude Code que van en herdr se marcan como «herdr». Se puede apagar en Perfil.

## Instalar
Necesita MyMouse 8.2 o más nueva. «Plugins… → Instalar desde .zip» con `MyMouse-Plugin-AiVerse-<versión>.zip`, y activarlo.

Para desarrollarlo:
```powershell
dotnet publish plugins/aiverse/src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o windows/out/aiverse
```
```powershell
Copy-Item plugins/aiverse/plugin.json, plugins/aiverse/ui -Destination windows/out/aiverse -Recurse -Force
```
```powershell
mymouse plugin link windows/out/aiverse
```

## Qué toca en tu PC
- **`~/.claude/settings.json`** (permiso `agents.hooks`): al activarlo añade sus hooks, que llaman a `mymouse send aiverse agent.event -` en segundo plano. Al desactivarlo o desinstalarlo los quita. Los demás hooks no se tocan, y antes de cambiar el fichero guarda una copia en su carpeta de estado. Si el fichero no es un JSON válido, no lo toca y lo dice en la página.
- **La línea de estado** (`statusLine`, en el mismo fichero): la envuelve, sin cambiar lo que enseña. Tu comando pasa a ser `…/AiVerse.exe statusline <carpeta de estado> | <tu comando>`, con una copia de `AiVerse.exe` en `bin` de su carpeta de estado (así la carpeta del plugin queda libre para actualizarlo): AiVerse le pasa el JSON tal cual y se queda con el modelo, el contexto en % y la cuota. Si no tenías línea de estado, pone una suya corta («modelo · ctx · 5h · 7d»). Al desactivarlo o desinstalarlo, deja tu comando como estaba. Si tu comando son varios seguidos (`;`, `&&`, `||`), no lo envuelve y lo dice en la página: ponlos en un script.
- **Lee** `~/.claude/sessions` (las sesiones abiertas) y `~/.claude/projects` (las transcripciones, para el contexto y los tokens). `sessions` no está documentado: si cambia, solo se dejan de descubrir las sesiones que ya estaban abiertas.
- **Codex CLI**, si existe `~/.codex` (o `CODEX_HOME`): añade sus hooks a `~/.codex/hooks.json` (`mymouse send aiverse codex.event -`, en segundo plano) y los quita al desactivarlo o desinstalarlo, con una copia de antes, como en Claude Code. Lee `~/.codex/sessions` (las sesiones guardadas, para los tokens, el contexto y la cuota).
- **herdr**, si está en el PATH: cada 3 s (cada 30 s si no está abierto) lanza `herdr api snapshot` y lee qué agente hay en cada panel y su estado. No le manda nada a los paneles.
- **Abrir una sesión del Historial** lanza `claude --resume <id>` (o `codex resume <id>`) en su carpeta, solo cuando pulsas el botón: en una ventana de PowerShell (la 7 si está instalada) o en un workspace nuevo de herdr (`herdr workspace create` y `herdr pane run`), que tiene que estar abierto. No se puede si su transcripción ya no está (Claude Code borra las viejas) o si su carpeta no existe. Con Codex y con herdr, sin probar.
- **El primer y el último mensaje** se leen de las transcripciones al enseñar el Historial. No se guardan.
- **Lo que hace cada sesión** (el fichero, el comando o lo que busca) llega por los hooks y solo está en memoria: se enseña en la página y no se guarda. Del contenido de los ficheros no se enseña nada.
- No sale a internet. De las transcripciones solo guarda cifras, horas, modelos, nombres de proyecto y de rama e identificadores, en `%LOCALAPPDATA%\MyMouse\plugin-state\aiverse`. De la línea de estado, solo el modelo, los % y las horas de renovación (en `statusline`, un fichero por sesión que se borra a los 2 días).

## Letras
Van dentro del plugin, para que la página se vea igual sin internet: Chakra Petch, IBM Plex Sans y JetBrains Mono, con licencia SIL OFL 1.1 (en `ui/fonts`).

## Todavía no
El resumen en la bandeja y la página en el móvil, que necesitan cambios en MyMouse. El coste en dinero de cada sesión. Un lector propio de Gemini CLI (o de Antigravity CLI, que lo sustituye). Sin él, solo se ve si va en herdr. Probar el de Codex CLI con un Codex real.
