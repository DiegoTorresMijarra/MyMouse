# MyMouse — Especificación v0

> Objetivos: [00-roadmap.md](00-roadmap.md#v0-trackpad) · Protocolo: [../protocol/PROTOCOL.md](../protocol/PROTOCOL.md)

## 1. Componentes

| Componente | Ubicación | Responsabilidad |
|---|---|---|
| App Android | `android/app` | UI, captura táctil, ajustes, conexión. |
| Núcleo Android | `android/core` | **Kotlin puro, sin dependencias de Android.** Intérprete de gestos, aceleración y codificación del protocolo. Testeable en la JVM. |
| Protocolo .NET | `windows/src/MyMouse.Protocol` | Decodificación y codificación. Multiplataforma y testeable. |
| Host Windows | `windows/src/MyMouse.Host` | Bandeja, servidor TCP, gestión de adb, inyección `SendInput`. |
| Cliente de prueba | `windows/src/MyMouse.TestClient` | Consola que simula el móvil para probar el host. |

## 2. App Android

### 2.1 Pantalla del trackpad
- Una Activity a pantalla completa, fondo negro, `FLAG_KEEP_SCREEN_ON` mientras está en primer plano.
- Un indicador de estado discreto en una esquina: gris = desconectado, verde = conectado.
- Orientación **libre** por defecto (gira con el móvil). En ajustes se puede bloquear en vertical o en horizontal.
- La app tiene dos modos: **bloqueado** y **ventana**. **Arranca en modo ventana**: el usuario configura y bloquea cuando empieza a usarla (botón Bloquear o Vol− ×2).

### 2.1.1 Modo bloqueado (kiosco)
El móvil es un dispositivo dedicado: la app ocupa toda la pantalla, la pantalla no se apaga y no se puede salir de la app por accidente.

- Toda la pantalla es trackpad. No hay barras del sistema ni botón de ajustes.
- Se bloquea la salida con el **modo de tarea bloqueada** de Android (`startLockTask`): los botones Inicio y Recientes y la barra de notificaciones no hacen nada.
- **Salir:** pulsar **dos veces Volumen −** en menos de 500 ms (configurable: Vol− ×2, Vol+ ×2, Vol+ y luego Vol−, o mantener Vol− 3 s). La app recibe las teclas de volumen mientras está en primer plano y las consume, así que el volumen del móvil no cambia.
- Pantalla siempre encendida: `KEEP_SCREEN_ON` en la app y, con el nivel completo (ver abajo), "mantener encendida mientras carga" a nivel de sistema. Atenuación tras X s sin uso, **sin llegar a apagarse**. El P10 es LCD IPS: no hay riesgo de pantalla quemada.

Dos niveles, porque Android solo permite el bloqueo completo a la app "propietaria del dispositivo":

| Nivel | Cómo se activa | Qué se consigue | Cómo se sale |
|---|---|---|---|
| **Básico** (por defecto) | Nada: la app llama a `startLockTask` y Android pide confirmación ("Fijar aplicación"). | Inicio, Recientes y notificaciones bloqueados. | El atajo de volumen pasa a modo ventana, pero la app sigue fijada para que Android no vuelva a preguntar en cada bloqueo; se suelta con el botón **Soltar**, con Salir, al desactivar el ajuste o al abrir otra app desde MyMouse (navegador, ajustes del sistema, instalador). Android también deja salir manteniendo Atrás + Recientes; es poco probable hacerlo sin querer. **Ojo:** muchos móviles (p. ej. Xiaomi/Poco) piden el PIN o muestran la pantalla de bloqueo al dejar de fijar; se desactiva en los ajustes del sistema. |
| **Sin fijar** (ajuste) | Desactivar "Fijar la app con Android". | Solo barras ocultas y Atrás anulado. Inicio sigue saliendo de la app. | El atajo de volumen. |
| **Completo** | Una vez, desde el PC: `adb shell dpm set-device-owner dev.mymouse/.AdminReceiver`. Exige quitar antes las cuentas del móvil (Google, Huawei). | Sin confirmación ni combinación de escape del sistema. Sin pantalla de bloqueo, pantalla siempre encendida mientras carga. (Pendiente: arranque automático al encender el móvil.) | Solo con el atajo de volumen. En modo ventana hay un botón "Quitar propietario" para volver a un móvil normal. |

Riesgo del nivel completo: mientras no haya arranque automático, un fallo de la app no deja el móvil atrapado (al reiniciar no se abre sola). Cuando se añada, si la app se cierra por un error 3 veces seguidas, arrancará sin bloqueo. **Hay que comprobar en el P10 que EMUI acepta `set-device-owner`** (añadido a M0).

### 2.1.2 Chuleta
Un recuadro gris oscuro, de poco contraste y esquinas redondeadas, en el centro del trackpad, que recuerda los gestos básicos:

| Icono | Texto |
|---|---|
| 1 dedo moviéndose | Mover |
| 1 toque | Clic |
| 2 toques a la vez | Clic derecho |
| 2 dedos moviéndose | Scroll |
| Pellizco | Zoom |
| Doble toque y mover | Arrastrar |
| 4 dedos mantenidos | Modo gestos (desde la v1; con 3 dedos hasta la v3.0) |
| 3 dedos deslizar | Gestos de Windows: vista de tareas, escritorio, cambio de app (v3.1) |
| 4 dedos juntar / separar | Mostrar / ocultar el panel de widgets (v3.1) |
| Vol− ×2 | Salir del bloqueo |

- Es solo dibujo: el recuadro también es trackpad.
- Se atenúa con el resto de la pantalla. En ajustes se puede ocultar entera o quitar filas sueltas.
- No necesita el PC: es fija y está en el móvil.
- Desde la v1, al activar el modo gestos, cambia para mostrar las formas y la sección "Tus formas" (ver [spec-v1-gestos.md](spec-v1-gestos.md#6-chuleta)).

### 2.1.3 Modo ventana
Se entra con el atajo de volumen. Sirve para cambiar ajustes o salir de la app.

- El trackpad se reduce y deja **un margen alrededor**, como una ventana, para que se vea a simple vista que no está bloqueado. Dentro del recuadro sigue funcionando como trackpad.
- Se muestran las barras del sistema y, arriba, los botones **Bloquear**, **Salir** y (más adelante) **Ajustes**.
- Se vuelve al modo bloqueado con el mismo atajo de volumen o con el botón "Bloquear". Opcional (desactivado por defecto): volver solo tras 30 s sin tocar la pantalla.
- Los botones y el trackpad respetan la barra de estado, la de navegación y el notch (Android 15 dibuja la app debajo de ellas).
- En modo bloqueado, Atrás no hace nada; en modo ventana, cierra la app.

### 2.2 Interpretación de gestos

El intérprete es una **máquina de estados pura** en `core`. Recibe eventos táctiles abstractos (`down`, `move` y `up` por puntero, con su marca de tiempo) y emite acciones (`Move`, `Button`, `Scroll`). No sabe nada de Android ni de sockets.

| Gesto | Condición | Acción |
|---|---|---|
| **Mover** | 1 dedo se desplaza más de `TOUCH_SLOP` | `MOVE` con delta acelerado |
| **Clic** | 1 dedo, pulsar y levantar en menos de `TAP_TIMEOUT` y sin pasar de `TOUCH_SLOP` | `BUTTON left ↓` + `↑` (diferido, ver arrastre) |
| **Clic derecho** | 2 dedos tocan y levantan en menos de `TAP_TIMEOUT`, sin pasar de `TOUCH_SLOP` | `BUTTON right ↓↑` |
| **Scroll** | 2 dedos se desplazan más de `TOUCH_SLOP` | `SCROLL` con el delta del centroide × `scrollSpeed` |
| **Zoom** | 2 dedos se separan o se juntan (pellizco) un `PINCH_RATIO` (8 %) del cociente de distancias y más de lo que se desplaza su centro (v3.1) | `ZOOM` (el PC lo convierte en Ctrl + rueda) |
| **Arrastrar** | Clic y, antes de `DOUBLE_TAP_TIMEOUT`, otro toque que se mueve | `BUTTON left ↓`, `MOVE`…, `BUTTON left ↑` al levantar |
| **Doble clic** | Dos clics seguidos | Dos clics completos (Windows decide si es doble clic) |

Valores por defecto (configurables internamente, no en la UI de v0):

| Constante | Valor |
|---|---|
| `TOUCH_SLOP` | 8 px |
| `TAP_TIMEOUT` | 180 ms |
| `DOUBLE_TAP_TIMEOUT` | 250 ms |
| `PINCH_SLOP` | 24 px de cambio en la distancia entre dedos |
| `PINCH_RATIO` | 8 % de cambio en la distancia entre los dedos decide el zoom. El delta es proporcional a `ln(distancia / distancia al inicio del tramo)` (v3.1, ver [spec-v3.1-ajustes.md](spec-v3.1-ajustes.md)) |

**Decisión sobre el clic diferido.** Para poder detectar el arrastre, el `BUTTON ↑` del primer toque espera hasta `DOUBLE_TAP_TIMEOUT`, o se envía en cuanto se descarta el arrastre. Así se evita el "clic fantasma" al empezar a arrastrar. El precio es que **el clic llega con hasta 250 ms de retraso**. Si molesta en la prueba de uso, se puede desactivar el arrastre por doble toque.

Reglas:
- Con 2 dedos, el primer gesto que se decide (scroll o zoom) se mantiene hasta levantar los dedos. Excepción (v3.1): desde scroll se pasa a zoom si la distancia cambia más de un 25 %.
- Pasar de 1 a 2 dedos en mitad de un movimiento cambia a scroll. Pasar de 2 a 1 no vuelve a mover hasta que se levantan todos los dedos (evita saltos).
- Con 3 o más dedos no se hace nada en v0; quedan reservados para el modo gestos de v1.
- Se procesan **todas las muestras históricas** de cada `MotionEvent`.

### 2.3 Aceleración

- `delta_salida = delta_entrada × sensitivity × curva(velocidad)`.
- `curva(v) = 1 + accel × max(0, v − v0) / v0`, con un tope de `maxGain`.
- El resultado se redondea a entero **acumulando el resto** para no perder los movimientos lentos.
- Valores por defecto: `sensitivity = 1.0`, `accel = 0.6`, `v0 = 0.3 px/ms`, `maxGain = 3.0`.

El scroll usa el mismo acumulador fraccionario.

### 2.4 Conexión
- Bucle de reconexión: intentarlo cada 1 s mientras no haya conexión.
- Al conectar, enviar `HELLO(1)` y esperar `HELLO_ACK` (timeout de 2 s).
- Enviar `PING` cada 1 s; dar la conexión por perdida tras 3 s sin recibir nada.
- Envío desde un único hilo con cola. Los `MOVE` pendientes se **fusionan**: si la cola se atasca, se suman los deltas en lugar de acumular mensajes.

### 2.4.1 Modo depuración
Se activa en Ajustes. Sobre el trackpad muestra:
- Una minipantalla (arriba a la izquierda, misma proporción que el trackpad) con cada dedo y su trazo del último segundo.
- El número de dedos y si se está enviando al PC.
- Las últimas acciones enviadas en texto ("Clic", "Doble clic", "Scroll ↓ 2"…), agrupando las seguidas del mismo tipo y desvaneciéndose a los pocos segundos. La traducción acción → texto está en `core` (`ActionDescriber`) y tiene tests.
- En la v1 mostrará también la forma reconocida en el modo gestos.

### 2.5 Ajustes (v0)
Sensibilidad, aceleración, velocidad de scroll, invertir scroll ("natural"), arrastrar con doble toque, orientación (libre / vertical / horizontal), segundos hasta atenuar la pantalla, mostrar la chuleta, fijar la app con Android en el modo bloqueado, volver solo al modo bloqueado tras 30 s, modo depuración. Pendiente: elegir el atajo de volumen (fijo en Vol− ×2).

## 3. Host de Windows

### 3.1 Bandeja
- Icono en la bandeja del sistema que indica el estado: sin móvil / esperando / conectado / pausado.
- Menú: **Pausar o Reanudar** (en pausa sigue conectado pero ignora la entrada), **Abrir carpeta de logs**, **Salir**.
- Una única instancia (mutex con nombre).

### 3.2 Servidor
- Escucha en `127.0.0.1:47800`, **nunca** en `0.0.0.0`.
- Aplica las reglas de HELLO, PING y desconexión de [PROTOCOL.md](../protocol/PROTOCOL.md).
- Al desconectarse el cliente, suelta los botones que sigan pulsados.

### 3.3 Gestión de adb
- Busca `adb.exe` en este orden: el valor de configuración, `PATH`, y `%LOCALAPPDATA%\Android\Sdk\platform-tools`.
- Cada 3 s ejecuta `adb reverse tcp:47800 tcp:47800`. La operación es idempotente y barata, y así cubre las reconexiones del cable sin necesidad de vigilar eventos USB.
- Si no encuentra adb, lo indica en el tooltip del icono y en el log.

### 3.4 Inyección
- `SendInput` con `MOUSEEVENTF_MOVE` (relativo), `LEFTDOWN`/`UP`, `RIGHTDOWN`/`UP`, `MIDDLEDOWN`/`UP`, `WHEEL` y `HWHEEL`.
- La inyección se aísla tras la interfaz `IInputInjector`, para poder testear el resto con un falso.
- **Recomendación al usuario:** desactivar "Mejorar la precisión del puntero" en Windows, porque la aceleración ya la aplica el móvil.

### 3.5 Configuración y logs
- `%APPDATA%\MyMouse\config.json`, con el puerto y la ruta de adb.
- Log diario en `%APPDATA%\MyMouse\logs\`; se conservan los 7 últimos ficheros.

## 4. Seguridad
- El host solo escucha en loopback. A ese puerto solo llegan procesos locales y el móvil a través de `adb reverse`.
- Aun así, cualquier proceso local podría conectarse y mover el ratón. Se acepta en v0: un proceso local ya podría usar `SendInput` por su cuenta.

## 5. Testing
- **Protocolo:** los vectores de PROTOCOL.md se prueban en .NET y en Kotlin.
- **Intérprete de gestos:** tests de la máquina de estados con secuencias de eventos sintéticas (tap, doble tap y arrastre, scroll, cambios en el número de dedos).
- **Host:** tests de la sesión (HELLO, mensajes, desconexión que suelta los botones) usando un `IInputInjector` falso.
- **Manual:** la prueba de una jornada.
