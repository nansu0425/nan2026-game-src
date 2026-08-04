"""소서리스 망토를 Blender cloth 로 드레이프시켜 굽는다.

<b>스커트와 같은 자리, 다른 목표.</b> 구조는 <c>skirt_sim.py</c> 를 그대로 따른다 —
형상만 만들고 스키닝·Unity <c>Cloth</c>·콜라이더는 <c>SorceressCloakBuilder.cs</c> 가 한다.
다만 <b>해상도 목표가 반대다.</b> 스커트는 주름을 지오메트리로 넣으려 했고 그래서 정점이
2,020 개까지 갔다. 다크나이트 망토를 실측해 보니 <b>520 정점</b>이고 품질은 전부
normal map 에 있었다(같은 지오메트리에서 normal 만 끄면 우리 스커트와 같은 매끈한 판이 된다).
그래서 여기서는 런타임 메시를 <b>일부러 성기게</b> 두고, 주름은 <c>HIGH_RES</c> 판을 따로 구워
normal 로 옮긴다.

<b>왜 두 판인가.</b> 같은 파라미터·같은 시드로 해상도만 올린 판이 high-poly 가 되어야
베이크가 성립한다(low 정점이 high 표면 위에 있어야 한다). 형상을 두 번 설계하지 않고
<c>--high</c> 플래그 하나로 가른다.

<b>팔을 덮지 않는다.</b> 칼라는 몸통 단면만 따라간다 — A-pose 에서 팔은 어깨 높이의
±90° 방향으로 뻗어 있어 단면 측정에 그대로 섞여 들어오고(실측 r≈0.83 m), 거르지 않으면
칼라가 팔까지 감싸는 원이 된다. <c>TORSO_RADIUS_CAP</c> 이 그 필터다.

<b>앞은 열려 있다.</b> 컨셉(v3b)대로 쇄골에서 클래스프 2개로 걸치고 앞이 벌어진다.
그래서 링이 아니라 <b>호(arc)</b> 이고, 그 양 끝 세로 모서리가 금색 룬 트림이 올라갈 자리다 —
UV 의 u=0 · u=1 이 그 두 모서리이므로 텍스처에서 가장자리 띠만 칠하면 트림이 된다.

좌표 규약은 스커트와 같다: <c>unity(x, y, z) = blender(x, z, -y)</c>.
"""
import bpy, bmesh, sys, os, math, random
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:]
BODY_FBX, OUT_DIR = argv[0], argv[1]
SIM_FRAMES = int(argv[2]) if len(argv) > 2 else 90

# ── 해상도 ────────────────────────────────────────────────────────────────
# <b>시뮬은 고해상도로 한 번만 돌리고, 런타임 메시는 그 격자를 솎아서 만든다.</b>
# 처음에는 <c>--high</c> 플래그로 두 판을 따로 돌렸는데 그러면 안 된다 — 같은
# 파라미터라도 해상도가 다르면 주름이 <b>다른 자리에</b> 잡히고, low 정점이 high 표면
# 위에 있지 않아 normal 베이크가 성립하지 않는다. 격자를 솎으면 런타임 정점이 high 의
# 정점 <b>부분집합</b>이므로 대응 오차가 0 이다.
# <b>열과 행의 값어치가 다르다.</b> 세로로 흐르는 주름과 밑단 외곽선을 그리는 것은 <b>열</b>이고,
# 행은 매끄럽게 늘어지는 곡선만 담당한다. 22열로 뽑았더니 밑단이 22각형이라 각져 보였다.
# 그래서 열은 늘리고 행은 줄인다 — 정점 수는 오히려 내려간다.
COLS = 60                            # 폭 분할 (호를 따라)
ROWS = 54                            # 길이 분할
DEC_COL = 2                          # 런타임 열 솎음 → 31
DEC_ROW = 3                          # 런타임 행 솎음 → 19

# <b>칼라는 수평 링이 아니다.</b> 첫 판이 그랬는데, 그러면 ±90° 구간이 어깨 위가 아니라
# 가슴 옆 <b>허공</b>을 지나 앞자락이 받칠 것 없이 흘러내렸다(렌더에서 자루처럼 뭉쳤다).
# 실제 망토처럼 <b>앞은 쇄골로 내려오고 옆은 어깨 위로 올라가는</b> 곡선을 쓴다.
# 값은 실측 기준이다 — Neck 1.5155 · Shoulder 1.5049 · 쇄골 약 1.44.
COLLAR_DROP_FRONT = 0.074   # Neck 아래로 이만큼 = 쇄골(클래스프 자리)
COLLAR_DROP_SIDE = 0.011    # 어깨 꼭대기
# 0.046 으로 두었더니 등 위쪽에 천이 시작되지 않는 <b>맨살 구간</b>이 20 cm 넘게 남았고
# (망토만 렌더해서야 보였다), 0.015 로 올렸더니 이번엔 그 높이의 단면이 <b>목</b>이라
# 반경이 4.3 cm 로 줄어 천이 목을 타고 7 cm 올라갔다(RISE 게이트가 잡았다).
COLLAR_DROP_BACK = 0.032    # 등 위쪽 — 목 아래, 어깨뼈 위
COLLAR_BAND = 0.022         # 고정될 밴드의 세로 폭
# <b>밑단은 발보다 위에 있어야 한다.</b> 0.16(발목)으로 두었더니 실제 최저 정점이 0.120 이라
# 발과 같은 공간에 있었고, play mode 에서 걸을 때 발이 천을 뚫고 나왔다. Unity Cloth 의
# 캡슐 충돌은 "축에서 r 이상"이라는 단면 조건뿐이라 앞뒤 구분이 없어서, 발이 한 번 넘어가면
# 반대편에서도 조건이 만족돼 <b>스스로 돌아오지 못한다</b> — 콜라이더를 아무리 맞춰도
# 확률만 낮아진다. 그래서 애초에 만나지 않게 한다.
# 실측(전투 씬, 걷기·달리기): 발목 최고 0.143 · 발 메시 상단 약 0.17 · 무릎 최고 0.463.
# 0.34 면 실제 최저 정점이 약 0.30 이라 발 상단과 13 cm 뜬다. 종아리 중간이고, 닿는 것은
# 이제 종아리인데 그쪽은 캡슐이 살갗까지 덮는다.
HEM_Y = 0.34                # 밑단 기준 높이(월드) — 종아리 중간. 찢김은 여기서 더 내려간다
# <b>앞자락은 팔보다 뒤에 있어야 한다.</b> 62° 만 열어 두면 천이 팔 바깥까지 감싸서 팔이
# 망토 속에 들어가 버린다. 팔은 몸 옆(정면에서 ±90°)에 걸리므로, 천의 끝을 그보다
# <b>뒤로</b> 보내면 어깨에 걸린 채 등으로만 흐르고 팔이 자유로워진다.
# 다크나이트 망토가 같은 구조다 — 폭 0.36 m 로 등만 덮는다.
# 184°(끝이 정면 ±92°)로는 끝이 <b>팔과 같은 자리</b>라 팔의 59% 가 가려졌다.
# 팔은 몸 옆 ±90° 에 있으므로 천의 끝은 그보다 확실히 뒤여야 한다.
OPEN_DEG = 210.0            # 앞이 벌어진 각도 → 천은 150°(등 중심 ±75°)만 덮는다
# 밑단만 160° 로 더 감싸게 했더니 fullness 까지 겹쳐 밑단 끝이 정면 ±71° 까지 와서
# <b>아래에서 팔을 다시 가렸다.</b> 위아래 같은 각도로 두어 자락이 끝까지 팔 뒤에 머문다.
OPEN_HEM_DEG = 210.0
# <b>망토는 원통이 아니라 원뿔이다.</b> 매 행의 반경을 "몸 단면 + 여유"로 잡으면 천이 몸을
# 따라 내려가는 통이 되고, 그러면 ① 밑단이 어깨 폭과 같고 ② 퍼질 곳이 없어 주름이 한둘이며
# ③ 실루엣이 망토가 아니라 몸의 것이 된다. 실제 망토는 원형으로 재단해 목에서 좁고 밑단이
# 어깨의 서너 배로 퍼지며, 그 <b>남는 둘레</b>가 목에서 밑단까지 길게 뻗는 방사형 주름이 된다.
CONE_GAIN = 0.40            # 밑단에서 몸 반경에 더해지는 양 — 이것이 원뿔의 기울기다
# 1.15 로 두면 가슴 높이에서 천이 반경 0.24 m 라 내린 팔 바깥면(0.22 m)과 겹쳐, 천이 팔에
# 걸려 원뿔이 무너졌다. 1 보다 <b>작게</b> 두면 위쪽에서 먼저 벌어져 팔 바깥으로 지나간다.
CONE_EASE = 0.85            # 1 이면 곧은 원뿔, 작을수록 위쪽에서 먼저 퍼진다
# <b>주름은 남는 천에서만 나온다.</b> 0.16 으로 돌렸더니 천이 몸에 그대로 붙어 등 렌더에
# 엉덩이 윤곽이 비쳤다 — 접힐 여유가 없으면 시뮬을 아무리 돌려도 매끈한 판이다.
#
# <b>다만 남는 천을 "각도로" 주면 안 된다.</b> 0.30 으로 올렸더니 호가 넓어지면서 그 몫이
# <b>앞자락에도</b> 실려, 앞단이 말려 굴러가고 한쪽이 통째로 뒤집혔다. 남는 천은 각도가
# 아니라 <b>반경 방향 파동</b>(주름 씨앗)으로 준다 — 파동은 호 길이를 늘리면서도 양 끝
# 위치를 건드리지 않아 앞자락이 제자리에 남는다.
# 원뿔이 되면 밑단 둘레가 커지므로, 그 위에 더 얹는 천이 방사형 주름이 된다.
# (원통일 때 0.30 을 줬다가 앞자락이 말렸던 것은 퍼질 곳이 없어서였다.)
# 각도 fullness 는 밑단을 <b>앞으로</b> 넓히므로 등 망토에서는 팔을 가리는 원인이 된다.
# 주름은 원뿔의 여유와 주름 씨앗이 만들게 두고 이 값은 최소로만 쓴다.
FULLNESS = 0.06             # 밑단 호 길이 배수 = 1 + 이 값
# 0.030 을 <b>깊이에 비례</b>해 주었더니 밑단에서 골이 가장 깊어, 천이 아니라 골판지로
# 보였다("구겨지고 말려 있다"). 남는 천은 <b>중간 높이</b>에서 가장 많아야 한다 —
# 거기서 접힌 주름이 아래로 흐르며 퍼지는 것이 실제 망토의 모습이다.
# 굽힘을 1.6 으로 낮추면서 이 값도 같이 내렸더니(0.017) 이번엔 주름이 아예 없는 밋밋한
# 판이 됐다. <b>부드러움은 굽힘이 정하고 주름의 양은 남는 천이 정한다</b> — 굽힘은 낮게 두고
# 천만 다시 넣는다.
PLEAT_DEPTH = 0.024         # 주름 씨앗 = 남는 천. fullness 를 줄인 몫을 여기서 채운다
PLEAT_WAVES = 9.0           # 폭 방향 파동 개수 — 레퍼런스는 방사형 주름이 여러 줄이다
# 원뿔에서는 주름이 <b>밑단까지 뻗어야</b> 한다(레퍼런스의 긴 세로 주름). 원통일 때
# 밑단을 죽였던 것은 퍼질 곳이 없어 골판지가 됐기 때문이고, 이제는 그럴 이유가 없다.
PLEAT_HEM_KEEP = 1.0
# <b>주름은 목에서 시작해야 한다.</b> 칼라에서 0 으로 두면 위쪽이 매끈한 판이고 아래에서만
# 천이 남아, 시뮬이 그것을 굵은 주름 한둘로 뭉친다. 레퍼런스처럼 목에서 천을 잡아 두면
# 주름이 위에서부터 갈라져 여러 줄로 내려온다. 고정되는 칼라 줄도 같이 물결지지만
# 진폭이 7 mm 라 몸에 뜨지 않는다.
PLEAT_COLLAR_KEEP = 0.38
# <b>찢김은 사인파로 안 된다.</b> 사인 합으로 만든 첫 판은 밑단이 매끈한 물결이라
# "찢김"이 아니라 "재단"으로 읽혔다 — 스커트가 §3-6 에서 지적당한 것과 같은 실패다.
# 뾰족한 끝과 깊은 골이 번갈아야 찢긴 천이 된다. 그래서 조각마다 난수 깊이를 주고
# <b>직선 보간</b>해 V 를 만든다.
TEARS = 7                   # 밑단 조각 수 — 9 는 저해상도 격자에서 한 조각이 2칸이라 뭉갰다
TEAR_DEEP_MIN = 0.05        # 골(깊이)
TEAR_DEEP_MAX = 0.13
TEAR_TIP_MAX = 0.030        # 뾰족한 끝은 거의 안 올라간다
SURFACE_OFFSET = 0.016      # 몸 표면에서 띄우는 거리. 충돌 여유(0.007)보다 커야 한다
THICKNESS = 0.0045          # solidify — 옆에서 종잇장으로 안 보이게

# ── 요크(어깨 띠) · 클래스프 · 체인 ───────────────────────────────────────
# <b>천을 붙잡는 물건이 없으면 망토가 맨살에서 시작한다.</b> 시뮬은 천만 만들 뿐이라
# 고정 줄이 어깨 피부에서 그냥 끝나 있었다. 어깨를 덮는 띠를 두고 그 <b>밑으로</b> 천의
# 고정 줄을 넣으면 이음매가 사라지고 "걸려 있다"가 눈에 보인다.
# Cloth 가 아니라 Spine2 에 붙는 정적 지오메트리라 시뮬과 충돌하지 않는다.
YOKE_OPEN_DEG = 60.0        # 앞 가운데만 열린다 → 띠는 300°(쇄골에서 끝난다)
# 어깨 <b>위 허공</b>까지 올리면 띠가 어깨 갑옷처럼 보인다 — 몸이 없는 높이라 반경이
# 어깨 두께 그대로인데 거기 판이 떠 있게 되기 때문이다. 어깨 바깥면만 지나게 낮춘다.
YOKE_TOP_ABOVE = 0.008      # 칼라선 위로
YOKE_DROP = 0.034           # 칼라선 아래로 — 천의 고정 줄을 덮는 깊이
YOKE_OFFSET = 0.006         # 몸 표면에서 띄우는 최소 거리(안쪽 면)
YOKE_OVER_CLOTH = 0.022     # 망토 고정 줄(SURFACE_OFFSET 0.016)보다 이만큼 바깥
YOKE_CLEAR = 0.009          # 시뮬된 천의 실제 반경보다 이만큼 더 바깥(아래 모서리)
YOKE_THICK = 0.007          # 띠 두께 — 13 mm 는 근접에서 선반처럼 튀어나왔다
YOKE_SAMPLES = 72
CLASP_RADIUS = 0.015        # 띠 끝의 금 장식
CLASP_THICK = 0.008
# 알이 굵으면 진주 목걸이로 보인다 — 실제로 8.5 mm 로 그렇게 나왔다.
CHAIN_LINKS = 15            # 쇄골을 가로지르는 체인
CHAIN_LINK_R = 0.0055
CHAIN_SAG = 0.014           # 가운데가 이만큼 처진다
# 칼라 높이에서 어깨 삼각근 바깥이 약 0.17 m 이고 LeftArm 본이 0.1696 m 다. 0.24 로 두면
# 겨드랑이·삼각근이 단면에 섞여 칼라가 팔 쪽으로 부풀었다(실측 radiusMax 가 상한에 딱 붙었다).
# 0.18·0.215 로 두면 <b>삼각근이 잘려</b> 칼라가 어깨 안쪽에 놓이고 관통으로 잡힌다
# (실측 radiusMax 가 두 번 다 상한에 붙었다 — 상한이 형상을 정하고 있다는 신호다).
# 어깨 높이에서는 팔 윗면이 곧 망토가 얹히는 면이므로 그것까지 포함해야 맞다.
TORSO_RADIUS_CAP = 0.26     # 이보다 먼 정점은 뻗은 팔이다. 칼라 단면에서 제외한다
SEED = 20260804

bpy.ops.wm.read_factory_settings(use_empty=True)

# ── 몸 ─────────────────────────────────────────────────────────────────────
before = set(bpy.data.objects)
bpy.ops.import_scene.fbx(filepath=BODY_FBX)
new = [o for o in bpy.data.objects if o not in before]
body = [o for o in new if o.type == "MESH"][0]
arm = [o for o in new if o.type == "ARMATURE"][0]

# ── 팔을 내린다 ───────────────────────────────────────────────────────────
# <b>bind pose(A-pose)로 시뮬하면 안 된다.</b> 이 rig 의 팔은 거의 수평이라(실측: 위팔이
# 25 cm 뻗는 동안 3 cm 밖에 안 내려온다) 망토가 <b>팔 위에 얹혀</b> 밀려 올라간다.
# 앞서 그것을 "충돌체에서 팔 제거"로 피했더니 이번엔 팔이 천을 통과해 보였다 — 당연하다,
# 없는 셈 치고 드레이프했으니까. 제대로 된 처방은 <b>게임에서 보이는 자세로 시뮬</b>하는
# 것이다. 망토는 Spine2 에 강체로 스킨되고 팔 본은 Spine2 의 <b>자식</b>이라, 팔을 돌려도
# 망토의 기준 좌표계는 그대로다 — 즉 이 포즈에서 구운 형상을 그대로 써도 정합이 깨지지 않는다.
# 62° 로는 팔꿈치가 몸 중심에서 29 cm 나 벌어져(수평에서 62° 면 위팔이 12 cm 옆으로 간다)
# 천이 팔에 걸렸다. 자연스러운 차렷은 거의 수직이다.
ARM_DOWN_DEG = 75.0        # 위팔을 수평에서 이만큼 내린다
FOREARM_DOWN_DEG = 10.0


def swing_down(bone_name, deg):
    """본을 <b>아래로</b> 돌린다. 회전축·부호는 rig 마다 다르므로 추정하지 않고
    여섯 조합을 다 넣어 보고 끝점이 가장 낮아지는 것을 고른다."""
    pb = arm.pose.bones.get(bone_name)
    if pb is None:
        raise SystemExit("본을 못 찾았다 — " + bone_name)
    base = pb.matrix.copy()
    head = base.translation.copy()
    best = None
    for axis in ("X", "Y", "Z"):
        for sign in (1.0, -1.0):
            rot = (Matrix.Translation(head)
                   @ Matrix.Rotation(math.radians(deg) * sign, 4, axis)
                   @ Matrix.Translation(-head))
            pb.matrix = rot @ base
            bpy.context.view_layer.update()
            z = (arm.matrix_world @ pb.tail).z
            if best is None or z < best[0]:
                best = (z, axis, sign)
    pb.matrix = (Matrix.Translation(head)
                 @ Matrix.Rotation(math.radians(deg) * best[2], 4, best[1])
                 @ Matrix.Translation(-head)) @ base
    bpy.context.view_layer.update()
    print("POSE %s 축 %s 부호 %+.0f -> 끝점 z %.4f" % (bone_name, best[1], best[2], best[0]))


for side in ("Left", "Right"):
    swing_down("mixamorig:%sArm" % side, ARM_DOWN_DEG)
    swing_down("mixamorig:%sForeArm" % side, FOREARM_DOWN_DEG)

# 포즈가 반영된 메시를 월드 좌표로 굳힌다 — 이후 코드는 전부 월드 좌표를 전제한다.
posed = bpy.data.meshes.new_from_object(
    body.evaluated_get(bpy.context.evaluated_depsgraph_get()))
posed.transform(body.matrix_world)
body_src = body
body = bpy.data.objects.new("BodyPosed", posed)
bpy.context.collection.objects.link(body)
body_src.hide_render = True
body_src.hide_viewport = True

bverts = [v.co.copy() for v in body.data.vertices]
zs = [v.z for v in bverts]
print("BODY tris=%d height=%.4f (z %.4f..%.4f)"
      % (len(body.data.polygons), max(zs) - min(zs), min(zs), max(zs)))

neck = arm.data.bones.get("mixamorig:Neck")
spine2 = arm.data.bones.get("mixamorig:Spine2")
if neck is None or spine2 is None:
    raise SystemExit("mixamorig:Neck / Spine2 를 못 찾았다")
neck_world = arm.matrix_world @ neck.head_local
spine2_world = arm.matrix_world @ spine2.head_local
print("NECK world=(%.4f, %.4f, %.4f)" % (neck_world.x, neck_world.y, neck_world.z))

axis = Vector((spine2_world.x, spine2_world.y, 0.0))

# ── 칼라 곡선 ─────────────────────────────────────────────────────────────
# 정면(unity +Z = blender -Y)을 0° 로 두고 시계 방향으로 잰다.
SECTORS = 72


def sector_of(dx, dy):
    ang = math.degrees(math.atan2(dx, -dy)) % 360.0
    return int(ang / 360.0 * SECTORS) % SECTORS


def smoothstep(t):
    t = min(max(t, 0.0), 1.0)
    return t * t * (3 - 2 * t)


def collar_z(ang_deg):
    """각도별 칼라 높이. 앞(쇄골) → 옆(어깨 위) → 뒤(등) 로 매끄럽게 잇는다."""
    a = abs(((ang_deg + 180.0) % 360.0) - 180.0)     # 0=정면, 180=등
    if a <= 90.0:
        drop = COLLAR_DROP_FRONT + (COLLAR_DROP_SIDE - COLLAR_DROP_FRONT) * smoothstep(a / 90.0)
    else:
        drop = COLLAR_DROP_SIDE + (COLLAR_DROP_BACK - COLLAR_DROP_SIDE) * smoothstep((a - 90.0) / 90.0)
    return neck_world.z - drop


collar_top = max(collar_z(s * 360.0 / SECTORS) for s in range(SECTORS))
collar_low = min(collar_z(s * 360.0 / SECTORS) for s in range(SECTORS))
collar_bottom = collar_low - COLLAR_BAND

# 몸통 단면 반경 — <b>각도마다 그 각도의 칼라 높이에서</b> 잰다. 팔은 반경 상한으로 거른다.
radii = [0.0] * SECTORS
hits = [0] * SECTORS
for v in bverts:
    dx = v.x - axis.x
    dy = v.y - axis.y
    r = math.hypot(dx, dy)
    if r > TORSO_RADIUS_CAP:        # 팔
        continue
    s = sector_of(dx, dy)
    cz = collar_z((s + 0.5) * 360.0 / SECTORS)
    if v.z < cz - COLLAR_BAND or v.z > cz + 0.012:
        continue
    radii[s] = max(radii[s], r)
    hits[s] += 1

for _ in range(SECTORS):
    if all(hits):
        break
    for s in range(SECTORS):
        if hits[s]:
            continue
        p, n = (s - 1) % SECTORS, (s + 1) % SECTORS
        if hits[p] or hits[n]:
            radii[s] = max(radii[p], radii[n])
            hits[s] = 1
if not all(hits):
    raise SystemExit("칼라 높이에서 몸통 단면을 못 쟀다 — COLLAR_BELOW_NECK 확인")
print("RADII min=%.4f max=%.4f" % (min(radii), max(radii)))


def radius_at(ang_deg):
    """각도에서 몸통 반경을 선형 보간해 읽는다."""
    f = (ang_deg % 360.0) / 360.0 * SECTORS
    i = int(f) % SECTORS
    t = f - int(f)
    return radii[i] * (1 - t) + radii[(i + 1) % SECTORS] * t


def ring_pos(ang_deg, z, extra):
    a = math.radians(ang_deg)
    r = radius_at(ang_deg) + SURFACE_OFFSET + extra
    return Vector((axis.x + math.sin(a) * r, axis.y - math.cos(a) * r, z))


# ── 몸 반경을 <b>각도 × 높이</b>로 잰다 ───────────────────────────────────
# 요크·체인은 몸에 <b>얹히는</b> 물건이라 칼라 높이의 반경 하나로는 안 된다.
# 실제로 그렇게 만들었더니 띠가 몸을 따르지 않고 수평 고리처럼 떠 있었다.
RAD_Z0 = collar_low - 0.16
RAD_Z1 = collar_top + 0.05
RAD_ROWS = 24
rad_table = [[0.0] * SECTORS for _ in range(RAD_ROWS + 1)]
rad_hits = [[0] * SECTORS for _ in range(RAD_ROWS + 1)]
_rad_step = (RAD_Z1 - RAD_Z0) / RAD_ROWS
for v in bverts:
    if v.z < RAD_Z0 or v.z > RAD_Z1:
        continue
    dx = v.x - axis.x
    dy = v.y - axis.y
    r = math.hypot(dx, dy)
    if r > TORSO_RADIUS_CAP:
        continue
    row = min(int((v.z - RAD_Z0) / _rad_step + 0.5), RAD_ROWS)
    s = sector_of(dx, dy)
    if r > rad_table[row][s]:
        rad_table[row][s] = r
    rad_hits[row][s] += 1

# <b>빈칸은 같은 높이의 이웃이 아니라 아래 행에서 끌어올린다.</b> 어깨 꼭대기보다 위에는
# ±90° 방향에 몸이 없는데, 같은 높이의 이웃(목)에서 메우면 반경이 6 cm 로 줄어 띠가
# 삼각근 안쪽으로 들어간다 — 어깨가 띠를 뚫고 나온 원인이 이것이었다. 몸이 없는 높이에서
# 필요한 여유는 <b>그 아래 몸의 두께</b>이므로 아래에서 올려 받는 것이 맞다.
for s in range(SECTORS):
    last = None
    for row in range(RAD_ROWS + 1):          # 아래 → 위
        if rad_hits[row][s]:
            last = rad_table[row][s]
        elif last is not None:
            rad_table[row][s] = last
            rad_hits[row][s] = 2             # 2 = 끌어올려 채운 값
    last = None
    for row in range(RAD_ROWS, -1, -1):      # 위 → 아래 (아래쪽 선행 빈칸)
        if rad_hits[row][s]:
            last = rad_table[row][s]
        elif last is not None:
            rad_table[row][s] = last
            rad_hits[row][s] = 2

for row in range(RAD_ROWS + 1):              # 그래도 빈 섹터는 같은 높이 이웃에서
    for _ in range(SECTORS):
        if all(rad_hits[row]):
            break
        for s in range(SECTORS):
            if rad_hits[row][s]:
                continue
            p, n = (s - 1) % SECTORS, (s + 1) % SECTORS
            if rad_hits[row][p] or rad_hits[row][n]:
                rad_table[row][s] = max(rad_table[row][p], rad_table[row][n])
                rad_hits[row][s] = 1


def body_radius(ang_deg, z):
    """몸 표면 반경을 각도·높이로 이중 선형 보간한다."""
    fz = min(max((z - RAD_Z0) / _rad_step, 0.0), float(RAD_ROWS))
    r0, t = int(fz), fz - int(fz)
    r1 = min(r0 + 1, RAD_ROWS)
    fa = (ang_deg % 360.0) / 360.0 * SECTORS
    a0, u = int(fa) % SECTORS, fa - int(fa)
    a1 = (a0 + 1) % SECTORS
    lo = rad_table[r0][a0] * (1 - u) + rad_table[r0][a1] * u
    hi = rad_table[r1][a0] * (1 - u) + rad_table[r1][a1] * u
    return lo * (1 - t) + hi * t


def body_radius_max(ang_deg, z_lo, z_hi):
    """<c>z_lo..z_hi</c> 구간에서 <b>가장 두꺼운</b> 몸 반경.

    <para>띠처럼 세로로 폭이 있는 물건은 한 높이의 반경으로 놓으면 안 된다. 특히 어깨
    꼭대기 높이에는 몸 정점이 거의 없어 표가 이웃에서 메운 작은 값을 주고, 그러면 띠가
    삼각근 <b>안쪽</b>으로 들어가 어깨가 띠를 뚫고 나온다. 구간의 최대를 쓰면 그 구간을
    통째로 감싸는 것이 보장된다.</para>


    <b>보간하면 안 된다.</b> <c>body_radius</c> 의 이중 선형 보간은 봉우리를 깎는다 —
    표에 0.186 이 들어 있는데 보간값이 0.164 로 내려가 삼각근이 띠를 16.6 mm 뚫었다.
    여유를 <b>보장</b>하려면 그 구간·그 각도 주변의 raw 최대를 써야 한다."""
    row_lo = max(0, int((z_lo - RAD_Z0) / _rad_step))
    row_hi = min(RAD_ROWS, int((z_hi - RAD_Z0) / _rad_step) + 1)
    s0 = int((ang_deg % 360.0) / 360.0 * SECTORS) % SECTORS
    r = 0.0
    for row in range(row_lo, row_hi + 1):
        for ds in (-1, 0, 1):
            r = max(r, rad_table[row][(s0 + ds) % SECTORS])
    return r


def body_pos(ang_deg, z, gap):
    """몸 표면에서 <c>gap</c> 만큼 띄운 자리. 체인처럼 <b>천이 없는</b> 곳이 쓴다."""
    a = math.radians(ang_deg)
    r = body_radius(ang_deg, z) + gap
    return Vector((axis.x + math.sin(a) * r, axis.y - math.cos(a) * r, z))


def yoke_pos(ang_deg, z, extra=0.0):
    """요크가 놓일 자리. <b>두 기준의 큰 쪽</b>을 쓴다 —
    ① 몸에서 <c>YOKE_OFFSET</c> 이상 떠 있어야 살을 파고들지 않고
    ② 망토 고정 줄(<c>SURFACE_OFFSET</c>)보다 바깥이어야 천 위를 덮는다.
    ①만 쓰면 천 속으로 파고들어 조각조각 보이고, ②만 쓰면 높이가 다른 곳에서
    몸을 떠나 수평 고리처럼 뜬다 — 둘 다 실제로 겪었다."""
    a = math.radians(ang_deg)
    r = max(radius_at(ang_deg) + YOKE_OVER_CLOTH,
            body_radius(ang_deg, z) + YOKE_OFFSET) + extra
    return Vector((axis.x + math.sin(a) * r, axis.y - math.cos(a) * r, z))


# ── 망토 생성 (시뮬 전 형상 + UV) ─────────────────────────────────────────
rng = random.Random(SEED)
bm = bmesh.new()
uv_layer = bm.loops.layers.uv.new("UVMap")
verts = []
uvs = []


def add(co, uv):
    verts.append(bm.verts.new(co))
    uvs.append(uv)
    return len(verts) - 1


# 밑단 찢김 — 조각 경계마다 깊은 골, 조각 중앙마다 뾰족한 끝. 폭도 난수라 균일해 보이지 않는다.
tear_nodes = []
_cut = 0.0
while _cut < 1.0:
    tear_nodes.append(_cut)
    _cut += rng.uniform(0.7, 1.4) / TEARS
tear_nodes.append(1.0)
# <b>찢김의 꼭짓점을 런타임 격자에 맞춘다.</b> 고해상도에서 만든 V 를 그냥 솎으면 뾰족한
# 끝이 열 사이에 떨어져 뭉개지고, 그 결과가 "각지고 구겨진" 밑단이었다. 살아남는 열
# (DEC_COL 배수)에 꼭짓점을 스냅하면 low 에서도 같은 V 가 그대로 남는다.
_step = DEC_COL / COLS
tear_nodes = sorted(set(min(1.0, round(n / _step) * _step) for n in tear_nodes))
tear_deep = [rng.uniform(TEAR_DEEP_MIN, TEAR_DEEP_MAX) for _ in tear_nodes]
tear_tip = [rng.uniform(0.0, TEAR_TIP_MAX) for _ in tear_nodes]


def ragged(across):
    """밑단이 이만큼 <b>올라간다</b>(찢겨 나간 깊이). 골 → 뾰족한 끝 → 골."""
    for i in range(len(tear_nodes) - 1):
        a, b = tear_nodes[i], tear_nodes[i + 1]
        if b <= a or across < a or across > b:
            continue
        t = (across - a) / (b - a)
        if t < 0.5:
            return tear_deep[i] + (tear_tip[i] - tear_deep[i]) * (t * 2.0)
        return tear_tip[i] + (tear_deep[i + 1] - tear_tip[i]) * ((t - 0.5) * 2.0)
    return tear_deep[0]


rows = []
for r in range(ROWS + 1):
    t = r / ROWS                       # 0 = 칼라, 1 = 밑단
    # 앞 열림이 아래로 갈수록 좁아지고, 천은 몸에서 멀어지며, 호가 길어진다(fullness).
    open_deg = OPEN_DEG + (OPEN_HEM_DEG - OPEN_DEG) * t
    span = (360.0 - open_deg) * (1.0 + FULLNESS * t)
    flare = CONE_GAIN * (t ** CONE_EASE)   # 원뿔 — 아래로 갈수록 몸에서 멀어진다
    row = []
    for c in range(COLS + 1):
        across = c / COLS              # 0 = 왼쪽 앞자락, 1 = 오른쪽 앞자락
        ang = 180.0 + (across - 0.5) * span   # 뒤(180°)를 중심으로 좌우로 펼친다
        # 앞자락(across 0·1)에서는 파동을 0 으로 죽인다 — 끝단이 물결치면 그대로 말린다.
        edge_fade = math.sin(min(max(across, 0.0), 1.0) * math.pi)
        # 칼라에서 이미 잡혀 있고 밑단으로 갈수록 깊어진다 — 주름이 목에서 갈라져 내려온다.
        depth_profile = (PLEAT_COLLAR_KEEP
                         + (PLEAT_HEM_KEEP - PLEAT_COLLAR_KEEP) * t)
        pleat = (PLEAT_DEPTH * math.sin(across * math.pi * 2 * PLEAT_WAVES)
                 * depth_profile * edge_fade)
        # 각 열은 <b>자기 각도의 칼라 높이</b>에서 출발해 같은 밑단 높이로 내려간다.
        top_z = collar_z(ang)
        z = top_z - (top_z - HEM_Y) * t
        if r == ROWS:
            z += ragged(across)        # 밑단만 불규칙하게 올라간다
        row.append(add(ring_pos(ang, z, flare + pleat), (across, 1.0 - t)))
    rows.append(row)

faces = []
for r in range(ROWS):
    a, b = rows[r], rows[r + 1]
    for c in range(COLS):
        faces.append((a[c], a[c + 1], b[c + 1], b[c]))

for f in faces:
    try:
        bm.faces.new([verts[i] for i in f])
    except ValueError:
        pass

bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
bm.verts.index_update()
for face in bm.faces:
    for loop in face.loops:
        loop[uv_layer].uv = uvs[loop.vert.index]

mesh = bpy.data.meshes.new("SM_Sorceress_Cloak")
bm.to_mesh(mesh)
bm.free()
cloak = bpy.data.objects.new("Cloak", mesh)
bpy.context.collection.objects.link(cloak)
print("CLOAK pre-sim verts=%d tris=%d cols=%d rows=%d"
      % (len(mesh.vertices), len(mesh.polygons), COLS, ROWS))

# 칼라 윗줄만 고정한다 — 나머지는 중력과 충돌이 정한다
band = list(rows[0])
band_before = [mesh.vertices[i].co.copy() for i in band]   # 게이트가 대조할 시뮬 전 자리
pin = cloak.vertex_groups.new(name="pin")
pin.add(band, 1.0, "REPLACE")

# ── 시뮬 ──────────────────────────────────────────────────────────────────
scene = bpy.context.scene
scene.frame_start = 1
scene.frame_end = SIM_FRAMES

# 충돌체는 <b>팔을 내린 몸 전체</b>다. 팔을 잘라내던 이전 판은 그 대가로 팔이 천을
# 통과해 보였다 — 포즈를 고친 지금은 잘라낼 이유가 없다.
collider = body
collider.modifiers.new("coll", "COLLISION")
collider.collision.thickness_outer = 0.003
collider.collision.thickness_inner = 0.003
collider.collision.damping = 0.4

cm = cloak.modifiers.new("cloth", "CLOTH")
cs = cm.settings
cs.quality = 12
cs.mass = 0.30
# 스커트에서 얻은 값. 굽힘을 세우고 감쇠를 올려 흔들림 없이 가라앉게 한다.
cs.tension_stiffness = 40
cs.compression_stiffness = 40
# <b>스커트 값을 그대로 쓰면 안 된다.</b> 스커트는 좁은 스트립 12장이라 굽힘을 세워야
# 꼬이지 않았지만(8.0), 큰 판에 그 값을 쓰면 각진 접힘을 붙잡고 놓지 않는다 —
# 4.5 로도 "딱딱해 보인다"는 판정이 나왔다. 부드럽게 흐르려면 굽힘·전단이 싸야 한다.
cs.shear_stiffness = 8
cs.bending_stiffness = 1.6
cs.tension_damping = 25
cs.compression_damping = 25
cs.shear_damping = 8
cs.bending_damping = 2.0
cs.air_damping = 3.0
cs.vertex_group_mass = "pin"
cs.pin_stiffness = 1.0
# self-collision 을 켠다 — 스커트와 다른 판단이다. 스커트는 스트립이 원래 떨어져 있었지만
# 망토는 한 장이 몸을 감싸며 앞자락이 겹치므로, 끄면 서로 통과해 형상이 무너진다.
cm.collision_settings.use_self_collision = True
cm.collision_settings.self_distance_min = 0.004
cm.collision_settings.distance_min = 0.006   # 4 mm 에서는 엉덩이 앞에서 5.1 mm 파고들었다
cm.collision_settings.collision_quality = 8

print("SIM %d frames..." % SIM_FRAMES)
for f in range(scene.frame_start, scene.frame_end + 1):
    scene.frame_set(f)
    if f % 30 == 0:
        print("  frame %d" % f)

bpy.ops.object.select_all(action="DESELECT")
cloak.select_set(True)
bpy.context.view_layer.objects.active = cloak
depsgraph = bpy.context.evaluated_depsgraph_get()
baked = bpy.data.meshes.new_from_object(cloak.evaluated_get(depsgraph))
cloak.modifiers.clear()
cloak.data = baked
scene.frame_set(1)

zs = [v.co.z for v in cloak.data.vertices]
print("POST-SIM z %.4f..%.4f (drop %.4f m)" % (min(zs), max(zs), collar_top - min(zs)))

# ── 런타임 메시 = 시뮬 격자를 솎은 것 ─────────────────────────────────────
# cloth 는 토폴로지를 바꾸지 않으므로 시뮬 뒤에도 rows[r][c] 가 그대로 유효하다.
# 그래서 솎아낸 정점은 <b>high 의 정점 그 자체</b>이고, 베이크의 대응 오차가 0 이다.
sim_co = [v.co.copy() for v in cloak.data.vertices]
low_bm = bmesh.new()
low_uv_layer = low_bm.loops.layers.uv.new("UVMap")
low_verts, low_uvs, low_rows = [], [], []
for r in range(0, ROWS + 1, DEC_ROW):
    row = []
    for c in range(0, COLS + 1, DEC_COL):
        gi = rows[r][c]
        low_verts.append(low_bm.verts.new(sim_co[gi]))
        low_uvs.append(uvs[gi])
        row.append(len(low_verts) - 1)
    low_rows.append(row)

for ri in range(len(low_rows) - 1):
    a, b = low_rows[ri], low_rows[ri + 1]
    for ci in range(len(a) - 1):
        try:
            low_bm.faces.new([low_verts[a[ci]], low_verts[a[ci + 1]],
                              low_verts[b[ci + 1]], low_verts[b[ci]]])
        except ValueError:
            pass

low_bm.verts.ensure_lookup_table()
low_bm.faces.ensure_lookup_table()
low_bm.verts.index_update()
for face in low_bm.faces:
    for loop in face.loops:
        loop[low_uv_layer].uv = low_uvs[loop.vert.index]

low_mesh = bpy.data.meshes.new("SM_Sorceress_Cloak_Low")
low_bm.to_mesh(low_mesh)
low_bm.free()
low = bpy.data.objects.new("CloakLow", low_mesh)
bpy.context.collection.objects.link(low)
print("LOW grid %d x %d verts=%d tris=%d"
      % (len(low_rows[0]), len(low_rows), len(low_mesh.vertices), len(low_mesh.polygons)))

# ── 게이트 ────────────────────────────────────────────────────────────────
# 핀이 실제로 걸렸는지. 이름이 틀리면 Blender 는 아무 말 없이 전부 떨어뜨린다.
pin_drift = max((cloak.data.vertices[i].co - band_before[k]).length
                for k, i in enumerate(band))
if pin_drift > 0.003:
    raise SystemExit("PIN_FAIL 칼라 고정이 안 먹었다 (%.4f m) — vertex_group_mass 확인" % pin_drift)
print("PIN drift=%.5f m (칼라 %.4f..%.4f)" % (pin_drift, collar_low, collar_top))

if max(zs) > collar_top + 0.006:
    # <b>어디가</b> 올라갔는지 없이 이 실패는 못 고친다 — 앞자락이 말린 것과 등이 뭉친 것은
    # 처방이 정반대다. 격자 좌표(열/행)로 찍어 준다.
    worst_i = max(range(len(cloak.data.vertices)), key=lambda i: cloak.data.vertices[i].co.z)
    where = "?"
    for r in range(ROWS + 1):
        if worst_i in rows[r]:
            where = "row %d/%d (t=%.2f), col %d/%d" % (r, ROWS, r / ROWS, rows[r].index(worst_i), COLS)
            break
    over = sum(1 for z in zs if z > collar_top + 0.006)
    raise SystemExit("RISE_FAIL 천이 칼라 위로 %.3f m 올라갔다 — %s · 넘은 정점 %d / %d · %s"
                     % (max(zs) - collar_top, where, over, len(zs),
                        cloak.data.vertices[worst_i].co))

# 몸을 뚫었는지. 망토 정점이 몸 표면 안쪽으로 들어가면 렌더에서 살이 비친다.
#
# <b>"안쪽"을 최근접 삼각형의 법선만으로 판정하면 안 된다.</b> 이 몸은 Meshy 산출물이라
# 닫힌 껍질이 아니고(원본 GLB 128 shell · 감량 후 166), 표면에서 멀리 떨어진 점은 어느
# 삼각형이 최근접이냐에 따라 부호가 뒤집힌다 — 실제로 가슴 옆 <b>빈 공간</b>의 정점이
# "9.5 cm 안쪽"으로 찍혔다. 닫히지 않은 메시라 ray parity 도 못 쓴다.
#
# 그래서 <b>가까운 곳에서만</b> 부호를 믿는다. 진짜 관통은 천이 표면 바로 안쪽 몇 mm 에
# 있는 상태이므로, 표면에서 <c>PENETRATION_NEAR</c> 밖의 점은 애초에 관통이 아니다.
# 0.02 로 두었더니 앞허리(벨트·반바지 주름이 겹친 오목한 자리)의 19.6 mm 떨어진 점이
# 또 "안쪽"으로 찍혔다. 오목면 근처에서는 최근접 삼각형이 멀수록 부호가 못 미덥다.
# 실제 관통은 천 두께(4.5 mm) 규모이므로 창을 그만큼으로 좁힌다.
PENETRATION_NEAR = 0.012
import mathutils
bvh = mathutils.bvhtree.BVHTree.FromObject(collider, depsgraph)
worst = 0.0
worst_at = None
inside_count = 0
for v in cloak.data.vertices:
    loc, nor, idx, dist = bvh.find_nearest(v.co)
    if loc is None or dist > PENETRATION_NEAR:
        continue
    if (v.co - loc).dot(nor) < 0:      # 표면 안쪽
        inside_count += 1
        if dist > worst:
            worst = dist
            worst_at = v.co.copy()
penetration_fail = worst > 0.004
print("PENETRATION worst=%.5f m  inside=%d / %d (판정 반경 %.3f m)"
      % (worst, inside_count, len(cloak.data.vertices), PENETRATION_NEAR))

# ── 두께 · 매끈한 음영 ────────────────────────────────────────────────────
# 둘 다 같은 두께로 굳힌다. 그래야 low 의 바깥 껍질과 high 의 바깥 껍질이 같은 면이 되고
# 베이크 광선 거리를 짧게 잡을 수 있다.
def solidify(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    sol = obj.modifiers.new("sol", "SOLIDIFY")
    sol.thickness = THICKNESS
    sol.offset = 0.0
    sol.use_rim = True
    bpy.ops.object.modifier_apply(modifier="sol")
    for p in obj.data.polygons:
        p.use_smooth = True


# ── 베이크로 얻을 것이 있는가 ─────────────────────────────────────────────
# <b>normal 베이크는 low 표면과 high 표면의 <i>차이</i>만 담는다.</b> 그 차이가 없으면
# 아무리 잘 구워도 평평한 맵이 나온다 — 계획을 세울 때 이걸 가정하지 말고 재야 한다.
# low 면 중심에서 high 표면까지의 거리 분포가 그 차이다.
high_bvh = mathutils.bvhtree.BVHTree.FromObject(cloak, bpy.context.evaluated_depsgraph_get())
gaps = []
for p in low.data.polygons:
    c = p.center
    loc, nor, idx, d = high_bvh.find_nearest(c)
    if loc is not None:
        gaps.append(d)
gaps.sort()
if gaps:
    print("BAKE_GAIN low->high 면중심 거리 mm: p50 %.2f  p95 %.2f  max %.2f  (n=%d)"
          % (gaps[len(gaps) // 2] * 1000, gaps[int(len(gaps) * 0.95)] * 1000,
             gaps[-1] * 1000, len(gaps)))

# ── normal · AO 베이크 ────────────────────────────────────────────────────
# <b>solidify 전에</b> 굽는다. 굳히면 안쪽 면이 바깥 면과 <b>같은 UV</b>를 갖게 되어
# 두 면이 한 텍셀에 겹쳐 구워진다. 단층일 때 구우면 그 충돌이 없고, 굳힌 뒤 안쪽 면은
# 바깥 면과 같은 맵을 쓰게 된다 — 안쪽은 거의 보이지 않으므로 그 편이 싸다.
BAKE_SIZE = 1024
# <b>굽기 전에 매끈 셰이딩을 켠다.</b> flat 인 채로 구우면 저해상도 메시의 <b>폴리곤 각짐</b>이
# 통째로 맵에 들어가 세로 줄무늬가 된다(실제로 그렇게 나왔다). 그건 천의 주름이 아니라
# 메시의 인공물이고, 런타임에는 어차피 매끈 셰이딩이라 이중으로 셈된다.
for _o in (cloak, low):
    for _p in _o.data.polygons:
        _p.use_smooth = True

scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 64
scene.render.bake.use_selected_to_active = True
scene.render.bake.cage_extrusion = 0.04
scene.render.bake.max_ray_distance = 0.07


def new_image(name, size, colour):
    img = bpy.data.images.new(name, size, size, alpha=False, float_buffer=False)
    img.generated_color = colour
    return img


normal_img = new_image("T_Sorceress_Cloak_BN", BAKE_SIZE, (0.5, 0.5, 1.0, 1.0))
ao_img = new_image("T_Sorceress_Cloak_AO", BAKE_SIZE, (1.0, 1.0, 1.0, 1.0))

bake_mat = bpy.data.materials.new("BakeTarget")
bake_mat.use_nodes = True
bake_tex = bake_mat.node_tree.nodes.new("ShaderNodeTexImage")
bake_mat.node_tree.nodes.active = bake_tex
low.data.materials.clear()
low.data.materials.append(bake_mat)

src_mat = bpy.data.materials.new("BakeSource")
src_mat.use_nodes = True
cloak.data.materials.clear()
cloak.data.materials.append(src_mat)

body.hide_render = True          # 몸의 접촉 그림자는 굽지 않는다 — 런타임에 천이 움직인다


def bake_to(img, bake_type):
    bake_tex.image = img
    bpy.ops.object.select_all(action="DESELECT")
    cloak.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.bake(type=bake_type)
    img.filepath_raw = os.path.join(OUT_DIR, img.name + ".png")
    img.file_format = "PNG"
    img.save()
    print("BAKED %s -> %s" % (bake_type, img.filepath_raw))


bake_to(normal_img, "NORMAL")
bake_to(ao_img, "AO")
body.hide_render = False
scene.render.engine = "BLENDER_EEVEE"

# 구운 맵이 실제로 무언가를 담았는지 잰다. 다크나이트 망토 실측이 기준선이다
# (평균 기울기 0.294 · 텍셀당 변화 0.162) — 그 수치를 목표로 §3-6 에 적어 두었다.
px = list(normal_img.pixels)
tilt_sum, tilt_n, flat_n = 0.0, 0, 0
for i in range(0, len(px), 4):
    nx, ny = px[i] * 2.0 - 1.0, px[i + 1] * 2.0 - 1.0
    t = math.hypot(nx, ny)
    if t < 1e-4:
        flat_n += 1
        continue
    tilt_sum += t
    tilt_n += 1
print("BAKE_NORMAL 평균 기울기 %.4f (덮인 텍셀 %d / 빈 텍셀 %d) — DK 기준 0.294"
      % (tilt_sum / max(tilt_n, 1), tilt_n, flat_n))

# ── albedo · 타일링 직조 normal ───────────────────────────────────────────
# <b>왜 두 층인가.</b> 이 망토는 단면 1.4 m² 로 다크나이트 망토(0.26 m²)의 5.4배라,
# 1024 한 장이면 870 texels/m 로 DK(2,513)의 35% 밖에 안 된다. 그래서 <b>고유 맵에는
# 주름</b>(저주파, 위에서 구운 것)만 담고 <b>직조·올</b>(고주파)은 작은 타일링 맵으로
# 분리해 URP Lit 의 Detail 슬롯에 물린다 — 타일링이라 실효 밀도는 DK 를 넘는다.
ALBEDO_SIZE = 1024
WEAVE_SIZE = 256
BASE_PURPLE = (0.325, 0.105, 0.415)   # 몸 아틀라스의 보라 천 계열
TRIM_GOLD = (0.78, 0.60, 0.22)
# <b>0 이면 트림이 없다.</b> 룬 무늬 → 민무늬 금색 띠 → 완전 제거 순으로 기각됐다.
# 금색 요소는 요크의 클래스프와 쇄골 체인만 남는다. 코드 경로는 남겨 두어 되돌리기 쉽다.
TRIM_WIDTH = 0.0                      # u 양끝에서 이만큼이 금색 띠
TRIM_TOP, TRIM_BOTTOM = 1.0, 0.34     # 트림이 덮는 v 구간 (무릎 높이까지)
ALBEDO_SEED = 20260804


def hash01(ix, iy, salt):
    h = (ix * 73856093) ^ (iy * 19349663) ^ (salt * 83492791) ^ ALBEDO_SEED
    h &= 0xFFFFFFFF
    h = (h ^ (h >> 16)) * 0x7feb352d & 0xFFFFFFFF
    h = (h ^ (h >> 15)) * 0x846ca68b & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / float(0xFFFFFF)


def value_noise(x, y, salt):
    ix, iy = int(math.floor(x)), int(math.floor(y))
    fx, fy = x - ix, y - iy
    fx = fx * fx * (3 - 2 * fx)
    fy = fy * fy * (3 - 2 * fy)
    a = hash01(ix, iy, salt)
    b = hash01(ix + 1, iy, salt)
    c = hash01(ix, iy + 1, salt)
    d = hash01(ix + 1, iy + 1, salt)
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(x, y, salt):
    return (value_noise(x, y, salt) * 0.6
            + value_noise(x * 2.3, y * 2.3, salt + 1) * 0.27
            + value_noise(x * 5.1, y * 5.1, salt + 2) * 0.13)


albedo = bpy.data.images.new("T_Sorceress_Cloak_D", ALBEDO_SIZE, ALBEDO_SIZE, alpha=False)
albedo.colorspace_settings.name = "Non-Color"    # 쓴 값이 그대로 PNG 에 들어가게
apx = [0.0] * (ALBEDO_SIZE * ALBEDO_SIZE * 4)
for py in range(ALBEDO_SIZE):
    v = py / (ALBEDO_SIZE - 1)          # 0 = 밑단, 1 = 칼라 (UV 와 같은 방향)
    for px_i in range(ALBEDO_SIZE):
        u = px_i / (ALBEDO_SIZE - 1)
        # 염색 얼룩 — 이것이 휘도 범위를 만든다. 없으면 어떤 조명에서도 평면이다.
        # 첫 판은 ±14% 라 천 휘도 범위가 0.0164 로 목표(0.020) 미달이었다.
        # 두 척도로 나눠 넣는다 — 넓은 얼룩(염색 불균일) + 좁은 얼룩(때·물자국).
        mottle = 0.74 + 0.46 * fbm(u * 3.2, v * 2.1, 11)
        stain = 0.90 + 0.20 * fbm(u * 9.5, v * 6.5, 17)
        grain = 1.0 + (hash01(px_i, py, 5) - 0.5) * 0.14
        # 밑단 마모 — 아래로 갈수록 색이 빠지고 얼룩이 커진다
        wear = (1.0 - 0.30 * max(0.0, 1.0 - v / 0.26)) * stain
        edge = min(u, 1.0 - u)
        edge_dark = 0.72 + 0.28 * min(1.0, edge / 0.03)
        shade = mottle * grain * wear * edge_dark
        r, g, b = (BASE_PURPLE[0] * shade, BASE_PURPLE[1] * shade, BASE_PURPLE[2] * shade)

        in_trim = (edge < TRIM_WIDTH) and (TRIM_BOTTOM <= v <= TRIM_TOP)
        if in_trim:
            # <b>민무늬 금색 띠.</b> 처음에는 룬 글리프를 넣었는데 근접에서 픽셀 블록으로
            # 보여 기각됐다. 40 px 화면에서 어차피 읽히는 것은 무늬가 아니라 <b>금색 세로
            # 줄</b> 하나이므로, 무늬 대신 양 끝 가장자리만 살짝 어둡게 눌러 띠의 경계를
            # 만든다(그게 없으면 금색 덩어리로 번진다).
            tu = edge / TRIM_WIDTH
            rim = min(tu, 1.0 - tu) / 0.16
            gold = 0.68 + 0.32 * min(1.0, rim)
            gshade = gold * (0.90 + 0.20 * fbm(u * 7.0, v * 5.0, 31)) * wear
            r = TRIM_GOLD[0] * gshade
            g = TRIM_GOLD[1] * gshade
            b = TRIM_GOLD[2] * gshade

        o = (py * ALBEDO_SIZE + px_i) * 4
        apx[o] = min(r, 1.0)
        apx[o + 1] = min(g, 1.0)
        apx[o + 2] = min(b, 1.0)
        apx[o + 3] = 1.0

albedo.pixels = apx
albedo.filepath_raw = os.path.join(OUT_DIR, albedo.name + ".png")
albedo.file_format = "PNG"
albedo.save()

# 휘도 범위 — DK 망토 실측 p05~p95 = 0.0261 이 기준선이다(스커트는 0.0071 이었다).
#
# <b>두 가지를 맞춰야 비교가 성립한다.</b> ① DK 수치는 <b>선형</b> 공간에서 쟀는데 여기 쓰는
# 값은 sRGB 라 그대로 비교하면 6~7배 부풀어 보인다. ② 금색 트림은 천이 아니므로 섞으면
# p95 가 트림 값이 되어 천의 범위를 못 본다. 그래서 선형으로 바꾸고 천만 따로 잰다.
def to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


cloth_lum, trim_lum = [], []
for py in range(0, ALBEDO_SIZE, 2):          # 절반만 표본 — 통계에 충분하다
    v = py / (ALBEDO_SIZE - 1)
    for px_i in range(0, ALBEDO_SIZE, 2):
        u = px_i / (ALBEDO_SIZE - 1)
        o = (py * ALBEDO_SIZE + px_i) * 4
        y = (to_linear(apx[o]) * 0.2126 + to_linear(apx[o + 1]) * 0.7152
             + to_linear(apx[o + 2]) * 0.0722)
        edge = min(u, 1.0 - u)
        if edge < TRIM_WIDTH and TRIM_BOTTOM <= v <= TRIM_TOP:
            trim_lum.append(y)
        else:
            cloth_lum.append(y)

cloth_lum.sort()
n = len(cloth_lum)
cloth_range = cloth_lum[n * 19 // 20] - cloth_lum[n // 20]
print("ALBEDO 천 휘도(선형) p05 %.4f p50 %.4f p95 %.4f — <b>p05~p95 %.4f</b> (DK 0.0261 · 스커트 0.0071)"
      % (cloth_lum[n // 20], cloth_lum[n // 2], cloth_lum[n * 19 // 20], cloth_range))
if trim_lum:
    trim_lum.sort()
    print("ALBEDO 트림 휘도(선형) p50 %.4f (천 대비 %.1f배)"
          % (trim_lum[len(trim_lum) // 2], trim_lum[len(trim_lum) // 2] / max(cloth_lum[n // 2], 1e-6)))
if cloth_range < 0.020:
    print("ALBEDO_WARN 천 휘도 범위가 %.4f 로 목표(0.020) 미달 — 얼룩·마모를 키울 것" % cloth_range)

# 타일링 직조 normal — 고주파는 여기서만 담당한다
weave = bpy.data.images.new("T_Sorceress_Cloak_Detail_BN", WEAVE_SIZE, WEAVE_SIZE, alpha=False)
weave.colorspace_settings.name = "Non-Color"
THREADS = 16.0
WEAVE_STRENGTH = 2.4


def weave_height(x, y):
    a = math.sin(2 * math.pi * x * THREADS)
    b = math.sin(2 * math.pi * y * THREADS)
    # 실이 교차하며 서로를 눌러 위아래로 오간다 — 평직의 단면이 이 곱이다
    return (a * b) * 0.5 + 0.16 * value_noise(x * 64, y * 64, 7)


wpx = [0.0] * (WEAVE_SIZE * WEAVE_SIZE * 4)
step = 1.0 / WEAVE_SIZE
for py in range(WEAVE_SIZE):
    y = py / WEAVE_SIZE
    for px_i in range(WEAVE_SIZE):
        x = px_i / WEAVE_SIZE
        dx = (weave_height(x + step, y) - weave_height(x - step, y)) * WEAVE_STRENGTH
        dy = (weave_height(x, y + step) - weave_height(x, y - step)) * WEAVE_STRENGTH
        nx, ny, nz = -dx, -dy, 1.0
        inv = 1.0 / math.sqrt(nx * nx + ny * ny + nz * nz)
        o = (py * WEAVE_SIZE + px_i) * 4
        wpx[o] = nx * inv * 0.5 + 0.5
        wpx[o + 1] = ny * inv * 0.5 + 0.5
        wpx[o + 2] = nz * inv * 0.5 + 0.5
        wpx[o + 3] = 1.0

weave.pixels = wpx
weave.filepath_raw = os.path.join(OUT_DIR, weave.name + ".png")
weave.file_format = "PNG"
weave.save()

# ── _MS 팩 ────────────────────────────────────────────────────────────────
# URP Lit 은 <b>같은 텍스처</b>를 <c>_MetallicGlossMap</c>(R=metallic, A=smoothness)과
# <c>_OcclusionMap</c>(G)에 물릴 수 있다. 몸(`T_Sorceress_Body_MS`)이 이미 그 구성이라
# 망토도 맞춘다 — AO 를 따로 반입하지 않아 텍스처가 한 장 줄어든다.
CLOTH_SMOOTHNESS = 0.20
ms = bpy.data.images.new("T_Sorceress_Cloak_MS", BAKE_SIZE, BAKE_SIZE, alpha=True)
ms.colorspace_settings.name = "Non-Color"
aopx = list(ao_img.pixels)
mspx = [0.0] * (BAKE_SIZE * BAKE_SIZE * 4)
for i in range(0, len(mspx), 4):
    ao = aopx[i]                      # 회색이라 R 하나면 된다
    mspx[i] = 0.0                     # metallic — 천은 비금속
    mspx[i + 1] = ao                  # occlusion
    mspx[i + 2] = 0.0
    # 주름 골은 실이 눌려 덜 매끈하다 — AO 로 약하게 변조한다
    mspx[i + 3] = CLOTH_SMOOTHNESS * (0.80 + 0.30 * ao)
ms.pixels = mspx
ms.filepath_raw = os.path.join(OUT_DIR, ms.name + ".png")
ms.file_format = "PNG"
ms.save()
print("WROTE albedo + 직조 detail normal + _MS (%d / %d)" % (ALBEDO_SIZE, WEAVE_SIZE))

solidify(cloak)
solidify(low)

# ── 요크 · 클래스프 · 체인 ────────────────────────────────────────────────
# 시뮬과 무관한 정적 지오메트리라 cloth 가 끝난 뒤에 만든다.
ybm = bmesh.new()
yuv_layer = ybm.loops.layers.uv.new("UVMap")
yverts, yuvs = [], []


def yadd(co, uv):
    yverts.append(ybm.verts.new(co))
    yuvs.append(uv)
    return len(yverts) - 1


# 띠의 아래 모서리가 덮어야 할 것은 <b>시뮬된 천</b>이다. 초기 형상으로 계산하면
# 원뿔이 이미 벌어진 만큼을 놓쳐 천이 띠를 뚫고 삐죽 나온다(실측: 그 높이에서 천이
# 띠보다 1 cm 바깥이었다). 결과 메시에서 그 높이의 실제 반경을 잰다.
cloth_edge_r = [0.0] * SECTORS
for v in cloak.data.vertices:
    dx = v.co.x - axis.x
    dy = v.co.y - axis.y
    s = sector_of(dx, dy)
    zb = collar_z((s + 0.5) * 360.0 / SECTORS) - YOKE_DROP
    if abs(v.co.z - zb) <= 0.014:
        cloth_edge_r[s] = max(cloth_edge_r[s], math.hypot(dx, dy))

yoke_span = 360.0 - YOKE_OPEN_DEG
yoke_end_angles = (180.0 - yoke_span * 0.5, 180.0 + yoke_span * 0.5)
top_row, bot_row = [], []
yoke_min_r = [None] * SECTORS       # 게이트가 쓸 섹터별 띠 안쪽 반경
yoke_z = [None] * SECTORS           # 섹터별 (아래, 위) 높이 — 칼라가 각도마다 다르다
for i in range(YOKE_SAMPLES + 1):
    u = i / YOKE_SAMPLES
    ang = 180.0 + (u - 0.5) * yoke_span
    cz = collar_z(ang)
    zt, zb = cz + YOKE_TOP_ABOVE, cz - YOKE_DROP
    # <b>위는 몸에 닿고 아래가 천을 덮는다.</b> 위아래 모두 "천 바깥" 기준으로 두면
    # 목 주위에서도 천 반경만큼 벌어져 뻣뻣한 고리가 된다 — 실제로 그렇게 나왔다.
    a = math.radians(ang)
    s = int((ang % 360.0) / 360.0 * SECTORS) % SECTORS
    # 띠가 지나는 높이 구간 전체에서 가장 두꺼운 몸 반경을 기준으로 삼는다.
    # 위 모서리도 <b>구간 최대</b>를 쓴다. 제 높이만 보면 어깨 위에 걸린 <b>머리카락</b>
    # (반경 0.11)이 잡혀 띠가 삼각근(0.158) 안쪽으로 들어간다 — 실제로 40 mm 뚫었다.
    # 두꺼워 보이는 것은 이 규칙 탓이 아니라 띠를 어깨 <b>위 허공</b>까지 올렸기 때문이라,
    # 그쪽(YOKE_TOP_ABOVE)을 낮춰서 잡는다.
    rspan = body_radius_max(ang, zb, zt)
    rt = rspan + YOKE_OFFSET
    rb = max(rspan + YOKE_OFFSET,
             cloth_edge_r[s] + YOKE_CLEAR, radius_at(ang) + YOKE_OVER_CLOTH)
    top_row.append(yadd(
        Vector((axis.x + math.sin(a) * rt, axis.y - math.cos(a) * rt, zt)), (u, 1.0)))
    bot_row.append(yadd(
        Vector((axis.x + math.sin(a) * rb, axis.y - math.cos(a) * rb, zb)), (u, 0.0)))
    smallest = min(rt, rb)
    if yoke_min_r[s] is None or smallest < yoke_min_r[s]:
        yoke_min_r[s] = smallest
    if yoke_z[s] is None:
        yoke_z[s] = [zb, zt]
    else:
        yoke_z[s][0] = min(yoke_z[s][0], zb)
        yoke_z[s][1] = max(yoke_z[s][1], zt)

for i in range(YOKE_SAMPLES):
    try:
        ybm.faces.new([yverts[top_row[i]], yverts[top_row[i + 1]],
                       yverts[bot_row[i + 1]], yverts[bot_row[i]]])
    except ValueError:
        pass

ybm.verts.ensure_lookup_table()
ybm.faces.ensure_lookup_table()
ybm.verts.index_update()
for face in ybm.faces:
    for loop in face.loops:
        loop[yuv_layer].uv = yuvs[loop.vert.index]

yoke_mesh = bpy.data.meshes.new("SM_Sorceress_Cloak_Yoke")
ybm.to_mesh(yoke_mesh)
ybm.free()
yoke = bpy.data.objects.new("Yoke", yoke_mesh)
bpy.context.collection.objects.link(yoke)
bpy.ops.object.select_all(action="DESELECT")
yoke.select_set(True)
bpy.context.view_layer.objects.active = yoke
ysol = yoke.modifiers.new("sol", "SOLIDIFY")
ysol.thickness = YOKE_THICK
ysol.offset = 0.0                      # 가운데 기준 — 한쪽으로 밀면 근접에서 선반이 된다
ysol.use_rim = True
bpy.ops.object.modifier_apply(modifier="sol")
for p in yoke.data.polygons:
    p.use_smooth = True

# 금 부품 — 띠 끝의 클래스프 2개 + 쇄골을 가로지르는 체인
gbm = bmesh.new()
guv_layer = gbm.loops.layers.uv.new("UVMap")


def clasp_at(ang):
    cz = collar_z(ang) - YOKE_DROP * 0.4
    centre = yoke_pos(ang, cz, YOKE_THICK)
    a = math.radians(ang)
    outward = Vector((math.sin(a), -math.cos(a), 0.0))
    rot = outward.to_track_quat("Z", "Y").to_matrix().to_4x4()
    bmesh.ops.create_cone(
        gbm, cap_ends=True, cap_tris=False, segments=12,
        radius1=CLASP_RADIUS, radius2=CLASP_RADIUS * 0.72, depth=CLASP_THICK,
        matrix=Matrix.Translation(centre) @ rot)


for ang in yoke_end_angles:
    clasp_at(ang)

# 체인은 두 클래스프 사이의 <b>앞</b> 구간을 지난다. 칼라 곡선이 앞에서 이미 내려오므로
# 거기에 처짐만 얹으면 자연스럽게 늘어진다.
for i in range(CHAIN_LINKS):
    u = (i + 0.5) / CHAIN_LINKS
    ang = yoke_end_angles[1] + (360.0 + yoke_end_angles[0] - yoke_end_angles[1]) * u
    sag = CHAIN_SAG * math.sin(math.pi * u)
    cz = collar_z(ang) - YOKE_DROP * 0.4 - sag
    centre = body_pos(ang, cz, CHAIN_LINK_R)
    bmesh.ops.create_uvsphere(
        gbm, u_segments=8, v_segments=5, radius=CHAIN_LINK_R,
        matrix=Matrix.Translation(centre))

for face in gbm.faces:
    for loop in face.loops:
        loop[guv_layer].uv = (0.5, 0.5)      # 단색 금속 — UV 를 쓸 무늬가 없다

gold_mesh = bpy.data.meshes.new("SM_Sorceress_Cloak_Gold")
gbm.to_mesh(gold_mesh)
gbm.free()
gold = bpy.data.objects.new("Gold", gold_mesh)
bpy.context.collection.objects.link(gold)
for p in gold.data.polygons:
    p.use_smooth = True
print("YOKE verts=%d tris=%d | GOLD verts=%d tris=%d (클래스프 2 + 체인 %d)"
      % (len(yoke.data.vertices), len(yoke.data.polygons),
         len(gold.data.vertices), len(gold.data.polygons), CHAIN_LINKS))

# 어깨가 띠를 뚫고 나오지 않는가. 전신 컷으로는 안 보이고 근접 컷에서야 드러났던
# 실패라, 눈이 아니라 수치로 잡게 둔다 — 띠 안쪽 면보다 바깥에 있는 몸 정점을 센다.
yoke_worst = 0.0
yoke_out = 0
yoke_worst_at = None
for v in body.data.vertices:
    dx, dy = v.co.x - axis.x, v.co.y - axis.y
    s = sector_of(dx, dy)
    if yoke_min_r[s] is None:
        continue                    # 띠가 없는 각도(앞 열린 구간)
    # 칼라 높이가 각도마다 다르므로 z 범위도 <b>섹터별로</b> 봐야 한다. 전체 범위로 보면
    # 그 각도에서는 띠보다 위에 있는 승모근이 "뚫었다"로 찍힌다(실제로 그렇게 찍혔다).
    if v.co.z < yoke_z[s][0] or v.co.z > yoke_z[s][1]:
        continue
    over = math.hypot(dx, dy) - (yoke_min_r[s] - YOKE_THICK * 0.5)
    if over > 0.0:
        yoke_out += 1
        if over > yoke_worst:
            yoke_worst = over
            yoke_worst_at = (v.co.copy(), math.degrees(math.atan2(dx, -dy)) % 360.0,
                             math.hypot(dx, dy), yoke_min_r[s])
print("YOKE_CLEARANCE 띠를 뚫고 나온 몸 정점 %d · 최대 %.4f m" % (yoke_out, yoke_worst))
if yoke_worst > 0.002:
    raise SystemExit(
        "YOKE_FAIL 어깨가 띠를 %.1f mm 뚫는다 — 위치 %s · 각 %.0f° · 몸 r %.4f · 띠 r %.4f"
        % (yoke_worst * 1000, yoke_worst_at[0], yoke_worst_at[1],
           yoke_worst_at[2], yoke_worst_at[3]))

# ── 팔이 보이는가 ─────────────────────────────────────────────────────────
# "등에만 걸치고 팔은 자유롭게"가 이 망토의 요구사항인데, 무채색 렌더로는 팔과 천이
# 구분되지 않아 눈으로 판정할 수 없었다. 정면 카메라에서 팔 정점으로 광선을 쏴
# <b>망토에 가려지는 비율</b>을 센다 — 이것이 그 요구사항의 검사다.
ARM_X_MIN = 0.19            # 이보다 바깥이면 팔이다(가슴 반폭 0.17, 다리 0.15)
ARM_Z_RANGE = (0.90, 1.46)
low_bvh = mathutils.bvhtree.BVHTree.FromObject(
    low, bpy.context.evaluated_depsgraph_get())
eye = Vector((0.0, -4.2, 1.05))     # 정면 카메라 자리
arm_total = 0
arm_hidden = 0
for v in body.data.vertices:
    if abs(v.co.x) < ARM_X_MIN or not (ARM_Z_RANGE[0] <= v.co.z <= ARM_Z_RANGE[1]):
        continue
    d = (eye - v.co)
    if v.normal.dot(d.normalized()) <= 0.0:
        continue                     # 카메라를 등진 면 — 망토와 무관하게 안 보인다
    arm_total += 1
    dist = d.length
    hit = low_bvh.ray_cast(v.co + d.normalized() * 0.002, d.normalized(), dist)
    if hit[0] is not None:
        arm_hidden += 1
if arm_total:
    print("ARM_VISIBILITY 팔 정점 %d 중 망토에 가림 %d (%.1f%%)"
          % (arm_total, arm_hidden, 100.0 * arm_hidden / arm_total))
else:
    print("ARM_VISIBILITY 팔 정점을 못 찾았다 — ARM_X_MIN/ARM_Z_RANGE 확인")
print("FINAL high verts=%d tris=%d | low verts=%d tris=%d"
      % (len(cloak.data.vertices), len(cloak.data.polygons),
         len(low.data.vertices), len(low.data.polygons)))

# ── 렌더 (형상 검수) ──────────────────────────────────────────────────────
# 수치로는 "천으로 보이는가"를 못 본다. 굽기 전에 무채색으로 찍는다 — albedo 를 씌우면
# 자기 대비가 형태 문제를 덮는다(LOOK.md 가 무채색을 기본으로 두는 것과 같은 이유).
os.makedirs(OUT_DIR, exist_ok=True)
gray = bpy.data.materials.new("Gray")
gray.use_nodes = True
gb = gray.node_tree.nodes["Principled BSDF"]
gb.inputs["Base Color"].default_value = (0.55, 0.55, 0.56, 1)
gb.inputs["Roughness"].default_value = 0.68
# 몸과 망토를 <b>다른 톤</b>으로 칠한다. 한 톤으로 찍으면 "팔이 망토에 가렸는가"를
# 그림으로 판정할 수 없다 — 실제로 그 질문에 답하지 못해 한 번 헛돌았다.
gray_cloak = bpy.data.materials.new("GrayCloak")
gray_cloak.use_nodes = True
gcb = gray_cloak.node_tree.nodes["Principled BSDF"]
gcb.inputs["Base Color"].default_value = (0.34, 0.35, 0.38, 1)
gcb.inputs["Roughness"].default_value = 0.72

leather = bpy.data.materials.new("Leather")
leather.use_nodes = True
lb = leather.node_tree.nodes["Principled BSDF"]
lb.inputs["Base Color"].default_value = (0.20, 0.20, 0.21, 1)
lb.inputs["Roughness"].default_value = 0.55

goldm = bpy.data.materials.new("Gold")
goldm.use_nodes = True
gm = goldm.node_tree.nodes["Principled BSDF"]
gm.inputs["Base Color"].default_value = (0.85, 0.85, 0.86, 1)
gm.inputs["Roughness"].default_value = 0.28
gm.inputs["Metallic"].default_value = 1.0

body.data.materials.clear()
body.data.materials.append(gray)
for o in (cloak, low):
    o.data.materials.clear()
    o.data.materials.append(gray_cloak)
yoke.data.materials.clear()
yoke.data.materials.append(leather)
gold.data.materials.clear()
gold.data.materials.append(goldm)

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


sun("key", (math.radians(52), 0, math.radians(-35)), 3.4)
sun("fill", (math.radians(72), 0, math.radians(130)), 1.2)
cam_data = bpy.data.cameras.new("C")
cam_data.lens_unit = "FOV"
cam_data.angle = math.radians(30)
cam = bpy.data.objects.new("C", cam_data)
bpy.context.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = "BLENDER_EEVEE"
scene.view_settings.view_transform = "Standard"

# 캐릭터 전신이 들어오게 잡는다 — 첫 판은 거리 2.4 m 에 FOV 30° 라 세로 1.3 m 밖에 못 담아
# 망토 중간만 찍혔고, 그 그림으로는 어디가 어떻게 흘러내렸는지 보이지 않았다.
focus_z = 0.95
CAM_DIST = 4.2


def shoot(name, pos, look, w, h):
    scene.render.resolution_x = w
    scene.render.resolution_y = h
    cam.location = pos
    cam.rotation_euler = (Vector(look) - Vector(pos)).normalized().to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(OUT_DIR, name)
    bpy.ops.render.render(write_still=True)
    print("RENDER " + name)


# unity +Z(정면) = blender -Y 이므로 정면 카메라는 -Y 쪽에 둔다.
FRONT = (0.0, -CAM_DIST, focus_z + 0.10)
BACK = (0.0, CAM_DIST, focus_z + 0.10)
SIDE = (CAM_DIST, 0.0, focus_z + 0.10)
PERSP = (CAM_DIST * 0.72, CAM_DIST * 0.72, focus_z + 0.45)
LOOK = (0.0, 0.0, focus_z)

# 런타임 판(low) — 실제로 게임에 들어가는 형상이다
cloak.hide_render = True
shoot("cloak_low_front.png", FRONT, LOOK, 620, 900)
shoot("cloak_low_back.png", BACK, LOOK, 620, 900)
shoot("cloak_low_side.png", SIDE, LOOK, 620, 900)
shoot("cloak_low_persp.png", PERSP, LOOK, 700, 900)

# 망토만. 몸이 가리면 "천이 저기 있는가 / 몸이 드러난 것인가"가 구분되지 않는다 —
# 실제로 등이 드러난 줄 알았던 것이 천의 안쪽 면인지 아닌지 이 그림으로만 갈렸다.
body.hide_render = True
shoot("cloak_low_only_back.png", BACK, LOOK, 620, 900)
shoot("cloak_low_only_persp.png", PERSP, LOOK, 700, 900)

# 베이크 원본(high) — low 와 같은 프레이밍이라 나란히 놓고 무엇이 사라졌는지 본다
cloak.hide_render = False
low.hide_render = True
shoot("cloak_high_only_back.png", BACK, LOOK, 620, 900)
shoot("cloak_high_only_persp.png", PERSP, LOOK, 700, 900)
body.hide_render = False
shoot("cloak_high_persp.png", PERSP, LOOK, 700, 900)
low.hide_render = False
cloak.hide_render = True

# 어깨 근접 — 요크·클래스프·체인이 천을 어떻게 붙잡는지는 전신 컷으로 판정할 수 없다.
SHOULDER_Z = collar_z(180.0)
shoot("cloak_detail_front.png", (0.0, -1.15, SHOULDER_Z + 0.10),
      (0.0, 0.0, SHOULDER_Z - 0.02), 760, 620)
shoot("cloak_detail_persp.png", (0.85, -0.85, SHOULDER_Z + 0.22),
      (0.0, 0.0, SHOULDER_Z - 0.04), 760, 620)
shoot("cloak_detail_back.png", (0.0, 1.15, SHOULDER_Z + 0.10),
      (0.0, 0.0, SHOULDER_Z - 0.02), 760, 620)

# ── 텍스처 입힌 미리보기 ──────────────────────────────────────────────────
# 무채색은 형태를 보는 눈이고, 이건 <b>재질이 천으로 읽히는가</b>를 보는 눈이다.
# 둘 다 필요하다 — 스커트는 형태를 고쳐도 재질에서 종이로 남았다(§3-6).
albedo.colorspace_settings.name = "sRGB"        # 저장은 끝났으니 표시용으로 되돌린다
tex_mat = bpy.data.materials.new("CloakTextured")
tex_mat.use_nodes = True
tn = tex_mat.node_tree
bsdf = tn.nodes["Principled BSDF"]
bsdf.inputs["Roughness"].default_value = 0.74

alb_node = tn.nodes.new("ShaderNodeTexImage")
alb_node.image = albedo
ao_node = tn.nodes.new("ShaderNodeTexImage")
ao_node.image = ao_img
ao_node.image.colorspace_settings.name = "Non-Color"
mix = tn.nodes.new("ShaderNodeMixRGB")
mix.blend_type = "MULTIPLY"
mix.inputs["Fac"].default_value = 0.85
tn.links.new(mix.inputs["Color1"], alb_node.outputs["Color"])
tn.links.new(mix.inputs["Color2"], ao_node.outputs["Color"])
tn.links.new(bsdf.inputs["Base Color"], mix.outputs["Color"])

nrm_node = tn.nodes.new("ShaderNodeTexImage")
nrm_node.image = normal_img
nrm_node.image.colorspace_settings.name = "Non-Color"
nmap = tn.nodes.new("ShaderNodeNormalMap")
tn.links.new(nmap.inputs["Color"], nrm_node.outputs["Color"])
tn.links.new(bsdf.inputs["Normal"], nmap.outputs["Normal"])

low.data.materials.clear()
low.data.materials.append(tex_mat)
cloak.hide_render = True
shoot("cloak_tex_persp.png", PERSP, LOOK, 700, 900)
shoot("cloak_tex_back.png", BACK, LOOK, 620, 900)
shoot("cloak_tex_close.png", (1.05, 1.05, focus_z + 0.35), (0.0, 0.0, focus_z), 760, 620)

for o in (body, cloak, low, yoke, gold):
    o.data.materials.clear()

# 관통 판정은 <b>렌더 뒤에</b> 낸다. 실패해도 그림은 남아야 원인을 볼 수 있다 —
# 수치만 보고 파라미터를 돌리면 무엇이 어떻게 틀어졌는지 모른 채 헤맨다.
if penetration_fail:
    raise SystemExit("PENETRATION_FAIL 몸 안쪽으로 %.4f m (%s) — SURFACE_OFFSET/distance_min 확인. "
                     "렌더는 %s 에 남았다" % (worst, worst_at, OUT_DIR))

# ── 내보내기 ──────────────────────────────────────────────────────────────
# FBX 를 쓰지 않는다 — 시뮬 결과를 FBX 로 내보냈더니 Unity 에 1/100 스케일 · Z-up 으로
# 들어왔다(규칙 17). 좌표를 직접 써서 넘기면 importer 의 숨은 변환이 개입할 여지가 없다.
#
#   Unity(x, y, z) = Blender(x, z, -y)
import json

def export(obj, tag):
    mesh_out = obj.data
    mesh_out.calc_loop_triangles()
    uv_data = mesh_out.uv_layers.active.data

    key_to_index = {}
    positions, normals, uvs_out, tris = [], [], [], []
    for tri in mesh_out.loop_triangles:
        for li in tri.loops:
            loop = mesh_out.loops[li]
            vi = loop.vertex_index
            uv = uv_data[li].uv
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

    area = sum(p.area for p in mesh_out.polygons)
    data = {
        "source": "cloak_sim.py (Blender cloth) — Unity 좌표계로 변환 완료",
        "axisMap": "unity(x,y,z) = blender(x,z,-y)",
        "resolution": tag,
        "collarTopY": round(collar_top, 6),
        "collarBottomY": round(collar_bottom, 6),
        "neckY": round(neck_world.z, 6),
        "hemY": round(HEM_Y, 6),
        "axisX": round(axis.x, 6),
        "axisZ": round(-axis.y, 6),
        "radiusMin": round(min(radii), 6),
        "radiusMax": round(max(radii), 6),
        "surfaceArea": round(area, 6),
        "vertices": positions,
        "normals": normals,
        "uvs": uvs_out,
        "triangles": tris,
    }
    out = os.path.join(OUT_DIR, "SM_Sorceress_Cloak_Sim_%s.json" % tag)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(data, f, separators=(",", ":"))
    print("WROTE %s  verts=%d tris=%d area=%.4f m2 (양면 포함)"
          % (out, len(positions) // 3, len(tris) // 3, area))


export(low, "low")       # 런타임
export(cloak, "high")    # normal 베이크 원본
export(yoke, "yoke")     # 어깨 띠 (정적, 가죽)
export(gold, "gold")     # 클래스프 + 체인 (정적, 금속)
print("EXPECT collar_top_z=%.5f collar_bottom_z=%.5f neck_z=%.5f radius=%.5f..%.5f"
      % (collar_top, collar_bottom, neck_world.z, min(radii), max(radii)))
print("CLOAK_DONE")
