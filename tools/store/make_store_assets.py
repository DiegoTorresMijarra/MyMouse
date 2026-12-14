#!/usr/bin/env python3
"""Genera las imágenes de la ficha de Play Store (docs/spec-v7-guia.md §3.3) en `store/`.

Uso (desde cualquier carpeta):  py -3 tools/store/make_store_assets.py

Necesita Pillow. Escribe:
  store/icon-512.png                      icono de la app, 512×512 (Play pone su propia máscara: va sin esquinas redondeadas)
  store/en/feature-graphic.png            gráfico destacado 1024×500, en inglés
  store/es/feature-graphic.png            gráfico destacado 1024×500, en español
Las capturas del móvil no se generan aquí: se hacen en «¿Cómo funciona MyMouse?» (Ajustes → Guía), ver store/README.md.
"""
import importlib.util
import pathlib

from PIL import Image, ImageDraw, ImageFont

ROOT = pathlib.Path(__file__).resolve().parents[2]
STORE = ROOT / "store"

# Reutiliza el dibujo del icono (una sola definición del arte).
spec = importlib.util.spec_from_file_location("make_icons", ROOT / "tools" / "icon" / "make_icons.py")
icons = importlib.util.module_from_spec(spec)
spec.loader.exec_module(icons)

TAGLINES = {
    "en": ("MyMouse", "Your phone is your PC's mouse and keyboard"),
    "es": ("MyMouse", "Tu móvil es el ratón y el teclado de tu PC"),
}


def font(size, bold=False):
    for name in ("segoeuib.ttf" if bold else "segoeui.ttf", "arialbd.ttf" if bold else "arial.ttf", "DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def feature_graphic(lang):
    w, h = 1024, 500
    img = Image.new("RGB", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            px[x, y] = icons.lerp(icons.VIOLET, icons.BLUE, min(1.0, (x + y * 0.6) / (w + h * 0.6)))
    img = img.convert("RGBA")
    art = icons.icon(300)
    img.alpha_composite(art, (90, 100))
    d = ImageDraw.Draw(img)
    title, tagline = TAGLINES[lang]
    d.text((440, 150), title, font=font(84, bold=True), fill=(255, 255, 255, 255))
    # La frase, en dos líneas como mucho.
    words, lines, line = tagline.split(), [], ""
    for word in words:
        trial = (line + " " + word).strip()
        if d.textlength(trial, font=font(34)) > w - 440 - 50 and line:
            lines.append(line)
            line = word
        else:
            line = trial
    lines.append(line)
    for i, text in enumerate(lines):
        d.text((444, 268 + i * 46), text, font=font(34), fill=(235, 238, 255, 255))
    return img.convert("RGB")


def main():
    (STORE / "en").mkdir(parents=True, exist_ok=True)
    (STORE / "es").mkdir(parents=True, exist_ok=True)
    icons.draw_art(512).convert("RGBA").save(STORE / "icon-512.png")
    for lang in TAGLINES:
        feature_graphic(lang).save(STORE / lang / "feature-graphic.png")
    print("Imágenes escritas en", STORE)


if __name__ == "__main__":
    main()
