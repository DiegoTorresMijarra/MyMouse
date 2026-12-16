# AiVerse

> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-29. Spec: [v8 §12](../../docs/spec-v8-plugins-aiverse.md).

Plugin de MyMouse para ver las sesiones de tus agentes de código: cuáles trabajan, cuáles te esperan y cuánto consumen. Hoy lee **Claude Code**. Solo ve: no responde a las sesiones ni cambia nada en ellas.

- **Tarjeta** en la caja de herramientas: «N trabajando · M te esperan».
- **Página** (desde la bandeja o el botón «Abrir»): Monitor, Totales, Historial y Perfil.
- **Aviso** opcional cuando una sesión pide permiso o te pregunta (se activa en la página).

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
- **Lee** `~/.claude/sessions` (las sesiones abiertas) y `~/.claude/projects` (las transcripciones, para el contexto y los tokens). `sessions` no está documentado: si cambia, solo se dejan de descubrir las sesiones que ya estaban abiertas.
- No sale a internet. De las transcripciones solo guarda cifras, modelos, nombres de proyecto e identificadores, en `%LOCALAPPDATA%\MyMouse\plugin-state\aiverse`.

## Todavía no
Codex CLI, Gemini CLI, herdr y la cuota del plan.
