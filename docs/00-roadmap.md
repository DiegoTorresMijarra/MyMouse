# MyMouse — Hoja de ruta

Cada versión tiene **un objetivo principal**, un alcance cerrado y un **criterio de "hecho"** comprobable, que están en su spec. No se empieza una versión hasta cerrar la anterior.

## Hecho

Hasta la v6.1 el proyecto era una versión de desarrollo: esas releases sirvieron para probar y no se mantiene compatibilidad con ellas (el protocolo móvil ↔ PC volvió a empezar en la versión 1).

| Versión | Objetivo | Spec |
|---|---|---|
| **v0** | Sustituir al ratón como trackpad de escritorio, por USB | [spec-v0.md](spec-v0.md) |
| **v1** | Lanzar atajos dibujando formas | [spec-v1-gestos.md](spec-v1-gestos.md) |
| **v2** | Panel de widgets junto al trackpad | [spec-v2-widgets.md](spec-v2-widgets.md) |
| **v3** | Modo Bluetooth, sin cable ni programa en el PC | [spec-v3-bluetooth.md](spec-v3-bluetooth.md) |
| **v3.1** | Gestos de Windows con 3 dedos, zoom e inercia | [spec-v3.1-ajustes.md](spec-v3.1-ajustes.md) |
| **v4** | La toolbox del PC: panel, gesto en vivo, editor y formas sincronizadas | [spec-v4-toolbox.md](spec-v4-toolbox.md) |
| **v4.5** | Estilo glass en el PC y el móvil, y diagnóstico del Bluetooth | [spec-v4.5-estilo.md](spec-v4.5-estilo.md) |
| **v4.7** | Fondo "universo", icono propio y retoques | [spec-v4.7-universo.md](spec-v4.7-universo.md) |
| **v4.8** | Temas elegibles en el móvil y en el PC | [spec-v4.8-temas.md](spec-v4.8-temas.md) |
| **v5** | Bluetooth completo (gestos, botones propios, scroll fino) e instalador de Windows | [spec-v5-bluetooth-completo.md](spec-v5-bluetooth-completo.md) |
| **v5.1** | Avisos de versión nueva, con actualización en un clic | [spec-v5.1-actualizaciones.md](spec-v5.1-actualizaciones.md) |
| **v6** | Modo teclado: un teclado de ordenador de verdad en el móvil | [spec-v6-teclado.md](spec-v6-teclado.md) |
| **v6.1** | Tema sincronizado entre móvil y PC por cable | [spec-v6.1-tema-sincronizado.md](spec-v6.1-tema-sincronizado.md) |

Probado en un PC con Windows 11 y un Xiaomi real. Cómo probar cada función: [probar.md](probar.md).

## Siguiente: v7, lista para Play Store

Spec: [spec-v7-guia.md](spec-v7-guia.md). Seguimiento: Notion (TheCoop), proyecto MyMouse.

| Fase | Objetivo |
|---|---|
| **v7.0** ✅ (COOP-19) | Textos en español e inglés, y dos variantes de la app: Play (sin autoactualizador) y GitHub. Hecha, pendiente de probar en un móvil y un PC reales |
| **v7.1** ✅ (COOP-20) | Guía para empezar: bienvenida, conexión paso a paso, zona de práctica y consejos. Hecha, pendiente de probar en un móvil y un PC reales |
| **v7.2** ✅ (COOP-21) | Modo demo, material de la ficha de Play y primera subida a un test cerrado. Preparada; la subida la hace el dueño de la cuenta de Play (lista en [play-store.md](play-store.md)) |
| **v7.3** ✅ | Ajustes de la guía tras probar la v7.2.1: práctica con pasos numerados y de color, pista en el trackpad, 3 dedos opcional, botones de la bienvenida y de Ajustes adaptables y arreglo del asistente de Bluetooth. Pendiente de probar en un móvil real |
| **v7.4** ✅ | El modo demo se funde con la práctica: «¿Cómo funciona MyMouse?» con Play por gesto, dedos fantasma, plantilla en el turno del usuario y Atrás, Repetir, Saltar y Siguiente. Pendiente de probar en un móvil real |
| **v7.5** ✅ | «¿Cómo funciona MyMouse?» con más sitio para el trackpad: pantalla 50/50 entre el escritorio simulado y el trackpad, y desaparecen el panel intermedio y la fila de botones. Pendiente de probar en un móvil real |
| **v7.6** ✅ | «¿Cómo funciona MyMouse?» más limpia: el chip «+ gesto» pasa a la esquina del trackpad, con la lista de gestos desplegable dentro, e iconos más pequeños. Pendiente de probar en un móvil real |
| **v7.7** ✅ | Más trackpad (el escritorio mide lo justo para su aspecto 16:9), bandeja de gestos más compacta y anillo más visible en el elemento activo. La v7.7.1 conserva el avance de la práctica al girar el móvil. Pendiente de probar en un móvil real |

## Después (en especificación)
El seguimiento está en Notion. Todas las tareas de la tabla tienen documento en el repo.

| Versión | Objetivo | Tarea |
|---|---|---|
| **v7.8** | Ronda de pruebas reales y feedback ([spec](spec-v7.8-feedback-pruebas.md), revisada) | COOP-23 |
| **v7.8** | Mejorar los modos Bluetooth y ADB y su oferta de funciones ([spec](spec-v7.8-paridad-bt-usb.md): 4 huecos definidos, publicados en la v7.9 y pendientes de probar en un móvil real; el resto por definir o investigar) | COOP-24 |
| **v7.8** | Aviso de que existe la app de escritorio para Windows ([spec](spec-v7.8-aviso-app-windows.md)). Hecho, publicado en la v7.8 y pendiente de probar en un móvil real | COOP-25 |
| **Antes de Play** | Dictado por voz, reconocido solo en el móvil ([spec](spec-dictado.md)). Especificado; falta comprobar en un móvil real que hay reconocimiento en español | COOP-39 |
| **AiVerse 1.4** | Lavado de cara con el diseño original: Monitor en árbol, detalle de sesión, Totales por periodo, Historial en tabla y Perfil ([README](../plugins/aiverse/README.md)). Hecho, sin publicar y sin probar en Windows. Queda el resumen en la bandeja | COOP-42 |
| **v8** | Una API para integrar otras apps con MyMouse, más CLI, hooks, plugins, servidor MCP y el primer plugin, AiVerse ([spec](spec-v8-plugins-aiverse.md), rehecha tras la [investigación](investigacion-plugins.md)). v8.0 API, CLI y hooks · v8.1 plugins · v8.2 MCP y AiVerse en Windows · v8.3 móvil. **La v8.0 y la v8.1 están publicadas en la [v8.1](releases/v8.1.md), sin probar en Windows, y la v8.2 en la [v8.2](releases/v8.2.md). La [v8.2.1](releases/v8.2.1.md) publica AiVerse 1.3 (cuota del plan, herdr y Codex CLI sin probar).** La v8.0: la [API](../api/README.md), el CLI `mymouse` y los hooks con «Ejecutar comando». De la v8.1, la plataforma de plugins (con el ejemplo «Hola»), sus páginas HTML en el PC (WebView2) e instalarlos desde `.zip`, GitHub y `link`. La [guía para integrar apps y crear plugins](../plugins/README.md) está escrita, con los ejemplos «Fecha» y «Pomodoro». De la v8.2, el servidor MCP (`mymouse mcp`), probado con Claude Code, y el plugin [AiVerse](../plugins/aiverse/README.md) para Claude Code, pendiente de probar con varias sesiones. Codex CLI, Gemini CLI, herdr y la cuota del plan pasan a «AiVerse v2» (COOP-40) | COOP-26 |

## Ideas sin versión
Gestos del sistema (zoom, cambio de escritorio) · más distribuciones de teclado (UK, AZERTY, QWERTZ) · **SDK oficial para plugins** (.NET, Node.js; la v8 va solo con el protocolo) · **Android a Android**: usar el móvil como trackpad y teclado de otro Android o tablet (pendiente de especificar cuando no haya desarrollos en marcha).
