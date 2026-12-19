"""The second set of effect templates, made like those of make.py:  python more.py

It has its own random numbers, so that the files of the first set stay as they are.
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make
from make import BILL, CASTER, CASTER_GROUND, PARTS, TARGET_GROUND, TAU, Mesh, grid, grow, keys, noise, part, save, smooth, write

make.R = R = np.random.default_rng(23)


# ===== Textures =====

def paint(name, light, alpha):
    """With light and dark of its own, for things that are not made of light."""
    light, alpha = np.clip(light, 0, 1), np.clip(alpha, 0, 1)
    Image.fromarray((np.dstack([light, light, light, alpha]) * 255 + 0.5).astype(np.uint8), 'RGBA').save(os.path.join(PARTS, name), optimize=True)


def glowing(image, size, near, far):
    """A large drawing made smaller, with light round its lines."""
    line = image.resize(size, Image.LANCZOS)
    return np.asarray(line, float) / 255 + sum(np.asarray(line.filter(ImageFilter.GaussianBlur(b)), float) / 255 * k for b, k in (near, far))


def jagged(a, b, rough, depth=7):
    """A line from a to b, broken up like lightning."""
    points = [np.array(a, float), np.array(b, float)]
    for _ in range(depth):
        out = [points[0]]
        for p, q in zip(points, points[1:]):
            d = q - p
            out += [(p + q) / 2 + np.array((-d[1], d[0])) * R.normal() * rough, q]
        points = out
    return points


def bolt(name):
    """Lightning from the top to the bottom, with branches."""
    w, h = 1024, 2048
    image = Image.new('L', (w, h), 0); d = ImageDraw.Draw(image)
    main = [np.array((np.clip(x, w * 0.2, w * 0.8), y)) for x, y in jagged((w * R.uniform(0.4, 0.6), -20), (w / 2, h + 10), 0.12)]
    d.line([tuple(q) for q in main], fill=255, width=22, joint='curve')
    for k in R.choice(np.arange(12, 95), 7, replace=False):
        start, side = main[k], R.choice((-1, 1))
        branch = jagged(start, (np.clip(start[0] + side * R.uniform(120, 330), 60, w - 60), min(h - 60, start[1] + R.uniform(180, 520))), 0.14, 5)
        for i, (a, b) in enumerate(zip(branch, branch[1:])): d.line([tuple(a), tuple(b)], fill=int(230 - 4 * i), width=max(2, int(11 * (1 - i / len(branch)))))
    x, y = grid(256, 512)
    save(name, glowing(image, (256, 512), (2.5, 0.8), (12, 1.1)) * np.clip(np.minimum(x, 1 - x) * 10, 0, 1) * np.clip(y * 12, 0, 1) * np.clip((1 - y) * 60, 0, 1))


def radial(branches, rough, width, forks):
    """Branches from the middle outwards."""
    image = Image.new('L', (1024, 1024), 0); d = ImageDraw.Draw(image)
    for k in range(branches):
        a, far = TAU * (k + R.uniform(-0.3, 0.3)) / branches, R.uniform(0.62, 0.94) * 512
        line = jagged((512, 512), (512 + math.cos(a) * far, 512 + math.sin(a) * far), rough, 5)
        for i, (p, q) in enumerate(zip(line, line[1:])): d.line([tuple(p), tuple(q)], fill=255, width=max(2, int(width * (1 - i / len(line)))))
        for i in R.integers(6, 28, forks):
            b, long = a + R.choice((-1, 1)) * R.uniform(0.5, 0.9), (1 - i / 32) * far * 0.6
            fork = jagged(line[i], line[i] + np.array((math.cos(b), math.sin(b))) * long, rough, 4)
            d.line([tuple(p) for p in fork], fill=220, width=max(2, int(width * 0.45)))
    return glowing(image, (256, 256), (1.6, 0.7), (7, 0.8))


def textures():
    bolt('bolt_a.png'); bolt('bolt_b.png')
    x, y = grid(256, 256); x, y = x * 2 - 1, y * 2 - 1
    r, a = np.hypot(x, y), np.arctan2(y, x)
    save('arcs.png', radial(9, 0.16, 13, 2) * smooth(1, 0.9, r))
    save('frost.png', (radial(14, 0.04, 11, 6) * 0.8 + smooth(0.95, 0.2, r) * noise(256, 256, (6, 6), 4) * 0.5) * smooth(1, 0.9, r))
    # A spiral drawn in to the middle
    save('swirl.png', (0.5 + 0.5 * np.cos(a * 3 + 9.0 * np.log(r + 0.12))) ** 4 * smooth(0.98, 0.45, r) * smooth(0.02, 0.2, r) + 0.5 * np.exp(-(r / 0.2) ** 2))
    # Ice: streaks along the crystal, clearer towards the tip
    u, v = grid(128, 256)
    paint('ice.png', 0.62 + 0.38 * smooth(0.3, 0.75, noise(128, 256, (6, 2), 4)), 0.95 - 0.35 * (1 - v) * noise(128, 256, (4, 3), 3))
    # Hexagons, seamless: one wide, one and a half rows high
    px, py = grid(128, 256); px, py = px * math.sqrt(3), py * 3
    near = np.full(px.shape, 9.0)
    for ox in (-math.sqrt(3), 0, math.sqrt(3)):
        for oy in (-3, 0, 3):
            for cx, cy in ((0, 0), (math.sqrt(3) / 2, 1.5)):
                dx, dy = np.abs(px - cx - ox), np.abs(py - cy - oy)
                near = np.minimum(near, np.maximum(dx, dx / 2 + dy * math.sqrt(3) / 2))
    d = math.sqrt(3) / 2 - near
    save('hex.png', np.exp(-(d / 0.05) ** 2) + 0.45 * np.exp(-d / 0.16) + 0.10)
    # Wind: streaks that climb as they go round, seamless
    rows, cols = np.mgrid[0:256, 0:256]
    save('wind.png', smooth(0.42, 0.80, noise(256, 256, (2, 16), 3)[(rows + cols) % 256, cols]) * 1.1 + 0.06)
    # A beam: along u (seamless), across v
    u, v = grid(256, 256)
    d = np.abs(v * 2 - 1)
    save('beam.png', np.exp(-(d / 0.16) ** 2) + np.exp(-(d / 0.42) ** 2) * (0.25 + 0.75 * smooth(0.35, 0.7, noise(256, 256, (3, 10), 4))) * 0.8 * np.clip((1 - d) * 5, 0, 1))
    # A tongue of fire, its foot at the bottom
    u, v = grid(128, 256)
    up = 1 - v
    sway = (noise(128, 256, (1, 3), 3) - 0.5) * 0.55 * up
    d = np.abs(u * 2 - 1 + sway) / (0.62 * np.sqrt(np.clip(up * 5, 0, 1)) * (1 - up) ** 0.85 + 0.001)
    save('flame.png', np.clip(1 - d, 0, 1) ** 0.8 * (0.5 + 0.7 * noise(128, 256, (3, 4), 4)) * np.clip(up * 8, 0, 1) * np.clip(v * 6, 0, 1) * np.clip((1 - np.abs(u * 2 - 1)) * 8, 0, 1))
    # A petal: narrow at the bottom, a notch at the top
    u, v = grid(128, 128)
    x, up = u * 2 - 1, 1 - v
    half = 0.80 * np.sin(np.pi * up ** 0.75) ** 0.7 + 0.02
    paint('petal.png', 0.72 + 0.28 * up - 0.10 * np.exp(-(x / 0.05) ** 2) - 0.06 * np.abs(np.sin(x * 14)),
          smooth(0, 0.07, half - np.abs(x)) * smooth(0.93, 0.89, up + 0.16 * np.exp(-(x / 0.12) ** 2)) * smooth(0.03, 0.07, up))
    # A feather, its quill at the bottom
    u, v = grid(128, 512)
    x, up = u * 2 - 1, 1 - v
    half = 0.86 * np.clip(up * 3.2, 0, 1) ** 0.7 * np.clip((1 - up) * 2.6, 0, 1) ** 0.55 + 0.001
    lines = 0.5 + 0.5 * np.sin(TAU * (up * 46 - np.abs(x) * 7))
    save('feather.png', smooth(0, 0.16, half - np.abs(x)) * (0.38 + 0.34 * lines + 0.45 * np.minimum(np.abs(x) / half, 1)) * 0.8
         + np.exp(-(x / 0.05) ** 2) * np.clip(up * 12, 0, 1) * np.clip((1 - up) * 8, 0, 1))


# ===== Meshes =====

def skin(mesh, rows):
    for low, high in zip(rows, rows[1:]): mesh.strip(list(zip(low, high)))


def spots(name, points):
    """Where things start from, and which way they go."""
    mesh = Mesh()
    for p, n in points:
        t = np.cross(n, (0.3, 0.2, 0.9))
        mesh.i += [mesh.vertex(np.array(p, float) + np.array(o) * 0.001, (0, 0), 1, n, t) for o in ((0, 0, 0), (1, 0, 0), (0, 0, 1))]
    mesh.save(name)


def crystals():
    """Six sides and a tip each, leaning outwards; every side has a brightness of its own."""
    mesh = Mesh()
    places = [(0, 0, 1.75, 0.27, 0.02)] + [(TAU * k / 5 + R.uniform(-0.25, 0.25), 0.36, R.uniform(1.0, 1.35), R.uniform(0.17, 0.22), R.uniform(0.28, 0.42)) for k in range(5)] \
        + [(TAU * (k + 0.5) / 8 + R.uniform(-0.2, 0.2), 0.74, R.uniform(0.5, 0.8), R.uniform(0.10, 0.15), R.uniform(0.5, 0.75)) for k in range(8)]
    for a, far, tall, w, lean in places:
        out = np.array((math.sin(a), 0, math.cos(a))); axis = out * math.sin(lean) + np.array((0, math.cos(lean), 0))
        one = np.cross(axis, (0.31, 0.2, 0.93)); one /= np.linalg.norm(one); two = np.cross(axis, one)
        turn, foot = R.uniform(0, TAU), out * far - axis * 0.15
        for k in range(6):
            sides = [math.cos(turn + TAU * j / 6) * one + math.sin(turn + TAU * j / 6) * two for j in (k, k + 1)]
            n, rows = sides[0] + sides[1], []
            light = 0.52 + 0.15 * (n[1] + 1) + R.uniform(-0.10, 0.18)
            for at, wide, v in ((0, 1.0, 0.98), (tall * 0.72, 0.82, 0.3), (tall, 0.04, 0.02)):
                rows.append(tuple(mesh.vertex(foot + axis * at + side * w * wide, ((k + j) / 6, v), 1, n, axis) for j, side in enumerate(sides)))
                shade = min(1, light + (0.22 if v < 0.1 else 0))
                for i in rows[-1]: mesh.c[i] = (shade, shade, shade, 1)
            mesh.strip(rows)
    mesh.save('crystals.glb')


def wing(name, m):
    """Towards +X (or its mirror): long feathers from the arm, shorter ones over them."""
    mesh = Mesh()
    for row, (count, long, wide) in enumerate(((11, 1.0, 0.115), (10, 0.60, 0.10), (9, 0.34, 0.085))):
        for k in range(count):
            s = k / (count - 1)
            root = np.array((0.08 + 0.86 * s, 0.10 + 0.62 * math.sin(s * 1.9) ** 1.2, -0.02 * row - 0.10 * s))
            a = math.radians(-82 + 112 * s ** 1.35)  # down near the body, up and out at the tip
            d, side = np.array((math.cos(a), math.sin(a), -0.10)), np.array((-math.sin(a), math.cos(a), 0))
            length, rows = long * (0.62 + 0.58 * math.sin(math.pi * (0.18 + 0.62 * s))), []
            for q in (0, 0.25, 0.5, 0.75, 1):
                middle = root + d * length * q + np.array((0.10 * q * q * math.cos(a), -0.13 * q * q, -0.06 * q * q))
                rows.append(tuple(mesh.vertex((middle + side * w * wide) * (m, 1, 1), (u, 0.99 - 0.98 * q), 1, (0, 0, 1), side * (m, 1, 1)) for w, u in ((-1, 0.01), (1, 0.99))))
            mesh.strip(rows)
    mesh.save(name)


def meshes():
    crystals()
    wing('wing_left.glb', 1); wing('wing_right.glb', -1)
    def round_(k, n): return math.sin(TAU * k / n), math.cos(TAU * k / n)
    # A ball of radius 1; its pattern fades out at the poles, where it is drawn together
    mesh, n, rows = Mesh(), 40, []
    for j in range(21):
        up = math.pi * (j / 20 - 0.5); c, h = math.cos(up), math.sin(up)
        rows.append([mesh.vertex((c * s, h, c * z), (k / n * 10, (1 - j / 20) * 3), float(smooth(0, 0.35, c)), (c * s, h, c * z), (z, 0, -s)) for k in range(n + 1) for s, z in (round_(k, n),)])
    skin(mesh, rows); mesh.save('ball.glb')
    # A whirlwind's funnel: thin at the ground, wide above, height 1
    mesh, n, rows = Mesh(), 48, []
    for j in range(17):
        h = j / 16; wide = 0.20 + 0.80 * h ** 1.5
        rows.append([mesh.vertex((wide * s, h, wide * z), (k / n * 2, 1.6 * (1 - h)), float(smooth(0, 0.08, h) * smooth(1, 0.6, h)), (s, -0.5, z), (z, 0, -s)) for k in range(n + 1) for s, z in (round_(k, n),)])
    skin(mesh, rows); mesh.save('funnel.glb')
    # A beam from the middle to +Z 1: three strips through its axis; and a tube round it
    along = ((0, 0.0), (0.02, 1.0), (0.85, 1.0), (1, 0.0))
    mesh = Mesh()
    for k in range(3):
        side = np.array((math.cos(math.pi * k / 3), math.sin(math.pi * k / 3), 0)); n = np.cross(side, (0, 0, 1))
        mesh.strip([(mesh.vertex(-side + (0, 0, z), (z * 3, 0.01), a, n, (0, 0, 1)), mesh.vertex(side + (0, 0, z), (z * 3, 0.99), a, n, (0, 0, 1))) for z, a in along])
    mesh.save('beam.glb')
    mesh, n = Mesh(), 32
    skin(mesh, [[mesh.vertex((s, c, z), (k / n, 3 * (1 - z)), a, (s, c, 0), (0, 0, 1)) for k in range(n + 1) for s, c in (round_(k, n),)] for z, a in along])
    mesh.save('beam_tube.glb')
    # A petal, bent along its length
    mesh = Mesh()
    mesh.strip([tuple(mesh.vertex((x, y, 0.45 * y * y), ((x + 1) / 2, (1 - y) / 2), 1, (0, -0.9 * y, 1)) for x in (-1, 1)) for y in (-1, -0.5, 0, 0.5, 1)])
    mesh.save('petal.glb')
    # All round and inwards; a ring at the feet, upwards; above, downwards; along a beam, outwards
    spots('from_around.glb', [(p * 1.25, -p) for p in (q / np.linalg.norm(q) for q in R.normal(size=(50, 3)))])
    spots('from_feet.glb', [((math.sin(a) * d, 0, math.cos(a) * d), (-math.sin(a) * 0.12, 1, -math.cos(a) * 0.12)) for a, d in zip(R.permutation(48) / 48 * TAU, R.uniform(0.30, 0.55, 48))])
    spots('from_above.glb', [((math.sin(a) * d, R.uniform(2.1, 2.9), math.cos(a) * d), (R.uniform(-0.35, 0.35), -1, R.uniform(-0.35, 0.35))) for a, d in zip(R.uniform(0, TAU, 60), np.sqrt(R.uniform(0.05, 1, 60)) * 1.6)])
    spots('from_beam.glb', [((math.sin(a) * 0.1, math.cos(a) * 0.1, z), (math.sin(a), math.cos(a), 0.8)) for a, z in zip(R.uniform(0, TAU, 50), R.uniform(0.2, 6, 50))])


# ===== Descriptions =====

UPRIGHT = {'facing': 'CameraBillboardAxisY'}
GROUND = {'rotation': [90, 0, 0], 'position': [0, 0.03, 0]}


def rim(edge, middle, power): return {'fresnel': {'edge': [edge] * 4, 'middle': [middle] * 4, 'power': power}}


def lightning():
    tall = {'position': [0, 3.3, 0], **UPRIGHT}
    def strike(w): return keys((0, [w, 3.3, 1]), (9, [w * 0.8, 3.3, 1]))
    write('lightning', 7, '落雷¦Lightning strike', '闪电从天上连劈两下，地面窜开电弧和冲击环¦Lightning strikes twice from above; arcs and a ring run over the ground', '雷系攻击、处决¦Thunder magic, finishers',
          [0.45, 0.55, 1.0], [0.80, 0.55, 1.0], [
        part('闪电 bolt', 'quad', 'bolt_a', 0, 9, 'main-light', 2.6, scale=strike(1.5), alpha=keys((0, 1), (2, 1), (3, 0.3), (4, 1), (9, 0)), priority=8, **tall),
        part('第二道闪电 bolt 2', 'quad', 'bolt_b', 6, 17, 'accent-light', 2.4, scale=strike(1.6), alpha=keys((0, 1), (2, 1), (4, 0.4), (5, 0.9), (11, 0)), priority=8, **tall),
        part('天光 sky glow', 'quad', 'column', 0, 16, 'main', 0.45, scale=keys((0, [1.6, 3.3, 1]), (16, [0.8, 3.3, 1])), alpha=keys((0, 1), (4, 0.6), (6, 1), (16, 0)), priority=4, **tall),
        part('落点闪光 flash', 'quad', 'glow', 0, 16, 'white', 1.6, position=[0, 0.35, 0], scale=grow((0, 0.8), (2, 1.5), (5, 0.8), (7, 1.5), (16, 0.5)), alpha=keys((0, 1), (3, 0.8), (7, 1), (16, 0)), priority=7, **BILL),
        part('地面电弧 arcs', 'quad', 'arcs', 1, 24, 'main-light', 2.0, scale=grow((0, 0.6), (4, 2.1), (23, 2.4)), alpha=keys((0, 1), (4, 1), (6, 0.4), (8, 1), (11, 0.5), (13, 0.8), (23, 0)), priority=6, **GROUND),
        part('冲击环 ring', 'quad', 'wave', 1, 20, 'accent', 1.5, scale=grow((0, 0.4), (6, 2.4), (19, 3.1)), alpha=keys((0, 1), (6, 0.8), (19, 0)), priority=5, **GROUND),
        part('地面余光 floor', 'quad', 'glow', 0, 34, 'main', 1.0, scale=grow((0, 1.4), (6, 2.6), (34, 2.2)), alpha=keys((0, 1), (8, 0.8), (34, 0)), priority=3, **GROUND),
        part('电火花 sparks', 'quad', 'glow', 1, 28, 'main-light', 2.4, count=24, emitFrom='from_ball', speed=0.10, life=24, position=[0, 0.3, 0], scale=grow((0, 0.06), (24, 0.0)), alpha=keys((0, 1), (6, 0.3), (9, 1), (24, 0)), priority=9, **BILL),
        part('烟 smoke', 'quad', 'smoke', 6, 50, 'main-dark', 1.0, position=keys((0, [0, 0.4, 0]), (44, [0, 1.0, 0])), scale=grow((0, 0.6), (44, 1.5)), alpha=keys((0, 0), (8, 0.5), (44, 0)), blend='Blend', priority=2, **BILL),
    ], TARGET_GROUND)


def ice():
    end = 75
    def rise(k=1.0): return keys((0, [0.5 * k, 0.02, 0.5 * k]), (3, [1.05 * k, 1.12 * k, 1.05 * k]), (6, [k, k, k]), (end, [k, k, k]))
    show = keys((0, 1), (end - 16, 1), (end, 0))
    write('ice', 8, '冰刺¦Ice spikes', '冰晶从目标脚下刺出，地面结霜，寒气散开，最后淡去¦Crystals shoot up from under the target, frost spreads, cold mist drifts off', '冰系攻击、控制¦Ice magic, binding',
          [0.45, 0.80, 1.0], [0.80, 0.95, 1.0], [
        part('冰晶 crystals', 'crystals', 'ice', 0, end, 'main', 1.25, blend='Blend', solid=True, scale=rise(), alpha=show, priority=4),
        part('冰晶亮边 rim', 'crystals', 'ice', 0, end, 'accent', 1.2, scale=rise(1.01), **rim(1, 0.15, 1.8), alpha=show, priority=5),
        part('地面霜纹 frost', 'quad', 'frost', 0, end + 10, 'accent', 1.1, scale=grow((0, 0.3), (8, 2.1), (end, 2.3)), alpha=keys((0, 0), (3, 1), (end - 10, 0.8), (end + 10, 0)), priority=3, **GROUND),
        part('冲击环 ring', 'quad', 'wave', 0, 18, 'main', 1.4, scale=grow((0, 0.4), (5, 2.0), (18, 2.7)), alpha=keys((0, 1), (5, 0.8), (18, 0)), priority=3, **GROUND),
        part('刺出闪光 flash', 'quad', 'star', 0, 10, 'accent-light', 1.5, position=[0, 0.9, 0], scale=grow((0, 0.5), (3, 1.9), (10, 1.2)), alpha=keys((0, 1), (3, 1), (10, 0)), priority=7, **BILL),
        part('冰屑 shards', 'quad', 'star', 0, 30, 'accent-light', 2.0, count=20, emitFrom='from_ball', speed=0.075, life=28, position=[0, 0.6, 0], scale=grow((0, 0.10), (28, 0.0)), rotation=keys((0, [0, 0, 0]), (28, [0, 0, 160])), alpha=keys((0, 1), (14, 1), (28, 0)), priority=8, **BILL),
        part('寒气 mist', 'quad', 'smoke', 2, end, 'accent-light', 0.9, count=1, interval=6, emitFrom='from_feet', speed=0.008, life=34, scale=grow((0, 0.4), (34, 1.1)), alpha=keys((0, 0), (10, 0.28), (34, 0)), blend='Blend', priority=2, **BILL),
    ], TARGET_GROUND)


def shield():
    end = 150
    centre = {'position': [0, 0.95, 0]}
    def size(k): return grow((0, 0.3 * k), (6, 1.08 * k), (10, k), (end - 8, k), (end, 1.12 * k))
    show = keys((0, 0), (5, 1), (end - 10, 1), (end, 0))
    write('shield', 9, '护盾¦Shield', '六角格光罩把角色包住，边缘发亮，光纹缓慢流动¦A dome of hexagons closes round the character, bright at the rim, light moving over it', '减伤、防护、无敌¦Protection and barriers',
          [0.35, 0.70, 1.0], [0.70, 0.90, 1.0], [
        part('六角格 hexes', 'ball', 'hex', 0, end, 'main', 1.2, scale=size(1.25), rotation=keys((0, [0, 0, 0]), (end, [0, 60, 0])), **rim(1, 0.4, 1.2), alpha=show, priority=6, **centre),
        part('亮边 rim', 'ball', 'strands', 0, end, 'accent', 0.35, scale=size(1.27), **rim(1, 0, 5.0), scroll=[0.02, 0.05], alpha=show, priority=5, **centre),
        part('展开闪光 flash', 'quad', 'wave', 0, 16, 'accent-light', 1.5, scale=grow((0, 0.4), (6, 1.5), (16, 2.0)), alpha=keys((0, 1), (6, 0.8), (16, 0)), priority=7, **centre, **BILL),
        part('地面光环 ground ring', 'quad', 'wave', 2, end, 'main', 0.9, scale=grow((0, 0.3), (8, 1.2), (end - 2, 1.2)), alpha=keys((0, 0), (8, 0.8), (end - 14, 0.8), (end - 2, 0)), priority=3, **GROUND),
        part('消散光环 fading ring', 'quad', 'wave', end - 8, end + 12, 'main-light', 1.2, scale=grow((0, 1.3), (20, 2.2)), alpha=keys((0, 0), (4, 0.8), (20, 0)), priority=7, **centre, **BILL),
        part('光点 motes', 'quad', 'glow', 6, end - 10, 'accent-light', 2.0, count=1, interval=4, emitFrom='from_feet', speed=0.03, life=45, scale=grow((0, 0.0), (6, 0.04), (45, 0.0)), alpha=keys((0, 1), (30, 1), (45, 0)), priority=8, **BILL),
    ], CASTER)


def charge():
    end = 90
    centre = {'position': [0, 1.1, 0]}
    write('charge', 10, '蓄力聚气¦Charge up', '光点和光环从四周往胸口收拢，光核越来越亮，最后爆开¦Motes and rings are drawn in from all round, the core grows brighter and then bursts', '蓄力、大招前摇¦Charging, before a big skill',
          [1.0, 0.45, 0.30], [1.0, 0.80, 0.40], [
        part('聚拢光点 motes', 'quad', 'glow', 0, end - 8, 'accent-light', 2.2, count=2, interval=2, emitFrom='from_around', speed=0.055, life=22, scale=grow((0, 0.0), (6, 0.055), (22, 0.02)), alpha=keys((0, 0), (5, 1), (19, 1), (22, 0)), priority=8, **centre, **BILL),
        part('收拢光环 closing rings', 'quad', 'wave', 0, end - 14, 'main', 1.0, count=1, interval=15, life=20, scale=grow((0, 1.7), (20, 0.15)), alpha=keys((0, 0), (8, 0.8), (17, 1), (20, 0)), priority=5, **centre, **BILL),
        part('旋涡 swirl', 'quad', 'swirl', 0, end, 'main', 1.1, scale=grow((0, 1.4), (end - 8, 0.95), (end, 0.1)), rotation=keys((0, [0, 0, 0]), (end, [0, 0, -900])), alpha=keys((0, 0), (20, 0.8), (end - 8, 1), (end, 0)), priority=4, **centre, **BILL),
        part('光核 core', 'quad', 'glow', 0, end, 'main-light', 2.0, scale=grow((0, 0.05), (end - 10, 0.55), (end - 3, 0.25), (end, 0.9)), alpha=keys((0, 0), (10, 1), (end, 1)), priority=7, **centre, **BILL),
        part('地面旋涡 ground swirl', 'quad', 'swirl', 0, end, 'accent', 0.9, scale=grow((0, 0.6), (20, 1.7), (end, 1.4)), rotation=keys((0, [90, 0, 0]), (end, [90, 0, -420])), position=[0, 0.03, 0], alpha=keys((0, 0), (15, 0.8), (end - 10, 1), (end, 0)), priority=3),
        part('爆发星芒 burst', 'quad', 'star', end, end + 14, 'accent-light', 2.2, scale=grow((0, 0.6), (3, 2.4), (14, 1.5)), alpha=keys((0, 1), (4, 1), (14, 0)), priority=9, **centre, **BILL),
        part('爆发光环 burst ring', 'quad', 'wave', end, end + 20, 'main', 1.7, scale=grow((0, 0.3), (6, 2.2), (20, 3.0)), alpha=keys((0, 1), (6, 0.8), (20, 0)), priority=6, **centre, **BILL),
        part('爆发火星 burst sparks', 'quad', 'glow', end, end + 26, 'accent-light', 2.4, count=26, emitFrom='from_ball', speed=0.10, life=24, scale=grow((0, 0.07), (24, 0.0)), alpha=keys((0, 1), (24, 0)), priority=9, **centre, **BILL),
    ], CASTER)


def tornado():
    end = 110
    def funnel(w, h): return keys((0, [w * 0.2, h * 0.1, w * 0.2]), (12, [w, h, w]), (end - 18, [w * 1.05, h, w * 1.05]), (end, [w * 1.5, h * 1.05, w * 1.5]))
    def turn(k): return keys((0, [0, 0, 0]), (end, [0, k, 0]))
    show = keys((0, 0), (8, 1), (end - 18, 1), (end, 0))
    write('tornado', 11, '龙卷风¦Whirlwind', '旋风从目标脚下卷起，气流向上盘旋，地面扬起尘烟¦A funnel of wind rises round the target, streaks climbing, dust thrown up at the ground', '风系攻击、击飞¦Wind magic, knock-ups',
          [0.45, 0.95, 0.70], [0.85, 1.0, 0.80], [
        part('外层气流 outer wind', 'funnel', 'wind', 0, end, 'main', 0.9, **rim(0.1, 1, 0.7), scale=funnel(1.6, 3.5), rotation=turn(-1500), scroll=[0, 0.4], alpha=show, priority=5),
        part('内层气流 inner wind', 'funnel', 'wind', 3, end, 'accent', 0.5, **rim(0.1, 1, 0.7), scale=funnel(1.05, 3.1), rotation=turn(-2300), scroll=[0, 0.7], alpha=keys((0, 0), (8, 1), (end - 21, 1), (end - 3, 0)), priority=6),
        part('地面旋涡 ground swirl', 'quad', 'swirl', 0, end, 'main', 1.0, scale=grow((0, 0.4), (10, 1.7), (end, 2.0)), rotation=keys((0, [90, 0, 0]), (end, [90, 0, -1100])), position=[0, 0.03, 0], alpha=show, priority=3),
        part('尘烟 dust', 'quad', 'smoke', 2, end - 10, 'accent', 0.7, count=1, interval=3, emitFrom='from_feet', speed=0.03, life=30, scale=grow((0, 0.3), (30, 1.0)), alpha=keys((0, 0), (8, 0.35), (30, 0)), blend='Blend', priority=2, **BILL),
        part('碎光 debris', 'quad', 'glow', 4, end - 14, 'accent-light', 2.0, count=2, interval=3, emitFrom='from_feet', speed=0.10, life=32, scale=grow((0, 0.0), (4, 0.045), (32, 0.0)), alpha=keys((0, 1), (22, 1), (32, 0)), priority=8, **BILL),
    ], TARGET_GROUND)


def beam():
    end, fire, reach = 60, 12, 7.5
    long = end - fire
    def shape(w): return keys((0, [w * 0.3, w * 0.3, 0.2]), (4, [w * 1.25, w * 1.25, reach]), (8, [w, w, reach]), (long - 10, [w * 0.9, w * 0.9, reach]), (long, [0.01, 0.01, reach]))
    show = keys((0, 1), (long - 6, 1), (long, 0))
    flicker = keys(*[(t, [0.85 + 0.15 * (t // 3 % 2)] * 3) for t in range(0, long - 5, 3)], (long, [0.1] * 3))
    write('beam', 12, '激光¦Beam', '掌心先聚光，再向前射出一道持续的光束，外面缠着流光¦Light gathers in the hand, then a steady beam shoots forward with streams wound round it', '射线、持续攻击¦Rays, channelled attacks',
          [0.30, 0.75, 1.0], [0.65, 0.50, 1.0], [
        part('聚光 gather', 'quad', 'glow', 0, fire + 2, 'main-light', 1.8, scale=grow((0, 0.05), (fire, 0.5), (fire + 2, 0.7)), alpha=keys((0, 0), (4, 1), (fire + 2, 1)), priority=8, **BILL),
        part('收拢光环 closing ring', 'quad', 'wave', 0, fire, 'accent', 1.2, scale=grow((0, 0.9), (fire, 0.1)), alpha=keys((0, 0), (4, 1), (fire, 1)), priority=6, **BILL),
        part('光束核心 core', 'beam', 'beam', fire, end, 'white', 1.2, scale=shape(0.13), scroll=[-3.0, 0], alpha=show, priority=7),
        part('光束 beam', 'beam', 'beam', fire, end, 'main', 0.9, scale=shape(0.40), scroll=[-2.2, 0], alpha=show, priority=6),
        part('缠绕流光 streams', 'beam_tube', 'wind', fire, end, 'accent', 0.65, scale=shape(0.27), rotation=keys((0, [0, 0, 0]), (long, [0, 0, 700])), scroll=[0, 1.6], alpha=show, priority=5),
        part('发射点星芒 muzzle', 'quad', 'star', fire, end, 'main-light', 1.6, scale=flicker, alpha=show, priority=8, **BILL),
        part('发射光环 muzzle ring', 'quad', 'wave', fire, fire + 14, 'main', 1.6, scale=grow((0, 0.2), (5, 0.9), (14, 1.3)), alpha=keys((0, 1), (5, 0.8), (14, 0)), priority=6, **BILL),
        part('飞散光点 motes', 'quad', 'glow', fire + 2, end - 4, 'accent-light', 2.2, count=2, interval=2, emitFrom='from_beam', speed=0.025, life=18, scale=grow((0, 0.05), (18, 0.0)), alpha=keys((0, 1), (18, 0)), priority=8, **BILL),
    ], {'to': 'caster', 'point': 33, 'follow': True})


def flames():
    end = 150
    show = keys((0, 0), (10, 1), (end - 16, 1), (end, 0))
    def tongue(w, h, life): return keys((0, [w * 0.6, h * 0.35, 1]), (life * 0.4, [w, h, 1]), (life, [w * 0.35, h * 0.8, 1]))
    write('flames', 13, '火焰气场¦Flame aura', '火舌从脚边窜起，把角色围在火光里，火星往上飘¦Tongues of fire leap up round the feet and wrap the character, embers drifting up', '爆发、狂暴、火系增益¦Bursts, rage, fire buffs',
          [1.0, 0.42, 0.10], [1.0, 0.75, 0.25], [
        part('外焰 outer flames', 'quad', 'flame', 0, end - 14, 'main', 1.3, count=2, interval=2, emitFrom='from_feet', speed=0.048, life=22, position=[0, 0.36, 0], scale=tongue(0.36, 0.78, 22), alpha=keys((0, 0), (5, 1), (13, 0.8), (22, 0)), priority=5, **UPRIGHT),
        part('内焰 inner flames', 'quad', 'flame', 2, end - 14, 'accent', 1.3, count=1, interval=2, emitFrom='from_feet', speed=0.036, life=17, position=[0, 0.24, 0], scale=tongue(0.21, 0.48, 17), alpha=keys((0, 0), (4, 1), (10, 0.8), (17, 0)), priority=6, **UPRIGHT),
        part('热浪 heat', 'tube', 'rise', 0, end, 'main', 0.8, **rim(0, 1, 1.0), scale=keys((0, [0.7, 0.1, 0.7]), (12, [0.75, 1.9, 0.75]), (end, [0.8, 1.7, 0.8])), mask='cracks', maskScroll=[0.1, 1.2], alpha=show, priority=4),
        part('地面火光 floor', 'quad', 'glow', 0, end, 'main', 1.0, scale=keys(*[(t, [1.5 + 0.08 * math.sin(t * 1.1) + 0.06 * math.sin(t * 0.47)] * 3) for t in range(0, end + 1, 5)]), alpha=show, priority=3, **GROUND),
        part('燃起光环 ring', 'quad', 'wave', 0, 18, 'accent', 1.5, scale=grow((0, 0.3), (6, 1.6), (18, 2.2)), alpha=keys((0, 1), (6, 0.8), (18, 0)), priority=4, **GROUND),
        part('火星 embers', 'quad', 'glow', 4, end - 20, 'accent-light', 2.4, count=1, interval=2, emitFrom='from_feet', speed=0.045, life=44, scale=grow((0, 0.035), (44, 0.0)), alpha=keys((0, 1), (30, 1), (44, 0)), priority=8, **BILL),
    ], CASTER_GROUND)


def petals():
    end = 240
    tumble = (((40, 0, 10), (300, 420, 130)), ((110, 60, 0), (-260, -300, 240)), ((0, 150, 60), (330, -380, -160)))
    elements = [part(f'花瓣 petals {n + 1}', 'petal', 'petal', n * 3, end - 90, colour, 1.0, blend='Blend', count=1, interval=7, emitFrom='from_above', speed=0.030, life=88, rotation=keys((0, a), (88, b)),
                     scale=[size * 0.75, size, size], alpha=keys((0, 0), (8, 1), (70, 1), (88, 0)), priority=5) for n, ((a, b), colour, size) in enumerate(zip(tumble, ('main-light', 'main', 'accent-light'), (0.105, 0.092, 0.085)))]
    elements += [
        part('地面柔光 floor', 'quad', 'glow', 0, end, 'main', 0.45, scale=grow((0, 1.2), (20, 2.2), (end, 2.2)), alpha=keys((0, 0), (20, 1), (end - 30, 1), (end, 0)), priority=3, **GROUND),
        part('光斑 sparkles', 'quad', 'star', 6, end - 50, 'accent-light', 1.8, count=1, interval=6, emitFrom='from_above', speed=0.022, life=48, scale=grow((0, 0.0), (12, 0.10), (24, 0.04), (36, 0.10), (48, 0.0)), alpha=keys((0, 0), (8, 1), (40, 1), (48, 0)), priority=7, **BILL),
    ]
    write('petals', 14, '花瓣飘落¦Falling petals', '花瓣在角色周围翻转飘落，夹着闪烁的光斑¦Petals tumble down round the character among glints of light', '出场、舞蹈、氛围¦Entrances, dances, mood',
          [1.0, 0.50, 0.68], [1.0, 0.80, 0.88], elements, CASTER_GROUND)


def wings():
    end = 180
    show = keys((0, 0), (10, 1), (end - 20, 1), (end, 0))
    def flap(m):
        def angle(t): return 62 - 50 * min(1, t / 16) ** 0.5 + (9 * math.sin(TAU * (t - 16) / 60) if t > 16 else 0)
        return keys(*[(t, [0, m * angle(t), 0]) for t in (0, 3, 6, 10, 13, 16, *range(21, end, 5), end)])
    back = {'position': [0, 1.12, -0.14]}
    elements = []
    for word, side, m in (('左', 'left', 1), ('右', 'right', -1)):
        elements += [
            part(f'{word}翼 {side} wing', f'wing_{side}', 'feather', 0, end, 'main', 0.32, rotation=flap(m), scale=grow((0, 0.3), (12, 1.22), (17, 1.15), (end, 1.15)), alpha=show, priority=6, **back),
            part(f'{word}翼光晕 {side} glow', f'wing_{side}', 'feather', 0, end, 'accent', 0.22, rotation=flap(m), scale=grow((0, 0.3), (12, 1.32), (17, 1.24), (end, 1.24)), alpha=show, priority=5, **back),
        ]
    elements += [
        part('展开闪光 flash', 'quad', 'star', 0, 14, 'accent-light', 1.8, scale=grow((0, 0.4), (5, 2.0), (14, 1.2)), alpha=keys((0, 1), (5, 1), (14, 0)), priority=7, **back, **BILL),
        part('背光 halo', 'quad', 'glow', 0, end, 'accent', 0.45, scale=grow((0, 0.4), (14, 1.3), (end, 1.2)), alpha=show, priority=3, **back, **BILL),
        part('落羽 falling feathers', 'quad', 'feather', 12, end - 60, 'main-light', 1.2, count=1, interval=14, emitFrom='from_above', speed=0.016, life=70, scale=[0.045, 0.16, 1], rotation=keys((0, [20, 0, 50]), (35, [-30, 80, 110]), (70, [25, 160, 60])), alpha=keys((0, 0), (12, 1), (55, 1), (70, 0)), priority=8),
        part('光点 motes', 'quad', 'glow', 8, end - 40, 'accent-light', 2.0, count=1, interval=4, emitFrom='from_around', speed=0.006, life=40, scale=grow((0, 0.0), (10, 0.035), (40, 0.0)), alpha=keys((0, 1), (25, 1), (40, 0)), priority=8, **back, **BILL),
    ]
    write('wings', 15, '光之羽翼¦Wings of light', '背后展开一对光翼，轻轻扇动，落下几根羽毛¦A pair of wings opens at the back and beats gently while feathers fall', '变身、翅膀装饰¦Transformations, wing decoration',
          [1.0, 0.85, 0.50], [0.65, 0.80, 1.0], elements, CASTER)


if __name__ == '__main__':
    os.makedirs(PARTS, exist_ok=True)
    textures(); meshes()
    for describe in (lightning, ice, shield, charge, tornado, beam, flames, petals, wings): describe()
