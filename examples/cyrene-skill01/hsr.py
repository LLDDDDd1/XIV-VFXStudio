"""Reads the decoded Star Rail effect data: prefabs, particle parameters, materials, meshes."""
import json, glob, math, os
import numpy as np

ROOT = 'F:/0codex/as/Games/StarRail/CyreneFX/'
cabs, params = {}, {}


def load(path): return json.load(open(path, encoding='utf-8-sig'))


def cab_data(cab):
    cab = cab.lower()
    if cab not in cabs:
        d = load(f'{ROOT}Decoded/{cab}/index.json')
        d['byID'] = {o['PathID']: o for o in d['Objects']}
        cabs[cab] = d
    return cabs[cab]


def resolve(cab, ref):
    pid = ref.get('PathID', ref.get('m_PathID', 0))
    fid = ref.get('FileID', ref.get('m_FileID', 0))
    if not pid: return None
    if fid: cab = cab_data(cab)['Externals'][fid - 1]
    return cab.lower(), pid


def obj(key): return cab_data(key[0])['byID'][key[1]]
def stem(key): return os.path.splitext(obj(key)['Raw'])[0]
def png(key): return f'{ROOT}Decoded/{key[0]}/{stem(key)}.png'


def parameter(key):
    if key not in params: params[key] = load(f'{ROOT}ParticleParameters/{key[0]}/{stem(key)}.json')['Fields']
    return params[key]


def v3(v): return np.array([v.get(k, v.get(k.upper(), 0.0)) for k in 'xyz'])


def quat(q):
    x, y, z, w = (q.get(k, q.get(k.upper(), 0.0)) for k in 'xyzw')
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def hermite(c, t):
    keys = c.get('m_Curve', [])
    if not keys: return 1.0
    if t <= keys[0]['time']: return keys[0]['value']
    if t >= keys[-1]['time']: return keys[-1]['value']
    for a, b in zip(keys, keys[1:]):
        if a['time'] <= t <= b['time']:
            d = b['time'] - a['time']
            u = (t - a['time']) / max(d, 1e-9)
            sa, sb = float(a['outSlope']), float(b['inSlope'])
            if not math.isfinite(sa) or not math.isfinite(sb): return a['value']
            return (2 * u ** 3 - 3 * u * u + 1) * a['value'] + (u ** 3 - 2 * u * u + u) * d * sa + (-2 * u ** 3 + 3 * u * u) * b['value'] + (u ** 3 - u * u) * d * sb
    return 1.0


def curve(c, t=0.0, r=0.5):
    s = c['minMaxState']
    hi = c['scalar'] * (hermite(c['maxCurve'], t) if s in (1, 2) else 1)
    lo = c['minScalar'] * (hermite(c['minCurve'], t) if s == 2 else 1)
    return lo * (1 - r) + hi * r if s in (2, 3) else hi


def rgba(v): return np.array([v.get(k, v.get(k.upper(), 0.0)) for k in 'rgba'], float)


def gradient(g, t):
    out = [1., 1., 1., 1.]
    for chans, pre, n in ((range(3), 'ctime', g['m_NumColorKeys']), ([3], 'atime', g['m_NumAlphaKeys'])):
        keys = [(g[pre + str(i)] / 65535, rgba(g['key' + str(i)])) for i in range(n)]
        for c in chans: out[c] = float(np.interp(t, [k[0] for k in keys], [k[1][c] for k in keys])) if keys else 1
    return np.array(out)


def color(g, t=0.0, r=0.5):
    s = g['minMaxState']
    hi = gradient(g['maxGradient'], t) if s in (1, 3, 4) else rgba(g['maxColor'])
    lo = gradient(g['minGradient'], t) if s == 3 else rgba(g['minColor'])
    return lo * (1 - r) + hi * r if s in (2, 3) else hi


class Prefab:
    def __init__(self, name):
        self.d = load(glob.glob(f'{ROOT}Prefabs/{name}__*.json')[0])
        self.nodes = {(o['Cab'].lower(), o['PathID']): o for o in self.d['Objects']}
        self.tr = {resolve(k[0], o['Parsed']['GameObject']): k for k, o in self.nodes.items() if o['Type'] in ('Transform', 'RectTransform') and o['Parsed']}
        self.comp = {}
        for k, o in self.nodes.items():
            if o['Type'] == 'GameObject': self.comp[k] = [resolve(k[0], c) for c in o['Parsed']['Components']]
        self.root = (self.d['Cab'].lower(), self.d['Root']['PathID'])

    def world(self, tkey):
        p = obj(tkey)['Parsed']
        m = np.eye(4)
        m[:3, :3] = quat(p['m_LocalRotation']) * v3(p['m_LocalScale'])
        m[:3, 3] = v3(p['m_LocalPosition'])
        up = resolve(tkey[0], p['Father'])
        return self.world(up) @ m if up else m

    def path(self, go):
        t = self.tr[go]
        names = []
        while t:
            p = obj(t)['Parsed']
            names.append(obj(resolve(t[0], p['GameObject']))['Name'])
            t = resolve(t[0], p['Father'])
        return '/'.join(reversed(names[:-1])) or '.'

    def systems(self):
        for go, cs in self.comp.items():
            ps = next((c for c in cs if c and c in self.nodes and self.nodes[c]['Type'] == 'ParticleSystem'), None)
            pr = next((c for c in cs if c and c in self.nodes and self.nodes[c]['Type'] == 'ParticleSystemRenderer'), None)
            if ps: yield go, parameter(ps), parameter(pr) if pr else None, ps, pr

    def active(self, go):
        # m_IsActive is the last byte of the object.
        t = self.tr[go]
        while t:
            p = obj(t)['Parsed']
            g = resolve(t[0], p['GameObject'])
            raw = open(f'{ROOT}Decoded/{g[0]}/{obj(g)["Raw"]}', 'rb').read()
            if raw and raw[-1] == 0: return False
            t = resolve(t[0], p['Father'])
        return True


def textures(mat):
    p = obj(mat)['Parsed']
    return {t['Key']: (resolve(mat[0], t['Texture']), t['m_Scale'], t['m_Offset']) for t in p['Textures'] if t['Texture']['PathID']}


def mesh(key):
    d = load(f'{ROOT}Decoded/{key[0]}/{stem(key)}.geometry.json')
    n = d['m_VertexCount']
    get = lambda k: np.array(d[k], float).reshape(n, -1) if d.get(k) else None
    return dict(p=get('m_Vertices')[:, :3], uv=get('m_UV0'), n=get('m_Normals'), c=get('m_Colors'), i=np.array(d['m_Indices'], int).reshape(-1, 3), name=obj(key)['Name'])
