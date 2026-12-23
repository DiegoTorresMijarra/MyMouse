# MyMouse — Dictado por voz

> Base: el [modo teclado](spec-v6-teclado.md).
>
> Seguimiento: Notion (TheCoop), proyecto MyMouse, tarea COOP-39 (solo la parte del dictado).
>
> Decidido por Diego (23-12-2026): el dictado entra **antes de la primera subida a Play** y la voz se reconoce **solo en el móvil**.
> Lo marcado con *(decisión)* se propuso sin Diego y está pendiente de que lo revise.

## 1. Qué se quiere
Hablar al móvil y que el texto salga en el PC, donde esté el cursor, como el micrófono de los teclados del móvil. Funciona por Bluetooth y por cable.

- La voz **nunca sale del móvil**. Si el móvil no puede reconocerla él solo, no hay dictado: no se recurre a Internet.
- Hay un acceso de fábrica: una tecla en el teclado y un botón en el panel de widgets.

## 2. En qué móviles funciona
Se usa el reconocedor del sistema que trabaja en el propio móvil (`SpeechRecognizer.createOnDeviceSpeechRecognizer`), disponible **desde Android 12 (API 31)**. La app no lleva un modelo propio.

| Móvil | Qué pasa |
|---|---|
| Android 13 o superior, con el idioma instalado | Funciona |
| Android 13 o superior, sin el idioma | Se ofrece descargarlo (§6) |
| Android 12 | Se intenta. Si falta el idioma, se explica cómo instalarlo: la app no puede pedir la descarga |
| Android 12 o superior, sin reconocedor en el móvil | No hay dictado |
| Android 8 a 11 | No hay dictado |

- **Por qué no usar el reconocedor normal con «preferir sin conexión»** (`EXTRA_PREFER_OFFLINE`): la documentación avisa de que, según el reconocedor, esa opción puede no tener efecto. Entonces no se podría asegurar que la voz no sale del móvil.
- Donde no hay dictado, la tecla y el botón **se ven atenuados** y al tocarlos se explica por qué *(decisión)*. Así se sabe que la función existe.
- La documentación marca `createOnDeviceSpeechRecognizer` como obsoleta en una API futura sin número real, y recomienda `EXTRA_PREFER_OFFLINE`. Hay que revisarlo cada vez que se suba el `targetSdk`.

## 3. Cómo se usa
### 3.1. Dónde está
| Acceso | Qué hace |
|---|---|
| Tecla **micrófono** en la barra de estado del teclado, a la derecha | Empieza y termina el dictado |
| Botón **Dictar** del panel de widgets | Empieza el dictado sin salir del trackpad |

- La tecla va en la barra de estado y no entre las demás, para no cambiar las medidas del teclado *(decisión)*.
- **Bluetooth:** acción nueva `dictate` en `bt-widgets.json` y `bt-gestures.json`, así que también se puede asignar a una forma. El botón «Dictar» entra en el panel de fábrica.
- **Cable:** acción nueva `{"type":"mymouse","command":"dictate"}`, que envía `DICTATE_OPEN` al móvil (§5). Se añade al `gestures.json` de fábrica.
- Quien ya tiene su panel configurado **no recibe el botón solo**: igual que con «Teclado», los paneles guardados no se tocan. Se añade desde el editor.

### 3.2. Mientras se dicta
Aparece un panel abajo, sobre el teclado o el trackpad:

- El micrófono, que se mueve con el volumen de la voz, y el idioma (`ES` o `EN`).
- El texto provisional, según se habla. **Se ve en el móvil y todavía no se envía.**
- Botones **Deshacer** y **Listo**.

**Al PC solo llegan frases terminadas** *(decisión)*. El texto provisional cambia mientras se habla, y corregirlo en el PC obligaría a borrar letras en una ventana que MyMouse no ve.

- El reconocedor corta al hacer una pausa. MyMouse envía la frase y **vuelve a escuchar solo**, hasta que se toca «Listo».
- Termina también tras **20 s sin voz** *(decisión)*, al salir de la app, al bloquear el móvil o al perder la conexión.
- **Atrás** termina el dictado y descarta la frase a medias. **Listo** la envía.
- Entre una frase y la siguiente se añade un espacio, salvo que la nueva empiece por un signo de cierre o vaya tras un salto de línea.
- **Deshacer** borra la última frase con tantos Retrocesos como caracteres se enviaron. Solo está activo si no se ha enviado otra tecla, clic o movimiento después.
- Con el dictado abierto, la pantalla no se apaga.

### 3.3. Puntuación y órdenes habladas
- En Android 13 o superior se pide el texto con puntuación (`EXTRA_ENABLE_FORMATTING`). No todos los reconocedores la ponen.
- Órdenes, solo si son la frase entera *(decisión)*:

| Español | Inglés | Resultado |
|---|---|---|
| «nueva línea» | "new line" | Intro |
| «punto», «coma», «interrogación» | "period", "comma", "question mark" | `.` `,` `?` |
| «borra eso» | "delete that" | Lo mismo que «Deshacer» |

«Nueva línea» pulsa Intro, y en un chat eso envía el mensaje. Se puede apagar en los ajustes.

## 4. Permiso del micrófono
- `RECORD_AUDIO` se pide **la primera vez que se toca Dictar**, no al instalar ni en la bienvenida.
- Antes sale una explicación corta: «MyMouse necesita el micrófono para dictar. Tu voz se convierte en texto en el móvil y no sale de él».
- Si se rechaza, el resto de la app sigue igual. Si se rechazó para siempre, se ofrece abrir los ajustes de la app.
- El micrófono solo se usa con el panel de dictado a la vista. No hay servicio en segundo plano ni se guarda audio o texto. **El texto dictado tampoco va al registro de depuración.**

## 5. Cómo llega el texto al PC
### 5.1. Bluetooth
Se reutiliza `BtAction.Text`: el texto se teclea según la distribución del teclado del PC que ya está configurada.

- El límite de `BtAction.MAX_TEXT` (300 caracteres) obliga a **partir las frases largas** y enviar cada trozo al terminar el anterior.
- Los caracteres que la distribución no tiene se sustituyen si hay equivalente (`“ ”` → `"`, `…` → `...`, `á` → `a` en un PC en inglés). Si no lo hay, se quitan y el panel lo avisa.
- Con Bloq Mayús encendido, las letras saldrían al revés. Si el PC ha informado de sus luces, se invierte Shift en las letras.

### 5.2. Cable
Mensajes nuevos, con **protocolo versión 2**:

| Tipo | Nombre | Sentido | Payload |
|---|---|---|---|
| `0x18` | `TEXT` | móvil → PC | `u16 len` + texto UTF-8 (1–1000 bytes) |
| `0x93` | `DICTATE_OPEN` | PC → móvil | — |

- El PC escribe el texto como caracteres Unicode, igual que la acción «Escribir texto». No depende de la distribución ni de Bloq Mayús.
- El móvil corta los textos largos sin partir un carácter.
- Con un PC de protocolo 1 no se envía `TEXT`, porque un tipo desconocido cierra la conexión. El dictado pide actualizar la app del PC.
- Con MyMouse en pausa, el PC descarta el texto, como el resto de la entrada.
- La v8.3 también tiene previsto el protocolo 2 para las páginas de plugins. **La que salga primero se queda el 2 y la otra pasa al 3.**

## 6. Idioma
- Por defecto, el idioma de la app: español (`es-ES`) o inglés (`en-US`). Se cambia tocando `ES`/`EN` en el panel, y se recuerda.
- En Android 13 o superior se comprueba con `checkRecognitionSupport` si el idioma está instalado, pendiente o se puede descargar.
- Si se puede descargar, se ofrece con `triggerModelDownload`. En Android 14 o superior se muestra el avance si el sistema lo da. En Android 13 se vuelve a comprobar al abrir el panel.
- La descarga la hace el sistema. La app sigue sin conectarse a servidores.

## 7. Errores
| Qué pasa | Qué se ve |
|---|---|
| No se ha oído nada | Nada: vuelve a escuchar, hasta los 20 s |
| No se ha entendido | «No te he entendido», y vuelve a escuchar |
| Falta el idioma | La oferta de descarga (§6) |
| Otra app usa el micrófono o el reconocedor está ocupado | Un reintento a los 500 ms; si falla, «El micrófono está ocupado» y termina |
| Sin conexión con el PC | No se abre: «Conecta con el PC para dictar» |
| Se corta a mitad | Termina y **conserva la frase sin enviar** en el panel, con «Reintentar» |

## 8. Ajustes (sección «Teclado»)
- **Idioma del dictado:** el de la app, español o inglés.
- **Órdenes habladas:** activadas.
- Una línea con el estado: disponible, falta el idioma o no disponible en este móvil, con el motivo.

## 9. Play y privacidad
- La voz se procesa en el móvil y el texto va solo al PC conectado. Google no considera «recogidos» los datos que se procesan en el dispositivo y no salen de él ([Seguridad de los datos](https://support.google.com/googleplay/android-developer/answer/10787469?hl=en)).
- El texto sí sale del móvil, hacia el PC del usuario, igual que hoy lo que se teclea. **Antes de rellenar el formulario hay que confirmar** que Google no lo cuenta como recogida.
- Se actualizan [privacy.md](privacy.md) (permiso del micrófono), [play-store.md](play-store.md) y las descripciones de `store/es` y `store/en`.
- La variante `github` y la `play` llevan el mismo dictado.

## 10. Qué hay que hacer
**`core` (lógica pura, con tests):**
- `DictationSession`: los estados (parado, escuchando, enviando, error), el reinicio tras cada frase y el límite de 20 s.
- `DictationText`: espacios entre frases, órdenes habladas, sustituciones y troceado.
- `TEXT` y `DICTATE_OPEN` en el protocolo, y `BtAction.Dictate`.

**`app`:** el envoltorio de `SpeechRecognizer` (se llama desde el hilo principal y se destruye al cerrar), el panel, la tecla, el permiso y los ajustes. En el manifiesto, `RECORD_AUDIO` y `<queries>` con `android.speech.RecognitionService`. El micrófono se declara como no obligatorio, para no excluir móviles en Play.

**Windows:** `TEXT` en `ClientSession`, la orden `dictate`, su opción en el editor y el botón de fábrica.

**Documentos:** `PROTOCOL.md` con vectores nuevos, `probar.md` y las notas de la versión.

**Orden:** 1) prototipo en el Xiaomi (§12), 2) `core` y Bluetooth, 3) cable, 4) ajustes, textos y Play.

## 11. Criterios de «hecho»
1. Con el móvil **en modo avión** y el Bluetooth encendido, se dictan tres frases seguidas en el Bloc de notas y salen bien, con tildes y `ñ`.
2. Lo mismo por cable.
3. «Deshacer» deja el texto como estaba antes de la última frase.
4. Al rechazar el permiso, el resto de la app funciona igual.
5. En un móvil sin reconocimiento propio, la tecla explica por qué no funciona.
6. Al salir de la app o bloquear el móvil, el indicador de micrófono de Android se apaga.

## 12. Lo primero que hay que comprobar
El prototipo en el Xiaomi tiene que responder a esto **antes de construir el resto**:
- ¿Hay reconocimiento en el móvil, y en español?
- ¿Pone puntuación?
- ¿Se pierden palabras al volver a escuchar tras cada pausa? La documentación avisa de que esta API no está pensada para reconocimiento continuo. Si se pierden, se probará la sesión por segmentos de Android 13 (`EXTRA_SEGMENTED_SESSION`) o se pasará a una frase por toque.
- ¿Suena un pitido cada vez que vuelve a escuchar?

**Si el Xiaomi no tiene reconocimiento en español en el móvil**, hay que decidir entre llevar un modelo propio en la app, que la haría bastante más grande, o dejar el dictado fuera de la primera versión de Play.

## 13. Fuera de alcance
- Reconocer la voz en Internet o en el PC.
- Otros idiomas, dar órdenes al PC por voz y traducir.
- Dictar con la pantalla apagada.
- Cambiar rápido entre varios dispositivos (la otra parte de COOP-39).
