"""소서리스 스커트를 Blender cloth 로 실제 드레이프시켜 굽는다.

<b>왜 절차 생성을 시뮬로 바꾸는가.</b> 현재 스커트는 두께 0 의 평면 리본 12장이라 옆에서
보면 종잇장이고, 주름이 텍스처에 그려진 세로 그라디언트뿐이다. 천으로 안 읽히는 원인은
음영이 아니라 <b>형태</b>다 — 주름이 지오메트리로 없으면 어느 조명에서도 평면으로 렌더된다.

<b>파이프라인에서의 자리.</b> 이 스크립트는 <b>형상만</b> 만든다. 스키닝(Hips 100%)·Unity
<c>Cloth</c>·콜라이더는 그대로 <c>SorceressSkirtBuilder.cs</c> 가 한다 — 그쪽이 이미
다크나이트와 같은 구성으로 검증돼 있고, 여기서 다시 만들 이유가 없다.

<b>UV 는 시뮬 <i>전에</i> 준다.</b> 시뮬은 정점을 움직일 뿐 토폴로지를 바꾸지 않으므로,
스트립 파라미터 공간(u=폭, v=길이)에서 UV 를 미리 박아 두면 주름이 져도 UV 가 깨끗하다.
시뮬 후 smart-project 를 돌리면 주름마다 섬이 갈려 이음매가 생긴다.
"""
import bpy, bmesh, sys, os, math, random
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
BODY_FBX, OUT_DIR = argv[0], argv[1]
SIM_FRAMES = int(argv[2]) if len(argv) > 2 else 90

# ── 형상 파라미터 ─────────────────────────────────────────────────────────
# <b>해상도는 Unity Cloth 비용이 정한다.</b> Cloth 는 정점마다 시뮬하고 WebGL 은 단일
# 스레드다. 첫 판(7/14/10 · 시뮬 후 3,500 정점)은 기존 520 정점의 6.7배라 과하다.
# 아래는 solidify 까지 거쳐 약 1,800 정점 — 기존의 3.4배에서 멈춘다.
SEGMENTS_PER_STRIP = 5      # 스트립 하나의 폭 분할
STRIP_ROWS = 11             # 세로 분할 — 적으면 시뮬이 각지게 접힌다
STRIP_COUNT = 10
GAP_SEGMENTS = 2            # 폭 > 간격 이어야 리본이 아니라 찢긴 <b>천</b>으로 읽힌다
BELT_ABOVE_HIPS = 0.035
BAND_HEIGHT = 0.032
# 충돌 여유(몸 thickness_outer + 천 distance_min = 0.007)보다 <b>커야</b> 한다.
# 0.010 으로 두었을 때 정확히 여유와 같아져, 경계에 놓인 정점이 밀려나며 스트립이
# 벨트 위로 1.9~3.0 cm 튀었다 (게이트가 두 번 잡았다).
SURFACE_OFFSET = 0.014
STRIP_LEN_MIN = 0.30
STRIP_LEN_MAX = 0.50
# 테이퍼 대신 <b>fullness</b> — 아래로 갈수록 천이 늘어나야 주름이 생긴다. 실제 치마의
# 주름은 밑단 둘레가 허리 둘레보다 길어서 생기고, 좁아지는 스트립에는 생길 수가 없다.
STRIP_TAPER_MIN = 0.02
STRIP_TAPER_MAX = 0.16
STRIP_FULLNESS = 0.24       # 밑단 각폭 배수 = 1 + 이 값
PLEAT_DEPTH = 0.006         # 초기 주름 씨앗 — 완전히 매끈한 원통은 시뮬해도 안 접힌다
UNDER_LAYER_DROP = 0.15     # 속치마 길이 (스트립 사이로 반바지가 그대로 보이던 것을 막는다)
UNDER_LAYER_INSET = 0.004
THICKNESS = 0.0045          # solidify — 옆에서 종잇장으로 안 보이게
SEED = 20260802

bpy.ops.wm.read_factory_settings(use_empty=True)

# ── 몸 ─────────────────────────────────────────────────────────────────────
before = set(bpy.data.objects)
bpy.ops.import_scene.fbx(filepath=BODY_FBX)
new = [o for o in bpy.data.objects if o not in before]
body = [o for o in new if o.type == "MESH"][0]
arm = [o for o in new if o.type == "ARMATURE"][0]

# 아마추어 보정 스케일이 빠지지 않게 월드 변환을 보존한 뒤 적용한다 (베이크에서 겪은 함정)
for m in list(body.modifiers):
    body.modifiers.remove(m)
bw = body.matrix_world.copy()
body.parent = None
body.matrix_world = bw
bpy.context.view_layer.update()
bpy.ops.object.select_all(action="DESELECT")
body.select_set(True)
bpy.context.view_layer.objects.active = body
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

bverts = [v.co.copy() for v in body.data.vertices]
zs = [v.z for v in bverts]
print("BODY tris=%d height=%.4f (z %.4f..%.4f)"
      % (len(body.data.polygons), max(zs) - min(zs), min(zs), max(zs)))

hips = arm.data.bones.get("mixamorig:Hips")
if hips is None:
    raise SystemExit("mixamorig:Hips 를 못 찾았다")
hips_world = arm.matrix_world @ hips.head_local
print("HIPS world=(%.4f, %.4f, %.4f)" % (hips_world.x, hips_world.y, hips_world.z))

belt_top = hips_world.z + BELT_ABOVE_HIPS
belt_bottom = belt_top - BAND_HEIGHT
segments = STRIP_COUNT * (SEGMENTS_PER_STRIP + GAP_SEGMENTS)

# ── 벨트 높이의 몸 단면 반경 ──────────────────────────────────────────────
axis = Vector((hips_world.x, hips_world.y, 0.0))
radii = [0.0] * segments
hits = [0] * segments
for v in bverts:
    if v.z < belt_bottom or v.z > belt_top:
        continue
    dx = v.x - axis.x
    dy = v.y - axis.y
    r = math.hypot(dx, dy)
    a = math.atan2(dy, dx) % (2 * math.pi)
    s = min(int(a / (2 * math.pi) * segments), segments - 1)
    radii[s] = max(radii[s], r)
    hits[s] += 1

for _ in range(segments):
    if all(hits):
        break
    for s in range(segments):
        if hits[s]:
            continue
        p, n = (s - 1) % segments, (s + 1) % segments
        if hits[p] or hits[n]:
            radii[s] = max(radii[p], radii[n])
            hits[s] = 1
if not all(hits):
    raise SystemExit("벨트 높이에서 몸 단면을 못 쟀다 — BELT_ABOVE_HIPS 확인")
print("RADII min=%.4f max=%.4f" % (min(radii), max(radii)))

# ── 스커트 생성 (시뮬 전 형상 + UV) ───────────────────────────────────────
rng = random.Random(SEED)
bm = bmesh.new()
uv_layer = bm.loops.layers.uv.new("UVMap")
verts = []
uvs = []


def ring_pos(s, z, extra):
    a = (s % segments) / segments * 2 * math.pi
    r = radii[s % segments] + SURFACE_OFFSET + extra
    return Vector((axis.x + math.cos(a) * r, axis.y + math.sin(a) * r, z))


def add(co, uv):
    verts.append(bm.verts.new(co))
    uvs.append(uv)
    return len(verts) - 1


stride = SEGMENTS_PER_STRIP + GAP_SEGMENTS
band_top = [add(ring_pos(s, belt_top, 0.0),
                ((s % stride) / SEGMENTS_PER_STRIP, 1.0)) for s in range(segments)]
band_bot = [add(ring_pos(s, belt_bottom, 0.0),
                ((s % stride) / SEGMENTS_PER_STRIP, 0.94)) for s in range(segments)]

faces = []
for s in range(segments):
    n = (s + 1) % segments
    faces.append((band_top[s], band_top[n], band_bot[n], band_bot[s]))

spans = []
cursor = 0
while cursor + SEGMENTS_PER_STRIP + GAP_SEGMENTS <= segments:
    spans.append((cursor, SEGMENTS_PER_STRIP))
    cursor += SEGMENTS_PER_STRIP + GAP_SEGMENTS

for first, width in spans:
    length = rng.uniform(STRIP_LEN_MIN, STRIP_LEN_MAX)
    taper = rng.uniform(STRIP_TAPER_MIN, STRIP_TAPER_MAX)
    tip = rng.randrange(3)
    phase = rng.uniform(0.0, math.pi * 2)
    cols = width + 1
    prev = [band_bot[(first + c) % segments] for c in range(cols)]
    for r in range(1, STRIP_ROWS + 1):
        t = r / STRIP_ROWS
        row = []
        for c in range(cols):
            across = c / (cols - 1)
            # 아래로 갈수록 각폭이 넓어진다(fullness). 넘치는 천이 시뮬에서 주름으로 접힌다.
            spread = (1.0 + STRIP_FULLNESS * t) * (1.0 - taper * t)
            centred = (across - 0.5) * spread + 0.5
            seg_pos = first + centred * width
            s0 = int(math.floor(seg_pos))
            frac = seg_pos - s0
            # 주름 씨앗 — 폭 방향 사인파를 반경에 실어 접힐 자리를 미리 만든다
            pleat = PLEAT_DEPTH * math.sin(across * math.pi * 2.0 + phase) * t
            a = ring_pos(s0, belt_top, pleat)
            b = ring_pos(s0 + 1, belt_top, pleat)
            p = a.lerp(b, frac)
            edge = abs(across - 0.5) * 2
            ragged = (1 - edge * edge * 0.26 * t if tip == 0 else
                      1 - (1 - across) * 0.22 * t if tip == 1 else
                      1 - edge * 0.09 * t)
            p.z = belt_bottom - length * t * ragged
            row.append(add(p, (across, 0.94 * (1 - t))))
        for c in range(cols - 1):
            faces.append((prev[c], prev[c + 1], row[c + 1], row[c]))
        prev = row

# ── 속치마 — 스트립 사이로 반바지가 그대로 보이던 것을 막는다 ──────────────
under_rows = 3
prev = list(band_bot)
for r in range(1, under_rows + 1):
    t = r / under_rows
    row = [add(ring_pos(s, belt_bottom - UNDER_LAYER_DROP * t, -UNDER_LAYER_INSET),
               (0.5, 0.94 * (1 - t * 0.35)))
           for s in range(segments)]
    for s in range(segments):
        n = (s + 1) % segments
        faces.append((prev[s], prev[n], row[n], row[s]))
    prev = row

for f in faces:
    try:
        bm.faces.new([verts[i] for i in f])
    except ValueError:
        pass                      # 중복 면은 건너뛴다

bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.verts.index_update()          # 인덱스를 갱신하지 않으면 아래 uvs[...] 조회가 어긋난다
for face in bm.faces:
    for loop in face.loops:
        loop[uv_layer].uv = uvs[loop.vert.index]

mesh = bpy.data.meshes.new("SM_Sorceress_Skirt")
bm.to_mesh(mesh)
bm.free()
skirt = bpy.data.objects.new("Skirt", mesh)
bpy.context.collection.objects.link(skirt)
print("SKIRT pre-sim verts=%d tris=%d" % (len(mesh.vertices), len(mesh.polygons)))

# 허리(밴드 윗줄)만 고정한다 — 나머지는 중력과 충돌이 정한다
pin = skirt.vertex_groups.new(name="pin")
pin.add(band_top, 1.0, "REPLACE")

# ── 시뮬 ──────────────────────────────────────────────────────────────────
scene = bpy.context.scene
scene.frame_start = 1
scene.frame_end = SIM_FRAMES

col = body.modifiers.new("coll", "COLLISION")
body.collision.thickness_outer = 0.003
body.collision.thickness_inner = 0.003
body.collision.damping = 0.4

cm = skirt.modifiers.new("cloth", "CLOTH")
cs = cm.settings
cs.quality = 12
cs.mass = 0.25
# 첫 판이 밧줄처럼 꼬였다: bending 0.6 · self-collision 3 mm 조합에서 좁은 스트립이
# 비틀리며 서로를 밀어냈다. 굽힘을 세우고 감쇠를 올려 <b>흔들림 없이 가라앉게</b> 한다.
cs.tension_stiffness = 40
cs.compression_stiffness = 40
cs.shear_stiffness = 20
cs.bending_stiffness = 8.0
cs.tension_damping = 25
cs.compression_damping = 25
cs.shear_damping = 15
cs.bending_damping = 5.0
cs.air_damping = 3.0
cs.vertex_group_mass = "pin"
cs.pin_stiffness = 1.0
# self-collision 을 끈다. 스트립은 원래 떨어져 있고, Unity 쪽 Cloth 도 같은 이유로
# selfCollisionDistance = 0 이다 (SorceressSkirtBuilder 주석). 켜면 터지고, 꺼도
# 쿼터뷰에서 관통이 보이지 않는다.
cm.collision_settings.use_self_collision = False
cm.collision_settings.distance_min = 0.004
cm.collision_settings.collision_quality = 8

print("SIM %d frames..." % SIM_FRAMES)
for f in range(scene.frame_start, scene.frame_end + 1):
    scene.frame_set(f)
    if f % 30 == 0:
        print("  frame %d" % f)

# 시뮬 결과를 형상으로 굳힌다
bpy.ops.object.select_all(action="DESELECT")
skirt.select_set(True)
bpy.context.view_layer.objects.active = skirt
depsgraph = bpy.context.evaluated_depsgraph_get()
baked = bpy.data.meshes.new_from_object(skirt.evaluated_get(depsgraph))
skirt.modifiers.clear()
skirt.data = baked
scene.frame_set(1)

zs = [v.co.z for v in skirt.data.vertices]
print("POST-SIM z %.4f..%.4f (drop %.4f m)" % (min(zs), max(zs), belt_top - min(zs)))

# 핀이 실제로 걸렸는지 확인한다. 핀 그룹 이름이 틀리거나 인덱스가 어긋나면 Blender 는
# 아무 말 없이 전부 떨어뜨린다 — 그 실패는 "천이 좀 처졌네"로 보여 놓치기 쉽다.
pin_drift = max(abs(skirt.data.vertices[i].co.z - belt_top) for i in band_top)
pin_radial = max(
    abs(math.hypot(skirt.data.vertices[i].co.x - axis.x,
                   skirt.data.vertices[i].co.y - axis.y)
        - (radii[i % segments] + SURFACE_OFFSET))
    for i in band_top)
print("PIN drift_z=%.5f drift_r=%.5f m" % (pin_drift, pin_radial))
if pin_drift > 0.002 or pin_radial > 0.004:
    raise SystemExit("PIN_FAIL 허리 고정이 안 먹었다 — vertex_group_mass 와 인덱스를 확인할 것")

# 스트립이 위로 말려 올라가지 않았는지. 첫 판은 벨트보다 4.7 cm 위로 튀었다.
if max(zs) > belt_top + 0.005:
    raise SystemExit("RISE_FAIL 스트립이 벨트 위로 %.3f m 올라갔다" % (max(zs) - belt_top))

# ── 두께 · 매끈한 음영 ────────────────────────────────────────────────────
sol = skirt.modifiers.new("sol", "SOLIDIFY")
sol.thickness = THICKNESS
sol.offset = 0.0
sol.use_rim = True
bpy.ops.object.modifier_apply(modifier="sol")

for p in skirt.data.polygons:
    p.use_smooth = True

print("FINAL verts=%d tris=%d" % (len(skirt.data.vertices), len(skirt.data.polygons)))

# ── 렌더 (형상 검수) ──────────────────────────────────────────────────────
# 수치만으로는 "스트립이 말려 올라갔는가"를 못 본다. 굽기 전에 그림으로 확인한다.
os.makedirs(OUT_DIR, exist_ok=True)
gray = bpy.data.materials.new("Gray")
gray.use_nodes = True
gb = gray.node_tree.nodes["Principled BSDF"]
gb.inputs["Base Color"].default_value = (0.62, 0.62, 0.63, 1)
gb.inputs["Roughness"].default_value = 0.62
for o in (body, skirt):
    o.data.materials.clear()
    o.data.materials.append(gray)

world = bpy.data.worlds.new("W")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.20, 1)


def sun(name, rot, energy):
    d = bpy.data.lights.new(name, "SUN")
    d.energy = energy
    o = bpy.data.objects.new(name, d)
    bpy.context.collection.objects.link(o)
    o.rotation_euler = rot


sun("key", (math.radians(55), 0, math.radians(-35)), 3.2)
sun("fill", (math.radians(75), 0, math.radians(125)), 1.1)
cam_data = bpy.data.cameras.new("C")
cam_data.lens_unit = "FOV"
cam_data.angle = math.radians(32)
cam = bpy.data.objects.new("C", cam_data)
bpy.context.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = "BLENDER_EEVEE"
scene.view_settings.view_transform = "Standard"

focus_z = (belt_top + min(v.co.z for v in skirt.data.vertices)) * 0.5


def shoot(name, pos, look, w, h):
    scene.render.resolution_x = w
    scene.render.resolution_y = h
    cam.location = pos
    cam.rotation_euler = (Vector(look) - Vector(pos)).normalized().to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(OUT_DIR, name)
    bpy.ops.render.render(write_still=True)
    print("RENDER " + name)


shoot("sim_front.png", (0.0, -1.05, focus_z + 0.05), (0.0, 0.0, focus_z), 760, 760)
shoot("sim_side.png", (1.05, -0.05, focus_z + 0.05), (0.0, 0.0, focus_z), 760, 760)
shoot("sim_persp.png", (0.72, -0.78, focus_z + 0.30), (0.0, 0.0, focus_z - 0.03), 760, 760)

for o in (body, skirt):
    o.data.materials.clear()

# ── 내보내기 ──────────────────────────────────────────────────────────────
# <b>FBX 를 쓰지 않는다.</b> 첫 판을 FBX 로 내보냈더니 Unity 에 <b>1/100 스케일 · Z-up</b> 으로
# 들어왔다 — ASSET_PIPELINE 규칙 17 이 경고하는 축·단위 사고 그대로다. 좌표를 직접 써서
# 넘기면 importer 의 숨은 변환이 개입할 여지가 없고, 아래 한 줄이 규약의 전부가 된다.
#
#   Unity(x, y, z) = Blender(x, z, -y)
#
# 이 매핑은 추정이 아니라 실측이다: 같은 FBX 에서 mixamorig:Hips 가 Blender 는
# (0.0000, -0.0091, 1.0312), Unity 는 (0.0000, 1.0312, 0.0091) 이다.
# 삼각형 winding 은 C# 쪽 법선 게이트(outwardDot)가 판정하므로 여기서 뒤집지 않는다.
import json

mesh_out = skirt.data
mesh_out.calc_loop_triangles()
uv_layer = mesh_out.uv_layers.active.data

# loop 마다 UV 가 다를 수 있으므로 (정점, UV) 조합으로 정점을 나눈다 — Unity Mesh 와 같은 모델
key_to_index = {}
positions, normals, uvs_out, tris = [], [], [], []
for tri in mesh_out.loop_triangles:
    for li in tri.loops:
        loop = mesh_out.loops[li]
        vi = loop.vertex_index
        uv = uv_layer[li].uv
        key = (vi, round(uv.x, 5), round(uv.y, 5))
        idx = key_to_index.get(key)
        if idx is None:
            co = mesh_out.vertices[vi].co
            no = mesh_out.corner_normals[li].vector if hasattr(mesh_out, "corner_normals") \
                else mesh_out.vertices[vi].normal
            idx = len(positions) // 3
            key_to_index[key] = idx
            positions += [round(co.x, 6), round(co.z, 6), round(-co.y, 6)]
            normals += [round(no.x, 6), round(no.z, 6), round(-no.y, 6)]
            uvs_out += [round(uv.x, 6), round(uv.y, 6)]
        tris.append(idx)

data = {
    "source": "skirt_sim.py (Blender cloth) — Unity 좌표계로 변환 완료",
    "axisMap": "unity(x,y,z) = blender(x,z,-y)",
    "beltTopY": round(belt_top, 6),
    "beltBottomY": round(belt_bottom, 6),
    "hipsY": round(hips_world.z, 6),
    "axisX": round(axis.x, 6),
    "axisZ": round(-axis.y, 6),
    "radiusMin": round(min(radii), 6),
    "radiusMax": round(max(radii), 6),
    "vertices": positions,
    "normals": normals,
    "uvs": uvs_out,
    "triangles": tris,
}
out = os.path.join(OUT_DIR, "SM_Sorceress_Skirt_Sim.json")
with open(out, "w", encoding="utf-8") as f:
    json.dump(data, f, separators=(",", ":"))
print("WROTE %s  verts=%d tris=%d" % (out, len(positions) // 3, len(tris) // 3))

# Unity 쪽 게이트가 대조할 기준값
print("EXPECT belt_top_z=%.5f belt_bottom_z=%.5f hips_z=%.5f radius=%.5f..%.5f"
      % (belt_top, belt_bottom, hips_world.z, min(radii), max(radii)))
print("SKIRT_DONE")
