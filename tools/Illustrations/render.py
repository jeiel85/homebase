"""Renders every picture of the lit-house design with Blender and writes the web files (docs/assets/scene/).

The published pictures, but for bell-night, came from an image generator and compose.py instead (guide/DESIGN.md).
This draws the whole set from code; its hero files are per theme (hero-wide-day-0.webp), where the page now loads one
set of light files for both (hero-wide-0.webp), so docs/index.html needs those names changed to use them.

    python3 render.py --blender /path/to/blender [--only hero-wide] [--draft]

Needs Blender 5.3 and Pillow. Finished renders are kept in --work, so a stopped run goes on where it left off.
A hero is one picture with every light off plus one black picture per house that holds only what that house's light
adds; the page lays them over each other with mix-blend-mode: lighten, and so can switch each house on its own.
"""
import argparse
import pathlib
import subprocess
import sys

from PIL import Image, ImageChops, ImageFilter

HERE = pathlib.Path(__file__).parent
P = argparse.ArgumentParser()
P.add_argument("--blender", default="blender")
P.add_argument("--work", default="/tmp/homebase-scenes")
P.add_argument("--out", default=str(HERE.parent.parent / "docs/assets/scene"))
P.add_argument("--only", default="")
P.add_argument("--draft", action="store_true")
A = P.parse_args()
WORK, OUT = pathlib.Path(A.work), pathlib.Path(A.out)
WORK.mkdir(parents=True, exist_ok=True)
OUT.mkdir(parents=True, exist_ok=True)


def render(name, *args, px, spp):
    f = WORK / f"{name}.png"
    if A.draft:
        px, spp = px // 3, 12
    if not f.exists():
        subprocess.run([A.blender, "-b", "-P", str(HERE / "village.py"), "--", *args, "--px", str(px), "--spp", str(spp), "--out", str(f)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        print("rendered", name, flush=True)
    return Image.open(f)


def save(img, name, q):
    img.save(OUT / f"{name}.webp", quality=q, method=6, alpha_quality=90)


def crop_box(img, pad=0.03):
    """The picture without its empty border; the faint end of the shadow does not count, feather() lets it run out."""
    x0, y0, x1, y1 = img.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    p = round(img.width * pad)
    return max(0, x0 - p), max(0, y0 - p), min(img.width, x1 + p), min(img.height, y1 + p)


def feather(img):
    """Fades the outer edge, so that a cut-off shadow never shows a straight line."""
    m = round(img.width * 0.028)
    edge = Image.new("L", img.size, 0)
    edge.paste(255, (m, m, img.width - m, img.height - m))
    img.putalpha(ImageChops.multiply(img.getchannel("A"), edge.filter(ImageFilter.GaussianBlur(m / 2.4))))
    return img


def hero(cam, light, px, spp):
    name = f"hero-{cam}-{light}"
    base_args = ("--scene", "hero", "--cam", cam, "--light", light, "--alpha")
    off = render(f"{name}-off", *base_args, "--lit", "0,0,0", px=px, spp=spp).convert("RGBA")
    box = crop_box(off)
    save(feather(off.crop(box)), f"{name}-off", 82)
    black = Image.new("RGBA", off.size, (0, 0, 0, 255))
    dark = Image.alpha_composite(black, off).convert("RGB")
    for i in range(3):
        lit = ",".join("1" if j == i else "0" for j in range(3))
        on = Image.alpha_composite(black, render(f"{name}-{i}", *base_args, "--lit", lit, px=px, spp=spp).convert("RGBA")).convert("RGB")
        r, g, b = ImageChops.subtract(on, dark).split()
        gain = ImageChops.lighter(ImageChops.lighter(r, g), b).point(lambda v: min(255, max(0, v - 5) * 24))
        layer = Image.composite(on, Image.new("RGB", on.size), gain)
        save(layer.crop(box), f"{name}-{i}", 76)
    print(name, "crop", *box, flush=True)


def single(name, *args, px, spp, crop=False, q=82):
    img = render(name, *args, px=px, spp=spp).convert("RGBA" if crop else "RGB")
    if crop:
        img = feather(img.crop(crop_box(img)))
    save(img, name, q)
    print(name, "size", *img.size, flush=True)


JOBS = {}
for L in ("night", "day"):
    JOBS[f"hero-wide-{L}"] = lambda L=L: hero("wide", L, 1900, 44)
    JOBS[f"bell-{L}"] = lambda L=L: single(f"bell-{L}", "--scene", "bell", "--light", L, px=1300, spp=56)
    JOBS[f"dome-{L}"] = lambda L=L: single(f"dome-{L}", "--scene", "dome", "--light", L, "--alpha", px=1100, spp=72, crop=True)
    JOBS[f"empty-{L}"] = lambda L=L: single(f"empty-{L}", "--scene", "empty", "--light", L, "--alpha", "--lit", "0", px=1000, spp=56, crop=True)
    JOBS[f"home-{L}"] = lambda L=L: single(f"home-{L}", "--scene", "empty", "--light", L, "--alpha", "--lit", "1", px=1000, spp=56, crop=True)
    JOBS[f"hero-tall-{L}"] = lambda L=L: hero("tall", L, 1250, 44)
for key, job in JOBS.items():
    if A.only in key:
        job()
sys.stdout.flush()
