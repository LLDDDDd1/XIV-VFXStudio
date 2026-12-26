"""Blender's side of the link test (tests/bridge.ps1): waits for what the editor sends, changes it, sends it back, reports.
blender -b --factory-startup -P blender/test_bridge.py -- <folder with ffxiv_vfx> <log file> <seconds>"""
import os, sys, time
import bpy
sys.path.insert(0, sys.argv[sys.argv.index("--") + 1])
import ffxiv_vfx
from ffxiv_vfx import bridge
log = open(sys.argv[sys.argv.index("--") + 2], "w", encoding="utf-8")
def say(*a):
    print(*a, file=log, flush=True)
bpy.ops.object.select_all(action="SELECT"); bpy.ops.object.delete()
ffxiv_vfx.register()
seen = []
real = bridge._state["on_import"]
def spy(request):
    message = real(request)
    seen.append(request)
    say("IMPORTED", request["kind"], request.get("name"), "->", message)
    return message
bridge._state["on_import"] = spy
end = time.time() + float(sys.argv[sys.argv.index("--") + 3])
sent = False
def _fcurves(anim):
    action = anim.action if anim else None
    if not action:
        return []
    if hasattr(action, "fcurves"):
        return action.fcurves
    slot = getattr(anim, "action_slot", None)
    return [
        fc
        for layer in getattr(action, "layers", ())
        for strip in getattr(layer, "strips", ())
        for bag in getattr(strip, "channelbags", ())
        if slot is None or bag.slot_handle == slot.handle
        for fc in bag.fcurves
    ]

while time.time() < end:
    bridge.pump()
    if seen and not sent:
        sent = True
        request = seen[-1]
        if request["kind"] == "effect":
            for obj in [o for o in bpy.data.objects if o.ffxiv.enabled][:1]:
                for fc in _fcurves(obj.animation_data):
                    if fc.data_path == "location":
                        for k in fc.keyframe_points: k.co.y += 0.5 if fc.array_index == 2 else 0
        elif request["kind"] == "model":
            model = ffxiv_vfx.linked_model(bpy.context)
            moved = 0
            for obj in (model.all_objects if model else []):
                if obj.type == "MESH":
                    for v in obj.data.vertices:
                        if v.co.z > 1.2:
                            v.co.z += 0.05; moved += 1
            say("MODEL", model.name if model else None, "moved", moved)
        else:
            arm = ffxiv_vfx.linked_armature(bpy.context)
            say("ARMATURE", arm.name if arm else None, "bones", len(arm.data.bones) if arm else 0)
            bone = arm.pose.bones[min(5, len(arm.pose.bones) - 1)]
            if request["kind"] == "animation":
                for f in (bpy.context.scene.frame_start, bpy.context.scene.frame_end):
                    bone.rotation_mode = "XYZ"; bone.rotation_euler = (0.6, 0, 0); bone.keyframe_insert("rotation_euler", frame=f)
                say("KEYED", bone.name)
            else:
                bpy.context.view_layer.objects.active = arm
                bpy.ops.object.mode_set(mode="EDIT")
                eb = arm.data.edit_bones[bone.name]; eb.head.z += 0.05; eb.tail.z += 0.05
                new = arm.data.edit_bones.new("j_test_added"); new.head = eb.tail; new.tail = (eb.tail[0], eb.tail[1], eb.tail[2] + 0.1); new.parent = eb
                bpy.ops.object.mode_set(mode="OBJECT")
                say("MOVED", bone.name)
        result = bpy.ops.ffxiv.send_back()
        say("SEND_BACK", result)
    time.sleep(0.05)
say("STATUS editor", bridge.editor_connected(), "imports", len(seen))
ffxiv_vfx.unregister()
log.close()
