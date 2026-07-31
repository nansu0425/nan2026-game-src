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

Pass a different mesh with `skin.ps1 -Candidate <fbx>` (env: NAN2026_SKIN_CANDIDATE).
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
# Fixed by default so the existing path and anything referencing it keep working;
# -OutputName gives each candidate its own asset when several must coexist.
OUTPUT_NAME = os.environ.get("NAN2026_SKIN_OUTPUT", "").strip() or "SKM_Candidate_Skinned"
OUTPUT_ASSET = "%s/%s" % (PKG, OUTPUT_NAME)

DONOR_FBX = cfg.TARGET_MESH_FBX()

# skin.ps1 -Candidate passes the mesh through the environment; -run=pythonscript
# leaves no argument slot of our own. Falling back to the Dark Knight keeps the
# default run identical to what skin_weight_compare.py scores against.
DEFAULT_CANDIDATE_FBX = cfg.repo_root("Assets", "Dark_Knight", "Meshes", "Male", "SKM_DKM_Full.fbx")
CANDIDATE_FBX = os.environ.get("NAN2026_SKIN_CANDIDATE", "").strip().strip('"') or DEFAULT_CANDIDATE_FBX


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
# Which mesh was skinned belongs in the report: with -Candidate the run is no
# longer self-evident from the stage name alone.
rep.set("candidate_fbx", CANDIDATE_FBX)
rep.set("candidate_source",
        "default" if CANDIDATE_FBX == DEFAULT_CANDIDATE_FBX else "NAN2026_SKIN_CANDIDATE")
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
def make_opts(radius, normal):
    o = unreal.GeometryScriptTransferBoneWeightsOptions()
    o.set_editor_property("transfer_method",
                          unreal.TransferBoneWeightsMethod.INPAINT_WEIGHTS)
    o.set_editor_property("output_target_mesh_bones",
                          unreal.OutputTargetMeshBones.SOURCE_BONES)
    o.set_editor_property("normal_threshold", normal)
    o.set_editor_property("radius_percentage", radius)
    o.set_editor_property("layered_mesh_support", True)
    o.set_editor_property("num_smoothing_iterations", SMOOTH_ITERS)
    o.set_editor_property("smoothing_strength", SMOOTH_STRENGTH)
    return o


def unweighted_count(dm):
    """Vertices carrying no non-zero weight. A hole here collapses to the origin
    the moment the mesh is posed, so it is the one result that must be zero."""
    n = 0
    for vid in range(dm.get_vertex_count()):
        _, bw, valid = GS_WEIGHTS.get_vertex_bone_weights(dm, vid)
        if not valid or not any(w.weight > 1e-6 for w in bw):
            n += 1
    return n


# 30 degrees is what the engine's own comment calls "works well in practice", and
# it is right when the candidate shares the donor's body shape -- that is the case
# skin_weight_compare.py scores, and it keeps its own CONFIGS, so nothing here
# changes that measurement. A generated mesh does not share the donor's shape, and
# there the same 30 degrees starves most of the surface. Measured on the monk body:
#
#   normal   30    45    60    75    90    120    -1
#   holes  15526 10516  6598  3277     1     0     0
#
# Coverage is decided by the normal threshold; the radius saturates almost at once
# (16,015 -> 15,526, then flat). 120 is the default because it is the first value
# that leaves no holes, and radius 0.10 because it is the smallest measured value
# that holds at 120 (r0.05 n120 left 2,241). The pair also reproduces the adopted
# monk asset without flags, which is what makes a v1/v2 comparison mean anything.
NORMAL_DEG = float(os.environ.get("NAN2026_SKIN_NORMAL") or 120.0)
RADIUS_PCT = float(os.environ.get("NAN2026_SKIN_RADIUS") or 0.10)
AUTO_RELAX = not os.environ.get("NAN2026_SKIN_NO_AUTORELAX")
# Smoothing blends each vertex's weights toward its neighbours'. It is NOT the knob
# for tearing, despite looking like it: 2/0.25 and 12/0.65 produced byte-different
# FBXs with identical deformation (edge stretch p99 1.62, max 64.57, 116 edges over
# 3x, both times). Garment hems that stand off a joint are geometry, not weights.
SMOOTH_ITERS = int(os.environ.get("NAN2026_SKIN_SMOOTH_ITERS") or 2)
SMOOTH_STRENGTH = float(os.environ.get("NAN2026_SKIN_SMOOTH_STRENGTH") or 0.25)

# Relaxation ladder, tried in order until nothing is left unweighted. The unbounded
# rung is last and separate: with no radius limit a vertex can match a surface on
# the far side of the body, and it did -- ankle-height vertices came back dominated
# by spine_04. Relaxing the normal threshold first reaches full coverage without
# that. The radius never shrinks below what the caller asked for.
RELAX_NORMALS = [90.0, 120.0]
RADIUS_FLOOR = 0.10

attempts = [(RADIUS_PCT, NORMAL_DEG)]
if AUTO_RELAX:
    relax_radius = -1.0 if RADIUS_PCT < 0 else max(RADIUS_PCT, RADIUS_FLOOR)
    # Widen to the floor before touching the normal test: r0.05/n120 leaves 2,241
    # holes and r0.10/n120 leaves none, so a caller who only tightened the radius
    # must not be dropped straight to the unbounded rung.
    if relax_radius > RADIUS_PCT >= 0:
        attempts.append((relax_radius, NORMAL_DEG))
    for n in RELAX_NORMALS:
        if NORMAL_DEG >= 0 and n > NORMAL_DEG:
            attempts.append((relax_radius, n))
    if attempts[-1] != (-1.0, -1.0):
        attempts.append((-1.0, -1.0))

tried = []
cand_verts_after = 0
cand_tris_after = 0
for radius, normal in attempts:
    # Each attempt needs a pristine copy: the transfer writes into the mesh.
    cand_dm = unreal.DynamicMesh()
    cand_dm, _ = GS_ASSET.copy_mesh_from_static_mesh(candidate, cand_dm, read_opts, lod0)
    cand_dm = GS_WEIGHTS.transfer_bone_weights_from_mesh(donor_dm, cand_dm, make_opts(radius, normal))
    if cand_dm is None:
        tried.append({"radius": radius, "normal": normal, "error": "transfer returned None"})
        continue
    cand_verts_after = cand_dm.get_vertex_count()
    cand_tris_after = cand_dm.get_triangle_count()
    holes = unweighted_count(cand_dm)
    tried.append({"radius": radius, "normal": normal,
                  "vertices": cand_verts_after, "unweighted": holes,
                  "coverage_pct": round(100.0 * (cand_verts_after - holes) / max(1, cand_verts_after), 2)})
    if holes == 0:
        break

rep.set("transfer_attempts", tried)
used = tried[-1] if tried else {}
rep.set("transfer_options", {
    "method": "InpaintWeights",
    "normal_threshold_deg": used.get("normal"), "radius_percentage": used.get("radius"),
    "layered_mesh_support": True, "smoothing": [SMOOTH_ITERS, SMOOTH_STRENGTH],
    "auto_relaxed": len(tried) > 1,
    # Worth reading before trusting the weights: this rung searches the whole mesh.
    "unbounded_fallback": used.get("radius") == -1.0 and used.get("normal") == -1.0})

rep.step("transfer_bone_weights_from_mesh returned a mesh", cand_dm is not None, str(cand_dm))
rep.step("transfer preserved the geometry", cand_verts_after == cand_verts_before,
         "%d -> %d verts" % (cand_verts_before, cand_verts_after))
rep.step("no vertex left unweighted", used.get("unweighted") == 0,
         "%s unweighted at radius=%s normal=%s" %
         (used.get("unweighted"), used.get("radius"), used.get("normal")))
if used.get("unweighted") != 0:
    rep.finish()
    raise RuntimeError("%s: vertices left unweighted, see report" % rep.name)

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

# ----------------------------------------------------------------- export
# Unity cannot read a .uasset, so the skinned mesh has to leave as FBX. Every
# option is set explicitly rather than left to the engine default: the defaults
# move between engine versions and a wrong axis or unit does not raise -- it just
# produces a character lying on its side or 100x too big (ASSET_PIPELINE rule 17).
EXPORT_FBX = os.environ.get("NAN2026_SKIN_EXPORT", "").strip().strip('"')

if EXPORT_FBX and result is not None:
    d = os.path.dirname(EXPORT_FBX)
    if d and not os.path.isdir(d):
        os.makedirs(d)

    applied = {}

    def opt(o, name, value):
        try:
            o.set_editor_property(name, value)
            applied[name] = str(value)
        except Exception as e:
            applied[name] = "UNSUPPORTED (%s)" % e

    fbx_opts = unreal.FbxExportOption()
    opt(fbx_opts, "ascii", False)
    opt(fbx_opts, "level_of_detail", False)
    opt(fbx_opts, "collision", False)
    opt(fbx_opts, "vertex_color", True)
    opt(fbx_opts, "export_morph_targets", True)
    opt(fbx_opts, "export_preview_mesh", False)
    # Front axis and skeletal-motion baking are the two that silently change the
    # result's orientation; pin both to the values the donor was authored with.
    opt(fbx_opts, "force_front_x_axis", False)
    opt(fbx_opts, "map_skeletal_motion_to_root", False)

    task = unreal.AssetExportTask()
    task.set_editor_property("object", result)
    task.set_editor_property("filename", EXPORT_FBX)
    task.set_editor_property("automated", True)
    task.set_editor_property("prompt", False)
    task.set_editor_property("replace_identical", True)
    task.set_editor_property("options", fbx_opts)

    export_ok = unreal.Exporter.run_asset_export_task(task)
    rep.set("export_options", applied)
    rep.set("export_fbx", EXPORT_FBX)
    rep.step("exported FBX", bool(export_ok) and os.path.isfile(EXPORT_FBX),
             "%s -> %s" % (export_ok, EXPORT_FBX))

    # --- verify by reading it back. An export that "succeeded" but dropped the
    # skeleton or halved the mesh still writes a file, so the file existing is
    # not the check -- these numbers are.
    if os.path.isfile(EXPORT_FBX):
        import_fbx(EXPORT_FBX, PKG, "SKM_Export_Verify", True)
        back = EAL.load_asset("%s/SKM_Export_Verify" % PKG)
        rep.step("re-imported the exported FBX", back is not None, str(back))
        if back is not None:
            back_bones = ue_skel.bone_names(ue_skel.skeleton_of(back))
            rep.set("export_bone_count", len(back_bones))
            rep.step("export kept 89 bones", len(back_bones) == 89, len(back_bones))
            rep.step("export still roots at 'root'",
                     bool(back_bones) and back_bones[0] == "root",
                     back_bones[0] if back_bones else None)

            back_dm = unreal.DynamicMesh()
            back_dm, back_ok = GS_ASSET.copy_mesh_from_skeletal_mesh(
                back, back_dm, read_opts, lod0)
            back_verts = back_dm.get_vertex_count() if back_ok == SUCCESS else -1
            back_tris = back_dm.get_triangle_count() if back_ok == SUCCESS else -1
            # Triangles, not vertices: FBX splits a vertex wherever the UV or the
            # normal is discontinuous, so the vertex count legitimately grows on
            # export (measured: 25,656 -> 26,167, +2.0%, with tris unchanged).
            # Triangle count is what actually has to survive.
            rep.set("export_vertex_count", back_verts)
            rep.set("export_triangle_count", back_tris)
            rep.set("export_vertex_split", back_verts - cand_verts_after)
            rep.step("export preserved the triangle count",
                     back_tris == cand_tris_after,
                     "%d -> %d tris (verts %d -> %d, seam split)" %
                     (cand_tris_after, back_tris, cand_verts_after, back_verts))

            # Bounds catch the axis/unit class of failure, which the counts cannot.
            try:
                box = unreal.GeometryScript_MeshQueries.get_mesh_bounding_box(back_dm)
                mn, mx = box.min, box.max
                rep.set("export_bounds_cm", {
                    "min": [round(mn.x, 3), round(mn.y, 3), round(mn.z, 3)],
                    "max": [round(mx.x, 3), round(mx.y, 3), round(mx.z, 3)],
                    "size": [round(mx.x - mn.x, 3), round(mx.y - mn.y, 3), round(mx.z - mn.z, 3)]})
            except Exception as e:
                rep.set("export_bounds_cm", "unavailable: %s" % e)

rep.finish()
