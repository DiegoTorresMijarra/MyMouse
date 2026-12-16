# Hola: el plugin de ejemplo

Un plugin completo y pequeño para ver cómo funcionan los plugins de MyMouse para Windows. La [guía](../../README.md) lo explica
paso a paso, junto con dos ejemplos más sencillos: [`fecha`](../fecha/) (solo órdenes) y [`pomodoro`](../pomodoro/) (un servicio en
Node.js).

- `plugin.json`: el manifiesto. Pide `notify`, `toolbox` y `pages`, tiene icono en la bandeja, dos acciones y un evento.
- `src/`: el servicio, `Hola.exe`. Se conecta a la API por WebSocket con el puerto y el token que le da MyMouse
  (`--port`, `--token`), pone una tarjeta con un contador en la caja de herramientas y la actualiza con lo que le llega:
  - la acción `contar` (desde una forma, el panel o `mymouse action run plugin:hola/contar`) y el botón `+1` suman uno;
  - el botón «A cero» lo pone a cero;
  - su página (abajo) suma y pone a cero con sus botones, y recibe la cuenta cada vez que cambia;
  - `mymouse send hola <tema>` enseña un aviso con quién lo manda y el tema.
- La acción `saludar` no pasa por el servicio: es una orden (`mymouse notify …`) que MyMouse lanza con el token del plugin.
- El evento `phone.connected` lanza otra orden.
- `ui/index.html`: la página `panel`. MyMouse la abre en una ventana (WebView2) desde la bandeja, desde el botón «Abrir» de la
  tarjeta y desde la página «Plugins». Usa `window.mymouse` (`api/README.md` §13): al cargar manda `ready`, el servicio le
  contesta con `page.post` (`count`), y sus botones le llegan al servicio como `page.event` (`plus` y `reset`). Los colores
  salen del tema de MyMouse con las variables CSS `--mm-*`.

No usa ningún SDK: solo `ClientWebSocket` y `System.Text.Json`. Cualquier lenguaje con WebSocket y JSON sirve.

## Probarlo

El CI lo publica como `MyMouse-Plugin-Hola-<versión>.zip`, y va en las releases de MyMouse desde la v8.1. Se instala de tres formas,
siempre con su vista previa (quién es, de dónde viene, qué podrá hacer y qué ejecutará):

- **Desde el .zip:** **Plugins… → Instalar desde .zip**, o `mymouse plugin install MyMouse-Plugin-Hola-8.1.0.zip`.
- **Desde GitHub:** **Plugins… → Desde GitHub…** con `DiegoTorresMijarra/MyMouse/plugins/examples/hola`, o
  `mymouse plugin install DiegoTorresMijarra/MyMouse/plugins/examples/hola`. Toma el `.zip` de Hola de la última release (o de
  la de `@v8.1`, por ejemplo). Si la release no lo tiene, bajaría el código, que no sirve: Hola hay que compilarlo.
- **Enlazado, para desarrollarlo:** compílalo en una carpeta (abajo) y usa **Plugins… → Enlazar carpeta…** o
  `mymouse plugin link out --watch`. Con `--watch`, MyMouse lo recarga cada vez que lo vuelves a compilar.

Después, actívalo: `mymouse plugin enable hola`, o «Activar» en la página «Plugins».

Para compilarlo a mano: `dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out`, y
copia `plugin.json` y `ui/` junto a `Hola.exe`.
