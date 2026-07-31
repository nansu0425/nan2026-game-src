"""Stage 2 -- get a SkeletalMesh whose Skeleton matches the source animations.

Which mesh gets imported is decided by parsing the FBX (see source_profile.py).
In practice every source here needs the synthesised proxy, for one of two
measured reasons: a geometry-less FBX yields no SkeletalMesh at all, and an FBX
that carries animation imports *frame 0* as its reference pose rather than its
own BindPose. A source that is skinned and animation-free is imported directly.

Re-runnable: deletes and rebuilds /Game/Retarget/Source/<name> each time.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from fbx_proxy_builder import build_proxy
from source_profile import strip_namespace, skeleton_groups
from ue_report import Report

EAL = unreal.EditorAssetLibrary
TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
rep = Report("stage2_acquire")


sources = cfg.source_files()
src = sources[0] if sources else None
rep.step("source fbx found", bool(src), "%d files, using %s" % (len(sources), src))
rep.set("source_files", sources)
if not src:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

profile = cfg.source_profile()
rep.step("source fbx profiled", profile is not None,
         profile.as_dict() if profile else None)
if profile is None:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)
rep.set("source_profile", profile.as_dict())
rep.log("source flavour=%s root=%s skinned=%s height=%s"
        % (profile.flavour, profile.root_bone, profile.has_skinned_mesh, profile.height))

# One batch == one source skeleton. A mixed set does not fail on its own: the
# clips that do not belong lose all their tracks on import and come out of the
# retarget as a static pose, passing every check except the travel one.
groups = skeleton_groups(sources)
rep.set("source_skeleton_groups",
        {"%s (%d bones)" % (sig[0], sig[1]): files for sig, files in groups.items()})
rep.step("all source clips share one skeleton", len(groups) == 1,
         ["%s (%d bones): %s" % (sig[0], sig[1], ", ".join(f[:40] for f in files))
          for sig, files in groups.items()] if len(groups) != 1 else
         "%d clips on '%s'" % (len(sources), profile.root_bone))
if len(groups) != 1:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

# ---------------------------------------------------- 2c: what do we import?
if profile.needs_proxy:
    rep.log("proxy needed: skinned_mesh=%s animation=%s"
            % (profile.has_skinned_mesh, profile.has_animation))
    proxy_path = cfg.PROXY_FBX()
    try:
        info = build_proxy(src, proxy_path)
        rep.step("proxy fbx built", os.path.isfile(proxy_path), info)
        rep.set("proxy_info", info)
    except Exception as e:  # noqa: BLE001
        rep.fail("proxy build failed", e)
        rep.finish()
        raise RuntimeError('%s: aborted, see report' % rep.name)
    import_fbx = proxy_path
    expected_bones = info["bone_count"]
else:
    rep.step("skinned, animation-free source -- importing it directly", True,
             "%d bones, no proxy needed" % profile.bone_count)
    import_fbx = src
    expected_bones = profile.bone_count

rep.set("imported_fbx", import_fbx)
rep.set("expected_bone_count", expected_bones)

# --------------------------------------------------------------- import it
# EAL.delete_directory alone is not enough: it reports "Could not remove the
# directory but its contained assets have been removed" and yet leaves the
# Skeleton package on disk. The importer then *reuses* that Skeleton and keeps
# its old reference pose -- measured: a stale Skeleton from an earlier run held
# a mid-animation reference pose (hips 80.5 / head 130.0) through two later
# imports of a corrected proxy. Delete asset by asset and assert the result.
def purge_package(pkg, passes=3):
    # Several passes because the assets reference each other: the Skeleton keeps
    # a PreviewSkeletalMesh pointer at the mesh, so deleting the mesh first
    # fails and only succeeds once the Skeleton is gone.
    if not EAL.does_directory_exist(pkg):
        return {"existed": False, "deleted": [], "survivors": [], "passes": 0}
    deleted, survivors, used = [], [], 0
    for attempt in range(passes):
        used = attempt + 1
        survivors = []
        for p in [str(x) for x in EAL.list_assets(pkg, True, False)]:
            base = p.split(".")[0]
            try:
                obj = EAL.load_asset(base)
                if obj is not None:
                    EAL.delete_loaded_asset(obj)
                if EAL.does_asset_exist(base):
                    EAL.delete_asset(base)
            except Exception as e:  # noqa: BLE001
                rep.log("delete %s raised: %s" % (base, e))
            if EAL.does_asset_exist(base):
                survivors.append(base)
            elif base not in deleted:
                deleted.append(base)
        if not survivors:
            break
    EAL.delete_directory(pkg)
    return {"existed": True, "deleted": deleted, "survivors": survivors, "passes": used}


# Drop this batch's rigs and retargeter first: they hold hard references to the
# source mesh, which would otherwise keep it alive through the purge. Stage 3
# recreates all three from scratch anyway.
dropped = []
for path in (cfg.RTG_ASSET, cfg.IK_SOURCE_ASSET, cfg.IK_TARGET_ASSET):
    if EAL.does_asset_exist(path):
        try:
            EAL.delete_asset(path)
            dropped.append(path)
        except Exception as e:  # noqa: BLE001
            rep.log("could not delete %s: %s" % (path, e))
rep.set("dropped_dependents", dropped)

purged = purge_package(cfg.SOURCE_PKG)
rep.set("purged_source_package", purged)
rep.step("source package emptied before import", not purged["survivors"],
         purged["survivors"] or "deleted %d" % len(purged["deleted"]))

asset_name = cfg.SOURCE_MESH_ASSET.rsplit("/", 1)[1]

task = unreal.AssetImportTask()
task.set_editor_property("filename", import_fbx)
task.set_editor_property("destination_path", cfg.SOURCE_PKG)
task.set_editor_property("destination_name", asset_name)
task.set_editor_property("automated", True)
task.set_editor_property("replace_existing", True)
task.set_editor_property("save", True)

ui = unreal.FbxImportUI()
ui.set_editor_property("import_mesh", True)
ui.set_editor_property("import_as_skeletal", True)
ui.set_editor_property("import_animations", False)
ui.set_editor_property("import_materials", False)
ui.set_editor_property("import_textures", False)
ui.set_editor_property("create_physics_asset", False)
ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_SKELETAL_MESH)
sk_data = ui.get_editor_property("skeletal_mesh_import_data")
sk_data.set_editor_property("import_morph_targets", False)
# The file we import is authoritative for this batch's skeleton, so if a
# Skeleton asset does survive the purge above its reference pose gets corrected
# rather than silently kept.
sk_data.set_editor_property("update_skeleton_reference_pose", True)
# Both source shapes carry an explicit BindPose (the proxy writes one; Mixamo
# ships one), so the reference pose comes from that rather than from frame 0.
sk_data.set_editor_property("use_t0_as_ref_pose", False)
sk_data.set_editor_property("convert_scene", True)      # Y-up sources included
sk_data.set_editor_property("force_front_x_axis", False)
sk_data.set_editor_property("convert_scene_unit", False)
task.set_editor_property("options", ui)

try:
    TOOLS.import_asset_tasks([task])
    imported = [str(p) for p in (task.get_editor_property("imported_object_paths") or [])]
except Exception as e:  # noqa: BLE001
    rep.fail("import raised", e)
    imported = []

rep.set("imported_object_paths", imported)
rep.step("source mesh import produced assets", bool(imported), imported)

# ------------------------------------------------------------------ verify
mesh_info = ue_skel.describe_asset(cfg.SOURCE_MESH_ASSET)
rep.step("source SkeletalMesh exists",
         bool(mesh_info) and mesh_info["class"] == "SkeletalMesh", mesh_info)

if not mesh_info:
    rep.log("assets present under %s: %s" % (cfg.SOURCE_PKG, EAL.list_assets(cfg.SOURCE_PKG, False, False)))
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

mesh = EAL.load_asset(cfg.SOURCE_MESH_ASSET)
skel = ue_skel.skeleton_of(mesh)
names = ue_skel.bone_names(skel)
name_set = set(names)
# UE drops the FBX namespace on import (`mixamorig:Hips` -> `Hips`), so every
# FBX-vs-skeleton name comparison below goes through strip_namespace.
clean = {strip_namespace(n): n for n in names}

rep.set("source_skeleton_asset", skel.get_path_name() if skel else None)
rep.set("source_bone_count", len(names))
rep.set("source_bone_names", names)
rep.set("source_root_bone", names[0] if names else None)

# the expected count and root come from the source FBX itself, not a constant
rep.step("bone count == source (%d)" % expected_bones,
         len(names) == expected_bones, len(names))
rep.step("root bone == '%s' (namespace optional)" % profile.root_bone,
         bool(names) and strip_namespace(names[0]) == profile.clean_root_bone,
         names[0] if names else None)

# Every bone in the FBX must have survived the import.
missing = [b for b in profile.clean_bone_names if b not in clean]
rep.step("every source bone imported", not missing, missing[:8] or "all %d" % len(names))

# The target is always the UE5 mannequin, so a source carrying UE5-only bones
# means an already-retargeted file was fed back in as input.
already = [b for b in ("spine_04", "spine_05", "neck_02", "upperarm_twist_02_l")
           if b in name_set]
rep.step("source is not already on the target skeleton", not already, already)

# -------------------------------------------------- reference pose sanity
# Named against the auto-characterizer's own template so this works for any
# recognised source: the pelvis/head/feet of whatever flavour was detected.
LANDMARKS = {
    "UE4": ("pelvis", "head", "foot_l", "foot_r"),
    "UE5": ("pelvis", "head", "foot_l", "foot_r"),
    "Mixamo": ("Hips", "Head", "LeftFoot", "RightFoot"),
}
wanted = LANDMARKS.get(profile.flavour) or ()
landmarks = [clean.get(strip_namespace(b)) for b in wanted]
rep.set("landmarks", landmarks)

if wanted and all(landmarks):
    pose = unreal.AnimPoseExtensions.get_reference_pose(skel)
    gp = lambda b: unreal.AnimPoseExtensions.get_bone_pose(
        pose, b, unreal.AnimPoseSpaces.WORLD).translation
    try:
        pelvis, head, foot_l, foot_r = (gp(b) for b in landmarks)
        height = head.z - foot_l.z
        rep.set("ref_pose", {"pelvis_z": round(pelvis.z, 2), "head_z": round(head.z, 2),
                             "foot_l_z": round(foot_l.z, 2), "height_cm": round(height, 1),
                             "foot_lr_diff": round(abs(foot_l.z - foot_r.z), 3)})
        rep.step("ref pose upright", head.z > pelvis.z > foot_l.z,
                 "head %.1f > pelvis %.1f > foot %.1f" % (head.z, pelvis.z, foot_l.z))
        rep.step("ref pose symmetric", abs(foot_l.z - foot_r.z) < 5.0,
                 abs(foot_l.z - foot_r.z))
        # A human-scaled skeleton in centimetres. Wider than the old 140-165
        # window because the source character is no longer fixed.
        rep.step("ref pose height 120-220cm", 120.0 < height < 220.0, round(height, 1))
    except Exception as e:  # noqa: BLE001
        rep.fail("ref pose evaluation failed", e)
else:
    rep.step("reference pose landmarks resolved", False,
             "flavour=%s wanted=%s resolved=%s" % (profile.flavour, wanted, landmarks))

# SystemExit inside a UE python commandlet produces a crash callstack;
# the JSON report is the pass/fail signal instead.
rep.finish()
