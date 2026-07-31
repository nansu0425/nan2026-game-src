"""Skin an unrigged mesh onto the project's standard skeleton, headless.

Why this exists
---------------
Generative 3D tools produce geometry, and the rig they optionally produce is
their own -- it is not the UE mannequin. Under rule 9 the project's clips are
Generic and bind to transform paths, so a mesh on a foreign skeleton cannot play
any of them. The mesh is therefore the only part worth keeping, and the rigging
step has to be a deterministic transfer onto the standard skeleton.

UE 5.8 ships that transfer and exposes it to script:

    GeometryScript_BoneWeights.transfer_bone_weights_from_mesh(...)
        ETransferBoneWeightsMethod.INPAINT_WEIGHTS

`InpaintWeights` copies weights where the target surface is close enough to the
source and *solves* smooth weights everywhere else, rather than leaving holes.
`LayeredMeshSupport` retries with a flipped normal when the closest point fails
the normal test, which is the garment-over-body case -- the shape this project
would hit if class variants are built as armour laid over a shared body.

With `OutputTargetMeshBones.SOURCE_BONES` the transfer also copies the source's
bone attributes onto the target, so no separate skeleton-copy step is needed.

Chain
-----
    mannequin SkeletalMesh -> DynamicMesh   (donor: geometry + weights + bones)
    candidate StaticMesh   -> DynamicMesh   (unrigged geometry)
    transfer_bone_weights_from_mesh(donor -> candidate)
    DynamicMesh -> SkeletalMesh asset

Run
---
    UnrealEditor-Cmd.exe <uproject> -run=pythonscript -script="skin_transfer.py"
        -unattended -nosplash -AllowCommandletRendering -stdout

The candidate defaults to the Dark Knight body, imported as a *StaticMesh* so it
arrives unrigged exactly as a generated mesh would. That choice is deliberate:
the same body already ships with professional skin weights, so the transfer has
a ground truth to be compared against rather than only being eyeballed.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

EAL = unreal.EditorAssetLibrary
TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
GS_ASSET = unreal.GeometryScript_AssetUtils
GS_WEIGHTS = unreal.GeometryScript_BoneWeights
GS_NEW = unreal.GeometryScript_NewAssetUtils

rep = Report("skin_transfer")

PKG = "/Game/Retarget/SkinTransfer"
DONOR_ASSET = "%s/SKM_Donor_Mannequin" % PKG
CANDIDATE_ASSET = "%s/SM_Candidate" % PKG
OUTPUT_ASSET = "%s/SKM_Candidate_Skinned" % PKG

DONOR_FBX = cfg.TARGET_MESH_FBX()
CANDIDATE_FBX = cfg.repo_root("Assets", "Dark_Knight", "Meshes", "Male", "SKM_DKM_Full.fbx")


def purge(pkg, passes=3):
    if not EAL.does_directory_exist(pkg):
        return
    for _ in range(passes):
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
        if not survivors:
            break
    EAL.delete_directory(pkg)


def import_fbx(path, dest_pkg, dest_name, as_skeletal):
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", path)
    task.set_editor_property("destination_path", dest_pkg)
    task.set_editor_property("destination_name", dest_name)
    task.set_editor_property("automated", True)
    task.set_editor_property("replace_existing", True)
    task.set_editor_property("save", True)

    ui = unreal.FbxImportUI()
    ui.set_editor_property("import_mesh", True)
    ui.set_editor_property("import_as_skeletal", as_skeletal)
    ui.set_editor_property("import_animations", False)
    ui.set_editor_property("import_materials", False)
    ui.set_editor_property("import_textures", False)
    ui.set_editor_property("create_physics_asset", False)
    ui.set_editor_property(
        "mesh_type_to_import",
        unreal.FBXImportType.FBXIT_SKELETAL_MESH if as_skeletal
        else unreal.FBXImportType.FBXIT_STATIC_MESH)

    if as_skeletal:
        d = ui.get_editor_property("skeletal_mesh_import_data")
        d.set_editor_property("import_morph_targets", False)
        d.set_editor_property("update_skeleton_reference_pose", True)
        d.set_editor_property("use_t0_as_ref_pose", False)
    else:
        d = ui.get_editor_property("static_mesh_import_data")
        # One shell, like a generated mesh. The Dark Knight FBX is 14 modular
        # pieces; combining them is what makes it a fair stand-in.
        d.set_editor_property("combine_meshes", True)
    d.set_editor_property("convert_scene", True)
    d.set_editor_property("force_front_x_axis", False)
    d.set_editor_property("convert_scene_unit", False)
    task.set_editor_property("options", ui)

    TOOLS.import_asset_tasks([task])
    return [str(p) for p in (task.get_editor_property("imported_object_paths") or [])]


# ------------------------------------------------------------------- inputs
rep.step("donor fbx found", os.path.isfile(DONOR_FBX), DONOR_FBX)
rep.step("candidate fbx found", os.path.isfile(CANDIDATE_FBX), CANDIDATE_FBX)
if not (os.path.isfile(DONOR_FBX) and os.path.isfile(CANDIDATE_FBX)):
    rep.finish()
    raise RuntimeError("%s: aborted, see report" % rep.name)

purge(PKG)

rep.set("donor_imported", import_fbx(DONOR_FBX, PKG, DONOR_ASSET.rsplit("/", 1)[1], True))
rep.set("candidate_imported",
        import_fbx(CANDIDATE_FBX, PKG, CANDIDATE_ASSET.rsplit("/", 1)[1], False))

donor = EAL.load_asset(DONOR_ASSET)
candidate = EAL.load_asset(CANDIDATE_ASSET)
rep.step("donor SkeletalMesh loaded", isinstance(donor, unreal.SkeletalMesh), str(donor))
rep.step("candidate StaticMesh loaded", isinstance(candidate, unreal.StaticMesh), str(candidate))
if donor is None or candidate is None:
    rep.finish()
    raise RuntimeError("%s: aborted, see report" % rep.name)

donor_bones = ue_skel.bone_names(ue_skel.skeleton_of(donor))
rep.set("donor_bone_count", len(donor_bones))
rep.step("donor carries the standard skeleton (89 bones)", len(donor_bones) == 89,
         len(donor_bones))

# -------------------------------------------------------------- to dynamic
donor_dm = unreal.DynamicMesh()
cand_dm = unreal.DynamicMesh()
read_opts = unreal.GeometryScriptCopyMeshFromAssetOptions()
lod0 = unreal.GeometryScriptMeshReadLOD()

SUCCESS = unreal.GeometryScriptOutcomePins.SUCCESS

donor_dm, donor_ok = GS_ASSET.copy_mesh_from_skeletal_mesh(donor, donor_dm, read_opts, lod0)
rep.step("donor -> DynamicMesh", donor_ok == SUCCESS,
         "%s, %d verts" % (donor_ok, donor_dm.get_vertex_count()))

cand_dm, cand_ok = GS_ASSET.copy_mesh_from_static_mesh(candidate, cand_dm, read_opts, lod0)
cand_verts_before = cand_dm.get_vertex_count()
rep.step("candidate -> DynamicMesh", cand_ok == SUCCESS,
         "%s, %d verts" % (cand_ok, cand_verts_before))

# --------------------------------------------------------------- transfer
opts = unreal.GeometryScriptTransferBoneWeightsOptions()
opts.set_editor_property("transfer_method",
                         unreal.TransferBoneWeightsMethod.INPAINT_WEIGHTS)
opts.set_editor_property("output_target_mesh_bones",
                         unreal.OutputTargetMeshBones.SOURCE_BONES)
# 30 degrees is the value the engine's own comment calls "works well in practice".
opts.set_editor_property("normal_threshold", 30.0)
opts.set_editor_property("radius_percentage", 0.05)
opts.set_editor_property("layered_mesh_support", True)
opts.set_editor_property("num_smoothing_iterations", 2)
opts.set_editor_property("smoothing_strength", 0.25)
rep.set("transfer_options", {
    "method": "InpaintWeights", "normal_threshold_deg": 30.0,
    "radius_percentage": 0.05, "layered_mesh_support": True,
    "smoothing": [2, 0.25]})

cand_dm = GS_WEIGHTS.transfer_bone_weights_from_mesh(donor_dm, cand_dm, opts)
rep.step("transfer_bone_weights_from_mesh returned a mesh", cand_dm is not None, str(cand_dm))

cand_verts_after = cand_dm.get_vertex_count() if cand_dm else 0
rep.step("transfer preserved the geometry", cand_verts_after == cand_verts_before,
         "%d -> %d verts" % (cand_verts_before, cand_verts_after))

# ------------------------------------------------------------ to skeletal
# Create the asset outright rather than duplicating the donor and overwriting
# it. CopyMeshToSkeletalMesh needs an existing USkeletalMesh, and the obvious way
# to get one -- EditorAssetLibrary.duplicate_asset -- returned None here, leaving
# nothing to write into. CreateNewSkeletalMeshAssetFromMesh takes the Skeleton
# directly, which is the thing that actually matters: the output binds to the
# donor's Skeleton, so it is on the project standard by construction.
donor_skeleton = ue_skel.skeleton_of(donor)
rep.step("donor Skeleton resolved", donor_skeleton is not None, str(donor_skeleton))

result = None
if cand_dm is not None and donor_skeleton is not None:
    new_opts = unreal.GeometryScriptCreateNewSkeletalMeshAssetOptions()
    new_opts.set_editor_property("enable_recompute_normals", False)
    new_opts.set_editor_property("enable_recompute_tangents", False)
    out, write_ok = GS_NEW.create_new_skeletal_mesh_asset_from_mesh(
        cand_dm, donor_skeleton, OUTPUT_ASSET, new_opts)
    rep.step("DynamicMesh -> new SkeletalMesh asset", write_ok == SUCCESS,
             "%s -> %s" % (write_ok, out))

    EAL.save_asset(OUTPUT_ASSET)
    result = EAL.load_asset(OUTPUT_ASSET)

if result is not None:
    out_bones = ue_skel.bone_names(ue_skel.skeleton_of(result))
    rep.set("output_bone_count", len(out_bones))
    rep.set("output_root_bone", out_bones[0] if out_bones else None)
    rep.step("output sits on the standard skeleton (89 bones)", len(out_bones) == 89,
             len(out_bones))
    rep.step("output roots at 'root'", bool(out_bones) and out_bones[0] == "root",
             out_bones[0] if out_bones else None)

rep.finish()
