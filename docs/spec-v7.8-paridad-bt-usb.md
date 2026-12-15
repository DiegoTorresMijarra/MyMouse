# MyMouse — v7.8: paridad entre Bluetooth y cable USB

> Base: la [v7.8](spec-v7.8-aviso-app-windows.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-24.
>
> Estado: **tabla cerrada** (14-12-2026). Diego aprobó cerrar los huecos viables. Cada hueco tiene un estado (§2):
> - **Definido:** listo para implementar, con su diseño en §3. Va en la v7.8.
> - **Por definir:** se sabe hacer, pero falta decidir cómo (§4).
> - **Por investigar:** hay que buscar una forma de hacerlo, o comprobar si se puede (§4).
>
> La tabla de §1 sale del código a fecha 14-12-2026 (v7.8). Las decisiones marcadas con *(decisión)* se tomaron sin Diego.
>
> **Implementado (15-12-2026):** los cuatro huecos definidos (§3.1–§3.4) están en el código, con tests en `core`. Falta probarlos en un
> móvil real y sacar versión: no entran en la v7.8 ya publicada, sino en la siguiente. Detalles de la implementación:
> - §3.1: `parseKeys` sigue siendo de una combinación; la coma la lee `parseShortcut`, que es lo que usa el fichero.
> - §3.3: la prueba está en el asistente de emparejado (tras «¿se mueve el cursor?», con «Omitir») y con el botón «Comprobar» junto
>   a la distribución del teclado del PC, que está en «Acciones por Bluetooth». Cuando no hay distribución que coincida, lo dice y
>   recuerda que los atajos funcionan igual.
> - §3.4: por Bluetooth no hay barra de volumen, sino botones Vol −, Vol + y Silencio. El aviso «El nivel del volumen solo se ve por
>   USB» sale la primera vez que se pulsa uno en cada sesión.

## 0. Los dos modos
| | **Bluetooth** | **Cable USB** |
|---|---|---|
| Cómo llega al PC | El móvil se empareja como ratón y teclado HID (`BluetoothHidTransport`) | Protocolo propio por `adb reverse` hasta MyMouse para Windows, que ejecuta con `SendInput` (`HostConnection`) |
| Qué hace falta en el PC | Nada | MyMouse para Windows abierto |
| Qué hace falta en el móvil | Android 9 o superior | Android 8 o superior, opciones de desarrollador y depuración USB |
| Canal de datos con el PC | **No**: solo informes HID (de salida, solo las luces del teclado) | Sí, en los dos sentidos |

## 1. Tabla de paridad
Leyenda: ✅ igual · 🟡 parcial o distinto · ❌ no hay.

### 1.1. Trackpad
| Función | Bluetooth | USB | Nota |
|---|---|---|---|
| Mover, clic, clic derecho, arrastrar | ✅ | ✅ | |
| Scroll y scroll con inercia | ✅ | ✅ | Bluetooth: «Scroll fino» con descriptor de alta resolución, o pasos de rueda si se apaga |
| Zoom con 2 dedos | ✅ | ✅ | Bluetooth: Ctrl + rueda |
| Gestos de Windows con 3 dedos | ✅ | ✅ | Bluetooth: atajos de teclado (Win+Tab, Win+D, Alt+Tab) |
| 4 dedos ↑/↓: toolbox | ❌ | ✅ | Por Bluetooth solo avisa (y, desde la v7.8, ofrece la app para Windows) |
| 4 dedos, doble toque: teclado | ✅ | ✅ | |
| Latencia | 🟡 | ✅ | Bluetooth depende del enlace; ajuste avanzado de la cadencia (6–20 ms) |

### 1.2. Formas (modo gestos)
| Función | Bluetooth | USB | Nota |
|---|---|---|---|
| Dibujar formas y reconocerlas | ✅ | ✅ | El reconocimiento es del móvil en los dos |
| Dónde se configuran las acciones | En el móvil (`bt-gestures.json`, «Acciones por Bluetooth») | En el PC (editor de la toolbox, `gestures.json`) | **Dos configuraciones separadas**: lo que se asigna en un modo no existe en el otro |
| Atajo de teclado | 🟡 | ✅ | Bluetooth: una combinación. USB: secuencias (`Ctrl+K, Ctrl+C`) |
| Tecla multimedia | ✅ | ✅ | |
| Escribir texto | 🟡 | ✅ | Bluetooth: tecleado con la distribución elegida en el móvil (`es` o `us`); si no coincide con la del PC, salen caracteres equivocados. USB: Unicode directo |
| Abrir una app, archivo o URL | ❌ | ✅ | `LaunchAction`, con «enfocar si ya está abierta» |
| Bloquear el PC | 🟡 | ✅ | Bluetooth: se puede asignar Win+L como atajo, no hay acción propia |
| Pausar MyMouse | ❌ | ✅ | Por Bluetooth no aplica igual: no hay programa que pausar |
| Abrir el teclado del móvil | ✅ | ✅ | |
| Acciones distintas según la app activa | ❌ | ✅ | `GestureBinding.App`; el PC sabe qué app está en primer plano |
| Gesto en vivo (el trazo se ve en el PC) | ❌ | ✅ | Toolbox |
| Formas propias grabadas en el móvil | ✅ | ✅ | USB: además se sincronizan con el PC y se pueden crear desde el PC |

### 1.3. Panel de widgets
| Función | Bluetooth | USB | Nota |
|---|---|---|---|
| Reproducir/pausar, siguiente, anterior | ✅ | ✅ | |
| Título y artista de lo que suena | ❌ | ✅ | Bluetooth: texto fijo «por Bluetooth» |
| Volumen | 🟡 | ✅ | Bluetooth: subir, bajar y silenciar por pasos, sin saber el nivel. USB: deslizador con el nivel real y estado de silencio |
| Botones propios | ✅ | ✅ | Bluetooth: en el móvil, con las mismas acciones que las formas (§1.2). USB: en el PC, con todas sus acciones |
| Widget Teclado | ✅ | ✅ | |

### 1.4. Modo teclado
| Función | Bluetooth | USB | Nota |
|---|---|---|---|
| Teclado completo, modificadores, bloques | ✅ | ✅ | |
| Luces (Bloq Mayús, Num, Despl) | ✅ | ✅ | Bluetooth: informe de salida HID |
| Distribución «Automática» | 🟡 | ✅ | USB: el PC dice cuál usa. Bluetooth: Windows no lo dice; se usa el ajuste del móvil |
| Repetición al mantener una tecla | ✅ (Windows) | ✅ (móvil) | |

### 1.5. PC y app
| Función | Bluetooth | USB | Nota |
|---|---|---|---|
| Tema sincronizado móvil ↔ PC | ❌ | ✅ | |
| Avisos de versión nueva del PC | ❌ | ✅ | |
| Toolbox (panel flotante, editor de formas y widgets) | ❌ | ✅ | |
| Funciona sin instalar nada en el PC | ✅ | ❌ | |
| Funciona en otros sistemas (macOS, Linux, tabletas) | 🟡 | ❌ | Bluetooth: ratón y teclado sí; los gestos de 3 dedos y los atajos son de Windows. **Sin probar** |
| Funciona en la pantalla de inicio de sesión de Windows | 🟡 | ❌ | Bluetooth: en principio sí, una vez emparejado. USB: la app del PC arranca con la sesión. **Sin probar** |
| Carga el móvil mientras se usa | ❌ | ✅ | |
| Android 8 | ❌ | ✅ | |

## 2. Estado de cada hueco

### 2.1. Por trabajo pendiente
| # | Hueco | Modo | Estado |
|---|---|---|---|
| 1 | Atajos de una sola combinación | Bluetooth | **Definido** (§3.1) |
| 2 | No hay «Abrir app o URL» | Bluetooth | Por investigar (§4.1) |
| 3 | No hay «Bloquear el PC» ni atajos frecuentes | Bluetooth | **Definido** (§3.2) |
| 4 | Dos configuraciones de acciones separadas | Los dos | Por definir (§4.2) |
| 5 | Texto con caracteres equivocados si la distribución no coincide | Bluetooth | **Definido** (§3.3) |
| 6 | El usuario no sabe qué gana con cada modo | Los dos | **Definido** (§3.4) |
| 7 | Otros sistemas y pantalla de inicio de sesión de Windows | Bluetooth | Por investigar (§4.3) |

### 2.2. Por límite técnico
Sin canal de datos con el PC no hay forma conocida de hacerlas por Bluetooth HID. Quedan **por investigar**, casi todas por la misma vía (§4.4).

| # | Hueco | Modo | Estado |
|---|---|---|---|
| 8 | Toolbox y gesto en vivo | Bluetooth | Por investigar (§4.4) |
| 9 | Tema sincronizado y avisos de versión del PC | Bluetooth | Por investigar (§4.4) |
| 10 | Título y artista de la música | Bluetooth | Por investigar (§4.4) |
| 11 | Volumen con su nivel real | Bluetooth | Por investigar (§4.4 y §4.5) |
| 12 | Acciones según la app activa | Bluetooth | Por investigar (§4.4) |
| 13 | Distribución de teclado «Automática» | Bluetooth | Por investigar (§4.4); mientras, la cubre en parte el #5 |
| 14 | Instalar algo en el PC y activar la depuración USB | USB | Límite aceptado: es lo que da las funciones del USB. No se propone otro transporte (el modo Wi-Fi se descartó el 01-12-2026) |
| 15 | Otros sistemas y antes de iniciar sesión | USB | Límite aceptado: la app del PC es de Windows y arranca con la sesión |
| 16 | Android 8 | Bluetooth | Límite aceptado: el perfil HID del sistema llega en Android 9 |

## 3. Definidos: listos para implementar (v7.8)

### 3.1. Secuencias de atajos por Bluetooth (#1)
- Nueva acción `BtAction.KeySequence(chords: List<BtAction.Keys>)`, de **2 a 4 combinaciones** *(decisión: lo que usan los atajos tipo `Ctrl+K, Ctrl+C`)*.
- En el fichero se escribe como hoy en el PC: `"keys": "Ctrl+K, Ctrl+C"`. Una sola combinación sigue leyéndose como `BtAction.Keys`, así que los ficheros que ya existen no cambian. `parseKeys` deja de rechazar la coma.
- Se envía cada combinación completa (pulsar y soltar), con **30 ms** entre una y la siguiente *(decisión)*.
- **Formulario** (`BtActionForm`, tipo Atajo): bajo la combinación, el botón «+ Añadir otra combinación». Cada combinación extra tiene su «Quitar». El resumen muestra `Ctrl+K, Ctrl+C`.
- **Tests en `core`:** leer y escribir secuencias, rechazar más de 4 y combinaciones vacías, compatibilidad con los ficheros de una combinación, y los informes HID en orden.

### 3.2. Atajos frecuentes por Bluetooth, con «Bloquear el PC» (#3)
- En el formulario, tipo Atajo, una fila de **atajos frecuentes** que rellenan la combinación con un toque. Son atajos normales, sin acción nueva:

| Atajo frecuente | Combinación |
|---|---|
| Bloquear el PC | Win+L |
| Mostrar el escritorio | Win+D |
| Captura de pantalla | Win+Shift+S |
| Explorador de archivos | Win+E |
| Cerrar la ventana | Alt+F4 |
| Copiar / Pegar / Deshacer | Ctrl+C / Ctrl+V / Ctrl+Z |

- Si la combinación de una acción coincide con un atajo frecuente, la lista de acciones muestra su nombre («Bloquear el PC») en lugar de `Win+L`.
- Hay que comprobar en un PC real que Windows acepta Win+L desde un teclado Bluetooth *(comprobar)*.

### 3.3. Comprobar la distribución del teclado (#5)
Problema: por Bluetooth el móvil teclea según la distribución elegida en el móvil (`es` o `us`). Si el PC usa otra, salen caracteres equivocados, y Windows no avisa de cuál usa.
- **Prueba:** el móvil teclea `ñ@"/;` (caracteres en sitios distintos en `es` y `us`) y pregunta qué se ve en el PC.
- **Dónde:**
  - en el asistente de emparejado (guía, Emparejar rápido), como paso opcional después de «¿se mueve el cursor?»;
  - en Ajustes, junto al ajuste de la distribución, con el botón «Comprobar».
- **Flujo:**
  1. «Haz clic en un sitio donde se pueda escribir en el PC (por ejemplo, la barra de búsqueda del navegador)» y el botón «Escribir prueba».
  2. «¿Ves exactamente `ñ@"/;`?» con «Sí» y «No, veo otra cosa».
  3. «No» muestra lo que saldría con la otra distribución y ofrece cambiar a ella y repetir la prueba.
- Lo que sale con cada combinación de distribución del móvil y del PC se calcula en `core`, con las tablas de distribución que ya existen, y tiene tests.
- Si se añaden más distribuciones (idea sin versión: UK, AZERTY, QWERTZ), la prueba elige caracteres que las distingan.

### 3.4. Contar qué da cada modo (#6)
- **«Cómo conectar» (guía):** bajo cada camino, una tabla corta «Qué tienes», con ✅ y ❌:

| | Bluetooth | Cable USB + app del PC |
|---|---|---|
| Ratón, teclado y gestos | ✅ | ✅ |
| Formas con atajos | ✅ | ✅ |
| Abrir apps desde una forma | ❌ | ✅ |
| Música con título y volumen con nivel | ❌ | ✅ |
| Toolbox en el PC | ❌ | ✅ |
| Sin instalar nada en el PC | ✅ | ❌ |
| Sin activar la depuración USB | ✅ | ❌ |

- **Ajustes → Conexión:** un enlace «Comparar modos» que abre la misma tabla.
- **Donde falta una función en el modo actual,** el aviso dice qué modo la tiene, como ya hace el de la toolbox. Por Bluetooth, al tocar el nivel del volumen: «El nivel del volumen solo se ve por USB».
- La tabla se actualiza cuando se cierre algún hueco de §2 (por ejemplo, si llega «Abrir app» por Bluetooth).

## 4. Por definir y por investigar

### 4.1. «Abrir app o URL» por Bluetooth (#2): por investigar
- La vía conocida, Win+R + ruta + Intro, puede escribir en la ventana equivocada si Ejecutar tarda en abrirse. Es la técnica que la spec del aviso de la app para Windows no usa sin que el usuario la pida.
- **Qué investigar:**
  - si la búsqueda del menú Inicio (Win, escribir el nombre, Intro) es más fiable;
  - si una pausa mayor o un atajo previo (Esc para cerrar menús) reduce el riesgo;
  - si se pueden abrir URLs con un atajo del navegador ya abierto (Ctrl+L, escribir, Intro).
- **Criterio para pasar a definido:** 20 intentos seguidos sin escribir fuera del cuadro de Ejecutar en un PC normal, también con el PC ocupado.

### 4.2. Compartir las acciones entre los dos modos (#4): por definir
- Se puede hacer: los atajos, las teclas multimedia, el texto y abrir el teclado existen en los dos.
- **Qué hay que decidir:**
  - si es exportar e importar, o una sincronización por cable al conectar;
  - qué pasa con las acciones que solo existen en el PC (abrir app, pausar, por app);
  - qué gana si hay conflicto.
- Depende de cuánto se cambie de modo en la práctica: preguntarlo en las pruebas (COOP-23).

### 4.3. Otros sistemas y la pantalla de inicio de sesión (#7): por investigar
- Probar el modo Bluetooth en macOS, Linux, una tableta Android o iPad, y en la pantalla de inicio de sesión de Windows.
- Va en la tanda de pruebas de COOP-23. Si funciona, se cuenta en la ficha de Play y en la tabla de §3.4.

### 4.4. Un canal de datos por Bluetooth con la app del PC (#8 a #13): por investigar
- Idea: mantener el ratón y teclado HID y, **si la app de Windows está instalada**, abrir a la vez un segundo canal Bluetooth de datos (RFCOMM o BLE GATT) por el que viaje el protocolo actual. Sin la app, todo sigue funcionando como hoy.
- Cerraría a la vez la toolbox, el tema, los avisos de versión, la música, el volumen, las acciones por app y la distribución automática.
- **Qué investigar:**
  - si Android puede ser dispositivo HID y servidor RFCOMM o GATT a la vez sin cortes;
  - si la app de Windows puede abrir ese canal sin emparejar de nuevo;
  - la latencia y el consumo.
- Encaja con la plataforma de módulos de la v8 (COOP-26), que también necesita un canal de datos con el móvil. **Se propone investigarlo allí**, no en la v7.8 *(decisión)*.

### 4.5. Volumen con nivel sin canal de datos (#11): por investigar
- HID solo tiene subir, bajar y silenciar. Se podría estimar el nivel contando pasos desde un tope (bajar 50 pasos = 0 %), pero se desajusta en cuanto el volumen cambia desde el PC.
- **Qué investigar:** si una estimación que se corrige yendo al tope es útil o confunde. Si no convence, se espera a §4.4.

## 5. Criterios de «hecho» (los definidos de §3)
1. Una forma por Bluetooth con `Ctrl+K, Ctrl+C` ejecuta las dos combinaciones en orden en el PC. Los ficheros de una combinación siguen funcionando igual.
2. Los atajos frecuentes rellenan la combinación, y la lista muestra su nombre. Win+L bloquea el PC por Bluetooth.
3. La prueba de distribución detecta un PC en inglés con el móvil en español (y al revés) y deja cambiar el ajuste desde la propia prueba.
4. «Cómo conectar» y Ajustes → Conexión muestran la tabla de §3.4 en español e inglés.
5. Tests en `core` de las secuencias y de la prueba de distribución.

## 6. Dudas abiertas
- ¿El feedback de las pruebas (COOP-23) cambia el orden de lo que queda por investigar?
- ¿Merece la pena que MyMouse funcione fuera de Windows, o el proyecto se queda en Windows?
