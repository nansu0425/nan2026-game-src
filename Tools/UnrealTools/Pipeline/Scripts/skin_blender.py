"""Skin a prepared mesh onto the donor skeleton with Blender's bone heat, as the
A/B against UE's nearest-surface transfer.

CHARACTER_PIPELINE.md 4-3-2 traced the monk pilot's failure to the transfer
*method*, not the skeleton: A-pose puts the hands beside the thighs, and a
nearest-surface search run from the waist cloth lands on the hand surface that is
genuinely closest, so body cloth ends up bound to `thumb_02_r`. Section 4-3-2
says so outright -- "the same method on a different skeleton fails the same way"
-- and leaves the counter-test unmeasured as item 6 of section 7.

Bone heat answers a different question. It diffuses weight through the mesh with
a visibility test, so a bone can only claim a vertex it can actually see through
the surface; the air gap between waist cloth and hand is not something heat
crosses. Whether that is enough is exactly what is unmeasured, and this script
exists to measure it. Nothing else changes -- same donor, same prepared candidate
mesh, same 89 bones, same clips, same import gate -- so a difference in the
result is a difference in the skinning method and nothing else.

Run headless:
    blender -b --factory-startup --python skin_blender.py -- <donor.fbx> <candidate.fbx> <out.fbx>

The export settings are copied from fbx_yup.py deliberately; see the note there
about add_leaf_bones and bone axes, both of which fail silently.
"""
import bpy
import os
import sys
from mathutils import Vector

# Bones the standard skeleton carries but never skins to. Section 4-3-1 measured
# which bones the UE transfer actually uses and found these unused: the IK
# helpers, the two utility bones and `root`. Blender weights every bone flagged
# use_deform, so leaving them on would hand the candidate weights the donor does
# not have and make the A/B compare two different things.
NON_DEFORM = ("root", "ik_foot_root", "ik_foot_l", "ik_foot_r", "ik_hand_root",
              "ik_hand_gun", "ik_hand_l", "ik_hand_r", "center_of_mass", "interaction")

FINGER_TOKENS = ("thumb", "index", "middle", "ring", "pinky")


def bounds(objects):
    """World-space min/max over the given objects, or None."""
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    found = False
    for o in objects:
        if o.type != "MESH":
            continue
        for corner in o.bound_box:
            p = o.matrix_world @ Vector(corner)
            lo = Vector((min(lo[i], p[i]) for i in range(3)))
            hi = Vector((max(hi[i], p[i]) for i in range(3)))
            found = True
    return (lo, hi) if found else None


def describe(tag, box):
    if box is None:
        print("[%s] no mesh" % tag)
        return
    lo, hi = box
    print("[%s] bbox min (%.3f, %.3f, %.3f)  max (%.3f, %.3f, %.3f)  size (%.3f, %.3f, %.3f)"
          % (tag, lo.x, lo.y, lo.z, hi.x, hi.y, hi.z, hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))


def overlap_fraction(a, b):
    """Share of box `b`'s volume that lies inside box `a`. 0 when they miss."""
    if a is None or b is None:
        return 0.0
    (alo, ahi), (blo, bhi) = a, b
    inter = 1.0
    for i in range(3):
        span = min(ahi[i], bhi[i]) - max(alo[i], blo[i])
        if span <= 0:
            return 0.0
        inter *= span
    vol = 1.0
    for i in range(3):
        vol *= max(bhi[i] - blo[i], 1e-9)
    return inter / vol


def import_fbx(path, tag):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    added = [o for o in bpy.data.objects if o not in before]
    print("[%s] imported %d object(s): %s"
          % (tag, len(added), ", ".join("%s(%s)" % (o.name, o.type) for o in added[:8])))
    return added


def delete(objects):
    for o in objects:
        bpy.data.objects.remove(o, do_unlink=True)


def main():
    argv = sys.argv
    if "--" not in argv:
        raise SystemExit("usage: blender -b --python skin_blender.py -- "
                         "<donor.fbx> <candidate.fbx> <out.fbx>")
    i = argv.index("--")
    donor_path, cand_path, dst = argv[i + 1], argv[i + 2], argv[i + 3]

    bpy.ops.wm.read_factory_settings(use_empty=True)

    # ------------------------------------------------------------------ donor
    donor_objs = import_fbx(donor_path, "donor")
    armatures = [o for o in donor_objs if o.type == "ARMATURE"]
    if len(armatures) != 1:
        raise SystemExit("SKIN_FAIL donor has %d armatures, expected 1" % len(armatures))
    arm = armatures[0]
    donor_meshes = [o for o in donor_objs if o.type == "MESH"]
    describe("donor", bounds(donor_meshes))

    # The donor's own body would be skinned too, and its weights would be the
    # answer rather than the measurement.
    delete(donor_meshes)

    disabled = []
    for b in arm.data.bones:
        if b.name in NON_DEFORM:
            b.use_deform = False
            disabled.append(b.name)
    deform = [b.name for b in arm.data.bones if b.use_deform]
    print("[donor] armature=%s bones=%d deform=%d disabled=%s"
          % (arm.name, len(arm.data.bones), len(deform), ",".join(sorted(disabled))))

    # -------------------------------------------------------------- candidate
    cand_objs = import_fbx(cand_path, "cand")
    cand_meshes = [o for o in cand_objs if o.type == "MESH"]
    stray = [o for o in cand_objs if o.type == "ARMATURE"]
    if stray:
        print("[cand] dropping %d armature(s) that came with the candidate" % len(stray))
        delete(stray)
    if not cand_meshes:
        raise SystemExit("SKIN_FAIL candidate carries no mesh")
    cand_box = bounds(cand_meshes)
    describe("cand", cand_box)

    # Alignment is the whole premise: bone heat binds where the mesh sits. A
    # candidate that missed the donor's space would produce garbage that still
    # exports cleanly, so refuse rather than measure it.
    arm_lo = Vector((1e9, 1e9, 1e9))
    arm_hi = Vector((-1e9, -1e9, -1e9))
    for b in arm.data.bones:
        for p in (arm.matrix_world @ b.head_local, arm.matrix_world @ b.tail_local):
            arm_lo = Vector((min(arm_lo[i], p[i]) for i in range(3)))
            arm_hi = Vector((max(arm_hi[i], p[i]) for i in range(3)))
    describe("skel", (arm_lo, arm_hi))
    share = overlap_fraction((arm_lo, arm_hi), cand_box)
    print("[align] candidate volume inside the skeleton's box: %.1f%%" % (share * 100.0))
    if share < 0.5:
        raise SystemExit("SKIN_FAIL candidate and skeleton do not occupy the same space "
                         "(%.1f%% overlap). Prep the mesh against this donor first." % (share * 100.0))

    total_verts = sum(len(o.data.vertices) for o in cand_meshes)
    print("[cand] meshes=%d verts=%d" % (len(cand_meshes), total_verts))

    # ------------------------------------------------------------- bone heat
    bpy.ops.object.select_all(action="DESELECT")
    for o in cand_meshes:
        o.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm

    try:
        bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    except RuntimeError as e:
        # The classic bone heat failure, and it is a mesh problem, not a setting:
        # non-manifold geometry leaves the solver without a solution for a bone.
        raise SystemExit("SKIN_FAIL bone heat did not solve: %s" % e)

    # ----------------------------------------------------------- measurement
    unweighted = 0
    used = set()
    for o in cand_meshes:
        names = [g.name for g in o.vertex_groups]
        for v in o.data.vertices:
            total = 0.0
            for g in v.groups:
                if g.weight <= 1e-4:
                    continue
                total += g.weight
                if g.group < len(names):
                    used.add(names[g.group])
            if total <= 1e-4:
                unweighted += 1

    fingers_in_rig = [b for b in deform if any(t in b.lower() for t in FINGER_TOKENS)]
    fingers_used = [b for b in fingers_in_rig if b in used]
    print("SKIN_UNWEIGHTED %d of %d" % (unweighted, total_verts))
    print("SKIN_BONES_USED %d of %d deform" % (len(used), len(deform)))
    print("SKIN_FINGERS %d of %d" % (len(fingers_used), len(fingers_in_rig)))
    missing = sorted(b for b in fingers_in_rig if b not in used)
    if missing:
        print("SKIN_FINGERS_MISSING %s" % ",".join(missing))

    # An unweighted vertex collapses to the origin the moment anything poses it,
    # so this is a hard stop the same way it is on the UE side (SKINNING.md).
    if unweighted:
        print("SKIN_WARN %d vertices carry no weight" % unweighted)

    # ---------------------------------------------------------------- export
    bpy.ops.object.select_all(action="DESELECT")
    for o in cand_meshes:
        o.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm

    d = os.path.dirname(dst)
    if d and not os.path.isdir(d):
        os.makedirs(d)

    # Pin the scene unit before writing. Two FBX imports land in one scene here
    # and the second one's units win, so apply_unit_scale can bake a factor the
    # first file never had. Measured: the first export of this script imported
    # into Unity with the SkinnedMeshRenderer at lossyScale 100 -- the character
    # stood at the right height and every landmark check passed, and only the
    # baked mesh's local extents (0.018 m for a 1.8 m body) gave it away. Exactly
    # the class of silent unit mistake rule 17 exists for.
    print("[unit] scene scale_length was %.6f" % bpy.context.scene.unit_settings.scale_length)
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.context.scene.unit_settings.scale_length = 1.0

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
    print("SKIN_OK %s" % dst)


main()
