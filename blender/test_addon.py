"""Headless check of the add-on: blender -b --factory-startup -P blender/test_addon.py -- <vfx.exe> <output folder>"""
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ffxiv_vfx

program, folder = sys.argv[sys.argv.index("--") + 1:]
ffxiv_vfx.register()
scene = bpy.context.scene
scene.render.fps = 60  # must come out at 30
settings = scene.ffxiv
settings.name, settings.folder, settings.program = "test_effect", folder, program
image = bpy.data.images.new("grid", 128, 128)
image.generated_type = "COLOR_GRID"
image.filepath_raw, image.file_format = os.path.join(bpy.app.tempdir, "grid.png"), "PNG"
image.save()

bpy.ops.object.select_all(action="SELECT")
bpy.ops.object.delete()
# An arrow ahead of the character that flies forward, grows and fades; and a ring that turns at its feet.
bpy.ops.mesh.primitive_cone_add(radius1=0.3, depth=1, location=(0, -1, 1), rotation=(1.5708, 0, 0))
cone = bpy.context.object
cone.ffxiv.enabled, cone.ffxiv.start, cone.ffxiv.end = True, 1, 61
for frame, y, scale, alpha in ((1, -1, 0.5, 1), (61, -5, 1.5, 0)):
    cone.location.y, cone.scale, cone.ffxiv.alpha = y, (scale,) * 3, alpha
    cone.keyframe_insert("location", frame=frame)
    cone.keyframe_insert("scale", frame=frame)
    cone.keyframe_insert("ffxiv.alpha", frame=frame)
cone.ffxiv.color = (1, 0.4, 0.1)
bpy.ops.mesh.primitive_torus_add(major_radius=1.5, minor_radius=0.1, location=(0, 0, 0.1))
ring = bpy.context.object
ring.ffxiv.enabled, ring.ffxiv.start, ring.ffxiv.end, ring.ffxiv.texture = True, 21, 121, image.filepath_raw
for frame, turn in ((21, 0), (121, 6.2832)):
    ring.rotation_euler.z = turn
    ring.keyframe_insert("rotation_euler", frame=frame)

assert bpy.ops.ffxiv.export() == {"FINISHED"}
assert bpy.ops.ffxiv.mod() == {"FINISHED"}
# Shards that leave a sphere's surface.
bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=1, location=(0, 0, 1))
sphere = bpy.context.object
bpy.ops.mesh.primitive_cube_add(size=0.1, location=(0, 0, 1))
shard = bpy.context.object.ffxiv
shard.enabled, shard.start, shard.end, shard.count, shard.emit_from, shard.speed = True, 1, 61, 40, sphere, 2
assert bpy.ops.ffxiv.export() == {"FINISHED"}
os.replace(os.path.join(folder, "test_effect.json"), os.path.join(folder, "shards.json"))
for obj in list(bpy.data.objects):
    obj.ffxiv.enabled = False
# A game effect taken apart and put together again.
settings.effect = "vfx/common/eff/comp_popf.avfx"
assert bpy.ops.ffxiv.effect_in() == {"FINISHED"}
assert any(o.ffxiv.look for o in bpy.data.objects)
assert bpy.ops.ffxiv.export() == {"FINISHED"}
assert bpy.ops.ffxiv.animation_in() == {"FINISHED"}
bpy.context.view_layer.objects.active = next(o for o in bpy.data.objects if o.type == "ARMATURE")
assert bpy.ops.ffxiv.animation_out() == {"FINISHED"}
ffxiv_vfx.unregister()
print("ADDON OK", sorted(os.listdir(folder)))
