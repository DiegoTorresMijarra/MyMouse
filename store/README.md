# Ficha de Play Store

Todo lo que se sube a Play Console, en inglés (`en/`) y español (`es/`). Los textos y los tamaños de las imágenes los comprueba un test de `core` (`StoreListingTest`).

| Elemento | Dónde | Límite / formato |
|---|---|---|
| Título | `en/title.txt`, `es/title.txt` | ≤ 30 caracteres |
| Descripción corta | `*/short-description.txt` | ≤ 80 caracteres |
| Descripción larga | `*/full-description.txt` | ≤ 4000 caracteres |
| Icono | `icon-512.png` | 512×512 PNG |
| Gráfico destacado | `*/feature-graphic.png` | 1024×500 |
| Capturas del móvil | `*/screenshots/` | de 2 a 8; proponemos 6 (ver abajo) |
| Vídeo (opcional) | enlace de YouTube | ver `tools/demo/record.ps1` |
| Política de privacidad | `docs/privacy.md` | página pública (GitHub Pages) |

Los límites y formatos de Play cambian: se comprueban en Play Console al subir *(comprobar)*.

## Regenerar las imágenes
```powershell
py -3 tools/store/make_store_assets.py
```

## Las capturas
Necesitan un móvil. «¿Cómo funciona MyMouse?» (Ajustes → Guía) reproduce una demo fija de cada gesto, con el tema elegido, así que las capturas salen iguales cada vez (pulsa Play y captura durante la demo, o al acabar para ver la plantilla). Seis capturas, con el móvil en cada idioma:

1. **Trackpad:** la pantalla principal con la chuleta de gestos.
2. **Práctica:** «¿Cómo funciona MyMouse?» con una demo en marcha o algún gesto hecho.
3. **Formas:** el modo gestos con la hoja de formas.
4. **Widgets:** el panel de widgets (por Bluetooth se definen en Ajustes → Botones propios).
5. **Teclado:** el modo teclado.
6. **Temas:** Ajustes con el selector de temas.

Se guardan en `store/en/screenshots/` y `store/es/screenshots/` como PNG (`01-trackpad.png`…). Con el móvil conectado por USB: `adb exec-out screencap -p > 01-trackpad.png`.
