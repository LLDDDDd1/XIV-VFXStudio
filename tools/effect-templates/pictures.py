"""The pictures shown for the templates: python pictures.py <vfx.exe> [id …] (needs the game; config and cache go to a temporary folder)"""
import os, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
from PIL import Image

OUT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../src/VfxEditor/Files/Templates'))
# What to render, and the part of it to keep (x, y, width of a 3:2 picture, out of 1280 x 960)
SHOTS = {
    'slash': ('--frame 5 --view caster --distance 5 --pitch 0.5 --yaw 0.5', (20, 160, 1080)),
    'magic_circle': ('--frame 60 --view caster --distance 7 --pitch 0.45', (160, 290, 960)),
    'hit': ('--frame 6 --view target --distance 5.5', (170, 110, 960)),
    'pillar': ('--frame 36 --view target --distance 8.5 --pitch 0.15', (140, 0, 960)),
    'trail': ('--frame 13 --view side --distance 7.5 --pitch 0.2', (60, 120, 1080)),
    'orbs': ('--frame 66 --view caster --distance 3.6 --pitch 0.35', (190, 210, 900)),
}


def shoot(item):
    (name, (options, (x, y, w))), work = item
    env = dict(os.environ, VFX_CONFIG_DIR=os.path.join(work, 'config-' + name), VFXSTUDIO_CACHE_DIR=os.path.join(work, 'cache-' + name), VFXSTUDIO_NO_UPDATE_NOTICE='1')
    big = os.path.join(work, name + '.png')
    subprocess.run([sys.argv[1], 'template', name, '--picture', big, *options.split()], env=env, check=True, stdout=subprocess.DEVNULL)
    Image.open(big).convert('RGB').crop((x, y, x + w, y + w * 2 // 3)).resize((480, 320), Image.LANCZOS).save(os.path.join(OUT, name + '.png'), optimize=True)


SHOTS |= {
    'lightning': ('--frame 8 --view target --distance 7.5 --pitch 0.3', (120, 60, 1040)),
    'ice': ('--frame 20 --view target --distance 5.5 --pitch 0.35', (190, 170, 900)),
    'shield': ('--frame 60 --view caster --distance 5 --pitch 0.2', (90, 100, 1100)),
    'charge': ('--frame 78 --view caster --distance 5.5 --pitch 0.3', (90, 110, 1100)),
    'tornado': ('--frame 55 --view target --distance 7.5 --pitch 0.2', (90, 0, 1100)),
    'beam': ('--frame 36 --view side --distance 7.5 --pitch 0.2', (60, 120, 1160)),
    'flames': ('--frame 70 --view caster --distance 4.5 --pitch 0.25', (90, 130, 1100)),
    'petals': ('--frame 120 --view caster --distance 5 --pitch 0.15', (90, 40, 1100)),
    'wings': ('--frame 60 --view caster --distance 6 --pitch 0.15 --yaw 3.6', (60, 60, 1160)),
}
ONLY = sys.argv[2:] or list(SHOTS)
with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work, ThreadPoolExecutor(3) as pool: list(pool.map(shoot, ((i, work) for i in SHOTS.items() if i[0] in ONLY)))
