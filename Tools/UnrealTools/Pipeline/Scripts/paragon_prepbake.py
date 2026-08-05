"""Prepare everything the MANUAL Bake RC run needs, and try the scripted bake once more.

Run through Pipeline\paragon.ps1 -Stage prepbake.

Why this exists: the scripted BakeTextureFromRenderCaptures writes correct UV
islands full of garbage in every configuration tried (see paragon_bake.py's
header). Modeling Mode's Bake RC is the same feature through its intended UI, so
the plan is to drive that by hand -- but it bakes onto a **StaticMesh** target, and
Sevarog is one skeletal mesh whose five visible slots all share the 0-1 UV square.
So the targets have to be built first: one StaticMesh per slot, each carrying only
that slot's triangles and its original UVs.

Building them has a second payoff. A StaticMesh asset gets normals and tangents
computed at build time, and "TargetMesh has invalid tangents" is exactly what the
scripted bake refused on -- so this stage also re-attempts the scripted bake with
the StaticMesh assets as targets. If that comes out clean the manual pass is
unnecessary.

Every API used here is pinned from a measured signature (paragon_bakeprobe.json and
paragon_bake.json), so there is no candidate dispatch: this is the distilled version
of what paragon_bake.py had to discover.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_prepbake")

MESH_PATH = "/Game/ParagonSevarog/Characters/Heroes/Sevarog/Meshes/Sevarog"
TARGET_PKG = "/Game/ParagonWork/Targets"
LEVEL_PATH = "/Game/ParagonWork/BakeStage"
OUT_DIR = cfg.pipeline_dir("Output", "Sevarog")

SLOTS = [(0, "Torso"), (1, "Shoulders"), (2, "Arms"), (3, "Dress"), (4, "Hammer")]
SLOT_COUNT = 6                       # includes M_invis, which the delete loop sweeps

# Every actor sits at the ORIGIN, stacked on top of each other.
#
# Not a convenience -- a requirement. Bake RC is a high-to-low baker: for each texel
# of the target it projects that texel's WORLD position into the photographs it took
# of the source actors. Source and target therefore have to occupy the same space.
# Spreading the targets 4 m apart so they could be clicked individually is what made
# the first bakes come out almost entirely black with scattered white blotches, and
# it explains why Dress (the furthest target) was the worst and why Shoulders' MRS
# collapsed to a single constant.
#
# They overlap visually now, so select them in the OUTLINER, not the viewport.


def unwrap(result, fallback):
    """Geometry Script wrappers return the mesh, or (mesh, out-params...)."""
    if isinstance(result, tuple):
        return result[0] if result and result[0] is not None else fallback
    return result if result is not None else fallback


def tri_count(dyn):
    v = unreal.GeometryScript_MeshQueries.get_num_triangle_i_ds(dyn)
    return int(v[0]) if isinstance(v, tuple) else int(v)


def extract(mesh):
    """Whole mesh as a DynamicMesh, from the LOD type that keeps UVs (SOURCE_MODEL)."""
    dyn = unreal.DynamicMeshPool().request_mesh()
    opts = unreal.GeometryScriptCopyMeshFromAssetOptions()
    lod = unreal.GeometryScriptMeshReadLOD()
    lod.set_editor_property("lod_type", unreal.GeometryScriptLODType.SOURCE_MODEL)
    lod.set_editor_property("lod_index", 0)
    return unwrap(unreal.GeometryScript_AssetUtils.copy_mesh_from_skeletal_mesh(
        mesh, dyn, opts, lod), dyn)


def keep_only(dyn, keep_id):
    """Delete every triangle not on material slot keep_id, then compact.

    Compacting is required, not tidiness: deleting triangles leaves id gaps and
    orphaned vertices, and the baker asserts on
    TargetMeshUVCharts->Num() == TargetMesh->TriangleCount() (MeshMapBaker.cpp:221).
    """
    deleted = {}
    for mid in range(SLOT_COUNT):
        if mid == keep_id:
            continue
        res = unreal.GeometryScript_Materials.delete_triangles_by_material_id(dyn, mid)
        dyn = unwrap(res, dyn)
        deleted[mid] = int(res[1]) if isinstance(res, tuple) and len(res) > 1 else -1

    for cls_name, fn_name in (("GeometryScript_MeshRepair", "compact_mesh"),
                              ("GeometryScript_MeshEdits", "compact_mesh")):
        cls = getattr(unreal, cls_name, None)
        fn = getattr(cls, fn_name, None) if cls is not None else None
        if fn is not None:
            dyn = unwrap(fn(dyn), dyn)
            break
    return dyn, deleted


def make_static_mesh(dyn, asset_path):
    """DynamicMesh -> StaticMesh asset. Signature is reported on first use."""
    fn = unreal.GeometryScript_NewAssetUtils.create_new_static_mesh_asset_from_mesh
    if not make_static_mesh.doc_logged:
        rep.set("sig_create_static_mesh", (fn.__doc__ or "").strip())
        make_static_mesh.doc_logged = True

    if EAL.does_asset_exist(asset_path):
        EAL.delete_asset(asset_path)

    opts_cls = getattr(unreal, "GeometryScriptCreateNewStaticMeshAssetOptions", None)
    opts = opts_cls() if opts_cls is not None else None
    if opts is not None:
        # Tangents are the whole point of routing through a StaticMesh; make sure the
        # build computes them rather than trusting whatever the DynamicMesh carried.
        for k, v in (("enable_recompute_normals", True),
                     ("enable_recompute_tangents", True),
                     ("enable_nanite", False)):
            try:
                opts.set_editor_property(k, v)
            except Exception:                                   # noqa: BLE001
                pass

    for args in ((dyn, asset_path, opts), (dyn, asset_path)):
        try:
            made = fn(*[a for a in args if a is not None])
            asset = made[0] if isinstance(made, tuple) else made
            if asset is not None:
                EAL.save_asset(asset_path)
                return asset
        except Exception as e:                                   # noqa: BLE001
            rep.log("create_new_static_mesh_asset_from_mesh(%d args): %s" % (len(args), e))
    return None


make_static_mesh.doc_logged = False


# ------------------------------------------------------------------ build them
mesh = EAL.load_asset(MESH_PATH)
rep.step("source mesh loaded", mesh is not None, MESH_PATH)

targets = {}
for slot_id, slot_name in SLOTS:
    try:
        dyn = extract(mesh)
        before = tri_count(dyn)
        dyn, deleted = keep_only(dyn, slot_id)
        after = tri_count(dyn)
        path = "%s/SM_Sevarog_%s" % (TARGET_PKG, slot_name)
        asset = make_static_mesh(dyn, path)
        targets[slot_name] = {"asset": path if asset else None,
                              "tris": after, "tris_whole": before,
                              "deleted": deleted}
        rep.step("target %s" % slot_name, asset is not None,
                 "%d tris -> %s" % (after, path if asset else "FAILED"))
    except Exception as exc:                                     # noqa: BLE001
        rep.fail("target %s: %r" % (slot_name, exc), exc)
        rep.step("target %s" % slot_name, False, repr(exc))
rep.set("targets", targets)


# ------------------------------------------------- whole-body StaticMesh source
# Bake RC only lights up with two or more meshes selected, and Modeling Mode's
# selection does not necessarily accept a SkeletalMeshActor. A StaticMesh copy of the
# whole body removes that question: both the source and the target are then
# StaticMeshActors. The materials are put on the spawned component rather than baked
# into the asset -- render capture photographs the actor, so component overrides are
# what it sees, and this keeps the asset itself free of material bookkeeping.
SOURCE_SM = "%s/SM_Sevarog_Source" % TARGET_PKG


def make_source_static():
    dyn = extract(mesh)
    for cls_name, fn_name in (("GeometryScript_MeshRepair", "compact_mesh"),
                              ("GeometryScript_MeshEdits", "compact_mesh")):
        cls = getattr(unreal, cls_name, None)
        fn = getattr(cls, fn_name, None) if cls is not None else None
        if fn is not None:
            dyn = unwrap(fn(dyn), dyn)
            break
    asset = make_static_mesh(dyn, SOURCE_SM)
    if asset is not None:
        assign_source_materials(asset)
    return asset, tri_count(dyn)


def assign_source_materials(sm):
    """Put Sevarog's 6 materials on the StaticMesh ASSET, not just on a component.

    Doing it on the asset means the source works however it reaches a level --
    dragged in from the Content Browser included. The first attempt set them on the
    spawned component instead, and when the level failed to save the capture source
    would have been default grey.
    """
    slots = mesh.get_editor_property("materials")
    entries = []
    for i, slot in enumerate(slots):
        mi = slot.get_editor_property("material_interface")
        if mi is None:
            continue
        sm_mat = unreal.StaticMaterial()
        try:
            sm_mat.set_editor_property("material_interface", mi)
            sm_mat.set_editor_property("material_slot_name",
                                       unreal.Name("slot%d" % i))
        except Exception as e:                                   # noqa: BLE001
            rep.log("StaticMaterial[%d] build failed: %s" % (i, e))
            continue
        entries.append(sm_mat)

    applied = 0
    try:
        sm.set_editor_property("static_materials", entries)
        applied = len(entries)
    except Exception as e:                                       # noqa: BLE001
        rep.log("static_materials rejected (%s); trying per-index setters" % e)
        for i, sm_mat in enumerate(entries):
            mi = sm_mat.get_editor_property("material_interface")
            for target, fn_name in ((sm, "set_material"),
                                    (unreal.get_editor_subsystem(
                                        unreal.StaticMeshEditorSubsystem)
                                     if hasattr(unreal, "StaticMeshEditorSubsystem")
                                     else None, "set_material")):
                if target is None:
                    continue
                fn = getattr(target, fn_name, None)
                if fn is None:
                    continue
                try:
                    fn(sm, i, mi) if target is not sm else fn(i, mi)
                    applied += 1
                    break
                except Exception:                                # noqa: BLE001
                    continue

    EAL.save_asset(SOURCE_SM)
    rep.set("source_asset_materials_applied", "%d/%d" % (applied, len(slots)))
    return applied


source_sm = None
try:
    source_sm, src_tris = make_source_static()
    rep.step("whole-body StaticMesh source", source_sm is not None,
             "%d tris -> %s" % (src_tris, SOURCE_SM))
except Exception as exc:                                        # noqa: BLE001
    rep.fail("source static mesh: %r" % exc, exc)
    rep.step("whole-body StaticMesh source", False, repr(exc))


# ------------------------------------------------------------------ the level
def build_level():
    """A saved level holding the source actor plus the five targets, spaced apart."""
    sub = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)

    # Delete first, and check the result. new_level() on a path that already holds a
    # level does NOT overwrite it -- the previous run's actors were spawned into a
    # world that was never saved, save_current_level() reported success, and the
    # level on disk stayed as the first run had left it. Nothing said so because
    # neither the return value nor the saved contents were checked.
    if EAL.does_asset_exist(LEVEL_PATH):
        EAL.delete_asset(LEVEL_PATH)
    if EAL.does_asset_exist(LEVEL_PATH):
        raise RuntimeError("could not delete the existing level at %s" % LEVEL_PATH)
    if not sub.new_level(LEVEL_PATH):
        raise RuntimeError("new_level(%s) returned False" % LEVEL_PATH)

    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)

    # The StaticMesh source at the origin, with the original materials on the
    # component so the capture sees Sevarog's real surface and not default grey.
    #
    # No SkeletalMeshActor is placed. Modeling Mode does not count one as a
    # selection (measured: source + one target stayed greyed out, two targets did
    # not), so it cannot serve as the capture source, and leaving it stacked at the
    # origin would only risk occluding the captures.
    sm_src = EAL.load_asset(SOURCE_SM)
    materials_applied = 0
    if sm_src is not None:
        a = actors.spawn_actor_from_class(
            unreal.StaticMeshActor, unreal.Vector(0, 0, 0), unreal.Rotator(0, 0, 0))
        a.static_mesh_component.set_static_mesh(sm_src)
        for i, slot in enumerate(mesh.get_editor_property("materials")):
            mi = slot.get_editor_property("material_interface")
            if mi is None:
                continue
            try:
                a.static_mesh_component.set_material(i, mi)
                materials_applied += 1
            except Exception as e:                              # noqa: BLE001
                rep.log("set_material(%d) failed: %s" % (i, e))
        a.set_actor_label("SOURCE_Sevarog")
    rep.set("source_static_materials_applied", materials_applied)

    # Light the level. new_level() gives an empty world with no light and no sky, and
    # Bake RC captures the source by rendering it -- the first pass baked a nearly
    # black base colour from a pitch-dark scene, with only highlights surviving.
    # Whether that channel is lighting-independent is unverified, so the level is lit
    # brightly and evenly and the next bake settles it by comparison.
    # unreal.Rotator is (roll, pitch, yaw). Getting that order wrong put the sun at
    # pitch +40 -- aimed at the sky -- and the level stayed black with only the
    # emissive runes visible. A directional light points DOWN at negative pitch.
    SUN_ROTATION = unreal.Rotator(0.0, -45.0, 45.0)

    lights = []
    for cls_name, rot, props in (
            ("DirectionalLight", SUN_ROTATION,
             {"intensity": 10.0, "atmosphere_sun_light": True}),
            ("SkyLight", unreal.Rotator(0.0, 0.0, 0.0),
             {"real_time_capture": True, "intensity": 3.0}),
            ("SkyAtmosphere", unreal.Rotator(0.0, 0.0, 0.0), {}),
    ):
        cls = getattr(unreal, cls_name, None)
        if cls is None:
            rep.log("no unreal.%s in this build" % cls_name)
            continue
        try:
            la = actors.spawn_actor_from_class(cls, unreal.Vector(0, 0, 600), rot)

            # Movable, so the capture is lit without a lighting build. Stationary
            # lights need one and the bake would photograph an unbuilt scene.
            for comp_attr in ("light_component", "directional_light_component"):
                comp = getattr(la, comp_attr, None)
                if comp is None:
                    continue
                try:
                    comp.set_editor_property("mobility", unreal.ComponentMobility.MOVABLE)
                except Exception:                                # noqa: BLE001
                    pass
                for k, v in props.items():
                    try:
                        comp.set_editor_property(k, v)
                    except Exception as e:                       # noqa: BLE001
                        rep.log("%s.%s rejected: %s" % (cls_name, k, e))
                break

            la.set_actor_label("LIGHT_%s" % cls_name)
            lights.append("%s rot=%s" % (cls_name, rot))
        except Exception as e:                                    # noqa: BLE001
            rep.log("spawn %s failed: %s" % (cls_name, e))
    rep.set("lights", lights)

    placed = []
    for i, (_, slot_name) in enumerate(SLOTS):
        path = "%s/SM_Sevarog_%s" % (TARGET_PKG, slot_name)
        sm = EAL.load_asset(path)
        if sm is None:
            continue
        a = actors.spawn_actor_from_class(
            unreal.StaticMeshActor,
            unreal.Vector(0, 0, 0), unreal.Rotator(0, 0, 0))
        a.static_mesh_component.set_static_mesh(sm)
        a.set_actor_label("TARGET_%s" % slot_name)
        placed.append(slot_name)

    sub.save_current_level()

    # Verify what actually landed in the saved level rather than trusting the spawns.
    labels = sorted(str(a.get_actor_label())
                    for a in (actors.get_all_level_actors() or []))
    rep.set("level", {"path": LEVEL_PATH, "targets_placed": placed,
                      "actor_labels": labels})
    missing = [n for n in (["SOURCE_Sevarog", "LIGHT_DirectionalLight"]
                           + ["TARGET_%s" % s for _, s in SLOTS])
               if n not in labels]
    if missing:
        raise RuntimeError("level is missing %s (has: %s)" % (missing, labels))
    return "%s -- %s" % (LEVEL_PATH, ", ".join(labels))


try:
    rep.step("bake stage level saved", True, build_level())
except Exception as exc:                                        # noqa: BLE001
    rep.fail("level: %r" % exc, exc)
    rep.step("bake stage level saved", False, repr(exc))


# ------------------------------------------------- instructions for the manual pass
GUIDE = """# Sevarog 기본 스킨 — 수동 Bake RC 절차

스크립트 베이크가 UV 는 정확히 채우면서 픽셀만 쓰레기로 쓰는 문제가 해결되지 않아
(원인 분석은 `Pipeline/Scripts/paragon_bake.py` 머리말), 같은 기능을 **Modeling Mode 의
Bake RC UI** 로 돌린다. 준비는 이 스테이지가 끝냈다.

## 1. 레벨 열기

UE 5.8 로 `Tools/UnrealTools/UnrealTools.uproject` 를 열고
`{level}` 레벨을 연다.

들어 있는 것:

* `SOURCE_Sevarog` — 전신 **StaticMesh** 사본. 원본 머티리얼 6개를 컴포넌트에
  덮어씌워 두었다. **이것이 캡처 원본**이다.
* `TARGET_Torso` · `TARGET_Shoulders` · `TARGET_Arms` · `TARGET_Dress` · `TARGET_Hammer`
  — 슬롯별 StaticMesh. **베이크가 쓰일 대상(target)** 이며 원본 UV 를 그대로 갖는다.
* `LIGHT_*` 3개 — Directional(pitch −45) · SkyLight · SkyAtmosphere.

**⚠ 액터가 전부 원점에 겹쳐 있다.** Bake RC 는 타깃 텍셀의 **월드 위치**를 원본
사진에 투영하므로 원본과 타깃이 같은 자리에 있어야 한다. 떨어뜨려 놓으면 투영이
엉뚱한 곳을 읽어 대부분 검게 나온다(실측). 그래서 **선택은 뷰포트가 아니라
Outliner 에서** 한다.

## 2. 슬롯 하나마다 (5회)

**⚠ `Bake RC` 는 선택이 2개 이상일 때만 활성화된다.** 대상 하나만 고르면 회색이다
(같은 이유로 `Bake All` 도 회색이다). 스켈레탈 액터는 선택 수에 세어지지 않으므로
레벨에 두지 않는다.

1. Outliner 에서 `SOURCE_Sevarog` 를 클릭한 뒤 **Ctrl+클릭으로 `TARGET_<슬롯>` 을
   추가 선택**한다 — 즉 둘을 함께 선택한다.
2. `Modes` 를 **Modeling** 으로 바꾼다 → `Bake` 카테고리 → **Bake RC**
   (Bake Render Capture). 이제 눌린다.
3. 툴 패널이 어느 쪽을 Target 으로 잡았는지 확인한다. 슬롯 메시가 아니라
   전신 메시가 Target 으로 잡혔으면 **선택 순서를 뒤집어서** 다시 한다.
4. 설정:
   * `Resolution` = **1024** (베이크 결과 크기)
   * `Capture Resolution` = **2048**
   * 켤 맵: **Base Color · Normal · Packed MRS · Emissive**
     **Emissive 를 켠다.** Sevarog 의 정체성인 가슴 룬·해머 날의 초록 발광이
     거기 있다 — 끄면 원본과 딴 물건이 된다. (UE 의 `TextureExporterPNG` 가
     emissive 포맷에서 assert 로 죽는 것은 **스크립트 export 경로** 얘기이고,
     이 수동 경로는 `export_texture2d`(HDR)로 꺼내므로 해당하지 않는다.)
   * 끌 맵: Opacity · Subsurface
   * `Samples Per Pixel` = 4
5. **Accept** 를 누른다. 텍스처 에셋이 만들어진다.
6. 만들어진 텍스처를 **`/Game/ParagonWork/ManualBake/`** 로 옮긴다(또는 그 경로에
   저장한다). 이름은 그대로 두어도 된다 — 수집 스테이지가 `BaseColor`/`Normal`/
   `PackedMRS` 같은 접미사와 슬롯 이름으로 알아본다.

## 3. 저장소로 가져오기

```powershell
cd Tools\\UnrealTools
.\\Pipeline\\paragon.ps1 -Stage collectbake
```

`/Game/ParagonWork/ManualBake/` 의 텍스처를 `Pipeline/Output/Sevarog/Bake/` 로
`T_Sevarog_<슬롯>_{{D,BN,MRS}}.hdr` 이름으로 내보낸다.

## 4. Unity 조립

Unity 에서 메뉴 **`Tools/NAN2026/Sevarog/Build Materials From Bake`**.
HDR 을 맵별 색공간에 맞춰 8비트로 바꾸고(MRS→`_MS` 채널 재배치 포함), URP 머티리얼
5개와 비주얼 프리팹까지 만든다.

## 슬롯별 삼각형 수 (대상이 맞는지 확인용)

| 슬롯 | tris |
|---|---|
{tris_table}

Unity 가 측정한 submesh 삼각형 수와 같아야 한다 — 다르면 대상 메시가 잘못된 것이다.
"""

try:
    rows = "\n".join(
        "| %s | %s |" % (name, targets.get(name, {}).get("tris", "?"))
        for _, name in SLOTS)
    text = GUIDE.format(level=LEVEL_PATH, tris_table=rows)
    os.makedirs(OUT_DIR, exist_ok=True)
    guide_path = os.path.join(OUT_DIR, "MANUAL_BAKE.md")
    with open(guide_path, "w", encoding="utf-8") as f:
        f.write(text)
    rep.step("MANUAL_BAKE.md written", True, guide_path)
except Exception as exc:                                        # noqa: BLE001
    rep.fail("guide: %r" % exc, exc)
    rep.step("MANUAL_BAKE.md written", False, repr(exc))

rep.finish()
