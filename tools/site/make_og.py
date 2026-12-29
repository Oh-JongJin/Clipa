"""The picture shown when the website's address is shared: docs/assets/og.png (1200 x 630).

    python tools/site/make_og.py

Uses the Segoe UI fonts of Windows; on another system set OG_FONT and OG_FONT_BOLD to .ttf files.
"""
import os, pathlib
from PIL import Image, ImageDraw, ImageFont

ASSETS = pathlib.Path(__file__).resolve().parents[2] / "docs" / "assets"
FONTS = pathlib.Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts"


def font(bold, size):
    path = os.environ.get("OG_FONT_BOLD" if bold else "OG_FONT") or str(FONTS / ("segoeuib.ttf" if bold else "segoeui.ttf"))
    return ImageFont.truetype(path, size)


def main():
    w, h = 1200, 630
    image = Image.new("RGB", (w, h))
    draw = ImageDraw.Draw(image)
    top, bottom = (234, 242, 255), (201, 222, 251)
    for y in range(h):
        t = y / (h - 1)
        draw.line([(0, y), (w, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)))

    icon = Image.open(ASSETS / "icon-240.png").convert("RGBA").resize((200, 200), Image.LANCZOS)
    image.paste(icon, (110, 215), icon)

    ink, muted, accent = (16, 21, 29), (70, 82, 100), (22, 103, 217)
    draw.text((360, 178), "Clipa", font=font(True, 112), fill=ink)
    draw.text((364, 318), "Copy on one computer,", font=font(True, 46), fill=ink)
    draw.text((364, 374), "paste on the other.", font=font(True, 46), fill=ink)
    draw.text((364, 452), "Clipboard sync for Windows and macOS  ·  free, open source", font=font(False, 27), fill=muted)
    draw.rectangle((0, h - 10, w, h), fill=accent)
    image.save(ASSETS / "og.png", optimize=True)
    print("wrote", ASSETS / "og.png")


if __name__ == "__main__":
    main()
