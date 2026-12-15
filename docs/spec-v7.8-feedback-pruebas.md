# MyMouse — v7.8: ronda de pruebas reales y feedback

> Base: la [v7.8](spec-v7.8-aviso-app-windows.md) y la [paridad Bluetooth / USB](spec-v7.8-paridad-bt-usb.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-23.
>
> Estado: **revisada con Diego** (15-12-2026). Lo decidido por Diego se marca *(Diego)*; lo marcado con *(decisión)* se propuso sin él y queda como está mientras no diga lo contrario.
>
> Prueba **solo Diego** *(Diego)*.

## 0. Objetivo
Desde la v7.0 todo está **sin probar en un móvil y un PC reales**: los textos y las variantes, la guía, la práctica, el aviso de la app de Windows... Esta tarea define una ronda de pruebas con una lista cerrada, cómo se apunta lo que salga y cómo se decide qué entra en la v7.8 y qué pasa a otra tarea.

Lo que **no** es: no define arreglos. Cada fallo o mejora aceptada se convierte en una tarea propia (§4).

## 1. Con qué se prueba
| Pieza | Mínimo | Ideal |
|---|---|---|
| Móvil | El Xiaomi de siempre, con la variante `github` | Un segundo móvil con Android 16 (la app apunta a la API 36), y las dos variantes (`github` y `play`). Diego buscará uno; si no lo encuentra, la API 36 se prueba en el test cerrado de Play |
| PC | Windows 11 con MyMouse para Windows instalado desde el instalador de la release | Un segundo PC con Windows 10 |
| Otros sistemas (para COOP-24 §4.3) | — | Cualquiera que haya a mano: macOS, Linux, Chromebook o iPad, solo por Bluetooth |

Versión a probar: **la última release** (v7.8 o la siguiente). No se prueban versiones intermedias *(decisión)*.

## 2. Lista de pruebas
Cada línea se marca **OK**, **Fallo**, **Falta** (no está y se esperaba) o **No probado**. Las que ya están en [probar.md](probar.md) se hacen como dice allí; aquí solo se listan.

### 2.1. Primer arranque y guía (v7.0–v7.7)
1. Instalar desde cero (borrando datos) y en otro idioma: el móvil en inglés sale en inglés y en español en español. Ningún texto cortado o sin traducir.
2. Bienvenida → «Cómo conectar» por Bluetooth y por cable: se puede seguir sin ayuda, de principio a fin.
3. «¿Cómo funciona MyMouse?»: cada gesto con Play, Atrás, Repetir, Saltar y Siguiente; girar el móvil a mitad no pierde el avance (v7.7.1).
4. Consejos: aparecen en su momento, no se repiten y se apagan desde Ajustes.
5. Variante `play`: no busca actualizaciones ni ofrece instalar APK.

### 2.2. Bluetooth
1. Emparejar con el asistente y reconectar tras reiniciar el móvil y tras reiniciar el PC.
2. Trackpad, scroll fino, zoom, gestos de 3 dedos y botones propios.
3. Modo teclado completo, con ñ, tildes y símbolos en distribución española.
4. **Win+L por Bluetooth** bloquea el PC (lo pide COOP-24 §3.2 antes de ofrecer el atajo «Bloquear el PC»).
5. **Pantalla de inicio de sesión de Windows:** ¿mueve el ratón y escribe la contraseña sin haber iniciado sesión? (COOP-24 §4.3).
6. **Aviso de la app de Windows** (COOP-25): sale en la 3.ª sesión tras 30 s y con 4 dedos ↑; «Ver cómo instalarla» lleva al README; no vuelve a salir.
7. Si hay otro sistema a mano: emparejar, mover, clic, scroll y escribir. Apuntar qué falla.

### 2.3. Cable USB
1. Instalar MyMouse para Windows con el instalador, conectar y desconectar el cable varias veces.
2. Toolbox (4 dedos ↑), gesto en vivo, editor de formas, música y volumen.
3. Tema sincronizado en los dos sentidos.
4. Aviso de versión nueva en el PC y en el móvil (variante `github`).

### 2.4. Uso en el día a día
MyMouse es un **complemento** del ratón, no un sustituto *(Diego)*. Usarlo cuando encaje (presentaciones, desde el sofá, poner música, escribir algo rápido) en el modo que toque, y apuntar lo que moleste, lo que se eche en falta y lo que no se use nunca. Sirve para encontrar lo que no sale en una prueba suelta y sí al repetir: cortes de conexión, pasos que cansan, funciones que sobran. No tiene plazo: acaba cuando Diego decida que hay suficiente *(Diego)*.

## 3. Cómo se apunta
- **Dónde:** en la propia tarea COOP-23 de Notion, en una tabla, porque el seguimiento vive allí *(decisión)*. El repositorio no guarda el feedback.
- **Una fila por cosa**, con estas columnas:

| Columna | Valores |
|---|---|
| Qué | La prueba de §2 (p. ej. «2.2.4») o «uso» |
| Versión | Móvil y PC (p. ej. `7.8 / 7.8`) |
| Modo y equipo | Bluetooth o USB; móvil, Android y PC |
| Resultado | OK · Fallo · Falta · No probado |
| Tipo | Fallo · Mejora · Idea (§4) |
| Gravedad | Solo para fallos: Bloquea · Molesta · Estética |
| Nota | Qué hiciste, qué pasó y qué esperabas; log si lo hay (ver «Qué anotar si algo falla» en [probar.md](probar.md)) |
| Decisión | v7.8 · Tarea nueva · Ideas · Descartada (§4) |

- Lo que llegue por otras vías (WhatsApp, otros probadores) se copia tal cual en la tabla.

## 4. Cómo se decide
| Tipo | Qué es | A dónde va |
|---|---|---|
| Fallo que **bloquea** | No se puede usar una función principal, o hay pérdida de datos | v7.8.x, antes de subir a Play. Tarea propia |
| Fallo que **molesta** | Funciona, pero mal | v7.8 si es pequeño (menos de un día) *(decisión)*; si no, tarea propia |
| Fallo **estético** | Texto, color, tamaño | Se agrupan en una sola tarea |
| **Mejora** | Algo que ya existe y podría ir mejor | Tarea propia, o se suma a COOP-24 si es de Bluetooth / USB |
| **Idea** | Algo nuevo | 💭 Lluvia de ideas de Notion, o «Ideas sin versión» de la hoja de ruta |

Decide Diego. Lo que salga de §2.2.4, §2.2.5 y §2.2.7 se pasa además a COOP-24 (§3.2 y §4.3 de su spec).

## 5. Criterios de «hecho»
1. Se ha hecho toda la lista de §2.1 a §2.3 con al menos un móvil en cada modo, y Diego da por terminado §2.4.
2. Cada fila de la tabla tiene Tipo y Decisión.
3. No queda ningún fallo que **bloquee** sin su tarea.
4. Las tareas nuevas existen en Notion, enlazadas al proyecto MyMouse.
5. La hoja de ruta y `probar.md` dicen qué versiones quedan probadas.
