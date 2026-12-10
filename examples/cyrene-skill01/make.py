"""Cyrene's skill 01 as an FFXIV effect, from the decoded particle systems (times, sizes, colours, meshes, textures).

  python make.py <folder with hsr.py>      writes the textures, meshes and cyrene_skill01.json
  vfx spec cyrene_skill01.json --out cyrene_skill01.pmp
"""
import json, math, os, struct, sys
import numpy as np
from PIL import Image

sys.path.insert(0, sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__)))
from hsr import Prefab, resolve, obj, textures, png, mesh, curve, color, v3

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, 'parts')
os.makedirs(OUT, exist_ok=True)
R = np.random.default_rng(11)
TAU = math.tau
PRE = 'eff_avatar_cyrene_00_skill01_'
prefabs = {}


def system(where, path, index=0):
    """One particle system: (world matrix, parameters, renderer, material)."""
    if where not in prefabs: prefabs[where] = Prefab(PRE + where)
    p = prefabs[where]
    go, ps, pr, _, prk = [s for s in p.systems() if p.path(s[0]) == 'internal/' + path][index]
    return p.world(p.tr[go]), ps, pr, resolve(prk[0], pr['m_Materials'][0]), prk


# ===== Textures =====

def load(name_or_key): return np.asarray(Image.open(png(name_or_key)).convert('RGBA'), np.float32) / 255


def save(name, alpha, rgb=1.0):
    alpha = np.clip(alpha, 0, 1)
    image = np.dstack([np.broadcast_to(np.clip(rgb, 0, 1), alpha.shape + (3,)) if np.ndim(rgb) < 3 else np.clip(rgb, 0, 1), alpha])
    Image.fromarray((image * 255 + 0.5).astype(np.uint8), 'RGBA').save(os.path.join(OUT, name + '.png'))
    return f'parts/{name}.png'


def texture(mat, key='_MainTex', channel=None, cell=None, gain=1.0, power=1.0, fringe=0):
    """A texture's working channel as the alpha of a white image. cell = (columns, rows, index) cuts out one picture of a sheet."""
    k, _, _ = textures(mat)[key]
    a = load(k)
    if cell:
        c, r, i = cell
        h, w = a.shape[0] // r, a.shape[1] // c
        a = a[i // c * h:(i // c + 1) * h, i % c * w:(i % c + 1) * w]
    if channel == 'rgba': return save(obj(k)['Name'].lower() + '_rgba', a[..., :3].max(-1) * gain, a[..., :3])
    value = np.clip((a[..., 'rgba'.index(channel)] if channel else a[..., :3].mean(-1)) * gain, 0, 1) ** power
    if fringe:  # soft border, so that sheets of one picture do not show their edge
        h, w = value.shape
        y, x = np.mgrid[0:h, 0:w]
        value = value * np.clip(np.minimum(np.minimum(x, w - 1 - x) / w, np.minimum(y, h - 1 - y) / h) / fringe, 0, 1)
    return save(f"{obj(k)['Name'].lower()}_{channel or 'l'}{cell[2] if cell else ''}{int(power * 10)}", value)


# ===== Meshes =====

FRONT = 0.5  # pictures that face the camera stand this far before their point, or the body hides them


def glb(name, p, uv, i, uv2=None, c=None, n=None):
    p, uv = np.asarray(p, np.float32), np.asarray(uv, np.float32)
    k = len(p)
    if n is None: n = np.tile([0, 0, 1], (k, 1))
    n = np.asarray(n, np.float32); n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)
    t = np.cross(n, [0, 1, 0]); flat = np.linalg.norm(t, axis=1) < 1e-3; t[flat] = [1, 0, 0]; t /= np.linalg.norm(t, axis=1, keepdims=True)
    parts = [p, n, np.hstack([t, np.ones((k, 1))]), uv, uv if uv2 is None else uv2, np.ones((k, 4)) if c is None else c, np.asarray(i, np.uint32).ravel()]
    kinds = ['VEC3', 'VEC3', 'VEC4', 'VEC2', 'VEC2', 'VEC4', 'SCALAR']
    parts = [np.ascontiguousarray(x, np.uint32 if j == 6 else np.float32) for j, x in enumerate(parts)]
    blob, views, access = b'', [], []
    for j, (a, kind) in enumerate(zip(parts, kinds)):
        views.append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': a.nbytes})
        access.append({'bufferView': j, 'componentType': 5125 if j == 6 else 5126, 'count': len(a), 'type': kind})
        blob += a.tobytes()
    access[0].update(min=p.min(0).tolist(), max=p.max(0).tolist())
    doc = {'asset': {'version': '2.0'}, 'scene': 0, 'scenes': [{'nodes': [0]}], 'nodes': [{'mesh': 0}], 'buffers': [{'byteLength': len(blob)}], 'bufferViews': views, 'accessors': access,
           'meshes': [{'primitives': [{'attributes': {'POSITION': 0, 'NORMAL': 1, 'TANGENT': 2, 'TEXCOORD_0': 3, 'TEXCOORD_1': 4, 'COLOR_0': 5}, 'indices': 6}]}]}
    text = json.dumps(doc).encode(); text += b' ' * (-len(text) % 4)
    with open(os.path.join(OUT, name + '.glb'), 'wb') as f:
        f.write(struct.pack('<4sII', b'glTF', 2, 28 + len(text) + len(blob)) + struct.pack('<I4s', len(text), b'JSON') + text + struct.pack('<I4s', len(blob), b'BIN\0') + blob)
    return f'parts/{name}.glb'


def tiled(uv, entry):
    """Unity's tiling and offset; its V runs up, the game's down."""
    if entry: uv = uv * [entry[1]['X'], entry[1]['Y']] + [entry[2]['X'], entry[2]['Y']]
    return np.column_stack([uv[:, 0], 1 - uv[:, 1]])


def placed(name, s, scale=1.0, turn=None):
    """A system's own mesh, with its place in the hierarchy and its start size applied. Returns the file and where it stands."""
    w, ps, pr, mat, prk = s
    m = mesh(resolve(prk[0], pr['m_Mesh']))
    I, tex = ps['InitialModule'], textures(mat)
    size = np.array([curve(I['startSize']), curve(I['startSizeY']), curve(I['startSizeZ'])]) if I['size3D'] else np.full(3, curve(I['startSize']))
    r = turn if turn is not None else curve(I['startRotation'])
    spin = np.array([[math.cos(r), -math.sin(r), 0], [math.sin(r), math.cos(r), 0], [0, 0, 1]])
    p = ((m['p'] + v3(pr['m_Pivot'])) * size @ spin.T) @ w[:3, :3].T * scale * [-1, 1, 1]
    uv = m['uv'][:, :2]
    c = m['c'] if m['c'] is not None and m['c'].shape[1] == 4 else None
    return glb(name, p, tiled(uv, tex.get('_MainTex')), m['i'], tiled(uv, tex.get('_MaskTex') or tex.get('_NoiseTex')), c), [round(float(x), 4) for x in w[:3, 3] * [-scale, scale, scale]]


def quad(name='quad', w=1.0, h=1.0): return glb(name, [(-w / 2, -h / 2, FRONT), (w / 2, -h / 2, FRONT), (w / 2, h / 2, FRONT), (-w / 2, h / 2, FRONT)], [(0, 1), (1, 1), (1, 0), (0, 0)], [(0, 1, 2), (0, 2, 3)])


def burst(name, count, width, length, start=(0.0, 0.1), short=0.55, lean=0.0):
    """Streaks that all leave one point, flat towards the camera: what stretched billboards on a sphere look like from any side."""
    p, uv, i, c = [], [], [], []
    for k in range(count):
        a = TAU * (k + R.uniform(-0.38, 0.38)) / count + lean
        far = R.uniform(short, 1)
        d, s = np.array([math.cos(a), math.sin(a), 0]), np.array([-math.sin(a), math.cos(a), 0])
        W, L, r = R.uniform(*width), R.uniform(*length) * far, R.uniform(*start)
        o = len(p)
        z = np.array([0, 0, FRONT + k * 0.002])
        p += [d * r - s * W / 2 + z, d * r + s * W / 2 + z, d * (r + L) + s * W / 2 + z, d * (r + L) - s * W / 2 + z]
        uv += [(0, 1), (0, 0), (1, 0), (1, 1)]
        i += [(o, o + 1, o + 2), (o, o + 2, o + 3)]
    return glb(name, p, uv, i)


def scatter(name, count, spread, size, sheet=(1, 1)):
    """Small pictures around a point; scaling the whole drives them apart."""
    p, uv, i = [], [], []
    for k in range(count):
        d = R.normal(size=3); d /= np.linalg.norm(d)
        o, at, s, a = len(p), d * R.uniform(*spread) * [1, 1, 0.3] + [0, 0, FRONT], R.uniform(*size) / 2, R.uniform(0, TAU)
        x, y = np.array([math.cos(a), math.sin(a), 0]) * s, np.array([-math.sin(a), math.cos(a), 0]) * s
        p += [at - x - y, at + x - y, at + x + y, at - x + y]
        u, v = R.integers(sheet[0]) / sheet[0], R.integers(sheet[1]) / sheet[1]
        uv += [(u + du / sheet[0], v + dv / sheet[1]) for du, dv in ((0, 1), (1, 1), (1, 0), (0, 0))]
        i += [(o, o + 1, o + 2), (o, o + 2, o + 3)]
    return glb(name, p, uv, i)


def tail(name, length, width, planes=3, u=(0, 1)):
    """Crossed strips along Z, the head at the origin and the rest behind it."""
    p, uv, i, n = [], [], [], []
    for k in range(planes):
        a = math.pi * k / planes
        s = np.array([math.cos(a), math.sin(a), 0]) * width / 2
        o = len(p)
        for z, q in ((0, u[0]), (-length, u[1])):
            p += [s + [0, 0, z], -s + [0, 0, z]]; uv += [(q, 0), (q, 1)]; n += [np.cross(s, [0, 0, 1])] * 2
        i += [(o, o + 1, o + 2), (o + 1, o + 3, o + 2)]
    return glb(name, p, uv, i, n=n)


# ===== Elements =====

E = []
keys = lambda *pairs: [{'time': int(t), 'value': v} for t, v in pairs]
STEPS = (0, 0.05, 0.1, 0.18, 0.3, 0.45, 0.6, 0.75, 0.88, 1)


def add(name, s, at, model, image, bri, *, life=None, fade=None, alpha=1.0, tint=None, grow=True, position=None, **more):
    """An element with the system's own delay, life, colours and sizes over its life. at = the frame its prefab starts."""
    ps = s[1]
    I, speed = ps['InitialModule'], ps['simulationSpeed']
    n = max(3, round((life or curve(I['startLifetime']) / speed) * 30))
    start = at + round(curve(ps['startDelay']) / speed * 30)
    rgb, a, size = [], [], []
    for t in STEPS:
        c = color(I['startColor']) * (color(ps['ColorModule']['gradient'], t) if ps['ColorModule']['enabled'] else 1)
        if tint is not None: c[:3] = c[:3] * tint
        rgb.append((t * n, [round(float(x), 3) for x in c[:3]]))
        f = 1 if fade is None else min(1, max(0, (1 - t) / (1 - fade)))
        a.append((t * n, round(float(min(1, c[3] * alpha) * f), 3)))
        q = round(float(curve(ps['SizeModule']['curve'], t)) if grow and ps['SizeModule']['enabled'] else 1.0, 3)
        size.append((t * n, [max(q, 0.001)] * 3))
    a[-1] = (n, 0)
    additive = obj(s[3])['Parsed']['Floats'].get('_DstBlend', 10) == 1
    e = {'name': name, 'model': model, 'texture': image, 'start': start, 'end': start + n, 'blend': 'Add' if additive else 'Blend', 'color': keys(*rgb), 'alpha': keys(*a), 'scale': keys(*size), 'brightness': bri}
    if position is not None: e['position'] = position
    e.update(more)
    E.append(e)
    return e


def hit(at):
    K = 0.62  # the game's targets stand closer together than Star Rail's
    place = {'bind': {'to': 'target', 'point': 29}}
    face = {'facing': 'CameraBillboard', **place}
    H = lambda path, index=0: system('hit01', path, index)
    Q = quad()
    low = lambda p: [p[0], p[1] - 0.75, p[2]]  # the prefab stands on the body's middle; domes and discs go lower

    # Dark bed, then domes
    s = H('dimian_an (1)'); m, p = placed('dimian', s, K)
    add('暗底', s, at, m, texture(s[3], channel='a'), 1, position=[0, -0.95, 0], priority=0, **place)
    s = H('wave (2)'); m, p = placed('wave2', s, K)
    add('穹顶极光', s, at, m, texture(s[3], channel='rgba'), 1.5, mask=texture(s[3], '_MaskTex', power=2.5, gain=1.3), position=low(p), alpha=0.8, scroll=[0, -0.4], priority=2, **place)
    s = H('wave (3)'); m, p = placed('wave3', s, K)
    add('穹顶暗纹', s, at, m, texture(s[3], channel='g'), 1.3, life=0.95, mask=texture(s[3], '_MaskTex', power=3, gain=1.25), position=low(p), alpha=0.7, scroll=[0, -0.5], priority=1, **place)
    # Rings
    s = H('Wave_01 (1)'); m, p = placed('wave01_1', s, K * 0.7)
    add('蓝紫冲击环', s, at, m, texture(s[3], channel='a'), 1.7, position=p, priority=3, **place)
    s = H('Wave_01 (2)'); m, p = placed('wave01_2', s, K)
    add('粉色波纹', s, at, m, texture(s[3]), 1.1, mask=texture(s[3], '_MaskTex'), position=p, scroll=[0.6, 0], priority=4, **place)
    s = H('san002 (1)'); m, p = placed('san002', s, K)
    add('放射丝', s, at, m, texture(s[3], channel='a'), 1.6, position=p, priority=4, **place)
    s = H('dajikuosan01'); m, p = placed('kuosan', s, K)
    add('扩散光环', s, at, m, texture(s[3]), 2, mask=texture(s[3], '_DisTex'), maskScroll=[0, 0.9], position=p, priority=4, **place)
    # Spikes: stretched billboards from the middle outwards
    s = H('ci02')
    add('暗紫尖刺', s, at, burst('ci02', 8, (0.40, 0.62), (1.1, 1.75)), texture(s[3], channel='r', gain=1.3), 1.5, life=0.95, fade=0.4, priority=5, **face)
    s = H('Line_glow_xu_02 (2)')
    add('放射光束', s, at, burst('rays', 15, (1.6, 2.4), (3.2, 5.4)), texture(s[3], '_MaskTex', gain=1.6, fringe=0.25), 1.6, alpha=2.6, blend='Add', priority=6, **face)
    s = H('ray02-Y (4)')
    add('紫色飞溅', s, at, burst('ray02', 5, (0.45, 0.75), (1.0, 1.5), (0.05, 0.2), lean=0.5), texture(s[3], channel='a'), 1.5, priority=7, **face)
    s = H('ci (3)')
    add('蓝色尖刺', s, at, burst('ci3', 8, (0.08, 0.11), (0.28, 0.46), (0.12, 0.3), lean=0.3), texture(s[3], channel='g'), 2.2, fade=0.35, priority=8, **face)
    s = H('ci (5)', 0)
    add('粉色尖刺', s, at, burst('ci5', 7, (0.07, 0.11), (0.2, 0.38), (0, 0.04)), texture(s[3], channel='g'), 2.4, fade=0.35, priority=9, **face)
    # Light in the middle
    s = H('Glow (1)')
    add('中心辉光', s, at, Q, texture(s[3], channel='a'), 1.5, alpha=4, position=[0, 0, 0], priority=10, **face)
    E[-1]['scale'] = keys((0, [1.6] * 3), (2, [3.4] * 3), (9, [3.7] * 3)); E[-1]['blend'] = 'Add'
    s = H('glow')
    add('十字星芒', s, at, Q, texture(s[3], channel='a'), 2.8, priority=12, **face)
    E[-1]['scale'] = keys((0, [1.2] * 3), (3, [3.4] * 3), (10, [2.9] * 3), (20, [0.9] * 3)); E[-1]['blend'] = 'Add'
    s = H('sart (4)')
    add('命中闪', s, at, Q, texture(s[3], channel='r', cell=(2, 2, 2)), 4, life=0.2, alpha=14, priority=13, **face)
    E[-1]['scale'] = keys((0, [3.4] * 3), (3, [2.6] * 3), (6, [0.4] * 3))
    # Sparks and stars
    s = H('lizi')
    add('火花', s, at, burst('lizi', 46, (0.02, 0.045), (0.1, 0.4), (0.35, 1.35), 0.4), texture(H('Glow (1)')[3], channel='a'), 3, tint=[1, 0.5, 0.95], blend='Add', priority=11, **face)
    E[-1]['scale'] = keys((0, [0.15] * 3), (3, [0.95] * 3), (8, [1.45] * 3), (18, [1.75] * 3)); E[-1]['alpha'] = keys((0, 0), (1, 1), (8, 1), (15, 0))
    s = H('star shine01')
    add('闪星', s, at, scatter('stars', 14, (0.35, 1.5), (0.12, 0.42), (2, 3)), texture(s[3], channel='a'), 3, tint=[2.0, 1.8, 2.6], priority=12, **face)
    E[-1]['scale'] = keys((0, [0.7] * 3), (6, [1] * 3), (16, [1.15] * 3)); E[-1]['alpha'] = keys((0, 0), (3, 1), (6, .35), (9, 1), (12, .4), (16, 0)); E[-1]['blend'] = 'Add'
    # Crystals: each flies and turns by itself
    for path, count, speed, tints in (('bol01', 11, (2.6, 5.2), [(0.1, 0.62, 0.95), (0.45, 0.3, 1.0), (0.95, 0.3, 0.8)]), ('bol02', 4, (1.4, 3.4), [(1.0, 0.55, 0.35), (0.8, 0.4, 1.0)])):
        s = H(path)
        debris = mesh(resolve(s[4][0], s[2]['m_Mesh']))
        flat = debris['p'][debris['i']].reshape(-1, 3)  # facets, not smooth
        m = glb('crystal', flat / 0.06 * [-1, 1, 1], tiled(debris['uv'][debris['i']].reshape(-1, debris['uv'].shape[1])[:, :2] * 1.4, None), np.arange(len(flat)))
        image = textures(s[3])['_MainTex'][0]
        a = load(image); lum = np.clip(a[..., :3].mean(-1) * 0.9 + a[..., 3] * 0.5, 0, 1)
        facet = save('crystal', 0.55 + 0.45 * lum, np.clip(0.12 + (lum[..., None] ** 1.6) * [0.95, 1.0, 1.1], 0, 1))
        for k in range(count):
            d = R.normal(size=3); d[1] = abs(d[1]) * 0.8 + 0.1; d /= np.linalg.norm(d)
            v, n, g = R.uniform(*speed), int(R.uniform(16, 30)), R.uniform(2.5, 5)
            axis, spin, size = R.uniform(-180, 180, 3), R.uniform(-420, 420, 3), R.uniform(0.07, 0.2) * (1.5 if path == 'bol02' else 1)
            path_keys, scales = [], []
            for f in range(0, n + 1, 3):
                t = f / 30
                reach = v * (1 - math.exp(-3.2 * t)) / 3.2
                q = [0.02, 0.28][1] * min(1, f / 5) * (1 - max(0, f / n - 0.45) / 0.55) / 0.28
                path_keys.append((f, [round(float(x), 3) for x in d * reach + [0, -g * t * t / 2, 0]])); scales.append((f, [round(float(max(q, .01) * size * x), 4) for x in (1, 1, 1.5)]))
            E.append({'name': f'水晶{path[-1]}-{k + 1}', 'model': m, 'texture': facet, 'start': at + 2, 'end': at + 2 + n, 'blend': 'Blend', 'color': list(tints[k % len(tints)]), 'alpha': keys((0, 1), (n * .8, 1), (n, 0)), 'brightness': 1.5,
                      'position': keys(*path_keys), 'scale': keys(*scales), 'rotation': keys((0, axis.round(1).tolist()), (n, (axis + spin * n / 30).round(1).tolist())), 'priority': 9, **place})


def arrow(at, frames):
    """The star that flies: trail prefab, its head at the bound point and its tail behind."""
    place = {'bind': {'to': 'caster', 'point': 33, 'travel': frames}}
    face = {'facing': 'CameraBillboard', **place}
    T = lambda path, index=0: system('trail', path, index)
    Q, life = quad(), (frames + 3) / 30

    def put(name, s, model, image, bri, size=None, **k):
        s[1]['startDelay']['scalar'] = 0
        e = add(name, s, at, model, image, bri, life=life, grow=False, **k)
        n = e['end'] - e['start']
        top = k.get('alpha', 1)
        e['alpha'] = keys((0, 0), (1, top), (n - 3, top), (n, 0))
        if size: e['scale'] = keys((0, [size[0] * .5] * 3), (2, [size[0]] * 3), (n, [size[1]] * 3))
        else: e['scale'] = keys((0, [1, 1, .1]), (4, [1, 1, 1]))
        return e

    s = T('light_ADD_canliu_01'); put('紫色残留', s, tail('tail_long', 4.6, 1.15, 3), texture(s[3], channel='r'), 2.0, tint=[2, 4, 1.4], blend='Add', priority=5, **place)
    s = T('01'); put('箭身光', s, tail('tail_body', 2.6, 0.95, 3), texture(s[3], channel='rgba'), 1.3, tint=[1.3, 0.95, 1.2], blend='Add', priority=7, **place)
    s = T('01/02'); put('箭头弧光', s, tail('tail_head', 1.9, 0.8, 3), texture(s[3], channel='g'), 1.1, blend='Add', priority=8, position=[0, 0, 0.25], **place)
    for path, name, bri in (('05', '缠绕带一', 1.6), ('04', '缠绕带二', 1.6)):
        s = T(path)
        m, p = placed('spiral' + path, s, 1.0)
        put(name, s, m, texture(s[3], channel='a'), bri, tint=[0.8, 0.5, 1.1], mask=texture(s[3], '_MaskTex'), scroll=[1.6, 0], alpha=0.65, position=[0, 0, -0.1], priority=6, **place)
    s = T('xing/Particle System (2)'); put('横向星光', s, Q, texture(s[3], channel='r'), 2.6, (1.5, 1.9), blend='Add', priority=10, **face)
    s = T('xing/shizi'); put('星芒', s, Q, texture(s[3], channel='a'), 3, (2.6, 3.2), blend='Add', priority=11, **face)
    s = T('xing/glow', 1); put('光晕', s, Q, texture(s[3], channel='r', gain=1.4), 2.2, (1.5, 1.7), blend='Add', tint=[1.5, 1.2, 1.5], priority=9, **face)


def release(at):
    """start01, in front of the bow."""
    place = {'bind': {'to': 'caster', 'point': 0, 'follow': False}}
    face = {'facing': 'CameraBillboard', **place}
    S = lambda path: system('start01', path)
    K, Z = 0.55, 0.9
    s = S('Saw_Hit_01 (5)'); s[0][:3, 2] *= 0.1; m, p = placed('saw', s, K)
    add('出手水花', s, at - 2, m, texture(s[3], channel='a'), 2, alpha=3, tint=[0.8, 0.45, 1], blend='Add', position=[0, 1.35, Z + 0.3], priority=4, **place)
    s = S('Wave_01 (3)'); m, p = placed('muzzle', s, K * 0.75)
    add('出手气浪', s, at - 2, m, texture(s[3], channel='a'), 1.6, alpha=6, mask=texture(s[3], '_MaskTex'), scroll=[1, 0], blend='Add', position=[0, 1.35, Z + 1.3], priority=3, **place)
    s = S('suip')
    add('三角碎片', s, at - 2, scatter('suip', 15, (0.3, 1.1), (0.1, 0.26), (2, 2)), texture(s[3], channel='r'), 1.5, life=0.5, tint=[1.1, 0.75, 1.3], position=[0, 1.3, Z + 0.4], priority=6, **face)
    E[-1]['scale'] = keys((0, [0.1] * 3), (4, [0.9] * 3), (15, [1.3] * 3))
    s = S('points')
    add('起手星点', s, at - 3, scatter('points', 18, (0.3, 1.3), (0.06, 0.2)), texture(s[3], channel='g'), 2.6, position=[0, 1.3, Z + 0.4], blend='Add', priority=7, **face)
    E[-1]['scale'] = keys((0, [0.3] * 3), (5, [1] * 3), (22, [1.2] * 3))


def charge(end):
    """The star that gathers at the bow: weapona_01_jnt, stretched over the draw."""
    face = {'facing': 'CameraBillboard', 'bind': {'to': 'caster', 'point': 33, 'follow': True}}
    W = lambda path, index=0: system('weapona_01_jnt', path, index)
    Q, n = quad(), end - 5
    for name, path, channel, bri, a, b, order in (('聚光晕', 'xing (23)/glow', 'r', 2.2, 0.5, 1.5, 6), ('聚星芒', 'xing (23)/shizi', 'a', 2.8, 0.6, 2.3, 8), ('聚横光', 'xing (23)/Particle System (2)', 'r', 2.4, 0.3, 1.3, 7)):
        s = W(path)
        s[1]['startDelay']['scalar'] = 0
        e = add(name, s, 5, Q, texture(s[3], channel=channel), bri, life=n / 30, blend='Add', priority=order, **face)
        e['alpha'] = keys((0, 0), (5, .7), (n - 3, 1), (n, 0)); e['scale'] = keys((0, [a * .3] * 3), (n * .55, [(a + b) / 2] * 3), (n - 4, [b * .8] * 3), (n - 1, [b * 1.4] * 3), (n, [b] * 3))
        e['color'] = [0.72, 0.55, 1]
    s = W('Star_Line_01')
    e = add('聚拢火花', s, 6, burst('gather', 22, (0.02, 0.04), (0.1, 0.3), (0.5, 1.2), 0.4), texture(system('hit01', 'Glow (1)')[3], channel='a'), 2.6, life=(n - 4) / 30, tint=[1.4, 1.2, 1.2], blend='Add', priority=6, **face)
    m = e['end'] - e['start']
    e['scale'] = keys((0, [1.3] * 3), (m // 2, [0.5] * 3), (m // 2 + 1, [1.2] * 3), (m, [0.15] * 3)); e['alpha'] = keys((0, 0), (4, 1), (m // 2, .2), (m // 2 + 4, 1), (m, 0))


if __name__ == '__main__':
    SHOT, FLIGHT = 28, 9
    charge(SHOT + 2)
    release(SHOT)
    arrow(SHOT, FLIGHT)
    hit(SHOT + FLIGHT)
    for e in E:
        if e.get('facing'):
            for k in e['scale']: k['value'][2] = 1
    E.sort(key=lambda e: e['start'])
    with open(os.path.join(HERE, 'cyrene_skill01.json'), 'w', encoding='utf-8') as f:
        json.dump({'format': 'ffxiv-vfx-spec', 'version': 1, 'name': 'cyrene_skill01', 'replaces': 'vfx/ws/wbw_ws_s18/eff/wbw_ws18_c0g.avfx', 'elements': E}, f, ensure_ascii=False, indent=1)
    print(len(E), 'elements')
