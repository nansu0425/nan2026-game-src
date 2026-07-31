"""Re-export a skinned FBX as Y-up, for Unity.

UE writes Z-up FBX. Unity wants Y-up. The tempting fix -- ticking
`bakeAxisConversion` on the Unity importer -- rotates the vertices and the bind
poses separately, and they end up disagreeing: the mesh looks perfect in bind
pose, passes every skeleton check, and then comes apart the moment a clip plays
(measured edge stretch p99 11.04 against 1.62 for this path). So the conversion
belongs in the file, not in the import settings.

Run headless:
    blender -b --factory-startup --python fbx_yup.py -- <in.fbx> <out.fbx>

Two settings here are load-bearing:

  add_leaf_bones=False  The exporter otherwise appends a `*_end` bone to every
                        chain and rule 9's 89-bone standard is gone.
  bone axes             Import and export must agree, or every bone's rest
                        orientation shifts. Generic clips supply LOCAL rotations
                        per transform path, so a rotated rest turns the same
                        curves into a different pose -- silently.

Prints landmark drift between input and output so the caller can check the
round-trip rather than trust it.
"""
import bpy
import os
import sys

LANDMARKS = ["pelvis", "spine_03", "head", "hand_l", "hand_r", "foot_l", "calf_r"]


def snapshot(tag):
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not arms:
        print("[%s] NO ARMATURE" % tag)
        return {}
    a = arms[0]
    leaf = [b.name for b in a.data.bones if b.name.endswith("_end")]
    print("[%s] armature=%s bones=%d meshes=%d leaf=%d vgroups=%d"
          % (tag, a.name, len(a.data.bones), len(meshes), len(leaf),
             sum(len(o.vertex_groups) for o in meshes)))
    out = {}
    for bn in LANDMARKS:
        b = a.data.bones.get(bn)
        if b is not None:
            out[bn] = a.matrix_world @ b.head_local
    return out


def main():
    argv = sys.argv
    if "--" not in argv:
        raise SystemExit("usage: blender -b --python fbx_yup.py -- <in.fbx> <out.fbx>")
    i = argv.index("--")
    src, dst = argv[i + 1], argv[i + 2]

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
    before = snapshot("IN ")

    for o in bpy.data.objects:
        o.select_set(o.type in ("MESH", "ARMATURE"))

    d = os.path.dirname(dst)
    if d and not os.path.isdir(d):
        os.makedirs(d)

    bpy.ops.export_scene.fbx(
        filepath=dst,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        bake_anim=False,
        path_mode="COPY",
        embed_textures=True,
    )

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=dst)
    after = snapshot("OUT")

    worst = 0.0
    for bn in LANDMARKS:
        if bn in before and bn in after:
            worst = max(worst, (before[bn] - after[bn]).length)
    print("YUP_WORST_DRIFT_M %.6f" % worst)
    print("YUP_OK %s" % dst)


main()
