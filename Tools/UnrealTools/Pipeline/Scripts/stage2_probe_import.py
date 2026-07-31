"""Stage 2 probe -- can UE build a Skeleton/SkeletalMesh from a geometry-less FBX?

The source clips carry a full 139-bone hierarchy but no skinned mesh, and an IK
Rig requires a USkeletalMesh. This script measures which import path (if any)
produces one, so we only fall back to synthesising a proxy mesh if we must.

Everything it creates lands under /Game/Retarget/_Probe and is deleted at the end.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

PROBE_PKG = "%s/_Probe" % cfg.CONTENT_ROOT
SRC_FBX = (cfg.source_files() or [None])[0]

EAL = unreal.EditorAssetLibrary
TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
rep = Report("stage2_probe")


def cleanup():
    if EAL.does_directory_exist(PROBE_PKG):
        EAL.delete_directory(PROBE_PKG)


def run_task(name, configure):
    """Run one import attempt; return (imported_paths, error_or_None)."""
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", SRC_FBX)
    task.set_editor_property("destination_path", PROBE_PKG)
    task.set_editor_property("destination_name", name)
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", False)
    try:
        configure(task)
        TOOLS.import_asset_tasks([task])
        return [str(p) for p in (task.get_editor_property("imported_object_paths") or [])], None
    except Exception as e:  # noqa: BLE001 - capture the message rather than abort
        return [], "%s: %s" % (type(e).__name__, e)


def summarize(paths):
    """Describe every asset an import produced, keyed by class."""
    out = []
    for p in paths:
        out.append(ue_skel.describe_asset(p.split(".")[0]))
    return [o for o in out if o]


# ------------------------------------------------------------- environment
rep.log("source fbx: %s" % SRC_FBX)
rep.step("source fbx exists", os.path.isfile(SRC_FBX), SRC_FBX)

tgt_skel = ue_skel.describe_asset(cfg.TARGET_SKELETON_ASSET)
tgt_mesh = ue_skel.describe_asset(cfg.TARGET_MESH_ASSET)
rep.step("target Skeleton SK_Mannequin",
         bool(tgt_skel) and tgt_skel["class"] == "Skeleton", tgt_skel)
rep.step("target SkeletalMesh SKM_Manny_Simple",
         bool(tgt_mesh) and tgt_mesh["class"] == "SkeletalMesh", tgt_mesh)

target_bones = ue_skel.bone_names(ue_skel.skeleton_of(EAL.load_asset(cfg.TARGET_MESH_ASSET)))
rep.set("target_bone_names", target_bones)
rep.set("target_bone_count", len(target_bones))
rep.log("target skeleton: %d bones, root=%s" % (len(target_bones),
                                                target_bones[0] if target_bones else "?"))
ue5_only = [b for b in ("spine_04", "spine_05", "neck_02", "upperarm_twist_02_l",
                        "lowerarm_twist_02_l", "thigh_twist_02_l", "calf_twist_02_l")
            if b in set(target_bones)]
rep.step("target has UE5-only bones", len(ue5_only) >= 5, ue5_only)

cleanup()

# ------------------------------------------------------------------ 2a
def cfg_legacy(task):
    ui = unreal.FbxImportUI()
    ui.set_editor_property("import_mesh", True)
    ui.set_editor_property("import_as_skeletal", True)
    ui.set_editor_property("import_animations", False)
    ui.set_editor_property("import_materials", False)
    ui.set_editor_property("import_textures", False)
    ui.set_editor_property("create_physics_asset", False)
    ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_SKELETAL_MESH)
    task.set_editor_property("options", ui)


paths, err = run_task("Probe2a_Legacy", cfg_legacy)
assets = summarize(paths)
got_mesh = any(a["class"] == "SkeletalMesh" for a in assets)
rep.step("2a legacy FbxImportUI -> SkeletalMesh", got_mesh,
         {"imported": paths, "error": err, "assets": assets})
rep.set("2a", {"imported": paths, "error": err, "assets": assets})
cleanup()

# ------------------------------------------------------------------ 2b
def cfg_interchange(task):
    # No options object -> UE 5.8 routes the import through Interchange with
    # the project-default pipeline stack.
    pass


paths, err = run_task("Probe2b_Interchange", cfg_interchange)
assets = summarize(paths)
got_mesh_b = any(a["class"] == "SkeletalMesh" for a in assets)
rep.step("2b interchange default -> SkeletalMesh", got_mesh_b,
         {"imported": paths, "error": err, "assets": assets})
rep.set("2b", {"imported": paths, "error": err, "assets": assets})
cleanup()

rep.set("verdict", "2a" if got_mesh else ("2b" if got_mesh_b else "need_proxy_2c"))
rep.log("VERDICT: %s" % rep.data["verdict"])
rep.finish()
