"""Export the Paragon Sevarog mesh, clips and (attempted) baked materials.

Run through Pipeline\paragon.ps1 -Stage export.

Measured facts this stage is built on (Pipeline/Logs/paragon_probe.json):

  * The 4.19 content loads in UE 5.8 unchanged.
  * SKM has 5 LODs: 51,034 / 27,224 / 15,105 / 9,319 / 4,821 verts.
  * 6 material slots, the last being M_invis -- an intentionally invisible slot,
    which is why LOD4 has 5 sections and not 6.
  * The base skin carries no textures of its own; its look comes from the shared
    material layers under Characters/Global. So the textures Unity needs have to
    be *baked*, and this stage tries the cheapest bake first: the FBX exporter's
    own material-input baking, which uses the mesh's existing UVs and therefore
    needs no UV repacking.

Export settings follow stage5_export.py, which is the proven UE->Unity recipe
in this repository.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_export")

SEVAROG = "/Game/ParagonSevarog/Characters/Heroes/Sevarog"
MESH_PATH = SEVAROG + "/Meshes/Sevarog"
ANIM_PATH = SEVAROG + "/Animations"
WORK_PKG = "/Game/ParagonWork"

OUT_DIR = cfg.pipeline_dir("Output", "Sevarog")
BAKE_DIR = os.path.join(OUT_DIR, "MaterialBake")

# The clip set for a boss, chosen from the 157 native assets. `_MSA` (additive
# correction) and `_120fps` (source-rate duplicates) are excluded on purpose --
# they double the payload without adding motion. Ultimate_Swing exists only at
# the 120fps rate, so that one keeps its suffix.
CLIPS = [
    "Idle",
    "Walk_Fwd", "Walk_Bwd", "Walk_Left", "Walk_Right",
    "Jog_Fwd",
    "Turn_Lt_90", "Turn_Rt_90",
    "Swing1_Medium", "Swing2_Medium", "Swing3_Medium",
    "Ultimate_Swing_120fps",
    "Subjugation", "Soul_Siphon",
    "Hitreact_Front", "Hitreact_Back", "Hitreact_Left", "Hitreact_Right",
    "Stun_Start", "Stun_Loop", "Stun_End",
    "Death_front", "Knock_back", "LevelStart",
]

for d in (OUT_DIR, BAKE_DIR):
    os.makedirs(d, exist_ok=True)
rep.log("output dir: %s" % OUT_DIR)

# The output folder is owned by the pipeline; clear stale FBX so a run with
# different naming cannot leave a mixed set behind (stage5_export.py does the
# same for the same reason).
stale = []
for d in (OUT_DIR, BAKE_DIR):
    for f in os.listdir(d):
        p = os.path.join(d, f)
        if os.path.isfile(p) and f.lower().endswith((".fbx", ".png", ".tga")):
            os.remove(p)
            stale.append(f)
rep.step("cleared %d stale output files" % len(stale), True, stale or "none")


# ----------------------------------------------------------------- options
def make_options(bake_materials=False, bake_size_px=1024, all_lods=False):
    """FbxExportOption for a Unity-bound export.

    `bake_material_inputs` and `default_material_bake_size` are typed enums, not
    a bool and an int, and the members differ between engine builds -- so the
    values are discovered from the enum at run time and the choice is reported.
    Guessing them wrong costs a whole editor relaunch.
    """
    o = unreal.FbxExportOption()
    wanted = [
        ("fbx_export_compatibility", unreal.FbxExportCompatibility.FBX_2020),
        ("ascii", False),
        ("force_front_x_axis", False),          # keep UE's default -Y front
        ("export_morph_targets", False),
        ("level_of_detail", all_lods),
        ("vertex_color", False),
        ("collision", False),
        ("export_preview_mesh", False),
        ("map_skeletal_motion_to_root", False),
    ]
    applied, failed = {}, {}
    for k, v in wanted:
        try:
            o.set_editor_property(k, v)
            applied[k] = str(o.get_editor_property(k))
        except Exception as e:                                  # noqa: BLE001
            failed[k] = str(e)

    chosen = {}
    if bake_materials:
        mode_enum = getattr(unreal, "FbxMaterialBakeMode", None)
        chosen["FbxMaterialBakeMode_members"] = (
            [m for m in dir(mode_enum) if m.isupper()] if mode_enum else None)
        # Prefer a member that clearly means "bake using the mesh's own UVs";
        # fall back to any non-disabled member, then to a plain True.
        candidates = []
        if mode_enum is not None:
            for name in ("USE_MESH_DATA", "SIMPLE", "ALL", "ENABLED"):
                if hasattr(mode_enum, name):
                    candidates.append(getattr(mode_enum, name))
        candidates.append(True)
        for cand in candidates:
            try:
                o.set_editor_property("bake_material_inputs", cand)
                chosen["bake_material_inputs"] = str(cand)
                break
            except Exception as e:                             # noqa: BLE001
                chosen.setdefault("bake_material_inputs_rejected", []).append(
                    "%s: %s" % (cand, e))

        size_enum = getattr(unreal, "FbxMaterialBakeSize", None)
        chosen["FbxMaterialBakeSize_members"] = (
            [m for m in dir(size_enum) if m.isupper()] if size_enum else None)
        for name in ("SIZE_1024", "S1024", "SIZE1024"):
            if size_enum is not None and hasattr(size_enum, name):
                try:
                    o.set_editor_property("default_material_bake_size",
                                          getattr(size_enum, name))
                    chosen["default_material_bake_size"] = name
                except Exception as e:                         # noqa: BLE001
                    chosen["default_material_bake_size_error"] = str(e)
                break
        else:
            # It may be a struct rather than an enum; report what it actually is
            # so the next run can set it without guessing.
            try:
                cur = o.get_editor_property("default_material_bake_size")
                chosen["default_material_bake_size_type"] = type(cur).__name__
                chosen["default_material_bake_size_repr"] = str(cur)
            except Exception as e:                             # noqa: BLE001
                chosen["default_material_bake_size_error"] = str(e)

    tag = "bake" if bake_materials else "plain"
    rep.set("export_options_%s" % tag, applied)
    if failed:
        rep.set("export_options_failed_%s" % tag, failed)
    if chosen:
        rep.set("export_options_bake_%s" % tag, chosen)
    rep.step("export options (%s)" % tag, not failed, failed or "%d set" % len(applied))
    return o


def export(asset, path, exporter, options):
    task = unreal.AssetExportTask()
    task.set_editor_property("object", asset)
    task.set_editor_property("filename", path)
    task.set_editor_property("automated", True)
    task.set_editor_property("prompt", False)
    task.set_editor_property("replace_identical", True)
    task.set_editor_property("exporter", exporter)
    task.set_editor_property("options", options)
    try:
        return bool(unreal.Exporter.run_asset_export_task(task))
    except Exception as e:                                     # noqa: BLE001
        rep.fail("export raised for %s" % path, e)
        return False


plain_options = make_options()

# --------------------------------------------------------------- the mesh
mesh = EAL.load_asset(MESH_PATH)
rep.step("mesh loaded", mesh is not None, MESH_PATH)

mesh_out = os.path.join(OUT_DIR, "SKM_Sevarog.fbx")
ok = export(mesh, mesh_out, unreal.SkeletalMeshExporterFBX(), plain_options)
size = os.path.getsize(mesh_out) if os.path.isfile(mesh_out) else 0
rep.set("mesh_fbx", {"path": mesh_out, "task_ok": ok, "bytes": size})
rep.step("mesh exported (LOD0)", size > 1024, "%.2f MB" % (size / 1048576.0))

# ------------------------------------------------------- lighter LOD variant
# A boss is one instance, but 51k verts is still the heaviest single mesh in the
# project. LOD2 (15,105 verts) is the candidate; export it as its own file so the
# choice can be made on a render and a build measurement rather than a guess.
# Removing LODs is destructive, so it happens on a duplicate under /Game/ParagonWork.
def _lod_variant():
    sub = unreal.get_editor_subsystem(unreal.SkeletalMeshEditorSubsystem)
    dup_path = WORK_PKG + "/SKM_Sevarog_LOD2"
    if EAL.does_asset_exist(dup_path):
        EAL.delete_asset(dup_path)
    dup = EAL.duplicate_asset(MESH_PATH, dup_path)
    if dup is None:
        raise RuntimeError("duplicate_asset returned None")
    before = sub.get_lod_count(dup)
    # Drop LOD0 and LOD1 so the former LOD2 becomes the base mesh.
    removed = None
    for args in ([0, 1], unreal.Array(int)):
        try:
            if isinstance(args, list):
                sub.remove_lods(dup, args)
                removed = args
                break
        except Exception as e:                                 # noqa: BLE001
            rep.log("remove_lods(%s) failed: %s" % (args, e))
    if removed is None:
        raise RuntimeError("remove_lods rejected every argument form")
    after = sub.get_lod_count(dup)
    verts = sub.get_num_verts(dup, 0)
    out = os.path.join(OUT_DIR, "SKM_Sevarog_LOD2.fbx")
    export(dup, out, unreal.SkeletalMeshExporterFBX(), plain_options)
    n = os.path.getsize(out) if os.path.isfile(out) else 0
    rep.set("mesh_lod2_fbx", {"path": out, "bytes": n,
                              "lod_count_before": before, "lod_count_after": after,
                              "base_verts": verts})
    return "%d verts, %.2f MB" % (verts, n / 1048576.0)


try:
    rep.step("LOD2 variant exported", True, _lod_variant())
except Exception as exc:                                       # noqa: BLE001
    rep.fail("LOD2 variant: %r" % exc, exc)
    rep.step("LOD2 variant exported", False, repr(exc))

# ------------------------------------------------------------ material bake
# Cheapest bake path: let the FBX exporter render each material input to a
# texture against the mesh's own UVs. If this produces usable maps there is no
# need for the render-capture route (GeometryScript_Bake), which additionally
# requires a UV-clean target mesh.
def _bake_export():
    bake_options = make_options(bake_materials=True)
    out = os.path.join(BAKE_DIR, "SKM_Sevarog_baked.fbx")
    export(mesh, out, unreal.SkeletalMeshExporterFBX(), bake_options)
    produced = sorted(f for f in os.listdir(BAKE_DIR)
                      if not f.lower().endswith(".fbx"))
    detail = {
        "fbx_bytes": os.path.getsize(out) if os.path.isfile(out) else 0,
        "side_files": produced,
        "side_file_count": len(produced),
    }
    rep.set("material_bake_attempt", detail)
    return "%d side files, fbx %.2f MB" % (
        len(produced), detail["fbx_bytes"] / 1048576.0)


try:
    rep.step("material bake attempted", True, _bake_export())
except Exception as exc:                                       # noqa: BLE001
    rep.fail("material bake: %r" % exc, exc)
    rep.step("material bake attempted", False, repr(exc))

# ------------------------------------------------------------------- clips
results = {}
for name in CLIPS:
    path = "%s/%s" % (ANIM_PATH, name)
    if not EAL.does_asset_exist(path):
        results[name] = {"exists_in_ue": False}
        rep.step("clip %s" % name, False, "asset not found")
        continue
    a = EAL.load_asset(path)
    out = os.path.join(OUT_DIR, "Sevarog@%s.fbx" % name)
    ok = export(a, out, unreal.AnimSequenceExporterFBX(), plain_options)
    n = os.path.getsize(out) if os.path.isfile(out) else 0
    results[name] = {
        "exists_in_ue": True, "task_ok": ok, "file": out, "bytes": n,
        "length": round(float(a.get_play_length()), 4),
    }
    rep.step("clip %s" % name, n > 1024,
             "%.3fs, %d KB" % (results[name]["length"], n // 1024))

rep.set("clips", results)
good = sum(1 for v in results.values() if v.get("bytes", 0) > 1024)
rep.step("all %d clips exported" % len(CLIPS), good == len(CLIPS),
         "%d/%d" % (good, len(CLIPS)))

# ------------------------------------------------------------------ summary
bones = ue_skel.bone_names(ue_skel.skeleton_of(mesh))
rep.set("bone_count", len(bones))
rep.set("root_bone", bones[0] if bones else None)
total = sum(os.path.getsize(os.path.join(OUT_DIR, f))
            for f in os.listdir(OUT_DIR)
            if os.path.isfile(os.path.join(OUT_DIR, f)))
rep.set("output_total_mb", round(total / 1048576.0, 2))

rep.finish()
