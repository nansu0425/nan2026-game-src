"""Split the Meshy shell into glass / shell(brass+cork) submeshes and build an
interior liquid mesh, so the glass can be transparent with real liquid inside.

Meshy returns one hollow shell, which cannot read as "a bottle with liquid in it":
from above the red is plainly paint on the outer surface. This rebuilds it as three
parts and normalises scale/origin for Unity.

Usage:
    blender --background --factory-startup --python build_health_potion.py -- \
        <model.glb> <texture_metallic.png> <out.fbx> <height> <level> <wall> <neck_z>

Arguments used for Assets/Props/HealthPotion (see Documentation/asset-ledger.md):
    height  1.0     metres, bottle is normalised to this and its origin put at the base
    level   0.44    liquid surface height in that space
    wall    0.024   glass thickness: liquid radius = body radius - wall
    neck_z  0.62    glass above this is emitted opaque, not transparent

Why the liquid is lathed rather than a shrunken copy of the shell, and why the neck
must be opaque, are recorded in the ledger row -- both were arrived at by discarding
the obvious approach first.
"""
import bpy, bmesh, sys, os, math, mathutils
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
src = argv[0]           # model.glb
metal_path = argv[1]    # texture_metallic.png
dst = argv[2]           # output fbx
target_height = float(argv[3])
liquid_level = float(argv[4])   # in final object space (0 = bottom)
wall = float(argv[5])           # inner-shell scale for the liquid
neck_z = float(argv[6])         # glass above this height is drawn opaque

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=src)

meshes = [o for o in bpy.data.objects if o.type == 'MESH']
for o in list(bpy.data.objects):
    if o.type != 'MESH':
        bpy.data.objects.remove(o, do_unlink=True)

bpy.ops.object.select_all(action='DESELECT')
for o in meshes:
    o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1:
    bpy.ops.object.join()
obj = bpy.context.view_layer.objects.active

bpy.ops.object.select_all(action='DESELECT')
obj.select_set(True)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def bounds(o):
    lo = mathutils.Vector((1e9, 1e9, 1e9))
    hi = mathutils.Vector((-1e9, -1e9, -1e9))
    for v in o.data.vertices:
        w = o.matrix_world @ v.co
        for i in range(3):
            lo[i] = min(lo[i], w[i])
            hi[i] = max(hi[i], w[i])
    return lo, hi


lo, hi = bounds(obj)
s = target_height / (hi.z - lo.z)
obj.scale = (s, s, s)
bpy.ops.object.transform_apply(scale=True)
lo, hi = bounds(obj)
offset = mathutils.Vector(((lo.x + hi.x) * 0.5, (lo.y + hi.y) * 0.5, lo.z))
for v in obj.data.vertices:
    v.co -= offset
obj.data.update()
lo, hi = bounds(obj)
print("SHELL size=%.4f %.4f %.4f lo.z=%.4f" % (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z, lo.z))

# ---- read metallic map so faces can be classified the same way the textures were
img = bpy.data.images.load(metal_path)
W, H = img.size
buf = np.empty(W * H * 4, dtype=np.float32)
img.pixels.foreach_get(buf)
metal = buf.reshape(H, W, 4)[:, :, 0]

mat_shell = bpy.data.materials.new("M_HealthPotion_Shell")
mat_glass = bpy.data.materials.new("M_HealthPotion_Glass")
mat_liquid = bpy.data.materials.new("M_HealthPotion_Liquid")
obj.data.materials.clear()
obj.data.materials.append(mat_shell)
obj.data.materials.append(mat_glass)

me = obj.data
uv_layer = me.uv_layers.active.data
info = []
for poly in me.polygons:
    u = 0.0
    v = 0.0
    for li in poly.loop_indices:
        uv = uv_layer[li].uv
        u += uv[0]
        v += uv[1]
    u /= poly.loop_total
    v /= poly.loop_total
    px = int(min(max(u, 0.0), 0.9999) * W)
    py = int(min(max(v, 0.0), 0.9999) * H)
    c = poly.center
    # Use the face's outermost VERTEX radius, not the face centre: on a faceted
    # mesh a large flat face has its centre pulled well inside the hull, which
    # makes ordinary body faces look like protruding ornaments.
    rmax = 0.0
    for vi in poly.vertices:
        p = me.vertices[vi].co
        rmax = max(rmax, (p.x * p.x + p.y * p.y) ** 0.5)
    info.append((poly.index, metal[py, px] > 0.45, rmax, c.z))

# Ornaments that stick out past the body (the front diamond's gem) are not glass:
# leaving them transparent makes them sort badly against the bottle. Build a
# per-height radius profile from the glass candidates and pull out the outliers.
# Metallic map decides glass vs brass, plus one height rule: the neck stays opaque.
# URP forces _ZWrite off on transparent materials (it re-validates on every load, so
# setting it sticks on disk but not in memory), and without depth the neck's glass
# blends over the body's glass in arbitrary order -> black shards. The body alone is
# convex, so after back-face culling its front faces never overlap each other.
# The HUD icon has an opaque black neck anyway.
candidates = [idx for (idx, is_metal, _, _) in info
              if not is_metal and me.polygons[idx].center.z <= neck_z]

# Split the candidates into connected islands. The body glass is one large sheet;
# fittings like the front diamond's gem are ringed by brass and come out as small
# separate islands. Leaving those transparent shows the liquid behind them, which
# reads as "the ornament is full of potion". Adjacency is by welded position, since
# Meshy splits vertices at every UV seam.
def vkey(p):
    return (round(p.x, 5), round(p.y, 5), round(p.z, 5))


parent = {i: i for i in candidates}


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


edge_owner = {}
for idx in candidates:
    vs = list(me.polygons[idx].vertices)
    for i in range(len(vs)):
        a = vkey(me.vertices[vs[i]].co)
        b = vkey(me.vertices[vs[(i + 1) % len(vs)]].co)
        e = (a, b) if a <= b else (b, a)
        if e in edge_owner:
            union(edge_owner[e], idx)
        else:
            edge_owner[e] = idx

islands = {}
for idx in candidates:
    islands.setdefault(find(idx), []).append(idx)

# The brass straps cut the body glass into several panels, so "largest island" is
# the wrong test — measured: six panels of 102..373 faces, each spanning z 0.14..0.637.
# Fittings and the base scraps stop far lower (the front diamond's gem is 29 faces,
# z 0.065..0.196). Keep only islands that run up the full body.
BODY_TOP = 0.55 * target_height
body_set = set()
for isl in islands.values():
    zmax = max(me.vertices[vi].co.z
               for idx in isl for vi in me.polygons[idx].vertices)
    if zmax >= BODY_TOP:
        body_set.update(isl)
print("GLASS islands=%d bodyPanelFaces=%d" % (len(islands), len(body_set)))

n_glass = 0
n_neck = 0
n_island = 0
for (idx, is_metal, _, _) in info:
    poly = me.polygons[idx]
    if is_metal:
        poly.material_index = 0
    elif poly.center.z > neck_z:
        poly.material_index = 0
        n_neck += 1
    elif idx not in body_set:
        poly.material_index = 0
        n_island += 1
    else:
        poly.material_index = 1
        n_glass += 1
print("FACES total=%d glass=%d shell=%d (neck=%d, detached fittings=%d)"
      % (len(me.polygons), n_glass, len(me.polygons) - n_glass, n_neck, n_island))

obj.name = "SM_HealthPotion"
me.name = "SM_HealthPotion"

# ---- liquid: inner shell, cut at the level, capped with a flat surface
liq_mesh = bpy.data.meshes.new("SM_HealthPotion_Liquid")
liq = bpy.data.objects.new("SM_HealthPotion_Liquid", liq_mesh)
bpy.context.collection.objects.link(liq)
liq.data.materials.append(mat_liquid)

bm = bmesh.new()
# Lathe the liquid from the body's radius profile instead of shrinking a copy of
# the shell. A shrunken copy drags every surface ornament inward with it, so the
# front diamond's bulge became a diamond-shaped pocket of liquid — the gem read as
# "filled with potion" rather than as a fitting on the glass.
# Sample the body glass by height AND azimuth. A purely axial profile makes the
# liquid a solid of revolution while the bottle is not one (panel radii measured
# 0.334..0.375 around the axis), so the gap — read as glass thickness — varies with
# direction. Following the hull per azimuth keeps that gap constant.
ZPROF = 24
APROF = 16
grid = [[[] for _ in range(APROF)] for _ in range(ZPROF)]
for poly in me.polygons:
    if poly.material_index != 1:      # body glass only (neck/brass are shell)
        continue
    for vi in poly.vertices:
        p = me.vertices[vi].co
        zi = min(ZPROF - 1, max(0, int(p.z / target_height * ZPROF)))
        ai = int((math.atan2(p.y, p.x) + math.pi) / (2 * math.pi) * APROF) % APROF
        grid[zi][ai].append((p.x * p.x + p.y * p.y) ** 0.5)

# Low percentile, not median: on a faceted hull the centre of a flat face sits well
# inside the vertex ring, so a median-radius liquid pokes out through those faces.
cell = [[0.0] * APROF for _ in range(ZPROF)]
for zi in range(ZPROF):
    for ai in range(APROF):
        xs = sorted(grid[zi][ai])
        if xs:
            cell[zi][ai] = xs[max(0, int(len(xs) * 0.15))]

rows = [zi for zi in range(ZPROF) if any(cell[zi][ai] > 0.0 for ai in range(APROF))]
lowest = rows[0] if rows else 0
highest = rows[-1] if rows else 0
for zi in rows:                                    # close azimuth gaps within a row
    for ai in range(APROF):
        if cell[zi][ai] == 0.0:
            for d in range(1, APROF):
                a1, a2 = cell[zi][(ai - d) % APROF], cell[zi][(ai + d) % APROF]
                if a1 > 0.0 or a2 > 0.0:
                    cell[zi][ai] = max(a1, a2) if min(a1, a2) == 0.0 else (a1 + a2) * 0.5
                    break
for zi in range(lowest, highest + 1):              # close row gaps
    if all(cell[zi][ai] == 0.0 for ai in range(APROF)):
        cell[zi] = list(cell[zi - 1])
# Below the panels there is no glass to measure — the body glass starts above the
# brass base ring. Carrying the nearest (widest) radius down there pushes the liquid
# out past the ring, so taper to the base instead.
for zi in range(lowest):
    f = zi / float(lowest) if lowest > 0 else 0.0
    cell[zi] = [cell[lowest][ai] * f for ai in range(APROF)]
for zi in range(highest + 1, ZPROF):
    cell[zi] = list(cell[highest])

# smooth around the axis so facet noise does not ripple the liquid surface
for zi in range(ZPROF):
    src = list(cell[zi])
    for ai in range(APROF):
        cell[zi][ai] = (src[(ai - 1) % APROF] + src[ai] * 2.0 + src[(ai + 1) % APROF]) / 4.0


def radius_at(z, ang):
    tz = z / target_height * ZPROF - 0.5
    z0i = int(math.floor(tz))
    fz = tz - z0i
    ta = (ang + math.pi) / (2 * math.pi) * APROF - 0.5
    a0i = int(math.floor(ta))
    fa = ta - a0i

    def at(zi, ai):
        return cell[min(ZPROF - 1, max(0, zi))][ai % APROF]

    top = at(z0i, a0i) * (1 - fa) + at(z0i, a0i + 1) * fa
    bot = at(z0i + 1, a0i) * (1 - fa) + at(z0i + 1, a0i + 1) * fa
    return top * (1 - fz) + bot * fz


SEG = 32
DIV = 16
z0 = wall
z1 = liquid_level
rings = []
for i in range(DIV + 1):
    z = z0 + (z1 - z0) * i / DIV
    ring = []
    for s in range(SEG):
        ang = 2 * math.pi * s / SEG - math.pi
        r = max(0.012, radius_at(z, ang) - wall)
        ring.append(bm.verts.new((r * math.cos(ang), r * math.sin(ang), z)))
    rings.append(ring)
bm.verts.ensure_lookup_table()
for i in range(DIV):
    for s in range(SEG):
        s2 = (s + 1) % SEG
        bm.faces.new([rings[i][s], rings[i][s2], rings[i + 1][s2], rings[i + 1][s]])
bm.faces.new(rings[DIV])                    # liquid surface
bm.faces.new(list(reversed(rings[0])))      # bottom
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
mid = [radius_at(0.30, 2 * math.pi * s / SEG - math.pi) for s in range(SEG)]
print("LIQUID hull-following: panelZmin=%.3f open=%d  glassR@0.30 min=%.4f max=%.4f spread=%.1f%%"
      % (lowest / float(ZPROF) * target_height,
         len([e for e in bm.edges if e.is_boundary]),
         min(mid), max(mid), (max(mid) / min(mid) - 1.0) * 100.0))
print("LIQUID r(z) at azimuth 0: " + " ".join(
    "%.2f:%.3f" % (zz, max(0.012, radius_at(zz, 0.0) - wall))
    for zz in [0.03, 0.06, 0.10, 0.14, 0.20, 0.30, 0.40, 0.44]))
for f in bm.faces:
    f.material_index = 0
bm.to_mesh(liq.data)
bm.free()
liq.data.update()
print("LIQUID verts=%d polys=%d" % (len(liq.data.vertices), len(liq.data.polygons)))

for m in (mat_shell, mat_glass, mat_liquid):
    if m.use_nodes and m.node_tree:
        for n in list(m.node_tree.nodes):
            if n.type == 'TEX_IMAGE':
                m.node_tree.nodes.remove(n)
for im in list(bpy.data.images):
    bpy.data.images.remove(im)

os.makedirs(os.path.dirname(dst), exist_ok=True)
bpy.ops.object.select_all(action='DESELECT')
obj.select_set(True)
liq.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.ops.export_scene.fbx(
    filepath=dst,
    use_selection=True,
    path_mode='STRIP',
    apply_scale_options='FBX_SCALE_ALL',
    bake_space_transform=True,
    object_types={'MESH'},
    use_mesh_modifiers=True,
    mesh_smooth_type='FACE',
    use_tspace=True,
    add_leaf_bones=False,
    axis_forward='-Z',
    axis_up='Y',
)
print("EXPORTED %s bytes=%d" % (dst, os.path.getsize(dst)))
