"""The galaxy of Cyrene's companion (skill 01) as the bard's limit break, from its own ribbons, nebulae, planets, meteors and shards:
the galaxy opens while the limit break is cast, the meteors leave over the bard's head when it is shot and come down on the target.

  python make.py, then: vfx spec cast.json shot.json hit.json --out galaxy.pmp
"""
import json, math, os, sys
import numpy as np
from PIL import Image, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'cyrene-skill01'))
import make as fx
from hsr import resolve, obj, textures, mesh, curve, color, v3, Prefab

fx.OUT = os.path.join(HERE, 'parts')
fx.PRE = 'eff_servant_cyreneservant_00_skill01_'
os.makedirs(fx.OUT, exist_ok=True)
keys, R = fx.keys, np.random.default_rng(5)
G = lambda path, i=0: fx.system('galaxy', path, i)
C = [0, 2.0, 0]  # where the ribbons meet
E = []


# ===== Ribbons =====

TRAILS = ['Trail01', 'Trail_b', 'Trail_c', 'Trail_D']


def ribbon(path):
    w, ps, pr, mat, prk = G(path)
    m = mesh(resolve(prk[0], pr['m_Mesh']))
    return m, (m['p'] + v3(pr['m_Pivot'])) * curve(ps['InitialModule']['startSize']) @ w[:3, :3].T + w[:3, 3]


shapes = [ribbon(t) for t in TRAILS]
tips = np.array([p[m['uv'][:, 0] < m['uv'][:, 0].min() + 0.02].mean(0) for m, p in shapes])
centre = tips.mean(0)
far = np.array([np.linalg.norm((p - centre)[:, :2], axis=1).max() for _, p in shapes])
K = 13 / far.mean()
print('tips', tips.round(1).tolist(), 'reach', far.round(1), 'scale', round(K, 3))


def ribbons(name, tile, offset, lift=0.0):
    """All four, with a layer's tiling on the first UVs and the plain ones on the second."""
    p, uv, uv2, i, n = [], [], [], [], 0
    for k, (m, q) in enumerate(shapes):
        u = m['uv'][:, :2]
        # The original camera looks along -Z, the player's along +Z.
        p.append((q - tips[k]) * K * [1, 1, -1] + [0, 0, lift + 0.02 * k])
        t = u * tile + offset + [0.23 * k, 0]
        uv.append(np.column_stack([t[:, 0], 1 - t[:, 1]]))
        uv2.append(np.column_stack([u[:, 0], 1 - u[:, 1]]) * 0.99 + 0.005)
        i.append(m['i'] + n); n += len(q)
    return fx.glb(name, np.vstack(p), np.vstack(uv), np.vstack(i), np.vstack(uv2))


def picture(mat, key, size=None):
    k, s, o = textures(mat)[key]
    im = Image.open(fx.png(k)).convert('RGBA')
    return np.asarray(im.resize(size) if size else im, np.float32) / 255, np.array([s['X'], s['Y']]), np.array([o['X'], o['Y']])


def sample(a, u, v):
    h, w = a.shape[:2]
    return a[(np.floor((1 - v) % 1 * h).astype(int)) % h, (np.floor(u % 1 * w).astype(int)) % w]


V, U = np.mgrid[0:256, 0:512]
U, V = (U + 0.5) / 512, 1 - (V + 0.5) / 256


def cover(name, mat, tint, gradient=True, cone=1.0):
    """What stays still on a ribbon: its gradient as colour, its mask as alpha, soft along the edges."""
    rgb = np.ones((256, 512, 3), np.float32)
    if gradient:
        a, s, o = picture(mat, '_MainTex')
        rgb = sample(a, np.clip(U * s[0] + o[0], 0.07, 0.97), V * s[1] + o[1])[..., :3]
    alpha = np.ones((256, 512), np.float32)
    if '_MaskTex' in textures(mat) and cone:
        a, s, o = picture(mat, '_MaskTex')
        alpha = sample(a, np.clip(U * s[0] + o[0], 0.01, 0.99), np.clip(V * s[1] + o[1], 0.01, 0.99))[..., 0] ** cone
    alpha = alpha * np.clip(np.minimum(V, 1 - V) * 8, 0, 1) * np.clip((1 - U) * 5, 0, 1) * np.clip(U * 40, 0.25, 1)
    return fx.save(name, alpha, rgb * np.array(tint))


def strands(name, mat, key='_DisTex', channel=0, gain=1.0, power=1.0):
    a, s, o = picture(mat, key)
    v = a[..., channel]
    return fx.save(name, np.clip(v / max(np.percentile(v, 99.7), 0.05) * gain, 0, 1) ** power), s, o


BLUE = np.array([0.42, 0.62, 1.0])  # what the original's grading does to the near-white gradients
GLOW = 0.58  # thirteen layers add up
START, END = 24, 160  # the cast takes 4.5 s; the game ends its effect when the shot goes
SPAN = END - START
GROW = keys((0, [0.1, 0.1, 0.5]), (3, [0.62, 0.62, 0.8]), (7, [0.92, 0.92, 1]), (14, [1, 1, 1]), (SPAN, [1.1, 1.1, 1]))


def layer(name, path, i, bri, flow=0.0, blend='Add', alpha=1.0, lift=0.0, gain=1.0, power=1.0, priority=4, channel=0, key='_DisTex', image=None, cone=1.0, start=START, end=END, tint=None):
    s = G(path, i)
    mat, n = s[3], end - start
    if image: tex, t, o = image
    else: tex, t, o = strands(f'l_{name}', mat, key, channel, gain, power)
    c = color(s[1]['InitialModule']['startColor'])[:3] * BLUE if tint is None else np.array(tint)
    E.append({'name': name, 'model': ribbons(f'r_{name}', t, o, lift), 'texture': tex, 'mask': cover(f'm_{name}', mat, c, gradient=key == '_DisTex' and image is None, cone=cone), 'start': start, 'end': end, 'blend': blend,
              'position': C, 'scale': GROW, 'scroll': [flow, 0], 'alpha': keys((0, 0), (4, alpha), (n - 6, alpha), (n, 0)), 'brightness': round(bri * (GLOW if blend == 'Add' else 1), 3), 'priority': priority})


def whole(name, mat, key='_MainTex', gain=1.0):
    """A picture with its own colours."""
    a, s, o = picture(mat, key, (1024, 512))
    return fx.save(name, a[..., 3], a[..., :3] * gain), s, o


T = 'Trail01/'
m = G(T + 'Trail01 (1)', 0)[3]
nebula = '_MainTex' in textures(m) and obj(textures(m)['_MainTex'][0])['Name'] == 'Eff_Aura_0918_02'
a, b = (0, 1) if nebula else (1, 0)  # two systems share the name
layer('星云底', T + 'Trail01 (1)', a, 1.6, flow=-0.12, alpha=0.9, image=whole('nebula', G(T + 'Trail01 (1)', a)[3], gain=1.5), priority=3)
layer('光纱', T + 'Trail01 (4)', 0, 1.3, flow=-0.35, key='_MainTex', alpha=0.7, priority=3)
layer('流丝一', 'Trail01', 0, 2.2, flow=-0.55, gain=1.4, priority=4)
layer('流丝二', T + 'Trail01 (1)', b, 2.0, flow=-0.8, gain=1.4, lift=0.05, priority=4)
layer('亮线', T + 'line', 0, 2.4, flow=-0.35, power=1.5, priority=5, cone=0.5)
layer('细亮线', T + 'line (1)', 0, 3.0, flow=-0.9, power=2.2, lift=-0.05, priority=5, cone=0.5)
layer('水光', T + 'Trail01 (2)', 0, 0.9, flow=-0.4, alpha=0.5, priority=4)
layer('流星丝', T + 'STAR2', 0, 2.6, flow=-1.3, gain=1.5, priority=5, cone=0.6)
layer('星点带', T + 'STAR3', 0, 3.2, flow=-0.3, gain=1.5, priority=6, cone=0.7)
layer('碎星带', T + 'STAR3 (1)', 0, 2.6, flow=-0.2, gain=1.2, power=1.6, priority=6, cone=0.7)
layer('陨石', T + 'Stone', 0, 0.8, flow=-0.12, blend='Blend', alpha=0.5, image=whole('stone', G(T + 'Stone')[3], gain=1.3), tint=[0.45, 0.62, 1], priority=5, lift=-0.08)
layer('亮边', T + 'Trail01flash', 0, 2.4, flow=-0.45, key='_MainTex', priority=6, cone=0.8, tint=[0.5, 0.8, 1])


# ===== Sky and planets =====

def sky():
    far_ = np.asarray(Image.open(fx.png(find('scene01', 'Eff_Aura_1000'))).convert('RGB').resize((2048, 1024)), np.float32) / 255
    stars = np.asarray(Image.open(fx.png(find('scene01', 'Eff_Nosie_256'))).convert('RGB').resize((1024, 340)), np.float32) / 255
    stars = np.concatenate([stars, stars[:, ::-1]], 1)
    stars = np.concatenate([stars] * 4)[:1024]
    cloud = np.asarray(Image.open(fx.png(find('galaxy', 'Eff_Aura_0918_02'))).convert('RGB').resize((2048, 512)), np.float32) / 255
    cloud = np.roll(np.concatenate([cloud[::-1], np.roll(cloud, 700, 1)]), 256, 0)  # a band at eye level
    soft = np.asarray(Image.fromarray((cloud * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(16)), np.float32) / 255
    return fx.save('sky', np.ones((1024, 2048)), far_ * 0.08 + stars * 0.3 + soft * [0.5, 0.2, 0.5] + cloud ** 2 * 0.15 + np.array([0.022, 0.02, 0.13]))


def find(where, name):
    """A texture by name, wherever the prefab uses it."""
    for place in dict.fromkeys((where, 'galaxy', 'scene01', 'scene02', 'bow', 'end', 'cam')):
        if place not in fx.prefabs: fx.prefabs[place] = Prefab(fx.PRE + place)
        for _, _, pr, _, prk in fx.prefabs[place].systems():
            for ref in pr['m_Materials'] if pr else []:
                mat = resolve(prk[0], ref)
                for k, _, _ in (textures(mat).values() if mat else ()):
                    if obj(k)['Name'] == name: return k
    raise KeyError(f'{where}: {name}')


def planet(index):
    a = np.asarray(Image.open(fx.png(find('galaxy', 'Eff_Object_902'))).convert('RGBA'), np.float32) / 255
    # Three moons on one sheet: cut each out by its alpha.
    h, w = a.shape[:2]
    boxes = ((0.08, 0.5, 0.17, 0.58), (0.44, 0.72, 0.55, 0.86), (0.72, 0.96, 0.3, 0.55))
    x0, x1, y0, y1 = (int(v * s) for v, s in zip(boxes[index], (w, w, h, h)))
    part = a[y0:y1, x0:x1]
    ys, xs = np.where(part[..., 3] > 0.5)
    part = part[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    part = np.asarray(Image.fromarray((part * 255).astype(np.uint8), 'RGBA').resize((256, 256)), np.float32) / 255
    return fx.save(f'planet{index}', part[..., 3], part[..., :3])


# ===== The rest of the show =====

old = {e['name']: e for e in json.load(open(os.path.join(HERE, '..', 'starfall', 'starfall.json'), encoding='utf-8'))['elements']}
for e in old.values():
    for key in ('model', 'texture', 'emitFrom'):
        if key in e: e[key] = '../starfall/' + e[key]
for name in ('光带', '光带柔光', '光带细丝', '星点', '亮星', '中心星芒', '中心横光'): old[name]['replaced'] = True
old['星空穹顶']['texture'] = sky()
old['星空穹顶']['brightness'] = keys((0, 1.4), (42, 1.2), (48, 0.8), (106, 0.8))

Q = fx.quad()


def texture_of(name, channel=None):
    a = np.asarray(Image.open(fx.png(find('galaxy', name))).convert('RGBA'), np.float32) / 255
    if channel is not None: return fx.save(name.lower(), a[..., channel])
    lum = a[..., :3].max(-1)
    return fx.save(name.lower(), lum, a[..., :3] / np.maximum(lum, 0.02)[..., None])


star, flare = texture_of('Eff_glow_614', 3), texture_of('Eff_Glow_3380_Lod')
face = {'facing': 'CameraBillboard', 'position': C}
E += [
    {'name': '中心星芒', 'model': Q, 'texture': star, 'start': START, 'end': END, **face, 'blend': 'Add', 'priority': 9, 'color': [0.85, 0.8, 1], 'brightness': 3,
     'scale': keys((0, [2.6] * 3), (6, [1.5] * 3), (SPAN - 44, [1.4] * 3), (SPAN - 34, [3] * 3), (SPAN - 22, [12] * 3), (SPAN, [14] * 3))},
    {'name': '中心横光', 'model': Q, 'texture': flare, 'start': START + 1, 'end': END - 1, **face, 'blend': 'Add', 'priority': 9, 'color': [0.7, 0.7, 1], 'brightness': 1.3,
     'scale': keys((0, [14, 6, 1]), (12, [11, 4, 1]), (SPAN - 2, [15, 6, 1])), 'alpha': keys((0, 1), (12, .8), (SPAN - 2, 1))},
]
# Moons in the distance: x to the player's left
for k, (which, x, y, z, size, shade) in enumerate(((0, 8.6, 2.4, 6, 2.5, 0.5), (1, 6.2, 0.7, 5, 0.75, 0.7), (2, 6.9, 1.0, 7, 0.45, 0.6), (0, -9.4, 0.2, 7, 2.2, 0.45), (1, -8.4, 6.2, 8, 1.3, 0.4))):
    E.append({'name': f'行星{k + 1}', 'model': Q, 'texture': planet(which), 'start': START, 'end': END, 'facing': 'CameraBillboard', 'blend': 'Blend', 'priority': 1, 'position': keys((0, [x * .9, y, z]), (SPAN, [x, y, z])),
              'scale': [size] * 3, 'color': [0.3 * shade, 0.27 * shade, 0.95 * shade], 'alpha': keys((0, 0), (6, 1), (SPAN - 4, 1), (SPAN, 0)), 'brightness': 1})
for name, hue in (('星点', None), ('亮星', None)):
    e = old[name]
    e['texture'] = star
    e['scale'] = [{'time': k['time'], 'value': [v * (1.5 if name == '星点' else 1.25) for v in k['value']]} for k in e['scale']]
    e.pop('replaced')

# Shards that leave the middle along the ribbons
s = G('bol01 (1)')
debris = mesh(resolve(s[4][0], s[2]['m_Mesh']))
flat = debris['p'][debris['i']].reshape(-1, 3)
crystal = fx.glb('crystal', flat / np.abs(flat).max() * [-1, 1, 1], fx.tiled(debris['uv'][debris['i']].reshape(-1, debris['uv'].shape[1])[:, :2] * 1.4, None), np.arange(len(flat)))
a = fx.load(textures(s[3])['_MainTex'][0])
lum = np.clip(a[..., :3].mean(-1) * 0.9 + a[..., 3] * 0.5, 0, 1)
facet = fx.save('crystal', 0.35 + 0.65 * lum, np.clip(0.25 + lum[..., None] * [0.95, 1.0, 1.1], 0, 1))
for k in range(22):
    _, p = shapes[k % 4]
    d = (p.mean(0) - centre) * [1, 1, 0]; d /= np.linalg.norm(d)
    angle = math.atan2(d[1], d[0]) + R.normal(0, 0.42)
    reach = R.uniform(1.0, 5.5)
    end = np.array([math.cos(angle) * reach, math.sin(angle) * reach * 0.8, R.uniform(-1.2, 0.6)])
    start, n = START + int(R.integers(0, 4)), SPAN - 5
    size, turn, spin = R.uniform(0.04, 0.12), R.uniform(-180, 180, 3), R.uniform(-160, 160, 3)
    E.append({'name': f'碎片{k + 1}', 'model': crystal, 'texture': facet, 'start': start, 'end': start + n, 'blend': 'Blend', 'priority': 7, 'brightness': 1.3, 'color': [[0.35, 0.75, 1], [0.7, 0.65, 1], [1, 0.75, 1]][k % 3],
              'position': keys(*((f, [round(float(x), 3) for x in np.array(C) + end * (1 - math.exp(-f / 7)) + end * f * 0.004]) for f in (0, 3, 6, 10, 16, 24, n))),
              'scale': keys((0, [0.01] * 3), (5, [size, size * .7, size * 1.4]), (n - 5, [size, size * .7, size * 1.4]), (n, [0.01] * 3)), 'alpha': keys((0, 1), (n - 4, 1), (n, 0)),
              'rotation': keys((0, turn.round(1).tolist()), (n, (turn + spin).round(1).tolist()))})

for e in E:
    if e.get('facing'):
        for k in e['scale'] if isinstance(e['scale'][0], dict) else []: k['value'][2] = 1
        if not isinstance(e['scale'][0], dict): e['scale'][2] = 1


# ===== Three effects =====

def shifted(e, by, **more):
    e = dict(e, start=e['start'] + by, end=e['end'] + by)
    e.update(more)
    return e


def write(name, replaces, elements):
    for e in elements:
        if e.get('facing'):
            for k in e['scale'] if isinstance(e['scale'], list) and isinstance(e['scale'][0], dict) else []: k['value'][2] = 1
            if isinstance(e['scale'], list) and not isinstance(e['scale'][0], dict): e['scale'][2] = 1
    elements = sorted(elements, key=lambda e: e['start'])
    with open(os.path.join(HERE, name + '.json'), 'w', encoding='utf-8') as f:
        json.dump({'format': 'ffxiv-vfx-spec', 'version': 1, 'name': f'cyrene_{name}', 'replaces': replaces, 'elements': elements}, f, ensure_ascii=False, indent=1)
    print(name, len(elements), 'elements')


# While it is cast: the bow gathers light, the sky opens, the ribbons spread and the stars come out.
cast = [old[n] for n in ('蓄力光', '蓄力星芒', '身后光翼')]
cast.append(shifted(old['星空穹顶'], -10, end=END + 4, alpha=keys((0, 0), (9, 1), (END - 18, 1)), brightness=keys((0, 1.4), (40, 1.2))))
cast += [shifted(old[n], START - 32) for n in ('爆光核心', '横向光晕', '水晶花瓣', '粉色光雾')]
cast += [shifted(old[n], START - 36, end=END) for n in ('星点', '亮星')]
cast += [shifted(old['放射线'], END - 22 - 57, end=END), shifted(old['白闪'], END - 12 - 69)]
write('cast', 'vfx/common/eff/lmba_castx3c.avfx', cast + E)


# ===== The shot: meteors leave over the bard's head and fly straight on =====

def find_any(name):
    for where in ('scene02', 'scene02_boom', 'scene03', 'galaxy', 'scene01'):
        try: return find(where, name)
        except KeyError: pass
    raise KeyError(name)


def rgba(name): return np.asarray(Image.open(fx.png(find_any(name))).convert('RGBA'), np.float32) / 255


line, grad = rgba('Eff_Line_615_03'), rgba('Eff_Gradient_056')
glow_alpha = np.clip(line[..., :3].max(-1) * 1.6, 0, 1)
tail_rgb = np.asarray(Image.fromarray((grad * 255).astype(np.uint8)).resize(line.shape[1::-1]), np.float32)[..., :3] / 255
meteor_tex = fx.save('meteor', glow_alpha, np.clip(tail_rgb * 0.7 + glow_alpha[..., None] ** 3 * 0.6, 0, 1))
star_tex = star


def pack(name, count, spread, lengths, width, direction=(0, 0, 1), seed=0):
    """Streaks that fly together: crossed strips with the head at the front, and a star on each head."""
    rng = np.random.default_rng(seed)
    d = np.array(direction, float); d /= np.linalg.norm(d)
    side = np.cross(d, [0, 1, 0] if abs(d[1]) < 0.9 else [1, 0, 0]); side /= np.linalg.norm(side)
    up = np.cross(side, d)
    p, uv, i, hp, huv, hi = [], [], [], [], [], []
    for _ in range(count):
        at = (rng.uniform(-1, 1, 3) * spread)
        head, L, w = at, rng.uniform(*lengths), width * rng.uniform(0.6, 1.3)
        for across in (side, up):
            o = len(p)
            p += [head - d * L - across * w, head - d * L + across * w, head + across * w, head - across * w]
            uv += [(0, 1), (0, 0), (1, 0), (1, 1)]
            i += [(o, o + 1, o + 2), (o, o + 2, o + 3)]
        s = w * rng.uniform(2.5, 5)
        for a, b in ((side, up), (side, d), (up, d)):
            o = len(hp)
            hp += [head - a * s - b * s, head + a * s - b * s, head + a * s + b * s, head - a * s + b * s]
            huv += [(0, 1), (1, 1), (1, 0), (0, 0)]
            hi += [(o, o + 1, o + 2), (o, o + 2, o + 3)]
    return fx.glb(name, p, uv, i), fx.glb(name + '_head', hp, huv, hi)


def volley(name, at, start, travel, frames, count, spread, lengths, width, colour, seed, bind, direction=(0, 0, 1), bri=2.2):
    streaks, heads = pack(name, count, spread, lengths, width, direction, seed)
    move = keys((0, at), (frames, list(np.array(at) + np.array(direction) / np.linalg.norm(direction) * travel)))
    fade = keys((0, 0), (2, 1), (frames - 4, 1), (frames, 0))
    return [{'name': name, 'model': streaks, 'texture': meteor_tex, 'start': start, 'end': start + frames, 'blend': 'Add', 'priority': 8, 'color': colour, 'brightness': bri, 'position': move, 'alpha': fade, 'bind': bind},
            {'name': name + '星', 'model': heads, 'texture': star_tex, 'start': start, 'end': start + frames, 'blend': 'Add', 'priority': 9, 'color': [0.8, 0.85, 1], 'brightness': bri * 1.2, 'position': move, 'alpha': fade, 'bind': bind}]


SHOT = 70
over = {'to': 'caster', 'point': 0, 'follow': False}  # where the bard stood, not where the bow turns
shot = [old['音效'], shifted(old['星空穹顶'], -28, end=SHOT + 56, alpha=keys((0, 1), (SHOT + 30, 1), (SHOT + 56, 0)), brightness=keys((0, 1.2), (SHOT, 1.2), (SHOT + 10, 0.9)))]
shot += [shifted(old[n], SHOT - 30) for n in ('爆光核心', '横向光晕', '粉色光雾')]
colours = ([0.45, 0.65, 1], [0.7, 0.5, 1], [0.4, 0.85, 1], [0.95, 0.6, 1])
# From the sky behind the bard, over its head and down to the ground ahead, where the target is
DOWN = np.array([0, -0.55, 1])
for k, (dt, y, x) in enumerate(((0, 13, 0), (2, 16, -3.0), (4, 11, 2.6), (6, 18, 1.0), (8, 14, -4.2), (10, 12, 3.8), (13, 17, -0.8), (16, 13, 1.8), (19, 15, -2.2), (23, 12, 3.0), (27, 16, 0.4))):
    travel = (y + 1) / 0.55 * np.linalg.norm(DOWN)  # a little into the ground, where the burst hides the end
    shot += volley(f'流星{k + 1}', [x, y, -14], SHOT + dt, travel, int(travel / 2.4), 12, np.array([3.4, 1.6, 6]), (6, 14), 0.12, colours[k % 4], k, over, tuple(DOWN), bri=2.8)
# A pale sky over the meteors
haze = fx.save('haze', np.asarray(Image.open(fx.png(find_any('Eff_Glow_202'))).convert('L'), np.float32) / 255 * 0.9)
for k, (y, z, c) in enumerate(((8.5, 14, [0.25, 0.75, 1]), (7.0, 26, [0.5, 0.45, 1]))):
    shot.append({'name': f'天光{k + 1}', 'model': Q, 'texture': haze, 'start': SHOT + 2, 'end': SHOT + 44, 'blend': 'Add', 'priority': 2, 'bind': over, 'position': [0, y, z], 'rotation': [90, 0, 0],
                 'scale': keys((0, [8, 6, 1]), (20, [40, 26, 1])), 'color': c, 'alpha': keys((0, 0), (8, .8), (30, .7), (42, 0)), 'brightness': 1.2})
write('shot', 'vfx/limitbreak/lbk_bard_lv3/eff/lbk_bard_lv3c0c.avfx', shot)


# ===== The hit: meteors come down on the target and the ground bursts =====

ground = {'to': 'target', 'point': 'ground'}
fall = (0.1, -1, 0.55)
hit = []
for k in range(4):
    hit += volley(f'坠星{k + 1}', list(-np.array(fall) / np.linalg.norm(fall) * 30 + [0, 0.5, 0]), k * 2, 32, 12, 7, np.array([2.2, 1.0, 2.2]), (6, 14), 0.09, colours[k % 4], 20 + k, ground, fall, 2.4)


def picture_named(name, channel=None, gain=1.0):
    a = rgba(name)
    if channel == 'rgba':
        lum = a[..., :3].max(-1)
        return fx.save(name.lower() + '_c', np.clip(lum * gain, 0, 1), a[..., :3] / np.maximum(lum, 0.02)[..., None])
    return fx.save(f'{name.lower()}_{channel}', np.clip((a[..., 'rgba'.index(channel)] if channel else a[..., :3].max(-1)) * gain, 0, 1))


def dome(name, rings=12, sides=32):
    p, uv, i = [], [], []
    for r in range(rings + 1):
        v = r / rings
        for s in range(sides + 1):
            u = s / sides
            a, h = u * math.tau, v * math.pi / 2
            p.append((math.cos(a) * math.cos(h), math.sin(h), math.sin(a) * math.cos(h))); uv.append((u * 3, 1 - v))
    for r in range(rings):
        for s in range(sides):
            a, b = r * (sides + 1) + s, (r + 1) * (sides + 1) + s
            i += [(a, b, a + 1), (a + 1, b, b + 1)]
    return fx.glb(name, p, uv, i, n=p)


T0 = 8  # the meteors land
K = 0.024  # Star Rail's units to metres


def disc(name, rim, centre, rim_rgb, centre_rgb, noise=0.45, size=256):
    """A sphere as its rim light shows it from any side: light at the edge, less in the middle, streaked by the original's noise."""
    y, x = (np.mgrid[0:size, 0:size] + 0.5) / size * 2 - 1
    r = np.hypot(x, y)
    angle = (np.arctan2(y, x) / math.tau) % 1
    n = sample(rgba('Eff_Nosie_1630')[..., 0], angle * 3, np.clip(r, 0, 1) * 3)
    shape = (np.clip(r, 0, 1) ** rim * (1 - centre) + centre) * np.clip((1 - r) * 14, 0, 1)
    shape *= 1 - noise + noise * n * 1.6
    t = np.clip(r, 0, 1)[..., None] ** 2
    return fx.save(name, np.clip(shape, 0, 1), np.array(centre_rgb) * (1 - t) + np.array(rim_rgb) * t)


def grows(life, top, delay_fade=20):
    """The original's size over life (0 to 3 over 2.5 s), towards a radius of top metres."""
    curve_ = (0, 0.4, 0.56, 0.88, 1.29, 2.71, 3.0)
    steps = (0, 0.05, 0.1, 0.25, 0.5, 0.75, 1)
    return keys(*((t * life, [max(0.02, top * c / 3)] * 3) for t, c in zip(steps, curve_)))


n1630 = rgba('Eff_Nosie_1630')[..., 0]
streaks = fx.save('n1630', np.clip(0.45 + n1630 * 0.9, 0, 1))  # the original's noise over its spheres
flash41, cross40 = picture_named('Eff_Glow_41', 'g'), picture_named('Eff_Glow_40', 'g')
# Where the original's meteors land, around the main one: x across, z away, delay in seconds, size of its shell
centre = np.array([32.7, 287.0])
impacts = [((32.7, 287), 0.05, 125 * 2.42), ((-139.5, 370.7), 0.05, 150 * 0.7), ((140.3, 435.3), 0.05, 150 * 0.8), ((-76.7, 372.3), 0.0, 175 * 1.7),
           ((-89.3, 723.7), 0.05, 150 * 2.0), ((179.1, 774.5), 0.05, 150 * 2.0), ((226.4, 564.1), 0.3, 150 * 1.7), ((-313.2, 534.8), 0.05, 150 * 2.2), ((-483.8, 613.6), 0.4, 150 * 1.4)]
LIFE = 75
for k, ((x, z), delay, size) in enumerate(impacts):
    at = list(((np.array([x, z]) - centre) * [K, K * 0.5]).round(2))  # less deep: the target may face any way
    place = [at[0], 0.2, at[1]]
    top = size * 0.23 * 3 * K * 0.5  # the original is seen from hundreds of units away
    start = T0 + round(delay * 30)
    end_fade = keys((0, 0.9), (LIFE * 0.4, 0.75), (LIFE - 6, 0.15), (LIFE, 0))
    hemi = dome('dome')
    rise = lambda r: [{'time': k_['time'], 'value': [v * f for v, f in zip(k_['value'], (1, 0.8, 1))]} for k_ in grows(LIFE, r)]
    hit += [
        {'name': f'爆点{k + 1}', 'model': hemi, 'texture': streaks, 'start': start, 'end': start + LIFE, 'bind': ground, 'position': place, 'blend': 'Add', 'priority': 10, 'scroll': [-0.25, 0],
         'fresnel': {'edge': [1, 0.62, 0.28, 1], 'middle': [1, 0.86, 0.6, 0.18], 'power': 1.6}, 'color': [1, 0.85, 0.6], 'scale': rise(top), 'alpha': end_fade, 'brightness': 2.4},
        {'name': f'爆点{k + 1}烟', 'model': hemi, 'texture': streaks, 'start': start + 2, 'end': start + LIFE, 'bind': ground, 'position': place, 'blend': 'Blend', 'priority': 9,
         'fresnel': {'edge': [1, 1, 1, 0], 'middle': [1, 1, 1, 1], 'power': 1}, 'color': [0.21, 0.02, 0.02], 'scale': rise(top * 0.85), 'alpha': keys((0, 0.45), (LIFE * 0.4, 0.3), (LIFE - 6, 0.05), (LIFE, 0)), 'brightness': 1},
        {'name': f'爆点{k + 1}芯', 'model': hemi, 'texture': streaks, 'start': start + 1, 'end': start + LIFE, 'bind': ground, 'position': place, 'blend': 'Add', 'priority': 11, 'scroll': [0.4, 0],
         'fresnel': {'edge': [1, 1, 1, 1], 'middle': [0.1, 0.15, 0.6, 0.2], 'power': 2.2}, 'color': [0.8, 0.85, 1], 'scale': rise(top * 0.75), 'alpha': keys((0, 0.8), (LIFE * 0.4, 0.45), (LIFE - 6, 0.05), (LIFE, 0)), 'brightness': 1.4},
    ]
# Flashes where they land, a little after
for k, ((x, z), delay, size) in enumerate((((24.7, 288), 0.3, 50 * 10.1), ((83.7, 278.4), 0.2, 50 * 6.2), ((-80.6, 305.1), 0.3, 50 * 4.3), ((18.7, 327), 0.5, 50 * 6.8), ((98.7, 343), 0.5, 50 * 3.6))):
    at = ((np.array([x, z]) - centre) * [K, K * 0.5]).round(2)
    s = size * K * 0.5
    start = T0 + round(delay * 30)
    hit.append({'name': f'闪光{k + 1}', 'model': Q, 'texture': flash41, 'start': start, 'end': start + 6, 'facing': 'CameraBillboard', 'bind': ground, 'position': [at[0], 0.5, at[1]], 'blend': 'Add', 'priority': 12,
                'color': [0.77, 0.86, 1], 'scale': keys((0, [s * 0.4] * 3), (2, [s] * 3), (6, [s * 0.7] * 3)), 'alpha': keys((0, 1), (3, 1), (6, 0)), 'brightness': 2.6})
# Crosses high over the main one, then the last burst
for k, (delay, life, size) in enumerate(((0.9, 0.25, 127.5), (1.2, 0.3, 327.9))):
    start, n, s = T0 + round(delay * 30), round(life * 30), size * K * 0.6
    hit.append({'name': f'十字星芒{k + 1}', 'model': Q, 'texture': cross40, 'start': start, 'end': start + n, 'facing': 'CameraBillboard', 'bind': ground, 'position': [0, 0.6 + k * 0.2, 0], 'blend': 'Add', 'priority': 13,
                'color': [1, 0.76, 0.5], 'scale': keys((0, [s * 0.5] * 3), (2, [s] * 3), (n, [s * 0.8] * 3)), 'alpha': keys((0, 1), (n - 3, 1), (n, 0)), 'brightness': 3})
y_, x_ = (np.mgrid[0:256, 0:256] + 0.5) / 128 - 1
rays = sample(rgba('Eff_Mask_117_02')[..., 1], (np.arctan2(y_, x_) / math.tau) % 1 * 4, np.hypot(x_, y_))
burst = fx.save('burst', np.clip(rays * 1.4 + (1 - np.hypot(x_, y_)) * 0.8, 0, 1) * np.clip((1 - np.hypot(x_, y_)) * 5, 0, 1))
n, start = 12, T0 + 42
hit.append({'name': '最终光爆', 'model': Q, 'texture': burst, 'start': start, 'end': start + n, 'facing': 'CameraBillboard', 'bind': ground, 'position': [-1.5, 0.3, 0], 'blend': 'Add', 'priority': 14,
            'color': [0.76, 0.52, 0.38], 'scale': keys(*((t * n, [700 * 0.23 * K * 2 * c] * 3) for t, c in ((0, 0.39), (0.25, 0.72), (0.5, 1.06), (1, 1.5)))), 'alpha': keys((0, 1), (n * 0.75, 0.76), (n, 0)), 'brightness': 3})
# The horizon catches fire
band = picture_named('Eff_Glow_202')
for k, (y, h, a) in enumerate(((0.1, 2.2, 1), (0.1, 0.6, 1), (1.0, 4.4, 0.6))):
    hit.append({'name': f'地平线光{k + 1}', 'model': Q, 'texture': band, 'start': T0, 'end': T0 + 150 // 2, 'facing': 'CameraBillboard', 'bind': ground, 'position': [0, y, 0], 'blend': 'Add', 'priority': 6,
                'color': [1, 0.37, 0.15], 'scale': keys((0, [6, h * 0.3, 1]), (12, [44 if k != 1 else 34, h, 1])), 'alpha': keys((0, 0), (15, 0.4 * a), (45, a), (60, 0.66 * a), (75, 0)), 'brightness': 3})
sparks = picture_named('Eff_glow_614', 'a')
hit.append({'name': '火花', 'model': fx.burst('sparks', 60, (0.03, 0.07), (0.4, 1.2), (0.4, 1.5), 0.3), 'texture': picture_named('Eff_Glow_202'), 'start': T0 + 7, 'end': T0 + 52, 'facing': 'CameraBillboard', 'bind': ground,
            'position': [0, 1, 0], 'blend': 'Add', 'priority': 11, 'color': [1, 0.72, 0.65], 'scale': keys((0, [0.5] * 3), (8, [3.5] * 3), (45, [6] * 3)), 'alpha': keys((0, 1), (25, 1), (45, 0)), 'brightness': 2.4})
write('hit', 'vfx/limitbreak/lbk_bard_lv3/eff/lbk_bard_lv3t0c.avfx', hit)
