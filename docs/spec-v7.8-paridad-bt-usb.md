# MyMouse — v7.8: paridad entre Bluetooth y cable USB

> Base: la [v7.8](spec-v7.8-aviso-app-windows.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-24.
>
> Estado: **borrador de análisis**. Cubre los pasos 1 y 2 de la tarea: la tabla de qué hace cada modo y la separación entre límite técnico y trabajo pendiente. Los pasos 3 (qué se cierra) y 4 (cómo se presenta en la app) quedan como propuestas en §4 y §5, **sin decidir**: los decide Diego. La tabla sale del código a fecha 14-12-2026 (rama `claude/brave-edison-bxqw4w`, v7.8).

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

## 2. Qué falta por límite técnico
Lo que **no se puede** cerrar sin cambiar de tecnología (un canal de datos con el PC, que por Bluetooth HID no existe):
- **Bluetooth:** toolbox y gesto en vivo; tema sincronizado; avisos de versión del PC; título y artista de la música; nivel real del volumen; saber la app activa (acciones por app); saber la distribución de teclado del PC; abrir apps de forma fiable (ver §3, punto 2).
- **USB:** funcionar sin instalar nada; funcionar fuera de Windows o antes de iniciar sesión; no depender de la depuración USB.

La spec de la v7 deja fuera el canal de datos por Bluetooth entre el móvil y la app del PC (§4 de la v7). Es la única forma de cerrar la mayoría de los huecos del Bluetooth, pero entonces deja de ser «sin instalar nada».

## 3. Qué falta por trabajo pendiente
Lo que **sí se puede** cerrar con la tecnología actual:

| # | Hueco | Modo | Cómo se cerraría | Tamaño |
|---|---|---|---|---|
| 1 | Atajos de una sola combinación | Bluetooth | Secuencias de combinaciones en `BtAction.Keys`, como en el PC | Pequeño |
| 2 | No hay «Abrir app o URL» | Bluetooth | Acción que teclea Win+R, la ruta o URL e Intro (lo mismo que «Escríbelo en el PC por mí»). Sin «enfocar si ya está abierta», y con el riesgo de escribir en otra ventana si Ejecutar tarda | Medio |
| 3 | No hay «Bloquear el PC» propio | Bluetooth | Acción predefinida Win+L en el selector | Pequeño |
| 4 | Dos configuraciones de formas separadas | Los dos | Exportar e importar entre `bt-gestures.json` y `gestures.json` las acciones que existen en los dos (atajos, multimedia, texto, teclado) | Medio |
| 5 | Texto con caracteres equivocados si la distribución no coincide | Bluetooth | Comprobar la distribución en el asistente de emparejado: teclear una prueba y preguntar si sale bien | Pequeño |
| 6 | El usuario no sabe qué gana con cada modo | Los dos | §5 | Medio |
| 7 | Otros sistemas y la pantalla de inicio de sesión | Bluetooth | Probarlo y, si funciona, contarlo | Pruebas |

## 4. Propuesta para el paso 3 (sin decidir)
- **Cerrar en la v7.8:** 1, 3, 5 y 6. Son pequeños y hacen el Bluetooth más completo sin promesas que no pueda cumplir.
- **Valorar:** 2. Es útil, pero es la misma técnica que la spec de la v7.8 descarta hacer *sin que el usuario lo pida*. Aquí sí lo pide (asigna la acción a una forma), pero sigue pudiendo escribir en la ventana equivocada.
- **Dejar para después:** 4 (necesita una pantalla de importar y exportar en los dos lados) y el canal de datos por Bluetooth (rompe la idea de «sin instalar nada»; cabría como opción de la app de Windows en la v8).
- **Hacer ya, sin código:** 7, en la próxima tanda de pruebas (COOP-23).

## 5. Propuesta para el paso 4: contarlo en la app (sin decidir)
- En **Cómo conectar** (guía), bajo cada camino, una tabla corta «Qué tienes» con ✅/❌, sacada de §1 y reducida a 6–8 filas: formas con atajos, abrir apps, música con título, volumen con nivel, toolbox, sin instalar nada en el PC, otros sistemas.
- En **Ajustes → Conexión**, un enlace «Comparar modos» a esa misma tabla.
- Donde una función no está en el modo actual (4 dedos ↑/↓ y el widget de volumen por Bluetooth), el aviso dice qué modo la tiene, como ya hace el de la toolbox.

## 6. Dudas abiertas
- ¿El feedback de las pruebas (COOP-23) cambia el orden de §4?
- ¿Merece la pena probar el Bluetooth en macOS, Linux o una tableta, o el proyecto se queda en Windows?
- Punto 2: ¿se acepta el riesgo de Win+R a cambio de tener «Abrir app» por Bluetooth?
