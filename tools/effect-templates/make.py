"""Draws the textures and meshes of the effect templates and writes their descriptions (src/VfxEditor/Files/Templates).

    python make.py            (the others: more.py)    then: vfx template <id> --render x.png

The format is the effect description of blender/README.md, with two additions: a "template" block (names, default colours)
and colours by name: main, accent, white, and with -light or -dark.
"""
import json, math, os, struct
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../src/VfxEditor/Files/Templates'))
PARTS = os.path.join(OUT, 'parts')
R = np.random.default_rng(11)
TAU = math.tau


# ===== Textures: white, the shape in alpha =====

def save(name, alpha):
    alpha = np.clip(alpha, 0, 1)
    Image.fromarray((np.dstack([np.ones(alpha.shape + (3,)), alpha]) * 255 + 0.5).astype(np.uint8), 'RGBA').save(os.path.join(PARTS, name), optimize=True)


def grid(w, h):
    y, x = np.mgrid[0:h, 0:w]
    return (x + 0.5) / w, (y + 0.5) / h


def noise(w, h, cells, octaves=5):
    """Seamless both ways."""
    total, weight = np.zeros((h, w)), 0
    for o in range(octaves):
        cx, cy = cells[0] << o, cells[1] << o
        if cx > w // 2 or cy > h // 2: break
        v = R.random((cy, cx))
        x, y = np.arange(w) / w * cx, np.arange(h) / h * cy
        x0, y0 = x.astype(int), y.astype(int)
        fx, fy = x - x0, y - y0
        fx, fy = fx * fx * (3 - 2 * fx), (fy * fy * (3 - 2 * fy))[:, None]
        a, b = v[y0 % cy], v[(y0 + 1) % cy]
        total += ((a[:, x0 % cx] * (1 - fx) + a[:, (x0 + 1) % cx] * fx) * (1 - fy) + (b[:, x0 % cx] * (1 - fx) + b[:, (x0 + 1) % cx] * fx) * fy) / 2 ** o
        weight += 1 / 2 ** o
    return total / weight


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def magic_circle(size, inner):
    big = size * 4
    image = Image.new('L', (big, big), 0)
    d, c = ImageDraw.Draw(image), big / 2
    def ring(r, w): d.ellipse([c - r * c, c - r * c, c + r * c, c + r * c], outline=255, width=max(1, int(w * c)))
    def at(a, r): return c + math.sin(a) * r * c, c - math.cos(a) * r * c
    def star(n, step, r, w, turn=0):
        for k in range(n): d.line([at(TAU * k / n + turn, r), at(TAU * (k + step) / n + turn, r)], fill=255, width=int(w * c))
    if inner:
        ring(0.92, 0.012); ring(0.60, 0.010); ring(0.22, 0.014)
        star(6, 2, 0.92, 0.012); star(6, 1, 0.60, 0.008, TAU / 12)
        for k in range(6):
            x, y = at(TAU * k / 6 + TAU / 12, 0.735); r = 0.085 * c
            d.ellipse([x - r, y - r, x + r, y + r], outline=255, width=int(0.010 * c)); d.ellipse([x - r / 3, y - r / 3, x + r / 3, y + r / 3], fill=255)
    else:
        ring(0.955, 0.016); ring(0.915, 0.006); ring(0.735, 0.012); ring(0.70, 0.005)
        # Runes: strokes between a few points of a small grid
        for k in range(24):
            a = TAU * k / 24
            if k % 6 == 0:
                p = [at(a, 0.885), at(a + 0.05, 0.825), at(a, 0.765), at(a - 0.05, 0.825)]
                d.polygon(p, fill=255); continue
            spots = [(da, r) for da in (-0.052, 0, 0.052) for r in (0.775, 0.825, 0.875)]
            pen = [spots[i] for i in R.choice(9, 5, replace=False)]
            d.line([at(a + da, r) for da, r in pen], fill=255, width=int(0.011 * c), joint='curve')
        for k in range(72): d.line([at(TAU * k / 72, 0.70), at(TAU * k / 72, 0.665 if k % 6 else 0.62)], fill=255, width=int(0.006 * c))
    line = image.resize((size, size), Image.LANCZOS)
    lit = [np.asarray(line.filter(ImageFilter.GaussianBlur(b)), float) / 255 for b in (size / 170, size / 40)]
    x, y = grid(size, size)
    return (np.asarray(line, float) / 255 + lit[0] * 0.5 + lit[1] * 0.55) * smooth(1, 0.965, np.hypot(x * 2 - 1, y * 2 - 1))


def textures():
    x, y = grid(256, 256)
    x, y = x * 2 - 1, y * 2 - 1
    r, edge = np.hypot(x, y), np.clip(1 - np.hypot(x, y), 0, 1)
    save('glow.png', edge ** 2.4 * 0.8 + np.exp(-(r / 0.14) ** 2) * edge)
    save('star.png', np.exp(-np.abs(y) * 30) * np.clip(1 - np.abs(x), 0, 1) ** 2.2 + np.exp(-np.abs(x) * 30) * np.clip(1 - np.abs(y), 0, 1) ** 2.2 + np.exp(-(r / 0.10) ** 2) + edge ** 4 * 0.35)
    a = np.arctan2(y, x) / TAU + 0.5
    ragged = noise(256, 64, (8, 2), 5)[np.clip((r * 63).astype(int), 0, 63), (a * 255).astype(int)]
    save('wave.png', np.exp(-((r - 0.86) / 0.035) ** 2) + smooth(0.50, 0.86, r) ** 1.5 * (r < 0.86) * smooth(0.35, 0.7, ragged) * 0.6)
    save('circle_outer.png', magic_circle(512, False))
    save('circle_inner.png', magic_circle(512, True))
    # A blade's streak: u from the tail to the head, v from the inside to the cutting edge
    u, v = grid(512, 128)
    hairs = noise(512, 128, (2, 24), 3)
    save('slash.png', u ** 1.3 * smooth(0, 0.75, v) * (0.35 + 0.95 * smooth(0.35, 0.75, hairs)) * np.clip((1 - v) * 14, 0, 1) * np.clip((1 - u) * 12, 0, 1) + u ** 2 * np.exp(-((v - 0.90) / 0.045) ** 2) * np.clip((1 - u) * 12, 0, 1))
    save('soft.png', np.sin(np.pi * v) ** 2 * u ** 1.2 * np.clip((1 - u) * 6, 0, 1))
    # What eats the streak away, and drifting light
    u, v = grid(256, 256)
    save('cracks.png', 0.25 + 1.1 * smooth(0.38, 0.62, noise(256, 256, (4, 4), 5)))
    # Rising strands of light, seamless both ways (u around, v down)
    total = 0.10 + 0.30 * noise(256, 256, (6, 2), 4)
    for _ in range(34):
        at, wide, where, long = R.random(), R.uniform(0.004, 0.016), R.random(), R.uniform(0.15, 0.45)
        du = np.abs((u - at + 0.5) % 1 - 0.5); dv = np.abs((v - where + 0.5) % 1 - 0.5)
        total += R.uniform(0.4, 1) * np.exp(-(du / wide) ** 2) * np.clip(1 - dv / long, 0, 1) ** 1.5
    save('strands.png', total)
    save('rise.png', v ** 2.2 * (0.45 + 0.55 * smooth(0.3, 0.7, noise(256, 256, (10, 1), 3))))
    # A column seen from the side
    d = np.abs(u * 2 - 1)
    save('column.png', (np.exp(-(d / 0.16) ** 2) + 0.45 * np.clip(1 - d, 0, 1) ** 2) * smooth(0, 0.45, v) * np.clip((1 - v) * 25, 0, 1))
    # A spike: wide near the middle of the burst, thin outside
    u, v = grid(256, 64)
    d = np.abs(v * 2 - 1)
    save('spike.png', np.exp(-(d / (0.05 + 0.45 * (1 - u) * np.sqrt(u + 0.02))) ** 2) * smooth(0, 0.12, u) * (1 - u) ** 0.7 * np.clip((1 - d) * 6, 0, 1))
    # A comet's tail: strands that run together at the head (u = 1)
    u, v = grid(512, 128)
    total = 0.45 * np.exp(-((v - 0.5) / (0.06 + 0.20 * u)) ** 2)
    for _ in range(12):
        off, w = R.uniform(-0.30, 0.30), R.uniform(0.008, 0.022)
        total += R.uniform(0.3, 0.9) * np.exp(-((v - 0.5 - off * (1 - u) ** 0.6 * (0.5 + 0.5 * u) - 0.03 * np.sin(TAU * (u * 2 + R.random())) * (1 - u)) / w) ** 2)
    save('tail.png', total * u ** 1.7 * np.clip((1 - u) * 30, 0, 1) * np.clip(np.minimum(v, 1 - v) * 10, 0, 1))
    # Smoke puff
    u, v = grid(256, 256)
    save('smoke.png', np.clip(1 - np.hypot(u * 2 - 1, v * 2 - 1), 0, 1) ** 1.1 * smooth(0.30, 0.72, noise(256, 256, (4, 4), 5)) * 1.3)


# ===== Meshes =====

class Mesh:
    def __init__(self): self.p, self.n, self.t, self.uv, self.c, self.i = [], [], [], [], [], []

    def vertex(self, p, uv, alpha=1.0, n=(0, 0, 1), t=(1, 0, 0)):
        n, t = np.array(n, float) / np.linalg.norm(n), np.array(t, float) / np.linalg.norm(t)
        self.p.append(tuple(p)); self.uv.append(uv); self.c.append((1, 1, 1, alpha)); self.n.append(n); self.t.append((*t, 1))
        return len(self.p) - 1

    def strip(self, rows):
        for (a, b), (c, d) in zip(rows, rows[1:]): self.i += [a, b, c, b, d, c]

    def save(self, name):
        arrays = [np.array(x, np.float32) for x in (self.p, self.n, self.t, self.uv, self.uv, self.c)] + [np.array(self.i, np.uint32)]
        blob, views, access = b'', [], []
        for k, (a, kind) in enumerate(zip(arrays, ('VEC3', 'VEC3', 'VEC4', 'VEC2', 'VEC2', 'VEC4', 'SCALAR'))):
            views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': a.nbytes})
            access.append({'bufferView': k, 'componentType': 5125 if k == 6 else 5126, 'count': len(a), 'type': kind})
            if k == 0: access[0].update(min=a.min(0).tolist(), max=a.max(0).tolist())
            blob += a.tobytes()
        names = ('POSITION', 'NORMAL', 'TANGENT', 'TEXCOORD_0', 'TEXCOORD_1', 'COLOR_0')
        doc = {'asset': {'version': '2.0'}, 'scene': 0, 'scenes': [{'nodes': [0]}], 'nodes': [{'mesh': 0}], 'buffers': [{'byteLength': len(blob)}], 'bufferViews': views, 'accessors': access,
               'meshes': [{'primitives': [{'attributes': {n: k for k, n in enumerate(names)}, 'indices': 6}]}]}
        text = json.dumps(doc).encode(); text += b' ' * (-len(text) % 4)
        with open(os.path.join(PARTS, name), 'wb') as f:
            f.write(struct.pack('<4sII', b'glTF', 2, 28 + len(text) + len(blob)) + struct.pack('<I4s', len(text), b'JSON') + text + struct.pack('<I4s', len(blob), b'BIN\0') + blob)


def crescent(name, start, end, wide, outer=1.0):
    """In the XY plane around the middle, open angles in degrees from +Y anticlockwise; u to the head, v to the outer edge."""
    mesh, rows = Mesh(), []
    for s in np.linspace(0, 1, 49):
        a = math.radians(start + (end - start) * s)
        w = wide * (s ** 0.8 * (1 - s) ** 0.4) / 0.52 + 0.004
        out = np.array((-math.sin(a), math.cos(a), 0))
        rows.append(tuple(mesh.vertex(out * r, (0.01 + 0.98 * s, 0.01 + 0.98 * v), 1, (0, 0, 1), (-math.cos(a), -math.sin(a), 0)) for r, v in ((outer - w, 0), (outer, 1))))
    mesh.strip(rows); mesh.save(name)


def tube(name, top, around, fade=True):
    """Radius 1 at the ground, height 1; u around, v down."""
    mesh, n = Mesh(), 48
    heights = (0, 0.06, 0.35, 0.7, 1) if fade else (0, 1)
    rows = [[mesh.vertex(((1 + (top - 1) * h) * math.sin(TAU * k / n), h, (1 + (top - 1) * h) * math.cos(TAU * k / n)), (k / n * around, 0.98 - 0.96 * h),
                         {0: 0.0, 0.06: 1.0, 0.35: 0.9, 0.7: 0.4, 1: 0.0}[h] if fade else 1 - h, (math.sin(TAU * k / n), 0, math.cos(TAU * k / n)), (math.cos(TAU * k / n), 0, -math.sin(TAU * k / n))) for k in range(n + 1)] for h in heights]
    for low, high in zip(rows, rows[1:]): mesh.strip(list(zip(low, high)))
    mesh.save(name)


def meshes():
    quad = Mesh()
    quad.strip([(quad.vertex((-1, -1, 0), (0, 1)), quad.vertex((1, -1, 0), (1, 1))), (quad.vertex((-1, 1, 0), (0, 0)), quad.vertex((1, 1, 0), (1, 0)))])
    quad.save('quad.glb')
    crescent('slash.glb', -110, 70, 0.46)
    crescent('slash_edge.glb', -80, 70, 0.10)
    tube('tube.glb', 1, 2)
    tube('wall.glb', 1.06, 3, False)
    # Spikes all round, leaning a little towards and away
    mesh = Mesh()
    for k in range(16):
        a, long, w, lean = TAU * (k + R.uniform(-0.3, 0.3)) / 16, R.uniform(0.55, 1.0), R.uniform(0.07, 0.13), R.uniform(-0.5, 0.5)
        out, side = np.array((math.cos(a), math.sin(a), lean)), np.array((-math.sin(a), math.cos(a), 0))
        mesh.strip([(mesh.vertex(out * r * long - side * w, (u, 0), 1, np.cross(out, side), out), mesh.vertex(out * r * long + side * w, (u, 1), 1, np.cross(out, side), out)) for r, u in ((0.05, 0), (1, 1))])
    mesh.save('spikes.glb')
    # A tail behind +Z: crossed strips, so it has a width from every side
    mesh = Mesh()
    for side in ((1, 0, 0), (0, 1, 0)):
        side = np.array(side, float)
        mesh.strip([(mesh.vertex(-side + (0, 0, z), (0.02 + 0.97 * (1 + z), 0), 1, np.cross(side, (0, 0, 1)), (0, 0, 1)), mesh.vertex(side + (0, 0, z), (0.02 + 0.97 * (1 + z), 1), 1, np.cross(side, (0, 0, 1)), (0, 0, 1))) for z in (-1, 0)])
    mesh.save('tail.glb')
    # The same, bent round an orbit of radius 1, its head at +Z
    mesh = Mesh()
    for flat in (True, False):
        rows = []
        for s in np.linspace(0, 1, 33):
            a, w = math.radians(-125 * (1 - s)), 0.02 + 0.12 * s
            out = np.array((math.sin(a), 0, math.cos(a))); side = out if flat else np.array((0, 1.0, 0)); along = np.array((math.cos(a), 0, -math.sin(a)))
            rows.append((mesh.vertex(out - side * w, (0.02 + 0.97 * s, 0), 1, np.cross(side, along), along), mesh.vertex(out + side * w, (0.02 + 0.97 * s, 1), 1, np.cross(side, along), along)))
        mesh.strip(rows)
    mesh.save('orbit_tail.glb')
    # Where sparks come from: a small ball, the ground (upwards), and along a cut (outwards and on in its direction)
    cut = [(np.array((math.sin(a) * d, R.uniform(-0.12, 0.12), math.cos(a) * d)), np.array((math.sin(a) + math.cos(a) * 0.9, R.uniform(-0.5, 0.7), math.cos(a) - math.sin(a) * 0.9))) for a, d in zip(R.uniform(-1.1, 0.9, 40), R.uniform(0.75, 0.97, 40))]
    for name, points in (('from_ball.glb', [(p / np.linalg.norm(p), 0.12) for p in R.normal(size=(40, 3))]), ('from_cut.glb', cut), ('from_ground.glb', None)):
        mesh = Mesh()
        if name == 'from_cut.glb': spots = [(p * 2.3, n) for p, n in points]
        elif points: spots = [(n * r, n) for n, r in points]
        else: spots = [(np.array((math.sin(a) * r, 0, math.cos(a) * r)), (0, 1, 0)) for a, r in zip(R.uniform(0, TAU, 60), np.sqrt(R.uniform(0.02, 1, 60)))]
        for p, n in spots:
            t = np.cross(n, (0.3, 0.2, 0.9))
            at = [mesh.vertex(np.array(p) + np.array(o) * 0.001, (0, 0), 1, n, t) for o in ((0, 0, 0), (1, 0, 0), (0, 0, 1))]
            mesh.i += at
        mesh.save(name)


# ===== Descriptions =====

def keys(*pairs): return [{'time': t, 'value': v if isinstance(v, (int, float, list, str)) else list(v)} for t, v in pairs]


def grow(*pairs): return keys(*[(t, [v, v, v]) for t, v in pairs])


def part(name, model, texture, start, end, color, bright, **more):
    e = {'name': name, 'model': f'parts/{model}.glb', 'texture': f'parts/{texture}.png', 'start': start, 'end': end, 'blend': 'Add', 'color': color, 'brightness': bright, **more}
    if 'mask' in e: e['mask'] = f"parts/{e['mask']}.png"
    if 'emitFrom' in e: e['emitFrom'] = f"parts/{e['emitFrom']}.glb"
    return e


GROUPS = {'support': ('magic_circle', 'pillar', 'orbs', 'shield', 'charge', 'flames'), 'mood': ('petals', 'wings')}  # the rest are attacks


def write(id, order, title, help, use, main, accent, elements, bind):
    for e in elements: e.setdefault('bind', bind)
    spec = {'format': 'ffxiv-vfx-spec', 'version': 1, 'name': id, 'template': {'order': order, 'title': title, 'help': help, 'use': use, 'group': next((g for g, ids in GROUPS.items() if id in ids), 'attack'), 'main': main, 'accent': accent}, 'elements': elements}
    with open(os.path.join(OUT, id + '.json'), 'w', encoding='utf-8', newline='\n') as f: json.dump(spec, f, ensure_ascii=False, indent=1)


BILL = {'facing': 'CameraBillboard'}
CASTER, CASTER_GROUND = {'to': 'caster', 'point': 0, 'follow': True}, {'to': 'caster', 'point': 'ground', 'follow': True}
TARGET, TARGET_GROUND = {'to': 'target', 'point': 29, 'follow': True}, {'to': 'target', 'point': 'ground', 'follow': True}


def slash():
    def sweep(late=0, tilt=76): return keys(*[(t, [tilt, 0, z + late]) for t, z in ((0, -95), (2, -15), (4, 38), (7, 62), (16, 74))])
    fade = keys((0, 0), (1, 1), (7, 1), (16, 0))
    at = {'position': [0, 1.05, 0.1]}
    write('slash', 1, '刀光¦Slash', '角色身前横扫一刀：刀刃亮边、碎裂的余光和火星¦A wide cut in front of the character: a bright edge, light that breaks up behind it, and sparks', '挥砍类技能¦Weapon skills',
          [0.25, 0.6, 1.0], [0.75, 0.45, 1.0], [
        part('柔光 glow', 'slash', 'soft', 0, 18, 'main', 0.9, scale=[2.55] * 3, rotation=sweep(), alpha=fade, priority=3, **at),
        part('余光 echo', 'slash', 'slash', 2, 20, 'accent', 1.1, scale=[2.2] * 3, rotation=sweep(-14, 70), alpha=fade, mask='cracks', maskScroll=[0.6, 0.2], priority=4, **at),
        part('刀光 blade', 'slash', 'slash', 0, 17, 'main', 2.0, scale=[2.4] * 3, rotation=sweep(), alpha=keys((0, 0), (1, 1), (6, 1), (15, 0)), mask='cracks', maskScroll=[0.8, 0], priority=5, **at),
        part('刀刃 edge', 'slash_edge', 'slash', 0, 11, 'main-light', 2.4, scale=[2.42] * 3, rotation=sweep(2), alpha=keys((0, 0), (1, 1), (4, 1), (10, 0)), priority=6, **at),
        part('火星 sparks', 'quad', 'glow', 1, 24, 'accent-light', 2.0, count=22, emitFrom='from_cut', speed=0.06, life=20, position=[0, 1.05, 0.1], scale=grow((0, 0.055), (20, 0.0)), alpha=keys((0, 1), (20, 0)), priority=7, **BILL),
    ], CASTER)


def circle():
    end = 150
    show = keys((0, 0), (8, 1), (end - 20, 1), (end, 0))
    def spin(turn): return keys((0, [90, 0, 0]), (end, [90, 0, turn]))
    def flat(size): return grow((0, size * 0.25), (7, size * 1.05), (11, size), (end, size))
    up = {'position': [0, 0.03, 0]}
    write('magic_circle', 2, '地面法阵¦Magic circle', '脚下展开的两层法阵，反向旋转，四周有光幕和升起的光点¦Two layers of a circle under the feet, turning against each other, with a curtain of light and rising motes', '咏唱、增益、召唤¦Casting, buffs, summons',
          [1.0, 0.62, 0.2], [1.0, 0.85, 0.5], [
        part('外圈 outer', 'quad', 'circle_outer', 0, end, 'main', 1.5, rotation=spin(120), scale=flat(2.6), alpha=show, priority=4, **up),
        part('内圈 inner', 'quad', 'circle_inner', 3, end, 'accent', 1.3, rotation=spin(-200), scale=flat(1.75), alpha=keys((0, 0), (8, 1), (end - 23, 1), (end - 3, 0)), priority=5, **up),
        part('地面柔光 floor glow', 'quad', 'glow', 0, end, 'main', 0.5, rotation=[90, 0, 0], scale=flat(3.2), alpha=show, priority=3, **up),
        part('光幕 curtain', 'wall', 'rise', 4, end, 'main', 0.7, scale=keys((0, [2.5, 0.05, 2.5]), (12, [2.5, 1.1, 2.5]), (end - 24, [2.5, 0.9, 2.5]), (end - 4, [2.5, 0.2, 2.5])), alpha=keys((0, 0), (10, 1), (end - 24, 1), (end - 4, 0)), mask='cracks', maskScroll=[0.05, 0.12], priority=6),
        part('展开闪光 flash', 'quad', 'wave', 0, 16, 'main-light', 1.4, rotation=[90, 0, 0], scale=grow((0, 0.4), (6, 2.6), (16, 3.3)), alpha=keys((0, 1), (6, 0.8), (16, 0)), priority=7, **up),
        part('光点 motes', 'quad', 'glow', 6, end - 10, 'accent-light', 2.0, count=2, interval=4, emitFrom='from_ground', speed=0.022, life=45, scale=grow((0, 0.0), (6, 0.05), (45, 0.0)), alpha=keys((0, 1), (30, 1), (45, 0)), priority=8, **BILL),
    ], CASTER_GROUND)


def hit():
    write('hit', 3, '命中¦Hit', '命中瞬间的爆闪：星芒、尖刺、冲击环、飞溅的火星和散开的烟¦The moment of a hit: a star, spikes, a shock ring, flying sparks and smoke', '命中、打击¦Hits and impacts',
          [1.0, 0.45, 0.12], [1.0, 0.85, 0.35], [
        part('中心闪光 flash', 'quad', 'glow', 0, 8, 'white', 2.0, scale=grow((0, 0.6), (2, 1.5), (8, 0.5)), alpha=keys((0, 1), (2, 1), (8, 0)), priority=7, **BILL),
        part('星芒 star', 'quad', 'star', 0, 10, 'accent-light', 2.2, scale=grow((0, 0.5), (3, 2.1), (10, 1.3)), alpha=keys((0, 1), (4, 1), (10, 0)), rotation=[0, 0, 20], priority=8, **BILL),
        part('尖刺 spikes', 'spikes', 'spike', 0, 11, 'main', 2.4, scale=grow((0, 0.5), (3, 1.7), (11, 2.1)), alpha=keys((0, 1), (4, 1), (11, 0)), priority=6, **BILL),
        part('尖刺 spikes 2', 'spikes', 'spike', 1, 10, 'accent', 2.4, scale=grow((0, 0.3), (3, 1.1), (9, 1.4)), rotation=[0, 0, 97], alpha=keys((0, 1), (3, 1), (9, 0)), priority=6, **BILL),
        part('冲击环 ring', 'quad', 'wave', 1, 18, 'main', 1.6, scale=grow((0, 0.3), (5, 1.5), (17, 2.1)), alpha=keys((0, 1), (5, 0.8), (17, 0)), priority=5, **BILL),
        part('余晖 afterglow', 'quad', 'glow', 0, 22, 'main', 0.8, scale=grow((0, 1.0), (6, 2.0), (22, 2.3)), alpha=keys((0, 1), (6, 0.7), (22, 0)), priority=3, **BILL),
        part('火星 sparks', 'quad', 'glow', 0, 26, 'accent-light', 2.4, count=26, emitFrom='from_ball', speed=0.11, life=24, scale=grow((0, 0.07), (24, 0.0)), alpha=keys((0, 1), (12, 1), (24, 0)), priority=9, **BILL),
        part('烟 smoke', 'quad', 'smoke', 3, 34, 'main-dark', 1.0, scale=grow((0, 0.7), (31, 1.9)), rotation=keys((0, [0, 0, 0]), (31, [0, 0, 40])), alpha=keys((0, 0), (5, 0.7), (31, 0)), blend='Blend', priority=2, **BILL),
    ], TARGET)


def pillar():
    end = 80
    def column(w, h): return keys((0, [w * 0.05, h, w * 0.05]), (4, [w * 1.25, h, w * 1.25]), (9, [w, h, w]), (end - 16, [w * 0.9, h, w * 0.9]), (end, [w * 0.02, h, w * 0.02]))
    show = keys((0, 0), (3, 1), (end - 14, 1), (end, 0))
    up, soft = {'position': [0, 0.03, 0]}, {'fresnel': {'edge': [0, 0, 0, 0], 'middle': [1, 1, 1, 1], 'power': 1.0}}
    write('pillar', 4, '光柱¦Pillar of light', '从目标脚下冲起的光柱，光丝向上流动，地面有冲击环¦Light bursts up from under the target, strands running upwards, with a ring over the ground', '治疗、神圣、复活¦Healing, holy, raising',
          [1.0, 0.8, 0.35], [0.55, 0.85, 1.0], [
        part('光柱中心 core', 'quad', 'column', 0, end, 'main-light', 0.55, facing='CameraBillboardAxisY', position=[0, 3.4, 0], scale=keys((0, [0.05, 3.4, 1]), (4, [1.1, 3.4, 1]), (9, [0.85, 3.4, 1]), (end - 16, [0.75, 3.4, 1]), (end, [0.02, 3.4, 1])), alpha=show, priority=5),
        part('光丝 strands', 'tube', 'strands', 0, end, 'main', 1.5, **soft, scale=column(0.62, 6.5), scroll=[0.04, 1.3], alpha=show, priority=6),
        part('外层光丝 outer strands', 'tube', 'strands', 2, end, 'accent', 1.3, **soft, scale=column(0.95, 5.2), scroll=[-0.06, 0.8], alpha=keys((0, 0), (4, 1), (end - 18, 0.8), (end - 2, 0)), priority=4),
        part('冲击环 ring', 'quad', 'wave', 0, 22, 'main', 1.6, rotation=[90, 0, 0], scale=grow((0, 0.4), (6, 2.1), (22, 3.0)), alpha=keys((0, 1), (6, 0.9), (22, 0)), priority=3, **up),
        part('地面光 floor', 'quad', 'glow', 0, end, 'main', 1.0, rotation=[90, 0, 0], scale=grow((0, 0.6), (5, 2.2), (end, 1.6)), alpha=show, priority=2, **up),
        part('光点 motes', 'quad', 'glow', 4, end, 'accent-light', 2.2, count=2, interval=3, emitFrom='from_ground', speed=0.055, life=40, scale=grow((0, 0.0), (5, 0.06), (40, 0.0)), alpha=keys((0, 1), (28, 1), (40, 0)), priority=7, **BILL),
    ], TARGET_GROUND)


def trail():
    fly = 18
    path = {'to': 'caster', 'point': 33, 'travel': fly}
    show = keys((0, 0), (2, 1), (fly, 1))
    write('trail', 5, '飞行拖尾¦Flying trail', '光弹从自己飞向目标，身后拖着流光，到达时炸开一小下¦A bolt flies from you to the target with streaming light behind it, and bursts when it gets there', '远程、魔法飞弹¦Ranged attacks, magic missiles',
          [0.35, 0.95, 0.65], [0.85, 1.0, 0.45], [
        part('光弹 bolt', 'quad', 'glow', 0, fly, 'main-light', 2.2, scale=grow((0, 0.1), (3, 0.42), (fly, 0.38)), alpha=show, priority=7, bind=path, **BILL),
        part('光弹外晕 halo', 'quad', 'glow', 0, fly, 'main', 1.0, scale=grow((0, 0.2), (3, 0.95), (fly, 0.9)), alpha=show, priority=4, bind=path, **BILL),
        part('拖尾 tail', 'tail', 'tail', 0, fly, 'main', 2.0, scale=keys((0, [0.3, 0.3, 0.1]), (6, [0.34, 0.34, 2.6]), (fly, [0.3, 0.3, 2.8])), alpha=show, priority=6, bind=path),
        part('内层拖尾 inner tail', 'tail', 'tail', 0, fly, 'accent-light', 2.4, scale=keys((0, [0.12, 0.12, 0.1]), (6, [0.14, 0.14, 1.7]), (fly, [0.12, 0.12, 1.8])), alpha=show, priority=6, bind=path),
        part('起手闪光 launch', 'quad', 'star', 0, 8, 'accent-light', 1.8, scale=grow((0, 0.2), (2, 0.8), (8, 0.4)), alpha=keys((0, 1), (3, 1), (8, 0)), priority=8, bind={'to': 'caster', 'point': 33, 'follow': True}, **BILL),
        part('到达闪光 burst', 'quad', 'star', fly, fly + 11, 'accent-light', 2.2, scale=grow((0, 0.4), (3, 1.4), (11, 0.9)), alpha=keys((0, 1), (3, 1), (11, 0)), priority=8, **BILL),
        part('到达光环 burst ring', 'quad', 'wave', fly, fly + 15, 'main', 1.5, scale=grow((0, 0.2), (4, 1.0), (15, 1.4)), alpha=keys((0, 1), (4, 0.8), (15, 0)), priority=5, **BILL),
        part('到达火星 burst sparks', 'quad', 'glow', fly, fly + 22, 'main-light', 2.2, count=16, emitFrom='from_ball', speed=0.07, life=20, scale=grow((0, 0.06), (20, 0.0)), alpha=keys((0, 1), (20, 0)), priority=9, **BILL),
    ], TARGET)


def orbs():
    end, turn, r = 180, 72, 0.85
    show = keys((0, 0), (12, 1), (end - 16, 1), (end, 0))
    elements = []
    for n, colour in enumerate(('main', 'accent', 'main')):
        first = n / 3 * 360
        def height(t): return 1.05 + 0.10 * math.sin(TAU * t / 90 + n * 2.1)
        def at(t):
            a, out = math.radians(first + 360 * t / turn), r * min(1, 0.3 + 0.7 * t / 14)
            return [math.sin(a) * out, height(t), math.cos(a) * out]
        path = keys(*[(t, at(t)) for t in range(0, end + 1, 3)])
        elements += [
            part(f'光球 orb {n + 1}', 'quad', 'glow', 0, end, colour + '-light', 2.2, position=path, scale=grow((0, 0.0), (12, 0.17), (end, 0.15)), alpha=show, priority=7, **BILL),
            part(f'光晕 halo {n + 1}', 'quad', 'glow', 0, end, colour, 0.9, position=path, scale=grow((0, 0.0), (12, 0.45), (end, 0.4)), alpha=show, priority=5, **BILL),
            part(f'拖尾 tail {n + 1}', 'orbit_tail', 'tail', 0, end, colour, 1.8, position=keys(*[(t, [0, height(t), 0]) for t in range(0, end + 1, 9)]),
                 rotation=keys((0, [0, first, 0]), (end, [0, first + 360 * end / turn, 0])), scale=grow((0, r * 0.3), (14, r), (end, r)), alpha=keys((0, 0), (16, 1), (end - 16, 1), (end, 0)), priority=6),
        ]
    elements.append(part('光点 motes', 'quad', 'glow', 10, end - 10, 'accent-light', 1.8, count=1, interval=5, emitFrom='from_ball', speed=0.012, life=40, position=[0, 1.05, 0], scale=grow((0, 0.0), (8, 0.03), (40, 0.0)), alpha=keys((0, 1), (25, 1), (40, 0)), priority=8, **BILL))
    write('orbs', 6, '环绕光球¦Orbiting orbs', '三颗光球绕着角色转，各自拖着弧形光尾¦Three orbs circle the character, each with a curved tail of light', '增益、蓄力、常驻装饰¦Buffs, charging up, decoration',
          [0.45, 0.65, 1.0], [1.0, 0.55, 0.85], elements, CASTER)


if __name__ == '__main__':
    os.makedirs(PARTS, exist_ok=True)
    textures(); meshes()
    for make in (slash, circle, hit, pillar, trail, orbs): make()
    print(OUT)
