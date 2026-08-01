"""Generated mesh -> a candidate the skinning transfer can use.

Steps 3 and 4 of the character pipeline (CHARACTER_PIPELINE.md section 3):
decimate, then put the mesh where the donor is so that nearest-surface weight
transfer has something sensible to match against.

Run headless:
    blender -b --factory-startup --python mesh_prep.py -- <donor.fbx> <src> <out.fbx> <tris>

`src` may be .glb/.gltf (straight from the generator) or .fbx.

Why the alignment is measured rather than eyeballed
---------------------------------------------------
Do NOT align by bounding box. The donor is in A-pose and its fingertips reach
about 28 cm further forward than its torso, which drags its bbox with them.
Aligning the candidate's bbox to that put the whole body 3.1 cm behind the donor
(chest +28.9, waist +31.8, thigh +30.8 mm). Weight transfer picks the nearest
surface, so a constant depth offset degrades every region at once.

Aligning on torso slabs instead -- the front/back midpoint of the vertices in a
few height bands, with an |x| gate so the arms stay out of it -- brings that to
0.3~1.6 mm. Feet are excluded from the reference on purpose: a toe box is
asymmetric by design and would bias the result the same way the fingers do.

Height comes from the donor MESH (1.8054 m for SKM_Manny_Simple), not from its
bones. The 1.54 m quoted elsewhere is head bone minus foot bone; scaling to that
makes the character 15% too short.

Why the hands are decimated separately
--------------------------------------
Collapse decimation spends its budget by geometric error, and a hand is small, so
it loses. Measured on monk v3 at 40,000 triangles: 2,690 in the two hands, 6.7% of
the mesh, against the donor's 20,588 or 22.3%. Fingers that thin end up sharing
surface with their neighbours, and weight transfer then cannot tell them apart --
16 of 38 finger bones came back with no weight at all, all of them in the index,
middle and ring fingers, while the thumb and pinky (which stick out on their own)
were fine.

So the hands get their own ratio: one pass that decimates the body while holding
the hands, then a second that decimates only the hands. Two passes rather than a
weighted group because the weight only buys all-or-nothing -- at factor 1 and at
factor 10 the hands came through completely untouched, taking 78.8% of the budget.
"""
import bpy
import mathutils
import os
import sys

# Height fractions and |x| limits for the torso reference bands.
BANDS = [(0.70, 0.80, 0.14), (0.58, 0.64, 0.14), (0.40, 0.48, 0.16)]

# Radius about each arm's far end that counts as "hand" for the protected pass.
# Slightly generous: including a little forearm costs nothing, losing fingers does.
HAND_R = 0.16
# Share of the triangle budget the hands get. The donor spends 22.3%, and 22 was
# tried: it buys nothing here and costs the gate. Finger bones carrying weight came
# out 32/38 either way, while the right palm drifted 24.8 -> 30.4 degrees and failed
# the A-pose gate, because a denser hand moves the palm estimate that pose_fit
# aligns on. 15% is what the adopted mesh was built with.
HAND_TRI_FRACTION = 0.15


def meshes():
    return [o for o in bpy.data.objects if o.type == "MESH"]


def bbox(objs):
    lo = mathutils.Vector((1e9, 1e9, 1e9))
    hi = mathutils.Vector((-1e9, -1e9, -1e9))
    for o in objs:
        for c in o.bound_box:
            w = o.matrix_world @ mathutils.Vector(c)
            for k in range(3):
                lo[k] = min(lo[k], w[k])
                hi[k] = max(hi[k], w[k])
    return lo, hi


def tri_count(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    n = 0
    for o in objs:
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        n += len(me.loop_triangles)
        ev.to_mesh_clear()
    return n


def torso_mid_y(objs, zbot, height):
    """Mean of the per-band front/back midpoints -- the body's depth axis."""
    mids = []
    for a, b, xlim in BANDS:
        z0, z1 = zbot + a * height, zbot + b * height
        ys = []
        for o in objs:
            mw = o.matrix_world
            for v in o.data.vertices:
                w = mw @ v.co
                if z0 <= w.z <= z1 and abs(w.x) <= xlim:
                    ys.append(w.y)
        if ys:
            mids.append((min(ys) + max(ys)) / 2.0)
    return sum(mids) / len(mids) if mids else 0.0


def hand_centres(objs):
    """Centre of each arm's far end -- the hand, found without any rig."""
    wv = []
    for o in objs:
        mw = o.matrix_world
        for v in o.data.vertices:
            wv.append(mw @ v.co)
    out = {}
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        ext = max(v.x * sgn for v in wv)
        tip = [v for v in wv if v.x * sgn >= ext - 0.04]
        c = mathutils.Vector((0.0, 0.0, 0.0))
        for v in tip:
            c += v
        out[side] = c / len(tip)
    return out


def tag_hands(objs, centres):
    """Vertex group over both hands, and the triangle count inside it."""
    n = 0
    for o in objs:
        mw = o.matrix_world
        idx = [i for i, v in enumerate(o.data.vertices)
               if min((mw @ v.co - centres[s]).length for s in ("l", "r")) < HAND_R]
        vg = o.vertex_groups.get("hands") or o.vertex_groups.new(name="hands")
        vg.add(idx, 1.0, "REPLACE")
        inside = set(idx)
        o.data.calc_loop_triangles()
        for t in o.data.loop_triangles:
            if all(v in inside for v in t.vertices):
                n += 1
    return n


def decimate(objs, ratio, group=None, invert=False):
    for o in objs:
        m = o.modifiers.new("dec", "DECIMATE")
        m.decimate_type = "COLLAPSE"
        m.ratio = max(0.0, min(1.0, ratio))
        m.use_collapse_triangulate = True
        if group:
            m.vertex_group = group
            m.invert_vertex_group = invert
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.modifier_apply(modifier=m.name)


def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)


def apply_transforms(objs):
    for o in bpy.data.objects:
        o.select_set(o.type == "MESH")
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def main():
    argv = sys.argv
    if "--" not in argv:
        raise SystemExit(
            "usage: blender -b --python mesh_prep.py -- <donor.fbx> <src> <out.fbx> <tris>")
    i = argv.index("--")
    donor_fbx, src, out_fbx = argv[i + 1], argv[i + 2], argv[i + 3]
    target_tris = int(argv[i + 4])

    # --- donor reference
    load(donor_fbx)
    dn = meshes()
    lo, hi = bbox(dn)
    donor_h = hi.z - lo.z
    donor_y = torso_mid_y(dn, lo.z, donor_h)
    print("donor mesh height : %.4f m" % donor_h)
    print("donor torso mid-y : %+.4f m" % donor_y)

    # --- candidate
    load(src)
    ms = meshes()
    if not ms:
        raise SystemExit("no mesh in %s" % src)
    lo, hi = bbox(ms)
    h0 = hi.z - lo.z
    t0 = tri_count(ms)
    print("before : H=%.4f tris=%d footZ=%.4f" % (h0, t0, lo.z))

    # 1) feet on z=0, centred on x. Y is handled below, on the torso.
    dx = -(lo.x + hi.x) / 2.0
    dz = -lo.z
    for o in ms:
        o.location = (o.location.x + dx, o.location.y, o.location.z + dz)
    bpy.context.view_layer.update()

    # 2) uniform scale to the donor's mesh height (feet stay on the floor)
    s = donor_h / h0
    for o in ms:
        o.scale = (o.scale.x * s, o.scale.y * s, o.scale.z * s)
        o.location = (o.location.x * s, o.location.y * s, o.location.z * s)
    bpy.context.view_layer.update()
    apply_transforms(ms)
    print("scale factor      : %.5f" % s)

    # 3) depth: line the torso axis up with the donor's
    lo, hi = bbox(ms)
    mid = torso_mid_y(ms, lo.z, hi.z - lo.z)
    ddy = donor_y - mid
    for o in ms:
        o.location = (o.location.x, o.location.y + ddy, o.location.z)
    bpy.context.view_layer.update()
    apply_transforms(ms)
    print("torso mid-y       : %+.4f -> %+.4f (shift %+.4f m)" % (mid, donor_y, ddy))

    # 4) decimate. After scaling, so the ratio is against the final geometry.
    #    Two passes: hold the hands while the body comes down, then bring the
    #    hands down on their own. See the module docstring for why.
    centres = hand_centres(ms)
    hand0 = tag_hands(ms, centres)
    body0 = t0 - hand0
    hand_target = int(target_tris * HAND_TRI_FRACTION)
    body_target = max(1, target_tris - hand_target)

    # Pass 1 keeps every hand triangle, so ask for hand0 + body_target overall.
    r_body = float(hand0 + body_target) / float(t0)
    decimate(ms, r_body, group="hands", invert=True)
    mid = tri_count(ms)

    # Pass 2 touches only the hands. The group survived the first modifier.
    r_hand = float(hand_target + body_target) / float(max(1, mid))
    decimate(ms, r_hand, group="hands", invert=False)

    hand1 = tag_hands(ms, centres)
    print("decimate hands    : %d -> %d tris (target %d, %.1f%% of mesh)"
          % (hand0, hand1, hand_target,
             100.0 * hand1 / max(1, tri_count(ms))))
    print("decimate ratio    : body %.5f then hands %.5f" % (r_body, r_hand))

    lo, hi = bbox(ms)
    print("after  : H=%.4f W=%.4f D=%.4f tris=%d footZ=%.4f uv=%s"
          % (hi.z - lo.z, hi.x - lo.x, hi.y - lo.y, tri_count(ms), lo.z,
             sorted(set(len(o.data.uv_layers) for o in ms))))

    d = os.path.dirname(out_fbx)
    if d and not os.path.isdir(d):
        os.makedirs(d)
    for o in bpy.data.objects:
        o.select_set(o.type == "MESH")
    bpy.ops.export_scene.fbx(
        filepath=out_fbx,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        object_types={"MESH"},
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="COPY",
        embed_textures=True,
    )
    print("PREP_OK %s" % out_fbx)


main()
