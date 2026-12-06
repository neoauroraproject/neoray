"""Renders the Neoray mark to app.ico (all Windows sizes) and logo PNGs. Needs only Pillow.

Geometry is in a 256-unit box and matches the vector logo in Views/BrandMark.axaml (flat: no sheen, no shadow):
  squircle r=64, gradient cyan -> indigo -> violet (top-left to bottom-right)
  "N" polyline (78,186) (78,74) (170,186) (170,112), stroke 30, round caps/joins
  sparkle at (170,62), radius 27, four quadratic curves through the center
Usage: python make_icon.py <out_dir>
"""
import os
import sys

from PIL import Image, ImageDraw

STOPS = [(0.0, (34, 211, 238)), (0.52, (99, 102, 241)), (1.0, (168, 85, 247))]
SS = 4
BASE = 256


def color_at(t):
    for (t0, c0), (t1, c1) in zip(STOPS, STOPS[1:]):
        if t <= t1:
            k = (t - t0) / (t1 - t0)
            return tuple(int(round(a + (b - a) * k)) for a, b in zip(c0, c1))
    return STOPS[-1][1]


def gradient(n):
    g = Image.new("RGB", (BASE, BASE))
    px = g.load()
    for y in range(BASE):
        for x in range(BASE):
            px[x, y] = color_at(min(1.0, (x * 0.55 + y * 0.45) / (BASE - 1)))
    return g.resize((n, n), Image.BICUBIC)


def sparkle(cx, cy, r, steps=24):
    tips = [(cx, cy - r), (cx + r, cy), (cx, cy + r), (cx - r, cy)]
    pts = []
    for i in range(4):
        (x0, y0), (x2, y2) = tips[i], tips[(i + 1) % 4]
        for s in range(steps):
            t = s / steps
            pts.append(((1 - t) ** 2 * x0 + 2 * (1 - t) * t * cx + t * t * x2,
                        (1 - t) ** 2 * y0 + 2 * (1 - t) * t * cy + t * t * y2))
    return pts


PAD = 10  # transparent margin (256 units) so the tile never touches the icon edge


def render(px, pad=PAD):
    n = px * SS
    k = n / BASE
    inner = n - 2 * int(pad * k)
    tile = gradient(inner).convert("RGBA")
    ki = inner / BASE

    glyph = Image.new("L", (inner, inner), 0)
    d = ImageDraw.Draw(glyph)
    pts = [(x * ki, y * ki) for x, y in [(78, 186), (78, 74), (170, 186), (170, 112)]]
    w = 30 * ki
    d.line(pts, fill=255, width=int(w), joint="curve")
    for x, y in pts:
        d.ellipse([x - w / 2, y - w / 2, x + w / 2, y + w / 2], fill=255)
    d.polygon([(x * ki, y * ki) for x, y in sparkle(170, 62, 27)], fill=255)
    tile = Image.composite(Image.new("RGBA", (inner, inner), (255, 255, 255, 255)), tile, glyph)

    mask = Image.new("L", (inner, inner), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, inner - 1, inner - 1], radius=int(64 * ki), fill=255)
    tile.putalpha(mask)

    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    off = (n - inner) // 2
    img.paste(tile, (off, off), tile)
    return img.resize((px, px), Image.LANCZOS)


def main(out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    # Each ICO frame is rendered at its own size (sharper than downscaling the 256 frame).
    frames = {s: render(s, pad=PAD if s >= 32 else 6) for s in sizes}
    frames[256].save(os.path.join(out_dir, "app.ico"), sizes=[(s, s) for s in sizes],
                     append_images=[frames[s] for s in sizes if s != 256])
    render(256, pad=0).save(os.path.join(out_dir, "logo-256.png"))
    render(512, pad=0).save(os.path.join(out_dir, "logo-512.png"))
    render(32).save(os.path.join(out_dir, "logo-32.png"))
    print("ok", out_dir)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
