# Publicar en Play Store: lista de pasos

Estado de cada paso para la primera subida (docs/spec-v7-guia.md §3.4). Lo que depende de reglas de Google lleva *(comprobar)*: cambian, así que se verifica en Play Console al hacerlo.

| | Paso | Quién |
|---|---|---|
| ✅ | La app apunta a la API 36 (`targetSdk 36`, que Play exige desde el 31-08-2026) | hecho en la v7.2 |
| ⬜ | Probar la app con `targetSdk 36` en un móvil real (los dos variantes) | tú |
| ✅ | Variante `play` sin autoactualizador, sin `REQUEST_INSTALL_PACKAGES` y sin administración del dispositivo | hecho en la v7.0 |
| ✅ | Textos de la ficha (inglés y español), icono y gráfico destacado: `store/` | hecho |
| ⬜ | Capturas del móvil en los dos idiomas (guía en `store/README.md`) | tú, con «¿Cómo funciona MyMouse?» (Ajustes → Guía) |
| ⬜ | Vídeo opcional (`tools/demo/record.ps1`) y subirlo a YouTube | tú |
| ✅ | Política de privacidad: `docs/privacy.md` | hecho |
| ⬜ | Publicar la política: activar GitHub Pages (Settings → Pages → rama y carpeta `docs`) y copiar la URL (`…github.io/MyMouse/privacy`) | tú |
| ⬜ | Cuenta de desarrollador de Play (pago único) *(comprobar el importe)* | tú |
| ⬜ | Crear la clave de subida y guardar sus datos fuera de git (ver abajo) | tú |
| ⬜ | Activar Play App Signing al crear la app en Play Console | tú |
| ⬜ | Rellenar el formulario de seguridad de los datos: «no se recogen ni se comparten datos» (es verdad: el autoactualizador no está en `play`) | tú |
| ⬜ | Clasificación de contenido, público objetivo y declaración de anuncios (ninguno) | tú |
| ⬜ | Test cerrado previo, si la cuenta personal es nueva: número de testers y días *(comprobar)* | tú |
| ⬜ | Construir el AAB firmado y subirlo a un test cerrado | tú |

## La clave de subida
Se crea una vez y no se pierde (se guardan el fichero y las contraseñas en un sitio seguro):

```powershell
keytool -genkeypair -v -keystore mymouse-upload.jks -alias upload -keyalg RSA -keysize 2048 -validity 10000
```

Los datos se leen de `android/local.properties` (que no está en git) o de variables de entorno:

```properties
upload.storeFile=C:/ruta/a/mymouse-upload.jks
upload.storePassword=…
upload.keyAlias=upload
upload.keyPassword=…
```
o `MYMOUSE_UPLOAD_STORE_FILE`, `MYMOUSE_UPLOAD_STORE_PASSWORD`, `MYMOUSE_UPLOAD_KEY_ALIAS` y `MYMOUSE_UPLOAD_KEY_PASSWORD`.

## Construir el AAB
```powershell
cd android
$env:MYMOUSE_VERSION_CODE = "<número que sube en cada subida>"; $env:MYMOUSE_VERSION_NAME = "<versión>"
./gradlew :app:bundlePlayRelease
```
Sale en `android/app/build/outputs/bundle/playRelease/`. Cada subida a Play necesita un `versionCode` mayor que el anterior.
