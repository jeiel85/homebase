"""Turns finished pictures into the files the website and the phone app use.

    python compose.py --src <folder with the PNGs> [--only hero-wide]

Needs only Pillow. This is the way in when the pictures come from an image generator instead of Blender (render.py):
each hero is drawn once and then edited, so "lights off", "lights on" and "day" line up. Expected in --src:

    wide-{off,lit,day}.png  tall-{off,lit,day}.png   one flat background colour, all three the same size and camera
    bell-day.png                                     fills the frame
    dome-night.png  {home,empty}-{night,day}.png      transparent background

A hero becomes one picture per theme with every light off, plus one black picture per house that holds only what that
house's light adds. The page lays those over with mix-blend-mode: lighten, so each house switches on its own. By day
only the windows are darker than the lit picture, so the same three light files serve both themes.
"""
import argparse
import pathlib

from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = pathlib.Path(__file__).parent
ROOT = HERE.parent.parent
P = argparse.ArgumentParser()
P.add_argument("--src", required=True)
P.add_argument("--only", default="")
A = P.parse_args()
SRC, WEB = pathlib.Path(A.src), ROOT / "docs/assets/scene"
APP = ROOT / "mobile/app/src/main/res/drawable-nodpi"

# Where one house's light ends and the next one's begins, and half the width of the blend (shares of the width).
SPLIT = {"wide": (0.371, 0.619, 0.016), "tall": (0.401, 0.651, 0.011)}
# The houses themselves (left, top, right, bottom as shares of the source), printed as CSS for the buttons over them.
HOUSES = {
    "wide": ((0.142, 0.108, 0.356, 0.628), (0.380, 0.180, 0.618, 0.545), (0.628, 0.226, 0.766, 0.492)),
    "tall": ((0.186, 0.110, 0.390, 0.448), (0.412, 0.270, 0.648, 0.532), (0.655, 0.402, 0.853, 0.640)),
}


def cut_out(day):
    """(what stands on the background, how dark its shadow is there) from the day picture on its flat background."""
    px, w = day.load(), day.width
    n = 12
    corner = [px[x, y] for x in range(n) for y in range(n)]
    bg = [sum(c[k] for c in corner) / len(corner) for k in range(3)]
    like, shade = bytearray(w * day.height), bytearray(w * day.height)
    raw = day.tobytes()
    for i, (r, g, b) in enumerate(zip(raw[::3], raw[1::3], raw[2::3])):
        k = (r / bg[0], g / bg[1], b / bg[2])
        lo, hi = min(k), max(k)
        if hi - lo < 0.09 and lo > 0.52:  # the background's own hue, no darker than a shadow makes it
            like[i] = 255
            shade[i] = max(0, min(255, round((1 - sum(k) / 3 - 0.012) * 255)))
    like = Image.frombytes("L", day.size, bytes(like))
    ImageDraw.floodfill(like, (0, 0), 128)
    outside = like.point(lambda v: 255 if v == 128 else 0)
    solid = ImageChops.invert(outside).filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.MinFilter(3))
    shadow = Image.composite(Image.frombytes("L", day.size, bytes(shade)), Image.new("L", day.size), outside)
    return solid.filter(ImageFilter.GaussianBlur(0.8)), shadow.filter(ImageFilter.GaussianBlur(1.5))


def ramp(size, start, end, half):
    """White between start and end (shares of the width), full strength up to both ends, then fading over 2 * half."""
    w, h = size
    row = Image.new("L", (w, 1))
    row.putdata([round(255 * max(0.0, min(1.0, 1 + (x / w - start) / half / 2, 1 + (end - x / w) / half / 2))) for x in range(w)])
    return row.resize((w, h))


def save(img, path, q):
    img.save(path, quality=q, method=6, alpha_quality=90)
    print(f"{path.name:28} {img.width}x{img.height} {path.stat().st_size // 1024} KB")


def hero(cam):
    day = Image.open(SRC / f"{cam}-day.png").convert("RGB")
    off, lit = (Image.open(SRC / f"{cam}-{n}.png").convert("RGB").resize(day.size, Image.LANCZOS) for n in ("off", "lit"))
    solid, shadow = cut_out(day)
    x0, y0, x1, y1 = solid.point(lambda v: 255 if v > 128 else 0).getbbox()
    p = round(day.width * 0.03)
    box = max(0, x0 - p), max(0, y0 - p // 2), min(day.width, x1 + p), min(day.height, y1 + p)

    ground = Image.new("RGB", day.size, (16, 48, 52))
    with_shadow = Image.composite(day, ground, solid)
    with_shadow.putalpha(ImageChops.lighter(solid, shadow))
    save(with_shadow.crop(box), WEB / f"hero-{cam}-day-off.webp", 84)
    night = off.copy()
    night.putalpha(solid)
    save(night.crop(box), WEB / f"hero-{cam}-night-off.webp", 84)

    # Lamplight is warm, so the red channel tells it from the small differences between two edits of one picture.
    red = ImageChops.subtract(lit, off).getchannel("R").filter(ImageFilter.GaussianBlur(0.7))
    gain = ImageChops.multiply(red.point(lambda v: min(255, max(0, (v - 12) * 8))), solid)
    a, b, half = SPLIT[cam]
    black = Image.new("RGB", day.size)
    for i, (start, end) in enumerate(((-1, a), (a, b), (b, 2))):
        layer = Image.composite(lit, black, ImageChops.multiply(gain, ramp(day.size, start, end, half)))
        save(layer.crop(box), WEB / f"hero-{cam}-{i}.webp", 80)
    w, h = box[2] - box[0], box[3] - box[1]
    print(f"  {cam}: aspect-ratio: {w} / {h};")
    for i, (l, t, r, d) in enumerate(HOUSES[cam]):
        print(f"  .h{i} {{ left: {(l * day.width - box[0]) / w:.1%}; top: {(t * day.height - box[1]) / h:.1%}; "
              f"width: {(r - l) * day.width / w:.1%}; height: {(d - t) * day.height / h:.1%}; }}")


def cropped(names, path_of, width, q):
    """Transparent pictures, cut to one shared box so that a day and a night version swap without a jump."""
    imgs = {n: Image.open(SRC / f"{n}.png").convert("RGBA") for n in names}
    size = next(iter(imgs.values())).size
    imgs = {n: i if i.size == size else i.resize(size, Image.LANCZOS) for n, i in imgs.items()}
    boxes = [i.getchannel("A").point(lambda v: 255 if v > 16 else 0).getbbox() for i in imgs.values()]
    p = round(size[0] * 0.012)
    box = (max(0, min(b[0] for b in boxes) - p), max(0, min(b[1] for b in boxes) - p),
           min(size[0], max(b[2] for b in boxes) + p), min(size[1], max(b[3] for b in boxes) + p))
    for n, i in imgs.items():
        i = i.crop(box)
        save(i.resize((width, round(i.height * width / i.width)), Image.LANCZOS), path_of(n), q)


def bell():
    img = Image.open(SRC / "bell-day.png").convert("RGB")
    w = min(img.width, round(img.height * 1300 / 1083))
    h = round(w * 1083 / 1300)
    x, y = (img.width - w) // 2, img.height - h
    save(img.crop((x, y, x + w, y + h)).resize((1300, 1083), Image.LANCZOS), WEB / "bell-day.webp", 82)


JOBS = {
    "hero-wide": lambda: hero("wide"),
    "hero-tall": lambda: hero("tall"),
    "bell": bell,
    "dome": lambda: cropped(["dome-night"], lambda n: WEB / f"{n}.webp", 900, 84),
    "home": lambda: cropped(["home-night", "home-day"], lambda n: WEB / f"{n}.webp", 640, 82),
    "empty": lambda: cropped(["empty-night", "empty-day"], lambda n: APP / f"{n.replace('empty', 'empty_house').replace('-', '_')}.webp", 800, 86),
}
for key, job in JOBS.items():
    if A.only in key:
        job()
