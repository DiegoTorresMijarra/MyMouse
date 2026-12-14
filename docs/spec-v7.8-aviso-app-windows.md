# MyMouse — v7.8: aviso de que existe la app para Windows

> Base: todo hasta la [v7.7.1](spec-v7-guia.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-25. Las otras dos tareas de la v7.8 (COOP-23, feedback; COOP-24, Bluetooth y ADB) tendrán su propia spec.
>
> Origen: quien usa MyMouse solo por Bluetooth no instala nada en el PC y puede no enterarse nunca de que existe MyMouse para Windows. Idea de Diego: que el aviso salga en Windows y, si no se puede, en el móvil, con algo como «abrir en el navegador» que lleve a la guía de instalación. Las decisiones marcadas con *(decisión)* se tomaron sin Diego. Las marcadas con *(comprobar)* dependen de reglas de Google.

## 0. Resumen
| | |
|---|---|
| **Objetivo** | Quien usa el modo Bluetooth se entera, una vez y sin molestar, de que existe la app de Windows, ve qué gana y llega a instalarla |
| **Dónde sale** | En el móvil, sobre el trackpad. En Windows no sale nada por iniciativa de la app (§2) |
| **A dónde lleva** | A la pantalla «App del PC» que ya existe (`PcAppActivity`, spec v7 §2.4), con un enlace que funcione (§4) |
| **Release** | v7.8, junto con COOP-23 y COOP-24 o antes, si estas tardan |

## 1. Lo que ya hay
- **Pantalla «App del PC»** (`PcAppActivity`): explica qué añade la app, muestra un enlace con los botones «Copiar» y «Abrir aquí», tiene el botón «Escríbelo en el PC por mí» (solo con el Bluetooth conectado), el aviso de SmartScreen y el paso siguiente (el cable USB). Hoy solo se llega a ella desde la guía (Conectar → App del PC).
- **Consejos al vuelo** (§2.7 de la v7): textos cortos dibujados sobre el trackpad, cada uno sale una vez. No tienen botones, así que este aviso no puede ser un consejo más.
- **4 dedos ↑/↓ por Bluetooth** ya avisa con «La toolbox del PC solo funciona por USB». Es el momento en que el usuario echa en falta justo lo que da la app de Windows.
- **Límite que el aviso debe contar:** la app de Windows solo habla con el móvil **por cable USB** (no hay canal de datos por Bluetooth; spec v7 §4). Instalarla no basta: hay que pasar al modo cable, con la depuración USB activada.

## 2. ¿Y en Windows?
En modo Bluetooth no hay ningún programa de MyMouse en el PC. Lo único que el móvil puede hacer allí es lo que haría un teclado: pulsar teclas.

**Decisión: el móvil no hace nada en el PC por su cuenta** *(decisión)*. Pulsar Win+R y teclear una dirección sin que el usuario lo pida:
- Es justo lo que hace un ataque «BadUSB». Si Windows o el antivirus lo detectan, MyMouse queda como sospechoso.
- Puede escribir dentro de la ventana que esté en primer plano (un documento, un chat o una terminal) si el cuadro de Ejecutar tarda en abrirse.
- Va contra las reglas de Play sobre comportamiento inesperado *(comprobar)*.

Lo que sí se mantiene es la versión que pide el usuario: el botón «Escríbelo en el PC por mí» de la pantalla «App del PC», con su aviso previo.

## 3. El aviso en el móvil

### 3.1. Cuándo sale
Se cumplen **todas** estas condiciones:
1. La conexión elegida es Bluetooth y el PC está conectado.
2. Es como mínimo la **3.ª sesión** con el Bluetooth conectado *(decisión: la primera es para aprender; avisar entonces satura)*. Una sesión cuenta cuando el transporte pasa a conectado. Si hace menos de 10 min que se vio conectado por última vez (al desconectar o al salir de la pantalla), sigue siendo la misma sesión: así, volver de Ajustes tras una hora de uso no cuenta como sesión nueva.
3. Lleva **30 s seguidos** conectado, no hay ningún dedo en la pantalla y el modo teclado está cerrado.
4. «Mostrar consejos» está activado *(decisión: es de la misma familia; quien apaga los consejos no quiere avisos)*.
5. No se ha mostrado nunca y la app del PC nunca se ha conectado por cable en este móvil (§3.4).

**Atajo por contexto:** si el usuario hace 4 dedos ↑/↓ por Bluetooth, sale el aviso de siempre («La toolbox del PC solo funciona por USB») y, al desaparecer, el aviso de la app de Windows, aunque sea antes de la 3.ª sesión. Se aplican las condiciones 4 y 5.

### 3.2. Cómo es
Una tarjeta glass pequeña, abajo del trackpad, como el resto de avisos. Tiene un título, dos líneas y dos botones:

> **¿Usas Windows?**
> La app gratuita MyMouse para Windows añade la toolbox, formas con atajos del PC, widgets de música y volumen y el tema sincronizado. Funciona por cable USB.
> [ Ver cómo instalarla ] [ Cerrar ]

- «Ver cómo instalarla» abre la pantalla «App del PC». Desde allí, «Abrir aquí» lleva al navegador, como pedía la idea original.
- «Cerrar», tocar fuera de la tarjeta o empezar a usar el trackpad la ocultan. **Sale una sola vez**, se toque lo que se toque.
- No tapa el trackpad entero: los toques fuera de la tarjeta la cierran y siguen llegando al trackpad.
- Textos en inglés y español, como el resto de la app.

### 3.3. Volver a verlo
- **Ajustes → Guía:** un botón nuevo, «App para Windows», que abre la pantalla «App del PC».
- **Ajustes → Guía → Consejos:** el aviso no aparece en la lista; no es un consejo de uso.

### 3.4. Estado guardado (`AppSettings`)
| Campo | Para qué |
|---|---|
| `btSessions: Int` | Sesiones con el Bluetooth conectado (§3.1 punto 2). Deja de contar al llegar a 3 |
| `btLastSessionAt: Long` | La última vez que se vio conectado, para no contar las reconexiones de menos de 10 min |
| `pcAppNoticeShown: Boolean` | Ya salió el aviso |
| `pcAppConnected: Boolean` | La app del PC se ha conectado alguna vez por cable. Se pone a `true` en la primera conexión USB y no vuelve a `false` |

- «Restablecer ajustes» (`resetKeepingGuide`) los conserva, como el resto del progreso de la guía.
- La lógica de cuándo toca mostrarlo va en `core` (`PcAppNotice`, con tests), igual que `TipCenter`. La app solo dibuja la tarjeta.

### 3.5. Variante Play
- El aviso lleva a descargar un programa de Windows desde GitHub, no otra app de Android. Que una app de Play enlace al programa de escritorio que la acompaña es lo normal en apps de mando a distancia *(comprobar en las políticas de Play antes de subir: «Device and Network Abuse» y enlaces a descargas fuera de Play)*.
- El aviso es igual en las dos variantes.

## 4. Arreglo previo: el enlace al instalador
Hoy la pantalla «App del PC» enlaza a `github.com/DiegoTorresMijarra/MyMouse/releases/latest`. **Ese enlace no funciona:** todas las releases están marcadas como *prerelease*, y GitHub solo resuelve `latest` con una release normal. La API devuelve 404 (comprobado el 14-12-2026). Por eso hoy fallan «Abrir aquí», «Copiar» y «Escríbelo en el PC por mí».

**Decisión:** una sección de instalación en el README con un ancla fija, y la app enlaza ahí *(decisión)*:
- `https://github.com/DiegoTorresMijarra/MyMouse#windows`: no depende de cómo se marquen las releases y se puede teclear.
- La sección, en español y en inglés, tiene:
  - qué añade la app de Windows;
  - el enlace a la lista de releases;
  - qué archivo bajar (`MyMouse-Setup-<versión>.exe`);
  - el aviso de SmartScreen;
  - el paso al cable USB (activar la depuración USB y elegir «Cable USB» en la app).
- `Releases` sigue sin usar `/releases/latest` para el autoactualizador, que ya busca la versión más alta.

Alternativa descartada por ahora: dejar de marcar las releases como prerelease. Arregla `latest`, pero cambia lo que ven los que siguen el repo, y es una decisión de publicación de Diego, no de esta tarea.

## 5. Criterios de «hecho»
1. Con un móvil nuevo en modo Bluetooth, el aviso no sale en las dos primeras sesiones y sale en la 3.ª, tras 30 s conectado y sin dedos en pantalla.
2. Hacer 4 dedos ↑ por Bluetooth antes de la 3.ª sesión saca el aviso justo después del de la toolbox.
3. Tras cerrarlo (de cualquier forma) no vuelve a salir, ni al reiniciar la app ni al restablecer los ajustes.
4. No sale en modo USB, ni si la app del PC se ha conectado alguna vez por cable, ni con «Mostrar consejos» apagado.
5. «Ver cómo instalarla» y Ajustes → Guía → «App para Windows» abren la pantalla «App del PC», y su enlace abre en el navegador una página que existe y explica la instalación.
6. Tests en `core` de `PcAppNotice`: sesiones, reconexiones de menos de 10 min, atajo de 4 dedos, consejos apagados y app del PC ya conectada.

## 6. Fuera de alcance
- Cualquier acción en el PC que no pida el usuario (§2).
- Detectar si la app de Windows ya está instalada en el PC: por Bluetooth no hay forma de saberlo.
- Un canal de datos por Bluetooth con la app de Windows (spec v7 §4). Si COOP-24 lo cambia, el texto del aviso dejará de decir «Funciona por cable USB».
- Avisos en otros momentos o con otras promociones.
