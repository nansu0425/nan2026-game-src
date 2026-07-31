"""Stage 5b/6 -- finish configuring the retarget op stack, then batch-retarget
all source clips onto the UE5 mannequin.

Two op tweaks matter here, both copied from what the editor does itself:
  * "Run IK Rig" is switched off -- auto-generated IK is not reliable enough and
    the engine disables it in its own auto-retarget path.
  * "Root Motion" puts the travel on the mannequin's `root` bone. How it gets
    there depends on whether the source has a ground root of its own; see the
    comment on the op below.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("stage4_batch")

N_CLIPS = cfg.expected_clip_count()
rep.set("expected_clip_count", N_CLIPS)

profile = cfg.source_profile()
rep.set("source_profile", profile.as_dict() if profile else None)

SRC = unreal.RetargetSourceOrTarget.SOURCE
TGT = unreal.RetargetSourceOrTarget.TARGET

rtg = EAL.load_asset(cfg.RTG_ASSET)
source_mesh = EAL.load_asset(cfg.SOURCE_MESH_ASSET)
target_mesh = EAL.load_asset(cfg.TARGET_MESH_ASSET)
rep.step("assets loaded", all((rtg, source_mesh, target_mesh)),
         {"rtg": bool(rtg), "source_mesh": bool(source_mesh), "target": bool(target_mesh)})
if not all((rtg, source_mesh, target_mesh)):
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

rc = unreal.IKRetargeterController.get_controller(rtg)
n_ops = rc.get_num_retarget_ops()
op_names = [str(rc.get_op_name(i)) for i in range(n_ops)]
rep.set("op_stack", op_names)


def op_index(substr):
    for i, n in enumerate(op_names):
        if substr.lower() in n.lower():
            return i
    return -1


# let each op resolve its own bone references against the assigned IK Rigs
for i in range(n_ops):
    try:
        rc.run_op_initial_setup(i)
    except Exception as e:  # noqa: BLE001
        rep.log("run_op_initial_setup(%d) failed: %s" % (i, e))

# ------------------------------------------------------- disable IK pass
ik_idx = op_index("Run IK Rig")
if ik_idx >= 0:
    rc.set_retarget_op_enabled(ik_idx, False)
    rep.step("IK pass disabled", not rc.get_retarget_op_enabled(ik_idx), "op %d" % ik_idx)
else:
    rep.step("IK pass disabled", False, "op not found")

# ------------------------------------------------------- root motion op
# The op stays ENABLED on purpose. Turning it off does not give in-place
# animation: `root` stops moving but the Pelvis Motion op still reproduces the
# source's global pelvis motion, so the travel simply moves onto `pelvis` and
# no downstream root-curve stripper can remove it. Keep travel on `root`.
#
# How the motion gets onto `root` depends on the source skeleton:
#
#   ground root (UE4-style `root` at the feet)
#       CopyFromSourceRoot -- copies the source root curve and rescales it for
#       the height difference. CopyHeightFromSource is safe because that bone
#       sits on the ground.
#   no ground root (Mixamo: the root bone *is* the pelvis, at hip height)
#       GenerateFromTargetPelvis -- synthesises the root from the retargeted
#       pelvis, then SnapToGround puts it at Z=0. Copying the height from
#       `mixamorig:Hips` instead would leave `root` floating ~90cm up.
#
# Either way SourceRoot must name a bone that exists: RootMotionGeneratorOp
# Initialize() fails the whole op if it cannot resolve it, even in the
# GenerateFromTargetPelvis path where the value is then unused.
rm_idx = op_index("Root Motion")
rep.step("root motion op present", rm_idx >= 0, rm_idx)

if rm_idx >= 0:
    ctrl = rc.get_op_controller(rm_idx)
    s = ctrl.get_settings()

    def bone_ref(name):
        br = unreal.BoneReference()
        br.set_editor_property("bone_name", name)
        return br

    def snapshot(settings):
        return {
            "source_root": str(settings.get_editor_property("source_root").get_editor_property("bone_name")),
            "target_root": str(settings.get_editor_property("target_root").get_editor_property("bone_name")),
            "target_pelvis": str(settings.get_editor_property("target_pelvis").get_editor_property("bone_name")),
            "root_motion_source": str(settings.get_editor_property("root_motion_source")),
            "root_height_source": str(settings.get_editor_property("root_height_source")),
        }

    before = snapshot(s)
    rep.set("root_motion_before", before)
    rep.log("root motion op before: %s" % before)

    # the source root bone name as it exists on the imported skeleton
    src_bones = ue_skel.bone_names(ue_skel.skeleton_of(source_mesh))
    src_root = src_bones[0] if src_bones else "root"
    ground_root = bool(profile and profile.has_ground_root)
    rep.set("source_root_bone", src_root)
    rep.set("source_has_ground_root", ground_root)

    if ground_root:
        motion_source = unreal.RootMotionSource.COPY_FROM_SOURCE_ROOT
        height_source = unreal.RootMotionHeightSource.COPY_HEIGHT_FROM_SOURCE
    else:
        motion_source = unreal.RootMotionSource.GENERATE_FROM_TARGET_PELVIS
        height_source = unreal.RootMotionHeightSource.SNAP_TO_GROUND

    s.set_editor_property("source_root", bone_ref(src_root))
    s.set_editor_property("target_root", bone_ref("root"))
    s.set_editor_property("target_pelvis", bone_ref("pelvis"))
    s.set_editor_property("root_motion_source", motion_source)
    s.set_editor_property("root_height_source", height_source)
    s.set_editor_property("propagate_to_non_retargeted_children", True)
    if not ground_root:
        # Snap `root` straight to the pelvis rather than maintaining the
        # ref-pose offset, and keep it unrotated: Unity wants a clean upright
        # ground root. Maintaining the offset (the engine default) rotates the
        # ~97cm root->pelvis vector by the pelvis's own rotation, so a clip that
        # pitches the pelvis swings the root around -- measured on these roars:
        # root travelled 63-71cm against 33cm in the source, and the leftover
        # showed up as 72-75cm of travel on `pelvis` in the exported FBX.
        for prop, val in (("rotate_with_pelvis", False),
                          ("maintain_offset_from_pelvis", False)):
            try:
                s.set_editor_property(prop, val)
            except Exception as e:  # noqa: BLE001
                rep.log("could not set %s: %s" % (prop, e))
    ctrl.set_settings(s)

    after = snapshot(ctrl.get_settings())
    rep.set("root_motion_after", after)
    rep.step("root motion configured (%s)" % ("copy from source root" if ground_root
                                              else "generate from target pelvis"),
             after["source_root"] == src_root and after["target_root"] == "root"
             and after["root_motion_source"] == str(motion_source)
             and after["root_height_source"] == str(height_source), after)
    rep.step("source root bone resolves on the source skeleton",
             src_root in set(src_bones), src_root)

EAL.save_asset(cfg.RTG_ASSET)

# ================================================== Stage 6: batch retarget
src_anim_paths = [p for p in EAL.list_assets(cfg.SOURCE_ANIM_PKG, True, False)]
asset_datas, src_names = [], []
src_lengths = {}
for p in src_anim_paths:
    base = p.split(".")[0]
    a = EAL.load_asset(base)
    if isinstance(a, unreal.AnimSequence):
        asset_datas.append(EAL.find_asset_data(base))
        src_names.append(a.get_name())
        src_lengths[a.get_name()] = round(float(a.get_play_length()), 4)
src_names.sort()
rep.set("source_clip_lengths", src_lengths)
rep.step("source anims collected == %d" % N_CLIPS,
         len(asset_datas) == N_CLIPS, src_names)

if EAL.does_directory_exist(cfg.RETARGETED_PKG):
    EAL.delete_directory(cfg.RETARGETED_PKG)

inputs = unreal.IKRetargetBatchOperationInputs()
inputs.set_editor_property("assets_to_retarget", asset_datas)
inputs.set_editor_property("source_mesh", source_mesh)
inputs.set_editor_property("target_mesh", target_mesh)
inputs.set_editor_property("ik_retarget_asset", rtg)
inputs.set_editor_property("search", cfg.SOURCE_ANIM_PREFIX)
inputs.set_editor_property("replace", "")
inputs.set_editor_property("prefix", cfg.RETARGET_PREFIX)
inputs.set_editor_property("suffix", "")
inputs.set_editor_property("target_path", cfg.RETARGETED_PKG)
inputs.set_editor_property("use_source_path", False)
inputs.set_editor_property("include_referenced_assets", False)
inputs.set_editor_property("overwrite_existing_files", True)
inputs.set_editor_property("retain_additive_flags", True)

try:
    results = unreal.IKRetargetBatchOperation.run_batch_retarget(inputs)
    produced = [str(d.get_editor_property("package_name")) for d in (results or [])]
except Exception as e:  # noqa: BLE001
    rep.fail("run_batch_retarget raised", e)
    produced = []

rep.set("batch_results", produced)
rep.step("batch retarget produced %d assets" % N_CLIPS,
         len(produced) == N_CLIPS, produced)

# ------------------------------------------------------------------ verify
unreal.EditorAssetLibrary.save_directory(cfg.RETARGETED_PKG, False, True)

target_skeleton = ue_skel.skeleton_of(target_mesh)
retargeted = []
for p in EAL.list_assets(cfg.RETARGETED_PKG, True, False):
    a = EAL.load_asset(p.split(".")[0])
    if isinstance(a, unreal.AnimSequence):
        retargeted.append(a)

rep.step("retargeted anims on disk == %d" % N_CLIPS,
         len(retargeted) == N_CLIPS, len(retargeted))

info = {}
for a in retargeted:
    sk = ue_skel.skeleton_of(a)
    info[a.get_name()] = {
        "length": round(float(a.get_play_length()), 4),
        "skeleton": sk.get_name() if sk else None,
        "on_target_skeleton": sk == target_skeleton,
    }
rep.set("retargeted", info)
rep.log("retargeted clips: %s" % info)

rep.step("all retargeted clips bound to SK_Mannequin",
         bool(info) and all(v["on_target_skeleton"] for v in info.values()),
         [k for k, v in info.items() if not v["on_target_skeleton"]])

# Lengths must survive the retarget. Compared per clip against the *source*
# asset it came from -- measured at run time, not hard-coded, so any batch can
# go through this stage (the batch op renames A_Src_<clip> -> A_Manny_<clip>).
expected_len = {cfg.RETARGET_PREFIX + n[len(cfg.SOURCE_ANIM_PREFIX):]: v
                for n, v in src_lengths.items() if n.startswith(cfg.SOURCE_ANIM_PREFIX)}
got = {k: v["length"] for k, v in info.items()}
rep.set("length_histogram", got)
mismatched = {k: (got.get(k), expected_len[k]) for k in expected_len if got.get(k) != expected_len[k]}
rep.step("clip lengths preserved (%d clips, per-clip vs source)" % len(expected_len),
         bool(expected_len) and not mismatched and len(got) == len(expected_len),
         mismatched or got)

# SystemExit inside a UE python commandlet produces a crash callstack;
# the JSON report is the pass/fail signal instead.
rep.finish()
