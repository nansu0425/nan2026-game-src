"""Render rigged FBX so a human -- or Claude -- actually LOOKS at the result.

    blender -b --factory-startup --python render_look.py -- \
        --fbx <a.fbx> --tag a [--fbx <b.fbx> --tag b] --out <dir> [--texture <png>]

Every other gate in this pipeline reduces a mesh to numbers, and the numbers have
a blind spot that has now cost two full round trips: edge stretch is measured as a
**ratio to bind length** (CHARACTER_PIPELINE.md section 6), so damage already baked
into the bind pose scores 1.0 -- identical to a healthy edge. Monk v3 carried 299
edges longer than 15 cm through the import gate untouched; a person rendered it,
said "the arms and waist look wrong", and only then did anyone measure it
(section 4-3-6). This script exists so that look happens first and by default,
instead of after someone notices.

It renders whatever animation the file carries, at several frames, from several
angles, plus close-ups of the places this project keeps breaking -- the hands and
the waist. Multiple `--fbx/--tag` pairs are rendered under one camera framing and
composited into a single A/B sheet, which is the only honest way to compare two
rigs: same clip, same camera, side by side.

Numbers still get printed (hand triangle density, absolute bind-pose edge length)
because they belong *next to* the picture. They just no longer stand in for it.
"""
import bpy, sys, os, math, argparse
import numpy as np
from mathutils import Vector

# Views are (label, yaw-degrees-about-Z). Ortho, so no perspective foreshortening
# to argue about when two rigs are compared.
VIEWS = {"front": 0.0, "side": 90.0, "back": 180.0}

# Close-ups are selected by vertex-group name. Aliases are '|'-separated because
# the rigs we compare do not agree on names: the mannequin says `pelvis`, Meshy and
# Mixamo say `Hips`. `split` renders each side on its own -- framing both hands at
# once just frames the torso, which is not a close-up of anything.
CLOSEUPS = {
    "hands": ("hand", True),
    "waist": ("pelvis|hips|spine", False),
    "elbows": ("lowerarm|forearm", True),
}

# Side detection works off names rather than geometry, so it survives a rig that is
# mirrored or off-centre: `LeftHand` and `hand_l` both read as left.
SIDES = {
    "l": lambda n: "left" in n or n.endswith("_l") or "_l_" in n,
    "r": lambda n: "right" in n or n.endswith("_r") or "_r_" in n,
}

# Hand-region density is the number that decides whether per-finger skinning can
# work at all (section 4-3-4: three adjacent fingers sharing a surface cannot be
# told apart). It has to cover fingers too -- see report_numbers().
HAND_REGION = ("hand", "finger", "index", "middle", "ring", "pinky", "thumb",
               "metacarpal")
FINGER_ONLY = ("finger", "index", "middle", "ring", "pinky", "thumb", "metacarpal")


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser(prog="render_look.py")
    p.add_argument("--fbx", action="append", required=True,
                   help="rigged FBX to render; repeat for an A/B sheet")
    p.add_argument("--tag", action="append", default=None,
                   help="short name per --fbx; defaults to the file stem")
    p.add_argument("--texture", action="append", default=None,
                   help="base colour per --fbx; '-' or omitted renders flat grey")
    p.add_argument("--out", required=True)
    p.add_argument("--frames", type=int, default=5,
                   help="frames sampled across the clip (1 = bind pose only)")
    p.add_argument("--views", default="front,side")
    p.add_argument("--closeups", default="hands,waist")
    p.add_argument("--width", type=int, default=440)
    p.add_argument("--height", type=int, default=780)
    return p.parse_args(argv)


def per_file(opt_list, n, name):
    """Broadcast an optional per-file list to length n, tolerating None and '-'."""
    if not opt_list:
        return [None] * n
    if len(opt_list) not in (1, n):
        raise SystemExit(f"--{name} given {len(opt_list)} times for {n} --fbx")
    vals = opt_list * n if len(opt_list) == 1 else opt_list
    return [None if v in ("-", "") else v for v in vals]


# ------------------------------------------------------------------ scene build
def build_scene(fbx, texture):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx)

    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    arms = [o for o in bpy.data.objects if o.type == 'ARMATURE']
    if not meshes:
        raise SystemExit(f"no mesh in {fbx}")

    # Blender 5 always node-backs materials; setting use_nodes only earns a
    # DeprecationWarning on stderr, which PowerShell then treats as a failure.
    mat = bpy.data.materials.new("Look")
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 0.85
    if texture:
        img = nt.nodes.new("ShaderNodeTexImage")
        img.image = bpy.data.images.load(texture)
        nt.links.new(bsdf.inputs["Base Color"], img.outputs["Color"])
    else:
        # Flat grey reads silhouette and shading damage better than an albedo map,
        # which hides creases under its own contrast.
        bsdf.inputs["Base Color"].default_value = (0.62, 0.62, 0.64, 1)
    for o in meshes:
        o.data.materials.clear()
        o.data.materials.append(mat)

    world = bpy.data.worlds.new("W")
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.55
    bpy.context.scene.world = world
    sun = bpy.data.objects.new("S", bpy.data.lights.new("S", 'SUN'))
    sun.data.energy = 3.0
    sun.rotation_euler = (math.radians(55), 0, math.radians(35))
    bpy.context.collection.objects.link(sun)

    cam_data = bpy.data.cameras.new("C")
    cam_data.type = 'ORTHO'
    cam = bpy.data.objects.new("C", cam_data)
    bpy.context.collection.objects.link(cam)
    bpy.context.scene.camera = cam

    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.render.film_transparent = False
    sc.render.image_settings.file_format = 'PNG'
    return meshes, arms, cam, cam_data


def report_numbers(meshes, tag):
    """The measurements that belong beside the picture, not instead of it."""
    for o in meshes:
        me = o.data
        me.calc_loop_triangles()
        groups = {g.name: g.index for g in o.vertex_groups}

        # Match the whole hand region, fingers included. Matching only "hand" makes
        # the number incomparable across rigs: on the mannequin `hand_l` is just the
        # palm and the fingers live on `index_*`/`thumb_*`, so a rig WITH fingers
        # scores lower than one without. That misreads as "sparser hands".
        hand_idx = {i for n, i in groups.items()
                    if any(k in n.lower() for k in HAND_REGION)}
        hv = {v.index for v in me.vertices
              if any(g.group in hand_idx and g.weight > 0.5 for g in v.groups)}
        hand_tris = sum(1 for t in me.loop_triangles if all(i in hv for i in t.vertices))
        total = len(me.loop_triangles)
        finger_bones = sorted(n for n in groups
                              if any(k in n.lower() for k in FINGER_ONLY))

        # Absolute bind-pose edge length. The import gate cannot see this -- it
        # measures ratios -- and this is exactly where monk v3 hid its damage.
        lens = sorted((o.matrix_world @ me.vertices[e.vertices[0]].co
                       - o.matrix_world @ me.vertices[e.vertices[1]].co).length
                      for e in me.edges)
        p99 = lens[int(len(lens) * 0.99)] if lens else 0.0
        over = sum(1 for x in lens if x > 0.15)

        unweighted = sum(1 for v in me.vertices
                         if not [g for g in v.groups if g.weight > 1e-6])
        max_inf = max((len([g for g in v.groups if g.weight > 1e-6])
                       for v in me.vertices), default=0)

        print(f"NUMBERS {tag} mesh={o.name} verts={len(me.vertices)} tris={total} "
              f"hand_region_tris={hand_tris} "
              f"hand_region_pct={100.0 * hand_tris / max(total, 1):.2f} "
              f"finger_bones_weighted={len(finger_bones)} "
              f"bind_p99={p99:.4f} bind_max={lens[-1] if lens else 0:.4f} "
              f"bind_over_15cm={over} unweighted={unweighted} max_influences={max_inf}")
        if finger_bones:
            print(f"FINGERS {tag} {finger_bones}")


# ---------------------------------------------------------------------- cameras
def aim(cam, cam_data, target, size, yaw_deg, dist):
    cam_data.ortho_scale = size
    yaw = math.radians(yaw_deg)
    cam.location = (target.x + math.sin(yaw) * dist,
                    target.y - math.cos(yaw) * dist,
                    target.z)
    cam.rotation_euler = (math.radians(90), 0, yaw)


def shoot(path, w, h):
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


def posed_points(obj, group_filter=None, side=None):
    """World-space vertex positions with the armature applied at the current frame.

    `group_filter` is a '|'-separated set of name fragments; `side` further narrows
    to 'l' or 'r' using SIDES.
    """
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    idx = None
    if group_filter:
        keys = group_filter.lower().split("|")
        want = SIDES.get(side) if side else None
        idx = {g.index for g in obj.vertex_groups
               if any(k in g.name.lower() for k in keys)
               and (want is None or want(g.name.lower()))}
    pts = []
    for v_src, v_ev in zip(obj.data.vertices, me.vertices):
        if idx is None:
            pts.append(obj.matrix_world @ v_ev.co)
        elif any(g.group in idx and g.weight > 0.5 for g in v_src.groups):
            pts.append(obj.matrix_world @ v_ev.co)
    ev.to_mesh_clear()
    return pts


# ----------------------------------------------------------------- contact sheet
def load_rgba(path):
    img = bpy.data.images.load(path)
    # Read the stored values, not a colour-managed reinterpretation of them; the
    # sheet is written back out the same way, so the round trip is a no-op.
    img.colorspace_settings.name = 'Non-Color'
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape(h, w, 4)


def write_sheet(rows, path):
    """rows: list of list of image paths (ragged tolerated). Bottom-up like Blender."""
    tiles = [[load_rgba(p) for p in row] for row in rows]
    cell_h = max(t.shape[0] for row in tiles for t in row)
    cell_w = max(t.shape[1] for row in tiles for t in row)
    cols = max(len(row) for row in tiles)
    pad = 6
    H = len(tiles) * (cell_h + pad) + pad
    W = cols * (cell_w + pad) + pad
    sheet = np.zeros((H, W, 4), dtype=np.float32)
    sheet[..., 3] = 1.0

    # Blender images are bottom-up, so row 0 of `tiles` goes at the TOP of the
    # sheet only if we write it into the last band.
    for r, row in enumerate(tiles):
        band = len(tiles) - 1 - r
        for c, t in enumerate(row):
            th, tw = t.shape[0], t.shape[1]
            # Centre each tile in its cell; close-ups are square and shorter than
            # the full-body views, and bottom-aligning them reads as a rendering bug.
            y0 = pad + band * (cell_h + pad) + (cell_h - th) // 2
            x0 = pad + c * (cell_w + pad) + (cell_w - tw) // 2
            sheet[y0:y0 + th, x0:x0 + tw, :] = t

    out = bpy.data.images.new("sheet", width=W, height=H, alpha=True, float_buffer=False)
    out.colorspace_settings.name = 'Non-Color'
    out.pixels.foreach_set(sheet.reshape(-1))
    out.filepath_raw = path
    out.file_format = 'PNG'
    out.save()
    bpy.data.images.remove(out)
    return path


# ------------------------------------------------------------------------- main
def main():
    args = parse_args()
    n = len(args.fbx)
    tags = args.tag or []
    if len(tags) not in (0, n):
        raise SystemExit(f"--tag given {len(tags)} times for {n} --fbx")
    if not tags:
        tags = [os.path.splitext(os.path.basename(f))[0] for f in args.fbx]
    textures = per_file(args.texture, n, "texture")

    os.makedirs(args.out, exist_ok=True)
    views = [v.strip() for v in args.views.split(",") if v.strip()]
    closeups = [c.strip() for c in args.closeups.split(",") if c.strip()]

    sheet_rows = []
    for fbx, tag, tex in zip(args.fbx, tags, textures):
        print(f"\n=== {tag} :: {fbx}")
        meshes, arms, cam, cam_data = build_scene(fbx, tex)
        report_numbers(meshes, tag)

        sc = bpy.context.scene
        acts = list(bpy.data.actions)
        print(f"ACTIONS {tag} {[ (a.name, tuple(a.frame_range)) for a in acts ]}")
        if acts and arms:
            arm = arms[0]
            if not arm.animation_data:
                arm.animation_data_create()
            arm.animation_data.action = acts[0]
            f0, f1 = int(acts[0].frame_range[0]), int(acts[0].frame_range[1])
            k = max(args.frames, 1)
            frames = [f0] if k == 1 else [f0 + round((f1 - f0) * i / k) for i in range(k)]
        else:
            print(f"NOTE {tag} no action -- rendering bind pose only")
            frames = [sc.frame_current]

        # One framing for the whole file, taken from the bind pose, so frames stay
        # registered against each other and against the other file in the sheet.
        sc.frame_set(frames[0])
        bpy.context.view_layer.update()
        allp = [p for o in meshes for p in posed_points(o)]
        lo = Vector((min(p.x for p in allp), min(p.y for p in allp), min(p.z for p in allp)))
        hi = Vector((max(p.x for p in allp), max(p.y for p in allp), max(p.z for p in allp)))
        ctr = (lo + hi) / 2
        height = hi.z - lo.z
        dist = max(height * 3, 3.0)

        made = {}
        for fi, f in enumerate(frames):
            sc.frame_set(f)
            bpy.context.view_layer.update()
            for v in views:
                if v not in VIEWS:
                    continue
                aim(cam, cam_data, ctr, height * 1.08, VIEWS[v], dist)
                made[(v, fi)] = shoot(
                    os.path.join(args.out, f"{tag}_f{fi}_{v}.png"), args.width, args.height)

        mid = len(frames) // 2
        cell = min(args.width, args.height)
        closeup_cells = []
        for cu in closeups:
            if cu not in CLOSEUPS:
                print(f"NOTE {tag} unknown closeup '{cu}' -- known: {sorted(CLOSEUPS)}")
                continue
            groups, split = CLOSEUPS[cu]
            for side in (["l", "r"] if split else [None]):
                label = f"{cu}_{side}" if side else cu
                sc.frame_set(frames[mid])
                bpy.context.view_layer.update()
                pts = [p for o in meshes for p in posed_points(o, groups, side)]
                if not pts:
                    print(f"NOTE {tag} closeup '{label}' matched no vertex group")
                    continue
                c = sum(pts, Vector()) / len(pts)
                ext = max(max((p - c).length for p in pts) * 2.4, 0.12)
                aim(cam, cam_data, c, ext, 0.0, dist)
                made[(label, mid)] = shoot(
                    os.path.join(args.out, f"{tag}_f{mid}_{label}.png"), cell, cell)
                closeup_cells.append(label)

        row = [made[k] for k in [("front", 0), ("front", mid), ("side", mid)] if k in made]
        row += [made[(label, mid)] for label in closeup_cells if (label, mid) in made]
        if row:
            sheet_rows.append(row)

    if sheet_rows:
        sheet = write_sheet(sheet_rows, os.path.join(args.out, "SHEET.png"))
        print(f"SHEET {sheet}  rows(top->bottom)={tags}")
    print("DONE")


main()
