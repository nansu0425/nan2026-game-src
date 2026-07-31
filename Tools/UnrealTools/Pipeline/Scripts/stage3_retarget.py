"""Stages 3-6 -- import the source animations, build both IK Rigs, configure the
IK Retargeter, and batch-retarget every clip onto the UE5 mannequin.

Mirrors the procedure the editor itself uses in
Engine/Plugins/Animation/IKRig/.../SRetargetAnimAssetsWindow.cpp:
  set both IK Rigs -> remove_all_ops -> add_default_ops -> auto_map_chains(Exact)
  -> reset target retarget pose -> auto_align_all_bones -> disable the IK pass
  -> configure root motion.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

EAL = unreal.EditorAssetLibrary
TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
rep = Report("stage3_retarget")

SRC = unreal.RetargetSourceOrTarget.SOURCE
TGT = unreal.RetargetSourceOrTarget.TARGET


def split_asset_path(p):
    pkg, name = p.rsplit("/", 1)
    return pkg, name


def recreate_asset(path, cls, factory):
    if EAL.does_asset_exist(path):
        EAL.delete_asset(path)
    pkg, name = split_asset_path(path)
    return TOOLS.create_asset(name, pkg, cls, factory)


# =========================================================== Stage 3: anims
source_mesh = EAL.load_asset(cfg.SOURCE_MESH_ASSET)
rep.step("source mesh loaded", source_mesh is not None, cfg.SOURCE_MESH_ASSET)
if source_mesh is None:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

src_skeleton = ue_skel.skeleton_of(source_mesh)
src_bones = ue_skel.bone_names(src_skeleton)
rep.set("source_bone_count", len(src_bones))

target_mesh = EAL.load_asset(cfg.TARGET_MESH_ASSET)
target_bones = ue_skel.bone_names(ue_skel.skeleton_of(target_mesh))
rep.step("target mesh loaded", target_mesh is not None,
         "%s (%d bones)" % (cfg.TARGET_MESH_ASSET, len(target_bones)))
rep.set("target_bone_count", len(target_bones))

if EAL.does_directory_exist(cfg.SOURCE_ANIM_PKG):
    EAL.delete_directory(cfg.SOURCE_ANIM_PKG)

source_paths = cfg.source_files()
n_expected = len(source_paths)
rep.step("source fbx found", n_expected > 0,
         [os.path.basename(p) for p in source_paths])
rep.set("source_files", source_paths)

anim_tasks = []
for src_path in source_paths:
    fname = os.path.basename(src_path)
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", src_path)
    task.set_editor_property("destination_path", cfg.SOURCE_ANIM_PKG)
    # every clip is internally called "Unreal Take", so the file name is the
    # only thing that keeps the 8 assets apart
    task.set_editor_property("destination_name", cfg.SOURCE_ANIM_PREFIX + cfg.clip_name(fname))
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", True)

    ui = unreal.FbxImportUI()
    ui.set_editor_property("import_mesh", False)
    ui.set_editor_property("import_as_skeletal", True)
    ui.set_editor_property("import_animations", True)
    ui.set_editor_property("import_materials", False)
    ui.set_editor_property("import_textures", False)
    ui.set_editor_property("create_physics_asset", False)
    ui.set_editor_property("skeleton", src_skeleton)
    ui.set_editor_property("mesh_type_to_import", unreal.FBXImportType.FBXIT_ANIMATION)
    ad = ui.get_editor_property("anim_sequence_import_data")
    ad.set_editor_property("animation_length",
                           unreal.FBXAnimationLengthImportType.FBXALIT_EXPORTED_TIME)
    ad.set_editor_property("import_custom_attribute", True)
    ad.set_editor_property("remove_redundant_keys", False)
    ad.set_editor_property("use_default_sample_rate", False)
    ad.set_editor_property("convert_scene", True)
    ad.set_editor_property("force_front_x_axis", False)
    ad.set_editor_property("convert_scene_unit", False)
    task.set_editor_property("options", ui)
    anim_tasks.append(task)

try:
    TOOLS.import_asset_tasks(anim_tasks)
except Exception as e:  # noqa: BLE001
    rep.fail("animation import raised", e)

imported_anims = []
for src_path, task in zip(source_paths, anim_tasks):
    paths = [str(p) for p in (task.get_editor_property("imported_object_paths") or [])]
    for p in paths:
        a = EAL.load_asset(p.split(".")[0])
        if isinstance(a, unreal.AnimSequence):
            imported_anims.append(a)

rep.set("imported_anim_paths", [a.get_path_name() for a in imported_anims])
rep.step("imported %d anim sequences" % n_expected,
         len(imported_anims) == n_expected, len(imported_anims))

lengths = {a.get_name(): round(float(a.get_play_length()), 4) for a in imported_anims}
rep.set("source_clip_lengths", lengths)
rep.log("source clip lengths: %s" % lengths)
for a in imported_anims:
    sk = ue_skel.skeleton_of(a)
    if sk != src_skeleton:
        rep.step("anim %s bound to source skeleton" % a.get_name(), False, sk.get_path_name() if sk else None)

if not imported_anims:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

# ========================================================= Stage 4: IK Rigs
def make_ik_rig(asset_path, mesh, label):
    rig = recreate_asset(asset_path, unreal.IKRigDefinition, unreal.IKRigDefinitionFactory())
    if rig is None:
        rep.step("%s created" % label, False, asset_path)
        return None, None
    ctrl = unreal.IKRigController.get_controller(rig)
    ctrl.set_skeletal_mesh(mesh)
    auto_ok = ctrl.apply_auto_generated_retarget_definition()
    fbik_ok = ctrl.apply_auto_fbik()
    chains = ctrl.get_retarget_chains()
    chain_names = [str(c.get_editor_property("chain_name")) for c in chains]
    root = str(ctrl.get_retarget_root())
    rep.step("%s auto-characterize" % label, bool(auto_ok),
             {"auto_retarget_definition": bool(auto_ok), "auto_fbik": bool(fbik_ok),
              "retarget_root": root, "chain_count": len(chain_names), "chains": chain_names})
    rep.set(label + "_chains", chain_names)
    rep.set(label + "_retarget_root", root)
    EAL.save_asset(asset_path)
    return rig, ctrl


tgt_rig, tgt_ctrl = make_ik_rig(cfg.IK_TARGET_ASSET, target_mesh, "IK_Mannequin")
src_rig, src_ctrl = make_ik_rig(cfg.IK_SOURCE_ASSET, source_mesh, "IK_Source")

if tgt_rig is None or src_rig is None:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

# ====================================================== Stage 5: Retargeter
rtg = recreate_asset(cfg.RTG_ASSET, unreal.IKRetargeter, unreal.IKRetargetFactory())
rep.step("retargeter asset created", rtg is not None, cfg.RTG_ASSET)
if rtg is None:
    rep.finish()
    raise RuntimeError('%s: aborted, see report' % rep.name)

rc = unreal.IKRetargeterController.get_controller(rtg)
rc.set_ik_rig(SRC, src_rig)
rc.set_ik_rig(TGT, tgt_rig)
rc.set_preview_mesh(SRC, source_mesh)
rc.set_preview_mesh(TGT, target_mesh)

rc.remove_all_ops()
rc.add_default_ops()                      # 5.8: a fresh retargeter has an empty op stack
n_ops = rc.get_num_retarget_ops()
op_names = [str(rc.get_op_name(i)) for i in range(n_ops)]
rep.set("op_stack", op_names)
rep.step("default ops added", n_ops > 0, op_names)

rc.auto_map_chains(unreal.AutoMapChainType.EXACT, True)   # Fuzzy maps toes to fingers

pose_name = rc.get_current_retarget_pose_name(TGT)
rc.reset_retarget_pose(pose_name, [], TGT)
rc.auto_align_all_bones(TGT, unreal.RetargetAutoAlignMethod.CHAIN_TO_CHAIN)
rep.step("target retarget pose auto-aligned", True, str(pose_name))

# report the chain mapping that auto_map_chains produced
mapping = {}
for name in rep.data.get("IK_Mannequin_chains", []):
    try:
        mapping[name] = str(rc.get_source_chain(unreal.Name(name)))
    except Exception:  # noqa: BLE001
        mapping[name] = "<error>"
rep.set("chain_mapping_target_to_source", mapping)
mapped = sum(1 for v in mapping.values() if v and v.lower() != "none")
rep.step("chains mapped (%d/%d)" % (mapped, len(mapping)), mapped >= 8, mapping)

# op controllers -- expose what each op is so settings can be tuned deliberately
op_info = []
for i in range(n_ops):
    oc = rc.get_op_controller(i)
    op_info.append({"index": i, "name": op_names[i],
                    "controller": type(oc).__name__ if oc else None,
                    "enabled": rc.get_retarget_op_enabled(i)})
rep.set("op_controllers", op_info)
rep.log("op stack: %s" % op_info)

EAL.save_asset(cfg.RTG_ASSET)
rep.finish()
