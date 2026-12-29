"""Turns the raw captures of the real Windows app into the screenshot of the website and the README.

    dotnet run --project windows/Clipa.Tests -- shots <Clipa.exe> <raw>/en en
    dotnet run --project windows/Clipa.Tests -- shots <Clipa.exe> <raw>/ko ko
    python tools/site/compose_shots.py <raw>          # -> docs/screenshot.png, docs/screenshot_kor.png

The captures are of the menu window and of the notification window only, but the notification's window is
larger than the card it shows, and what is behind it on the desktop comes along. So this script keeps the
card alone: it cuts it out, rounds the corners, and paints the card's background one flat colour (the card
is slightly see-through). LOOK AT THE RESULT before publishing it: nothing of the desktop may be left.
"""
import pathlib, sys
from PIL import Image, ImageChops, ImageDraw, ImageFilter

DOCS = pathlib.Path(__file__).resolve().parents[2] / "docs"
NAMES = {"en": "screenshot.png", "ko": "screenshot_kor.png"}
SIZE = (1200, 675)
MENU_HEIGHT, TOAST_WIDTH = 440, 500


def rounded(image, radius):
    """The image with everything outside a rounded rectangle made transparent."""
    mask = Image.new("L", (image.width * 4, image.height * 4), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, mask.width - 1, mask.height - 1), radius * 4, fill=255)
    out = image.convert("RGBA")
    out.putalpha(mask.resize(image.size, Image.LANCZOS))
    return out


def toast_card(image):
    """The notification card out of the capture of its window, on a background of its own colour."""
    rgb = image.convert("RGB")
    w, h = rgb.size
    # The card is the big light rectangle. Its edges: where a row or column is mostly light.
    light = rgb.convert("L").point(lambda v: 255 if v > 190 else 0)
    cols = [x for x in range(w) if sum(light.getpixel((x, y)) > 0 for y in range(h // 4, h * 3 // 4)) > h * 0.4]
    rows = [y for y in range(h) if sum(light.getpixel((x, y)) > 0 for x in range(w // 4, w * 3 // 4)) > w * 0.4]
    box = (cols[0], rows[0], cols[-1] + 1, rows[-1] + 1)
    assert box[2] - box[0] > w * 0.8 and box[3] - box[1] > h * 0.55, ("the card was not found", box, (w, h))
    card = rgb.crop(box).crop((2, 2, box[2] - box[0] - 2, box[3] - box[1] - 2))      # without the outline

    # One flat colour where there is nothing but background (the card lets a blur of the desktop through)
    base = card.getpixel((card.width // 2, 6))
    flat = Image.new("RGB", card.size, base)
    near = ImageChops.difference(card, flat).convert("L").point(lambda v: 255 if v < 16 else 0)
    card = Image.composite(flat, card, near)
    scale = w / 396.0                                   # the window is 396 units wide at any display scale
    return rounded(card, round(8 * scale))


def shadow(canvas, box, radius, blur=26, offset=14, strength=90):
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    x0, y0, x1, y1 = box
    ImageDraw.Draw(layer).rounded_rectangle((x0, y0 + offset, x1, y1 + offset), radius, fill=(10, 30, 70, strength))
    canvas.alpha_composite(layer.filter(ImageFilter.GaussianBlur(blur)))


def fit(image, width=None, height=None):
    k = width / image.width if width else height / image.height
    return image.resize((round(image.width * k), round(image.height * k)), Image.LANCZOS)


def compose(raw, out):
    menu = Image.open(raw / "menu.png")
    menu = fit(rounded(menu, round(menu.width * 0.02) + 2), height=MENU_HEIGHT)
    toast = fit(toast_card(Image.open(raw / "toast.png")), width=TOAST_WIDTH)

    # The website's own sky
    canvas = Image.new("RGBA", SIZE)
    top, bottom = (234, 242, 255), (201, 222, 251)
    draw = ImageDraw.Draw(canvas)
    for y in range(SIZE[1]):
        t = y / (SIZE[1] - 1)
        draw.line([(0, y), (SIZE[0], y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)) + (255,))

    gap = 70
    left = (SIZE[0] - menu.width - gap - toast.width) // 2
    spots = [(menu, (left, (SIZE[1] - menu.height) // 2), 12),
             (toast, (left + menu.width + gap, (SIZE[1] - toast.height) // 2), 14)]
    for image, (x, y), radius in spots:
        shadow(canvas, (x, y, x + image.width, y + image.height), radius)
    for image, (x, y), radius in spots:
        canvas.alpha_composite(image, (x, y))
    canvas.convert("RGB").save(out, optimize=True)
    print("wrote", out)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    for lang, name in NAMES.items():
        compose(pathlib.Path(sys.argv[1]) / lang, DOCS / name)
