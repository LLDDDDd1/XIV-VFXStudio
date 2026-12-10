"""Textures, meshes and the description of the "starfall" effect. Run it, then: vfx spec starfall.json starfall_hit.json --out starfall.pmp"""
import json, math, os, struct
import numpy as np
from PIL import Image, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
R = np.random.default_rng(7)
TAU = math.pi * 2


# ===== Textures =====

def save(name, rgb, alpha):
    rgb = np.broadcast_to(rgb, alpha.shape + (3,)) if np.ndim(rgb) == 1 else rgb
    image = np.dstack([np.clip(rgb, 0, 1), np.clip(alpha, 0, 1)])
    Image.fromarray((image * 255 + 0.5).astype(np.uint8), 'RGBA').save(os.path.join(HERE, name))


def grid(w, h):
    y, x = np.mgrid[0:h, 0:w]
    return (x + 0.5) / w, (y + 0.5) / h


def noise(w, h, cells, octaves=5, tile=True):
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
        top = a[:, x0 % cx] * (1 - fx) + a[:, (x0 + 1) % cx] * fx
        low = b[:, x0 % cx] * (1 - fx) + b[:, (x0 + 1) % cx] * fx
        total += (top * (1 - fy) + low * fy) / 2 ** o
        weight += 1 / 2 ** o
    return total / weight


def mix(a, b, t): return np.asarray(a) * (1 - t[..., None]) + np.asarray(b) * t[..., None]


def textures():
    x, y = grid(256, 256)
    x, y = x * 2 - 1, y * 2 - 1
    r = np.hypot(x, y)
    edge = np.clip(1 - r, 0, 1)
    save('glow.png', np.ones(3), edge ** 2.2 + np.exp(-(r / 0.13) ** 2))
    save('band.png', np.ones(3), np.exp(-(y / 0.33) ** 2) * np.clip((1 - np.abs(y)) * 4, 0, 1))
    # Four-pointed star
    star = np.exp(-np.abs(y) * 26) * np.clip(1 - np.abs(x), 0, 1) ** 2.5 + np.exp(-np.abs(x) * 26) * np.clip(1 - np.abs(y), 0, 1) ** 2.5
    save('star.png', np.ones(3), star * 0.95 + np.exp(-(r / 0.12) ** 2) + edge ** 4 * 0.3)
    # Flat lens flare
    save('flare.png', np.ones(3), (np.exp(-np.abs(y) * 55) + 0.35 * np.exp(-np.abs(y) * 12)) * np.clip(1 - np.abs(x), 0, 1) ** 1.8 * np.clip((1 - np.abs(y)) * 4, 0, 1))
    # Light ribbon: strands that flow along u
    u, v = grid(512, 256)
    total = 0.32 * np.exp(-((v - 0.5 - 0.05 * np.sin(TAU * u)) / 0.17) ** 2) * (0.45 + noise(512, 256, (4, 8)))
    for k in range(26):
        centre = 0.5 + R.normal(0, 0.13) + R.uniform(0.01, 0.07) * np.sin(TAU * (R.integers(1, 3) * u + R.random()))
        bright = np.clip(0.45 + 0.55 * np.sin(TAU * (R.integers(1, 4) * u + R.random())), 0, 1)
        total += R.uniform(0.25, 0.9) * np.exp(-((v - centre) / R.uniform(0.004, 0.014)) ** 2) * bright
    total *= np.clip(np.minimum(v, 1 - v) * 7, 0, 1)
    save('ribbon.png', mix((0.35, 0.6, 1), (1, 1, 1), np.clip(total - 0.35, 0, 1)), total)
    # Comet: head at the right end, long tail
    u, v = grid(512, 64)
    d = np.abs(v * 2 - 1)
    tail = np.clip(u / 0.94, 0, 1) ** 2.6 * (u < 0.94)
    comet = tail * np.exp(-(d / (0.10 + 0.22 * u)) ** 2) + 1.2 * np.exp(-((u - 0.93) / 0.018) ** 2 - (d / 0.5) ** 2)
    save('comet.png', mix((0.75, 0.8, 1), (1, 1, 1), np.clip(comet, 0, 1)), comet * np.clip((1 - d) * 4, 0, 1))
    # Night sky, seamless in u
    n, m = noise(1024, 512, (4, 2), 6), noise(1024, 512, (3, 2), 5)
    sky = mix((0.006, 0.014, 0.085), (0.055, 0.05, 0.30), np.clip((n - 0.42) * 2.6, 0, 1))
    sky = sky + mix((0, 0, 0), (0.15, 0.03, 0.22), np.clip((m - 0.56) * 3.2, 0, 1)) + mix((0, 0, 0), (0.0, 0.10, 0.26), np.clip((0.44 - m) * 3, 0, 1))
    for _ in range(900):
        px, py, b = R.integers(0, 1024), R.integers(0, 512), R.random() ** 4
        sky[py, px] += b * np.array([0.7, 0.8, 1])
    save('sky.png', sky, np.ones((512, 1024)))
    # Crystal petal: bright edges, facets inside
    u, v = grid(256, 128)
    d = np.abs(v * 2 - 1)
    facet = 0.35 + 0.25 * np.sign(np.sin(TAU * (u * 2.5 + d * 1.2))) * 0.5 + 0.4 * noise(256, 128, (4, 2), 4)
    save('crystal.png', mix((0.45, 0.6, 1), (1, 0.82, 1), np.clip(u * 0.6 + d * 0.5, 0, 1)), np.clip(facet * 0.6 + np.exp(-((1 - d) / 0.14)) + np.exp(-d * 18) * 0.7, 0, 1))


# ===== Meshes =====

class Mesh:
    def __init__(self): self.p, self.n, self.t, self.uv, self.c, self.i = [], [], [], [], [], []

    def vertex(self, p, uv, c=(1, 1, 1, 1), n=(0, 0, 1), t=(1, 0, 0)):
        n, t = np.array(n, float) / np.linalg.norm(n), np.array(t, float) / np.linalg.norm(t)
        self.p.append(p); self.uv.append(uv); self.c.append(c); self.n.append(n); self.t.append((*t, 1))
        return len(self.p) - 1

    def strip(self, rows):
        for (a, b), (c, d) in zip(rows, rows[1:]): self.i += [a, b, c, b, d, c]

    def save(self, name):
        parts = [np.array(x, np.float32) for x in (self.p, self.n, self.t, self.uv, self.c)] + [np.array(self.i, np.uint32)]
        blob, views, access = b'', [], []
        for k, (a, kind) in enumerate(zip(parts, ('VEC3', 'VEC3', 'VEC4', 'VEC2', 'VEC4', 'SCALAR'))):
            views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': a.nbytes})
            access.append({'bufferView': k, 'componentType': 5125 if k == 5 else 5126, 'count': len(a), 'type': kind})
            if k == 0: access[0].update(min=a.min(0).tolist(), max=a.max(0).tolist())
            blob += a.tobytes()
        doc = {'asset': {'version': '2.0'}, 'scene': 0, 'scenes': [{'nodes': [0]}], 'nodes': [{'mesh': 0}], 'buffers': [{'byteLength': len(blob)}], 'bufferViews': views, 'accessors': access,
               'meshes': [{'primitives': [{'attributes': {'POSITION': 0, 'NORMAL': 1, 'TANGENT': 2, 'TEXCOORD_0': 3, 'COLOR_0': 4}, 'indices': 5}]}]}
        text = json.dumps(doc).encode()
        text += b' ' * (-len(text) % 4)
        with open(os.path.join(HERE, name), 'wb') as f:
            f.write(struct.pack('<4sII', b'glTF', 2, 28 + len(text) + len(blob)) + struct.pack('<I4s', len(text), b'JSON') + text + struct.pack('<I4s', len(blob), b'BIN\0') + blob)


def beam(mesh, a, b, width, uv0, uv1, color=(1, 1, 1), fade=(1, 1)):
    """Two crossed strips from a to b, so it has a width from every side."""
    a, b = np.array(a, float), np.array(b, float)
    along = (b - a) / np.linalg.norm(b - a)
    side = np.cross(along, (0, 1, 0) if abs(along[1]) < 0.9 else (1, 0, 0)); side /= np.linalg.norm(side)
    for across in (side, np.cross(along, side)):
        n = np.cross(along, across)
        mesh.strip([(mesh.vertex(p - across * width / 2, (u, 0), (*color, f), n, along), mesh.vertex(p + across * width / 2, (u, 1), (*color, f), n, along)) for p, u, f in ((a, uv0, fade[0]), ((a + b) / 2, (uv0 + uv1) / 2, 1), (b, uv1, fade[1]))])


def spline(points, count):
    p = np.array(points, float)
    p = np.vstack([2 * p[0] - p[1], p, 2 * p[-1] - p[-2]])
    out = []
    for s in np.linspace(0, len(p) - 3 - 1e-6, count):
        i, t = int(s), s % 1
        a, b, c, d = p[i:i + 4]
        out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return np.array(out)


def world(px, py, z=0): return np.array([-(px - 400) / 66, (222 - py) / 66, z])  # as seen from behind the character


def meshes():
    quad = Mesh()
    quad.strip([(quad.vertex((-1, -1, 0), (0, 1)), quad.vertex((1, -1, 0), (1, 1))), (quad.vertex((-1, 1, 0), (0, 0)), quad.vertex((1, 1, 0), (1, 0)))])
    quad.save('quad.glb')

    # Four ribbons out of one point, traced from the reference
    paths = [[(402, 220), (430, 188), (480, 130), (560, 78), (650, 62), (730, 70), (860, 30)], [(398, 220), (350, 182), (290, 128), (200, 92), (100, 72), (30, 25), (-70, -20)],
             [(403, 225), (440, 258), (500, 284), (570, 272), (625, 298), (680, 355), (740, 412), (860, 450)], [(398, 226), (368, 268), (320, 330), (240, 385), (120, 418), (20, 440), (-80, 452)]]
    for name, thick, z in (('ribbons.glb', 1.5, 0.0), ('ribbons2.glb', 0.9, 0.35), ('ribbons_soft.glb', 3.0, 0.0)):
        mesh = Mesh()
        for k, path in enumerate(paths):
            line = spline([world(x, y, (i / len(path)) ** 2 * (1.2 if k % 2 else -1.2) + z * math.sin(i + k)) for i, (x, y) in enumerate(path)], 48)
            rows = []
            # No wider than the bend allows, or the mesh folds over itself
            flat = line[:, :2]
            d1 = np.gradient(flat, axis=0); d2 = np.gradient(d1, axis=0)
            radius = np.linalg.norm(d1, axis=1) ** 3 / np.maximum(np.abs(d1[:, 0] * d2[:, 1] - d1[:, 1] * d2[:, 0]), 1e-6)
            room = np.array([min(9, radius[max(0, j - 6):j + 7].min()) for j in range(len(radius))])
            room = np.convolve(np.pad(room, 4, 'edge'), np.ones(9) / 9, 'valid')
            for j, p in enumerate(line):
                s = j / (len(line) - 1)
                along = line[min(j + 1, len(line) - 1)] - line[max(j - 1, 0)]; along /= np.linalg.norm(along)
                across = np.cross(along, (0, 0, 1)); across /= np.linalg.norm(across)
                twist = 0.5 * math.sin(s * 5 + k)
                across = across * math.cos(twist) + np.array((0, 0, 1)) * math.sin(twist)
                w = min(thick * (0.05 + 0.95 * min(1, s * 1.7) ** 0.9), 1.3 * room[j])
                c = (1, 1, 1, min(1, s * 30) * min(1, (1 - s) * 5))
                rows.append((mesh.vertex(p - across * w / 2, (s * 1.5 + k * 0.23, 0), c, np.cross(along, across), along), mesh.vertex(p + across * w / 2, (s * 1.5 + k * 0.23, 1), c, np.cross(along, across), along)))
            mesh.strip(rows)
        mesh.save(name)

    # Crystal petals bursting outwards
    mesh = Mesh()
    for k in range(22):
        a, length, w = k / 22 * TAU + R.uniform(-0.2, 0.2), R.uniform(1.2, 4.2), R.uniform(0.2, 0.6)
        out, side, z = np.array((math.cos(a), math.sin(a), R.uniform(-0.3, 0.3))), np.array((-math.sin(a), math.cos(a), R.uniform(-0.5, 0.5))), R.uniform(-0.3, 0.3)
        c = [(0.75, 0.85, 1, 1), (1, 0.75, 1, 1), (0.6, 0.7, 1, 1)][k % 3]
        rows = []
        for s in np.linspace(0, 1, 7):
            h = w * math.sin(math.pi * min(1, s ** 0.7)) / 2
            p = out * (0.2 + length * s) + (0, 0, z)
            rows.append((mesh.vertex(p - side * h, (s, 0), c), mesh.vertex(p + side * h, (s, 1), c)))
        mesh.strip(rows)
    mesh.save('petals.glb')

    # Speed lines out of the centre; each runs at its own phase
    mesh = Mesh()
    for k in range(110):
        a, near, tilt = R.random() * TAU, R.uniform(0.4, 1.6), R.uniform(-0.35, 0.35)
        d = np.array((math.cos(a), math.sin(a), tilt)); d /= np.linalg.norm(d)
        u, length = R.random(), R.uniform(5, 9)
        c = [(0.55, 0.45, 1), (0.35, 0.6, 1), (0.95, 0.55, 1), (0.9, 0.9, 1)][R.integers(0, 4)]
        beam(mesh, d * near, d * (near + length), R.uniform(0.05, 0.16), u, u + 1, c, (0, 0.6))
    mesh.save('lines.glb')

    # Places for glittering stars
    for name, count in (('stars_far.glb', 260), ('stars_near.glb', 60)):
        mesh = Mesh()
        for k in range(count):
            p = np.array((R.uniform(-8, 8), R.uniform(-2, 4.6), R.uniform(-2, 4)))
            n = p / np.linalg.norm(p)
            i = [mesh.vertex(p + o, (0, 0), n=n) for o in ((0, 0, 0), (0.001, 0, 0), (0, 0.001, 0))]
            mesh.i += i
        mesh.save(name)

    # Meteors: every line ends on the ground around the target
    fall = np.array((-0.62, -0.50, 0.60)); fall /= np.linalg.norm(fall)
    for name, count, wide, spread in (('meteors.glb', 150, (0.09, 0.2), 12), ('meteors_big.glb', 16, (0.2, 0.42), 7)):
        mesh = Mesh()
        for k in range(count):
            end = np.array((R.normal(0, spread / 3), 0.05, R.uniform(2, 24)))  # the line it hits
            length, u = R.uniform(9, 22), R.random()
            c = [(0.35, 0.5, 1), (0.5, 0.75, 1), (0.8, 0.45, 1), (0.85, 0.9, 1)][R.integers(0, 4)]
            beam(mesh, end - fall * length, end, R.uniform(*wide), u, u + R.uniform(1.2, 2), c, (0, 1))
        mesh.save(name)
    mesh = Mesh()
    beam(mesh, -fall * 26, (0, 0.05, 0), 1.2, 0, 2, (1, 1, 1), (0.5, 0.35))
    mesh.save('lance.glb')
    mesh = Mesh()
    beam(mesh, -fall * 26, (0, 0.05, 0), 2.6, 0.25, 0.75, (1, 1, 1), (0.5, 0.2))  # across the middle of a soft glow
    mesh.save('lance_glow.glb')

    # The sky, seen from inside
    mesh = Mesh()
    rows = 20
    for j in range(rows):
        ring = []
        for i in range(33):
            pair = []
            for q in (j, j + 1):
                e, a = -1.2 + q / rows * (math.pi / 2 + 1.2), i / 32 * TAU
                d = np.array((math.cos(e) * math.cos(a), math.sin(e), math.cos(e) * math.sin(a)))
                pair.append(mesh.vertex(d * 24, (i / 32 * 2, 1 - q / rows), n=-d, t=(-math.sin(a), 0, math.cos(a))))
            ring.append(tuple(pair))
        mesh.strip(ring)
    mesh.save('dome.glb')


# ===== Description =====

def keys(*pairs): return [{'time': t, 'value': v} for t, v in pairs]


def write(name, replaces, elements):
    json.dump({'format': 'ffxiv-vfx-spec', 'version': 1, 'name': name, 'replaces': replaces, 'elements': elements}, open(os.path.join(HERE, name + '.json'), 'w', encoding='utf-8'), indent=1, ensure_ascii=False)


def effect():
    """The bard's limit break: gathering while it kneels, the burst as it rises, the meteors with the arrow (frame 76)."""
    T = 28                       # frames before the burst
    C = [0, 2.0, 0]
    E = []

    def add(name, model, texture, start, end, **more): E.append({'name': name, 'model': model + '.glb', 'texture': texture + '.png', 'start': max(0, start + T), 'end': end + T, **more})

    face = {'facing': 'CameraBillboard', 'position': C}
    low = {'facing': 'CameraBillboard', 'position': keys((0, [0, 1.0, 0.2]), (20, [0, 1.1, 0.2]), (30, C))}
    ground = {'bind': {'to': 'caster', 'point': 'ground'}}
    # The limit break's sound is in the effect this replaces
    add('音效', 'quad', 'glow', -T, 270, scale=[0.01] * 3, alpha=0, sound='sound/vfx/lbk/SE_VFX_LBK_Brd_Lv3_Hatsudo_c1.scd')
    # Gathering
    add('蓄力光', 'quad', 'glow', -24, 8, **low, scale=keys((0, [.2] * 3), (22, [.8] * 3), (32, [1.6] * 3)), color=[0.4, 0.65, 1], alpha=keys((0, 0), (10, .6), (30, 1)), brightness=1.4)
    add('蓄力星芒', 'quad', 'star', -20, 8, **low, scale=keys((0, [.1] * 3), (18, [.7] * 3), (22, [.45] * 3), (28, [1.4] * 3)), color=[0.85, 0.85, 1], brightness=2)
    add('身后光翼', 'ribbons', 'ribbon', -18, 8, position=[0, 1.3, -.2], scale=keys((0, [.02, .02, .05]), (14, [.2, .22, .1]), (26, [.24, .26, .1])), scroll=[-0.8, 0], color=[0.3, 0.75, 1], alpha=keys((0, 0), (8, .8), (22, 1), (26, 0)), brightness=2)
    # The sky closes in, crystal burst
    add('星空穹顶', 'dome', 'sky', 0, 106, blend='Blend', priority=0, scroll=[0.004, 0], alpha=keys((0, 0), (9, 1), (90, 1), (106, 0)), brightness=keys((0, 1.5), (42, 1.3), (48, 0.8), (106, 0.8)))
    add('爆光核心', 'quad', 'glow', 2, 14, **face, scale=keys((0, [.4] * 3), (4, [3.4] * 3), (12, [1] * 3)), color=[0.85, 0.8, 1], alpha=keys((0, 0), (3, 1), (6, 1), (12, 0)), brightness=2.2)
    add('横向光晕', 'quad', 'flare', 3, 16, **face, scale=keys((0, [2, .8, 1]), (3, [9, 1.6, 1]), (13, [7, .5, 1])), color=[0.6, 0.6, 1], alpha=keys((0, 0), (2, 1), (13, 0)), brightness=2.5)
    add('水晶花瓣', 'petals', 'crystal', 4, 13, position=C, scale=keys((0, [.15] * 3), (3, [1.3] * 3), (9, [2.6] * 3)), alpha=keys((0, 0), (2, 1), (4, .7), (8, 0)), brightness=keys((0, 3), (4, 2), (9, 1)))
    add('粉色光雾', 'quad', 'glow', 5, 14, **face, scale=keys((0, [2] * 3), (9, [7, 4, 1])), color=[0.95, 0.4, 0.95], alpha=keys((0, 0), (2, .9), (9, 0)), brightness=1.8)
    # Ribbons
    grow = keys((0, [.12, .12, .5]), (3, [.6, .6, .8]), (7, [.92, .92, 1]), (14, [1, 1, 1]), (37, [1.1, 1.1, 1]))
    add('光带', 'ribbons', 'ribbon', 8, 46, position=C, scale=grow, scroll=[-0.9, 0], color=keys((0, [.55, .9, 1]), (10, [.35, .75, 1]), (20, [.45, .55, 1]), (37, [.5, .5, 1])), alpha=keys((0, 0), (2, 1), (34, 1), (38, 0)), brightness=keys((0, 2.6), (9, 1.9), (18, 1.1), (37, 1.2)))
    add('光带柔光', 'ribbons_soft', 'band', 8, 46, position=C, scale=grow, color=keys((0, [.25, .6, 1]), (14, [.2, .35, 1]), (37, [.25, .2, .9])), alpha=keys((0, 0), (2, .9), (12, .6), (34, .5), (38, 0)), brightness=keys((0, 1.6), (14, .7)))
    add('光带细丝', 'ribbons2', 'ribbon', 9, 46, position=C, scale=grow, scroll=[-1.6, 0], color=keys((0, [.8, 1, 1]), (18, [.75, .7, 1])), alpha=keys((0, 0), (2, 1), (33, .9), (37, 0)), brightness=keys((0, 2.2), (18, 1.1)))
    add('中心星芒', 'quad', 'star', 8, 48, **face, scale=keys((0, [1.6] * 3), (6, [.9] * 3), (28, [.8] * 3), (34, [1.8] * 3), (40, [9] * 3)), color=[0.85, 0.8, 1], brightness=2.4)
    add('中心横光', 'quad', 'flare', 10, 46, **face, scale=keys((0, [6, .35, 1]), (20, [4, .2, 1]), (36, [6, .5, 1])), color=[0.6, 0.6, 1], alpha=keys((0, 1), (10, .5), (36, .8)), brightness=1.2)
    stars = {'facing': 'CameraBillboard', 'position': [0, 0, 0], 'bind': {'to': 'caster', 'point': 29}}
    add('星点', 'quad', 'star', 8, 47, **stars, emitFrom='stars_far.glb', count=170, speed=0.02, scale=keys((0, [.05] * 3), (5, [.17] * 3), (20, [.11] * 3), (38, [.15] * 3)), color=[0.55, 0.65, 1], brightness=keys((0, 2.5), (8, 1.8), (16, 1), (24, 2), (38, 1.4)))
    add('亮星', 'quad', 'star', 8, 47, **stars, emitFrom='stars_near.glb', count=34, speed=0.03, scale=keys((0, [.1] * 3), (4, [.42] * 3), (18, [.26] * 3), (30, [.4] * 3)), color=[0.95, 0.6, 1], brightness=keys((0, 2.5), (14, 1), (22, 2.2), (38, 1.6)))
    # Speed lines, then white with the shot
    add('放射线', 'lines', 'comet', 29, 46, position=C, scale=keys((0, [.6] * 3), (14, [1.3] * 3)), scroll=[-2.2, 0], alpha=keys((0, 0), (6, .8), (14, 1)), brightness=keys((0, 1), (14, 2.4)))
    add('白闪', 'quad', 'glow', 41, 54, **face, scale=keys((0, [4] * 3), (4, [40] * 3), (13, [40] * 3)), color=[1, 1, 1], alpha=keys((0, 0), (3, 1), (6, 1), (13, 0)), brightness=keys((0, 2), (4, 4), (13, 1)), priority=15)
    # Meteors along the line in front
    add('流星雨', 'meteors', 'comet', 46, 104, **ground, scroll=[-1.1, 0], alpha=keys((0, 0), (3, 1), (44, 1), (58, 0)), brightness=1.7)
    add('大流星', 'meteors_big', 'comet', 48, 100, **ground, scroll=[-1.0, 0], alpha=keys((0, 0), (4, 1), (38, 1), (50, 0)), brightness=2)
    add('天箭柔光', 'lance_glow', 'band', 49, 98, **ground, position=[0, 0, 8], color=[0.1, 0.4, 1], alpha=keys((0, 0), (2, .9), (34, .8), (48, 0)), brightness=1.2)
    add('天箭', 'lance', 'ribbon', 49, 98, **ground, position=[0, 0, 8], scroll=[-2.5, 0], color=[0.3, 0.75, 1], alpha=keys((0, 0), (2, 1), (34, .9), (48, 0)), brightness=2.8)
    impact = {'facing': 'CameraBillboard', **ground}
    add('落点光', 'quad', 'glow', 51, 102, **impact, position=[0, .3, 8], scale=keys((0, [.5] * 3), (4, [5, 3.4, 1]), (48, [5.6, 3.8, 1])), color=[0.8, 0.45, 1], alpha=keys((0, 0), (3, .9), (36, .8), (50, 0)), brightness=1.5)
    add('地平线光', 'quad', 'flare', 51, 102, **impact, position=[0, .15, 8], scale=keys((0, [2, 1, 1]), (6, [12, 2.6, 1]), (48, [14, 2.2, 1])), color=[1, 0.42, 0.3], alpha=keys((0, 0), (3, 1), (36, .9), (50, 0)), brightness=2.6)
    add('地面火光', 'quad', 'glow', 51, 104, **ground, position=[0, .06, 12], rotation=[-90, 0, 0], scale=keys((0, [1] * 3), (8, [7, 13, 1]), (48, [8, 15, 1])), color=[1, 0.35, 0.45], alpha=keys((0, 0), (4, .9), (36, .7), (52, 0)), brightness=1.3)
    write('starfall', 'vfx/limitbreak/lbk_bard_lv3/eff/lbk_bard_lv3c0c.avfx', E)

    # On everything it hits
    T, E[:] = 0, []
    at = {'bind': {'to': 'target'}}
    mid = {'facing': 'CameraBillboard', 'position': [0, 1.2, 0], **at}
    add('命中闪光', 'quad', 'glow', 0, 14, **mid, scale=keys((0, [.5] * 3), (3, [2.6] * 3), (14, [1.2] * 3)), color=[0.7, 0.6, 1], alpha=keys((0, 1), (5, 1), (14, 0)), brightness=2.2)
    add('命中星芒', 'quad', 'star', 0, 16, **mid, scale=keys((0, [1] * 3), (3, [3.2] * 3), (16, [.6] * 3)), color=[0.9, 0.85, 1], alpha=keys((0, 1), (8, 1), (16, 0)), brightness=2.6)
    add('命中水晶', 'petals', 'crystal', 0, 16, **at, position=[0, 1.2, 0], scale=keys((0, [.1] * 3), (4, [.5] * 3), (16, [.75] * 3)), alpha=keys((0, 1), (6, .7), (16, 0)), brightness=2)
    add('命中横光', 'quad', 'flare', 0, 22, **mid, scale=keys((0, [1, .6, 1]), (4, [5, 1.2, 1]), (22, [4, .3, 1])), color=[1, 0.5, 0.6], alpha=keys((0, 1), (8, .9), (22, 0)), brightness=2.2)
    write('starfall_hit', 'vfx/limitbreak/lbk_bard_lv3/eff/lbk_bard_lv3t0c.avfx', E)


textures(); meshes(); effect()
print('ok')
