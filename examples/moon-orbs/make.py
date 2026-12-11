"""Textures and the effect description for the floating moon orbs.

Purple orbs, each with a pale crescent, a chequered lower half and drips running
off the bottom; two white crescents; and four-pointed sparkles around them.

    python make.py            writes the textures and moon_orbs.json next to this file
    vfx spec moon_orbs.json --out moon_orbs.avfx --render preview.png
"""
import json
import math
import os

from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
BIG = 1024  # drawn large, then made smaller for smooth edges
SIZE = 256


def circle(draw, cx, cy, r, fill):
    draw.ellipse((cx - r, cy - r, cx + r, cy + r), fill=fill)


def disc_mask(cx, cy, r, size=BIG):
    m = Image.new("L", (size, size), 0)
    circle(ImageDraw.Draw(m), cx, cy, r, 255)
    return m


def crescent_mask(cx, cy, r, dx, dy, cut, size=BIG):
    """A disc with another, moved by (dx, dy) and cut times as big, taken out of it."""
    m = disc_mask(cx, cy, r, size)
    hole = disc_mask(cx + dx, cy + dy, r * cut, size)
    return ImageChops.subtract(m, hole)


def glow(mask, radius, strength=1.0):
    g = mask.filter(ImageFilter.GaussianBlur(radius))
    return g.point(lambda v: min(255, int(v * strength)))


def rgba(color, alpha):
    layer = Image.new("RGBA", alpha.size, color + (0,))
    layer.putalpha(alpha)
    return layer


def small(img):
    return img.resize((SIZE, SIZE), Image.LANCZOS)


def orb():
    """The purple orb: dark inside, bright rim, a pale crescent, chequers below, drips under it."""
    c, r = BIG // 2, int(BIG * 0.30)
    cy = int(BIG * 0.44)
    out = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))

    body = disc_mask(c, cy, r)
    # Drips: rounded strands hanging from the lower edge, of different lengths
    drips = Image.new("L", (BIG, BIG), 0)
    d = ImageDraw.Draw(drips)
    for x, length, width in [(-0.55, 0.34, 0.09), (-0.18, 0.52, 0.11), (0.22, 0.40, 0.10), (0.52, 0.26, 0.08)]:
        px = c + int(x * r)
        top = cy + int(math.sqrt(max(0.0, 1 - x * x)) * r) - int(0.15 * r)
        w = int(width * r)
        bottom = top + int(length * r)
        d.rectangle((px - w, top, px + w, bottom), fill=255)
        circle(d, px, bottom, w, 255)
    drips = drips.filter(ImageFilter.GaussianBlur(3))
    shape = ImageChops.lighter(body, drips)

    # Outer purple glow
    out.alpha_composite(rgba((150, 70, 255), glow(shape, 40, 1.3)))
    # The body: dark violet, lighter towards the rim
    fill = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
    px = fill.load()
    for y in range(max(0, cy - r - 2), min(BIG, cy + r + int(0.9 * r))):
        for x in range(max(0, c - r - 2), min(BIG, c + r + 3)):
            dist = math.hypot(x - c, y - cy) / r
            t = min(1.0, dist)
            px[x, y] = (int(40 + 70 * t ** 2), int(10 + 20 * t ** 2), int(90 + 130 * t ** 2), 255)
    fill.putalpha(shape)
    out.alpha_composite(fill)

    # Chequers on the lower half, cut by a wavy line, inside the body only
    cheq = Image.new("L", (BIG, BIG), 0)
    cd = ImageDraw.Draw(cheq)
    cell = int(r * 0.22)
    for gy in range(0, BIG, cell):
        for gx in range(0, BIG, cell):
            if (gx // cell + gy // cell) % 2 == 0:
                cd.rectangle((gx, gy, gx + cell - 1, gy + cell - 1), fill=255)
    wave = Image.new("L", (BIG, BIG), 0)
    wd = ImageDraw.Draw(wave)
    pts = [(x, cy + int(0.10 * r + 0.10 * r * math.sin(x / r * 5.0))) for x in range(0, BIG, 4)]
    wd.polygon(pts + [(BIG, BIG), (0, BIG)], fill=255)
    cheq = ImageChops.multiply(ImageChops.multiply(cheq, wave), ImageChops.multiply(body, disc_mask(c, cy, int(r * 0.97))))
    out.alpha_composite(rgba((225, 205, 255), cheq.point(lambda v: v * 230 // 255)))

    # The crescent, pale lilac, with a soft halo
    moon = crescent_mask(c - int(0.05 * r), cy - int(0.12 * r), int(0.55 * r), int(0.28 * r), int(-0.12 * r), 0.86)
    out.alpha_composite(rgba((210, 170, 255), glow(moon, 14, 1.2)))
    out.alpha_composite(rgba((248, 240, 255), moon))

    # A thin bright rim
    rim = ImageChops.subtract(disc_mask(c, cy, r), disc_mask(c, cy, r - 10))
    out.alpha_composite(rgba((200, 150, 255), rim.filter(ImageFilter.GaussianBlur(2))))
    return small(out)


def white_moon():
    c = BIG // 2
    out = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
    moon = crescent_mask(c - 40, c, int(BIG * 0.30), int(BIG * 0.15), int(-BIG * 0.06), 0.88)
    out.alpha_composite(rgba((170, 120, 255), glow(moon, 50, 1.4)))
    out.alpha_composite(rgba((235, 220, 255), glow(moon, 10, 1.3)))
    out.alpha_composite(rgba((255, 255, 255), moon))
    return small(out)


def sparkle():
    """A four-pointed star: two long thin diamonds, a round core and a glow."""
    c = BIG // 2
    m = Image.new("L", (BIG, BIG), 0)
    d = ImageDraw.Draw(m)
    long, thin = int(BIG * 0.46), int(BIG * 0.045)
    d.polygon([(c, c - long), (c + thin, c), (c, c + long), (c - thin, c)], fill=255)
    d.polygon([(c - long, c), (c, c - thin), (c + long, c), (c, c + thin)], fill=255)
    circle(d, c, c, int(BIG * 0.06), 255)
    out = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
    out.alpha_composite(rgba((180, 130, 255), glow(m, 40, 1.6)))
    out.alpha_composite(rgba((255, 255, 255), m.filter(ImageFilter.GaussianBlur(2))))
    return small(out)


def soft():
    """A round soft glow, for the light behind each orb."""
    c = BIG // 2
    return small(rgba((255, 255, 255), glow(disc_mask(c, c, int(BIG * 0.22)), 90, 1.0)))


# ===== The effect =====

LENGTH = 180  # frames: six seconds


def bob(x, y, z, height, period, phase):
    """Up and down along Y, with keys every quarter turn and a smooth curve between them."""
    keys, t = [], 0
    while t <= LENGTH:
        keys.append({"time": t, "value": [x, y + height * math.sin(2 * math.pi * (t / period) + phase), z]})
        t += period // 4
    return keys


def fade(peak=1.0, rise=15):
    return [{"time": 0, "value": 0}, {"time": rise, "value": peak}, {"time": LENGTH - rise, "value": peak}, {"time": LENGTH, "value": 0}]


def twinkle(phase, period=40):
    keys, t = [{"time": 0, "value": 0}], 8
    while t < LENGTH - 8:
        keys.append({"time": t, "value": 0.25 + 0.75 * (0.5 + 0.5 * math.sin(2 * math.pi * (t + phase) / period))})
        t += period // 4
    keys.append({"time": LENGTH, "value": 0})
    return keys


def element(name, texture, at, size, blend="Blend", priority=8, period=90, phase=0.0, height=0.05, alpha=None, brightness=1.0, color=(1, 1, 1), spin=None):
    e = {
        "name": name, "model": "quad.glb", "texture": texture, "start": 0, "end": LENGTH,
        "blend": blend, "priority": priority, "facing": "CameraBillboard",
        "color": list(color), "brightness": brightness,
        "position": bob(*at, height, period, phase),
        "scale": [{"time": 0, "value": [size / 2, size / 2, 1]}],
        "alpha": alpha or fade(),
        "bind": {"to": "caster"},
    }
    if spin:
        e["rotation"] = [{"time": 0, "value": [0, 0, 0]}, {"time": LENGTH, "value": [0, 0, spin]}]
    return e


def spec():
    # Metres from the character's feet: +X to its left as seen from the front, Y up, +Z ahead of it
    orbs = [("月球1", (0.42, 1.95, 0.15), 0.34, 0.0), ("月球2", (-0.55, 1.75, 0.10), 0.40, 1.7),
            ("月球3", (0.75, 1.45, 0.05), 0.30, 3.1), ("月球4", (-0.70, 1.20, 0.10), 0.36, 4.4)]
    moons = [("白月1", (-0.30, 2.15, 0.12), 0.28, 0.9), ("白月2", (0.55, 1.15, 0.12), 0.24, 2.6)]
    stars = [("星1", (0.62, 2.05, 0.2), 0.14, 0), ("星2", (-0.78, 1.95, 0.2), 0.10, 13), ("星3", (-0.40, 1.42, 0.2), 0.12, 27),
             ("星4", (0.95, 1.30, 0.2), 0.10, 7), ("星5", (0.20, 2.30, 0.2), 0.09, 33), ("星6", (-0.95, 1.05, 0.2), 0.11, 19)]
    elements = []
    for name, at, size, phase in orbs:
        elements.append(element(name + "光", "soft.png", at, size * 2.2, blend="Add", priority=6, phase=phase, alpha=fade(0.5), color=(0.65, 0.35, 1.0)))
        elements.append(element(name, "orb.png", at, size, priority=8, phase=phase))
    for name, at, size, phase in moons:
        elements.append(element(name, "white_moon.png", at, size, blend="Add", priority=9, phase=phase, brightness=1.3))
    for name, at, size, phase in stars:
        elements.append(element(name, "sparkle.png", at, size, blend="Add", priority=10, period=60, height=0.03, alpha=twinkle(phase), brightness=1.5, spin=45))
    return {"format": "ffxiv-vfx-spec", "version": 1, "name": "moon_orbs", "elements": elements}


if __name__ == "__main__":
    for name, make in [("orb.png", orb), ("white_moon.png", white_moon), ("sparkle.png", sparkle), ("soft.png", soft)]:
        make().save(os.path.join(HERE, name))
    with open(os.path.join(HERE, "moon_orbs.json"), "w", encoding="utf-8") as f:
        json.dump(spec(), f, ensure_ascii=False, indent=1)
    print("wrote textures and moon_orbs.json")
