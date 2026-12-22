"""Draws OmniGraft's icon, one stem branching into three, and saves every size.

Usage: python tools/make-icon.py        (needs Pillow)
"""
from pathlib import Path

from PIL import Image, ImageDraw

GROUND = (31, 107, 90, 255)
LINE = (255, 255, 255, 255)
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
OUT = Path(__file__).resolve().parent.parent / "src" / "OmniGraft.App" / "Assets" / "OmniGraft.ico"


def curve(points, steps=400):
    for i in range(steps + 1):
        t = i / steps
        weights = ((1 - t) ** 3, 3 * t * (1 - t) ** 2, 3 * t * t * (1 - t), t ** 3)
        yield tuple(sum(w * p[axis] for w, p in zip(weights, points)) for axis in (0, 1))


def draw(size):
    scale = 8
    side = size * scale
    image = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    pen = ImageDraw.Draw(image)
    pen.rounded_rectangle((0, 0, side - 1, side - 1), radius=side * 0.2, fill=GROUND)
    # Thin lines vanish at tray size, so small icons get a heavier stroke.
    radius = side * (0.062 if size <= 24 else 0.05 if size <= 48 else 0.043)

    def stroke(points):
        for x, y in points:
            x, y = x * side, y * side
            pen.ellipse((x - radius, y - radius, x + radius, y + radius), fill=LINE)

    stroke((0.5, 0.2 + 0.62 * i / 400) for i in range(401))
    for tip in (0.22, 0.78):
        stroke(curve([(0.5, 0.78), (0.5, 0.5), (tip, 0.62), (tip, 0.3)]))
    return image.resize((size, size), Image.LANCZOS)


images = [draw(size) for size in SIZES]
OUT.parent.mkdir(parents=True, exist_ok=True)
images[-1].save(OUT, sizes=[(s, s) for s in SIZES], append_images=images[:-1])
