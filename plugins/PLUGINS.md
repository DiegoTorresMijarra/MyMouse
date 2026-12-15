# Contrato de plugins de MyMouse

API de plugins: versión **1**. Este documento es la **fuente de verdad** del contrato entre MyMouse para Windows y sus plugins, como lo es [`PROTOCOL.md`](../protocol/PROTOCOL.md) entre el móvil y el PC. MyMouse y la biblioteca `MyMouse.Plugins` lo siguen, y sus tests usan los vectores de [`vectors.json`](vectors.json) (§6). Un plugin escrito en otro lenguaje debería pasar los mismos vectores.

Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-26 («v8.0 Contrato de plugins»). El porqué de cada decisión está en la [spec de la v8](../docs/spec-v8-plugins-aiverse.md).

> Estado: **sustituido** (15-12-2026). La [spec de la v8 rehecha](../docs/spec-v8-plugins-aiverse.md) cambia el enfoque a una API JSON-RPC con tubería del usuario, WebSocket para los plugins, CLI y hooks. Este documento y `vectors.json` se sustituyen por `api/` en la tarea «v8.0 API de MyMouse»; se conservan como referencia de las reglas del manifiesto.

## 1. Qué es un plugin

Una **carpeta** con un manifiesto, `plugin.json`, y un **ejecutable propio**. MyMouse arranca el ejecutable como un proceso aparte y habla con él por una tubería con nombre de Windows. El plugin puede estar escrito en cualquier lenguaje; si es .NET, puede usar la biblioteca `MyMouse.Plugins` (`windows/src/MyMouse.Plugins`), que trae el manifiesto, los mensajes y el canal.

Un plugin es **un programa con los permisos del usuario**. El proceso aparte evita que un fallo tumbe MyMouse, pero no lo aísla (spec §6).

## 2. La carpeta y el manifiesto

La carpeta se instala en `%LOCALAPPDATA%\MyMouse\plugins\<id>\`. Dentro, como mínimo:

```
plugin.json
<entry>            el ejecutable, p. ej. AiVerse.exe o bin\Hola.exe
<phone.views>      solo si tiene pantallas en el móvil, p. ej. phone\index.html
```

### 2.1. `plugin.json`

UTF-8. Ejemplo completo (el de AiVerse):

```json
{
  "id": "aiverse",
  "name": { "es": "AiVerse", "en": "AiVerse" },
  "version": "1.0.0",
  "api": 1,
  "author": "TheCoop",
  "entry": "AiVerse.exe",
  "permissions": ["agents.hooks", "files.read:%USERPROFILE%\\.claude", "notify", "phone.views"],
  "tray": true,
  "toolbox": true,
  "actions": [{ "id": "open", "name": { "es": "Abrir AiVerse", "en": "Open AiVerse" } }],
  "phone": { "views": "phone/index.html" }
}
```

| Campo | Obligatorio | Qué es | Regla |
|---|---|---|---|
| `id` | sí | Identificador único; nombre de la carpeta | Minúsculas, números y guiones sueltos (`^[a-z0-9]+(-[a-z0-9]+)*$`), de 1 a 40 |
| `name` | sí | Nombre visible, por idioma | Objeto con `es`, `en` o los dos; de 1 a 40 caracteres. Si falta el idioma de MyMouse, se usa el inglés y luego el español |
| `version` | sí | Versión del plugin | Tres números: `1.0.0` |
| `api` | sí | Versión del contrato que usa | Entero desde 1. Si MyMouse no la conoce, no lo carga y la página «Plugins» dice que necesita una MyMouse más nueva |
| `author` | sí | Quién lo hizo | De 1 a 60 caracteres. Sin firma verificada se enseña como «Autor sin verificar» (spec §6) |
| `entry` | sí | El ejecutable | Ruta relativa a la carpeta, terminada en `.exe`. Vale `/` o `\`. Sin unidad, sin raíz, sin `.` ni `..` y sin segmentos vacíos |
| `permissions` | no | Lo que el plugin declara que hará (§2.2) | Lista de permisos conocidos. Uno desconocido invalida el manifiesto. Los repetidos cuentan una vez |
| `tray` | no | Entrada con su nombre en el menú de la bandeja | `true`/`false`; por defecto `false`. Al pulsarla, MyMouse manda `open` |
| `toolbox` | no | Puede poner una tarjeta en la toolbox | `true`/`false`; por defecto `false`. Sin él, `card` se rechaza |
| `actions` | no | Acciones asignables a formas, gestos y botones del panel | Hasta 20, cada una con `id` (misma regla que el del plugin, único) y `name` (como el del plugin) |
| `phone.views` | no | La página de sus pantallas del móvil | Ruta relativa terminada en `.html`, con las mismas reglas que `entry`. Va siempre junto con el permiso `phone.views` |

Los campos que MyMouse no conoce se ignoran.

### 2.2. Permisos

| Permiso | Qué dice | ¿Lo hace cumplir MyMouse? |
|---|---|---|
| `phone.views` | Tiene pantallas propias en el móvil (por cable) | Sí: sin él, MyMouse no sirve sus páginas ni reenvía `phone` |
| `notify` | Saca avisos de Windows con su nombre | Sí: sin él, `notify` se rechaza |
| `agents.hooks` | Instala hooks en los agentes de código (cambia su configuración) | No, solo informa |
| `network` | Se conecta a internet | No, solo informa |
| `files.read:<ruta>` | Lee ficheros de esa carpeta. La ruta puede llevar variables de entorno | No, solo informa |
| `files.write:<ruta>` | Escribe ficheros en esa carpeta | No, solo informa |

La tarjeta de la toolbox y la entrada de la bandeja no son permisos: van con `toolbox` y `tray`. Si una versión nueva del plugin pide un permiso que la instalada no tenía, MyMouse vuelve a pedir la confirmación antes de activarla (spec §6.3).

## 3. Ciclo de vida

1. **Descubrir.** Al arrancar, MyMouse lee `%LOCALAPPDATA%\MyMouse\plugins\*\plugin.json`. Si el `id` no coincide con el nombre de la carpeta, el plugin sale con error.
2. **Comprobar.** Manifiesto válido (§2.1), `api` conocida y `entry` que existe dentro de la carpeta.
3. **Activar.** Solo si el usuario lo activó. Un plugin recién instalado empieza desactivado (spec §6.1).
4. **Arrancar.** MyMouse crea una tubería con nombre, accesible solo para el usuario actual, y arranca el ejecutable con la carpeta del plugin como carpeta de trabajo y estos argumentos:

   ```
   <entry> --pipe <nombre>
   ```

   El nombre es `mymouse-plugin-<id>-<aleatorio>`; en .NET se abre con `new NamedPipeClientStream(".", nombre, PipeDirection.InOut, PipeOptions.Asynchronous)`. Otros argumentos que lleguen se ignoran.
5. **Saludo.** El plugin se conecta y manda `hello` con su `api`. Tiene **10 s** desde que arranca. MyMouse responde `welcome` con la API, el idioma, el tema y su versión. Antes de `welcome`, MyMouse no hace caso de nada más.
6. **En marcha.** Se cruzan los mensajes de §4.
7. **Parar.** MyMouse manda `stop` y espera **3 s**; si el proceso sigue, lo mata. Pasa al desactivarlo, al desinstalarlo, al instalar una versión nueva encima y al cerrar MyMouse. Si el plugin se cierra solo con código 0, no cuenta como caída: queda parado hasta que MyMouse vuelva a arrancar o el usuario lo vuelva a activar.
8. **Si se cae.** Una caída es salir con un código distinto de 0 sin haber recibido `stop`, cerrar la tubería sin salir, o no saludar a tiempo. MyMouse lo vuelve a arrancar una vez. Si cae otra vez en menos de **1 minuto** desde la anterior, queda desactivado y la página «Plugins» lo enseña con error y con el motivo. Volver a activarlo a mano pone la cuenta a cero.

## 4. Mensajes

### 4.1. Formato

- Un mensaje es un **objeto JSON en una línea**, en UTF-8 sin BOM, terminado en `\n`. Al leer se acepta también `\r\n`, y la última línea sin salto.
- Todos llevan `type`. Los demás campos dependen del tipo (§4.2).
- **Máximo 1 MiB** por línea (1 048 576 bytes, sin el salto).
- Al leer: los campos de más se ignoran, y el orden no importa. Un `type` desconocido se **ignora** (así se pueden añadir mensajes sin cambiar la API).
- Al escribir, MyMouse pone `type` primero, los campos en el orden de la tabla y ningún espacio: es la **forma canónica** de los vectores (§6). Un plugin puede escribir en otra forma.
- Si MyMouse recibe del plugin un mensaje que no cumple el contrato, le contesta `error` y **sigue**: la conexión no se cierra.

### 4.2. Tipos

| Sentido | `type` | Campos | Para qué |
|---|---|---|---|
| plugin → MyMouse | `hello` | `api` (entero) | Saludo. Primer mensaje |
| MyMouse → plugin | `welcome` | `api` (entero), `lang` (`es`/`en`), `theme` (§4.3), `host` (versión de MyMouse, texto) | Respuesta al saludo |
| MyMouse → plugin | `theme` | `theme` (§4.3) | El usuario cambió el tema |
| MyMouse → plugin | `lang` | `lang` (`es`/`en`) | El usuario cambió el idioma |
| MyMouse → plugin | `open` | — | El usuario pulsó su entrada de la bandeja: abrir su ventana o traerla al frente |
| MyMouse → plugin | `action` | `id` (una de sus acciones o un botón de su tarjeta), `from` (`binding`/`card`) | Se ejecutó una acción: asignada a una forma, un gesto o un botón del panel (`binding`), o pulsada en su tarjeta (`card`) |
| plugin → MyMouse | `card` | `text` (0–120 caracteres), `buttons` (opcional, hasta 3: `id` y `text` de 1–24 caracteres; ids únicos) | Pone o cambia su tarjeta de la toolbox. `text` vacío y sin botones la quita. Necesita `toolbox: true` |
| plugin → MyMouse | `phone` | `topic`, `data` (cualquier valor JSON, también `null`) | Datos para sus pantallas del móvil (spec §5). Necesita `phone.views` |
| MyMouse → plugin | `phone.event` | `topic`, `data` | Algo pulsado en sus pantallas del móvil |
| plugin → MyMouse | `notify` | `text` (1–200 caracteres) | Aviso de Windows con su nombre. Necesita `notify` |
| plugin → MyMouse | `log` | `level` (`info`/`warn`/`error`), `text` (0–2000) | Una línea en el log de MyMouse, con su id delante |
| MyMouse → plugin | `error` | `code`, `text` | Un mensaje suyo no se aceptó (§4.4) |
| MyMouse → plugin | `stop` | — | Debe cerrarse en 3 s |

`topic`: minúsculas, números, `.`, `_` y `-`, empezando por letra o número, hasta 64 caracteres (`^[a-z0-9][a-z0-9._-]*$`).

Los ids de `action` que vienen de `binding` son siempre de `actions` del manifiesto. Los de `card` son los `id` de los botones de la tarjeta que puso el plugin; pueden coincidir con una acción o no.

### 4.3. El tema

```json
{ "id": "universe", "background": ["#0B1026", "#1B1F4B", "#2A1B3D"], "surface": "#262A42",
  "accent": "#7AA2F7", "text": "#F4F5FA", "dim": "#B9BDD0", "stars": true }
```

| Campo | Qué es |
|---|---|
| `id` | El tema elegido en MyMouse (`universe`, `graphite`…). Solo informa: los colores ya vienen resueltos |
| `background` | De 1 a 3 colores: el degradado del fondo, en diagonal de arriba a la izquierda a abajo a la derecha |
| `surface` | Fondo sólido de tarjetas, menús y diálogos |
| `accent` | El acento: botones principales y selección. Ya tiene en cuenta el acento elegido por el usuario |
| `text` | Texto normal |
| `dim` | Texto secundario |
| `stars` | Si MyMouse dibuja estrellas en el fondo. Un plugin puede ignorarlo |

Los colores van como `#RRGGBB`, en mayúsculas.

### 4.4. Errores (`error.code`)

| Código | Cuándo |
|---|---|
| `bad_message` | La línea no es JSON, no es un objeto, le falta un campo o un valor no cumple su regla |
| `too_long` | La línea pasa de 1 MiB. MyMouse la descarta entera |
| `not_allowed` | El mensaje necesita algo que el manifiesto no declara: `card` sin `toolbox`, `phone` sin `phone.views`, `notify` sin `notify` |
| `unknown_action` | Reservado para avisos sobre acciones que no existen |

MyMouse puede descartar avisos (`notify`) si llegan más de uno cada 5 s del mismo plugin, y lo anota en el log.

## 5. Un intercambio de ejemplo

```
MyMouse arranca:   AiVerse.exe --pipe mymouse-plugin-aiverse-3f9c1a
plugin → MyMouse   {"type":"hello","api":1}
MyMouse → plugin   {"type":"welcome","api":1,"lang":"es","theme":{…},"host":"8.0"}
plugin → MyMouse   {"type":"card","text":"2 sesiones trabajando · 1 te espera","buttons":[{"id":"open","text":"Abrir"}]}
                   (el usuario pulsa «Abrir» en la toolbox)
MyMouse → plugin   {"type":"action","id":"open","from":"card"}
                   (el usuario cierra MyMouse)
MyMouse → plugin   {"type":"stop"}
                   (el plugin sale con código 0)
```

## 6. Vectores

[`vectors.json`](vectors.json) tiene cinco listas:

- `canonical`: una línea por tipo de mensaje, tal como la escribe MyMouse. Leerla y volver a escribirla da la misma línea.
- `accepted`: líneas en otra forma (otro orden, espacios, campos de más, escapes) que se leen igual que una canónica.
- `unknown`: tipos desconocidos, que se leen sin error para ignorarlos.
- `rejected`: líneas que deben dar un `error` con el código indicado.
- `manifests`: manifiestos con los campos que deben fallar (lista vacía = válido).

Los tests de Windows están en `windows/tests/MyMouse.Plugins.Tests`.

## 7. Cambios respecto al borrador de la spec

Para revisar con Diego:

1. **Mensajes nuevos:** `lang` (cambia el idioma sin reiniciar el plugin) y `error` (para que quien escribe un plugin sepa por qué no se aceptó algo).
2. **`action` lleva `from`** (`binding` o `card`), y los botones de la tarjeta tienen `id` y `text`; al pulsarlos llega `action` con `from: "card"`.
3. **Permiso `notify`:** la spec no lo nombraba; avisar es algo que controla MyMouse, así que lo pide como los demás. AiVerse lo declara.
4. **Permisos `network` y `files.write:<ruta>`** se añaden a la lista de permisos que solo informan.
5. **`entry` solo `.exe`** en la API 1. Un plugin en Python o JavaScript necesita su propio lanzador `.exe`.
6. **Plazos:** 10 s para saludar; una caída es salir con código distinto de 0 sin `stop`, cortar la tubería o no saludar.
7. **Un mensaje mal formado no cierra la conexión** (al revés que en `PROTOCOL.md`): con JSON por líneas se puede seguir leyendo.
