# Hola: el plugin de ejemplo

Un plugin completo y pequeño para ver cómo funcionan los plugins de MyMouse para Windows (`docs/spec-v8-plugins-aiverse.md` §7).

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

El CI lo publica como `MyMouse-Plugin-Hola-<versión>.zip`. Instálalo desde **Plugins… → Instalar desde .zip** o con:

```
mymouse plugin install MyMouse-Plugin-Hola-8.1.0.zip
mymouse plugin enable hola
```

Para compilarlo a mano: `dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out`, y
copia `plugin.json` y `ui/` junto a `Hola.exe`.
