"""Measure how close a transferred skinning is to a professional one.

skin_transfer.py proves the transfer *runs*. That is not the same as proving
the weights are any good, and the weights are the whole point: a skinning that
binds the right bones with the wrong falloff looks fine in bind pose and falls
apart the moment the character moves.

So this compares against ground truth. The Dark Knight body already ships with
hand-authored weights on the same 89-bone skeleton, so it can play both roles:

    truth mesh = Dark Knight SkeletalMesh -> DynamicMesh   (its own weights)
    test  mesh = Dark Knight SkeletalMesh -> DynamicMesh   (identical copy)
                 then the mannequin's weights transferred onto it

Both come from the same asset through the same call, so vertex i in one is
vertex i in the other and the comparison is exact. That is why the test mesh is
NOT the StaticMesh import used by skin_transfer.py -- combining the 14 modular
pieces welds 22k vertices down to 17.7k and destroys the correspondence.

Bone *indices* are not comparable: OutputTargetMeshBones.SOURCE_BONES replaces
the target's bone attributes with the donor's, so the test mesh is indexed by
the mannequin's bone order and the truth mesh by the Dark Knight's. Everything
below is therefore compared by bone NAME.

Reported
--------
dominant agreement   share of vertices whose heaviest bone is the same bone.
                     The headline number: it answers "is this vertex attached
                     to the right body part at all".
L1 distance          sum |w_truth - w_test| over bone names, per vertex. 0 is
                     identical, 2 is completely disjoint. Catches the case where
                     the dominant bone agrees but the falloff is wrong -- which
                     is exactly what makes joints collapse in motion.
worst regions        disagreement grouped by the truth mesh's dominant bone, so
                     the output names *where* it fails rather than just how much.

Run
---
    UnrealEditor-Cmd.exe <uproject> -run=pythonscript
        -script="skin_weight_compare.py" -unattended -nosplash -stdout
"""
import os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
TOOLS = unreal.AssetToolsHelpers.get_asset_tools()
GS_ASSET = unreal.GeometryScript_AssetUtils
GS_WEIGHTS = unreal.GeometryScript_BoneWeights
SUCCESS = unreal.GeometryScriptOutcomePins.SUCCESS

rep = Report("skin_weight_compare")

PKG = "/Game/Retarget/WeightCompare"
DONOR_ASSET = "%s/SKM_Donor_Mannequin" % PKG
TRUTH_ASSET = "%s/SKM_Truth_DarkKnight" % PKG

DONOR_FBX = cfg.TARGET_MESH_FBX()
TRUTH_FBX = cfg.repo_root("Assets", "Dark_Knight", "Meshes", "Male", "SKM_DKM_Full.fbx")

# Sampling: 22k vertices x two per-vertex script calls is a lot of round trips
# for no extra confidence. An evenly spaced sample of this size puts the margin
# of error on the headline percentage well under a point.
MAX_SAMPLES = 4000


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


def import_skeletal(path, dest_name):
    task = unreal.AssetImportTask()
    task.set_editor_property("filename", path)
    task.set_editor_property("destination_path", PKG)
    task.set_editor_property("destination_name", dest_name)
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
    ui.set_editor_property("mesh_type_to_import",
                           unreal.FBXImportType.FBXIT_SKELETAL_MESH)
    d = ui.get_editor_property("skeletal_mesh_import_data")
    d.set_editor_property("import_morph_targets", False)
    d.set_editor_property("update_skeleton_reference_pose", True)
    d.set_editor_property("use_t0_as_ref_pose", False)
    d.set_editor_property("convert_scene", True)
    d.set_editor_property("force_front_x_axis", False)
    d.set_editor_property("convert_scene_unit", False)
    task.set_editor_property("options", ui)
    TOOLS.import_asset_tasks([task])


def to_dynamic(asset):
    dm = unreal.DynamicMesh()
    dm, ok = GS_ASSET.copy_mesh_from_skeletal_mesh(
        asset, dm, unreal.GeometryScriptCopyMeshFromAssetOptions(),
        unreal.GeometryScriptMeshReadLOD())
    return dm, ok


def index_to_name(dm):
    _, bones = GS_WEIGHTS.get_all_bones_info(dm)
    return {b.index: str(b.name) for b in bones}


_TWIST = re.compile(r"^(.*)_twist_\d+(_[lr])$")


def family(bone):
    """Fold a twist bone into the bone it twists: upperarm_twist_01_l -> upperarm_l.

    Raw dominant-bone agreement conflates two different things. A vertex on the
    upper arm can be weighted mostly to `upperarm_l` or mostly to
    `upperarm_twist_01_l` depending on who rigged it, and the two deform almost
    identically because the twist bone is a child that follows its parent. That
    is a convention difference, not a transfer error -- and the transfer is
    *supposed* to reproduce the donor's convention. Comparing at family level
    separates "attached to the wrong limb" from "attached to the same limb, in
    the donor's style".
    """
    m = _TWIST.match(bone)
    return (m.group(1) + m.group(2)) if m else bone


def fold(weights):
    out = {}
    for k, v in weights.items():
        f = family(k)
        out[f] = out.get(f, 0.0) + v
    return out


def weights_by_name(dm, vid, names):
    """{bone name: weight} for one vertex, or None if it carries no weights."""
    _, bw, valid = GS_WEIGHTS.get_vertex_bone_weights(dm, vid)
    if not valid:
        return None
    out = {}
    for w in bw:
        if w.weight <= 0.0:
            continue
        n = names.get(w.bone_index)
        if n is not None:
            out[n] = out.get(n, 0.0) + float(w.weight)
    return out


# ------------------------------------------------------------------ inputs
rep.step("donor fbx found", os.path.isfile(DONOR_FBX), DONOR_FBX)
rep.step("truth fbx found", os.path.isfile(TRUTH_FBX), TRUTH_FBX)
if not (os.path.isfile(DONOR_FBX) and os.path.isfile(TRUTH_FBX)):
    rep.finish()
    raise RuntimeError("%s: aborted, see report" % rep.name)

purge(PKG)
import_skeletal(DONOR_FBX, DONOR_ASSET.rsplit("/", 1)[1])
import_skeletal(TRUTH_FBX, TRUTH_ASSET.rsplit("/", 1)[1])

donor = EAL.load_asset(DONOR_ASSET)
truth_asset = EAL.load_asset(TRUTH_ASSET)
rep.step("donor loaded", isinstance(donor, unreal.SkeletalMesh), str(donor))
rep.step("truth loaded", isinstance(truth_asset, unreal.SkeletalMesh), str(truth_asset))
if donor is None or truth_asset is None:
    rep.finish()
    raise RuntimeError("%s: aborted, see report" % rep.name)

donor_dm, donor_ok = to_dynamic(donor)
truth_dm, truth_ok = to_dynamic(truth_asset)
test_dm, test_ok = to_dynamic(truth_asset)      # second identical copy
rep.step("donor -> DynamicMesh", donor_ok == SUCCESS,
         "%d verts" % donor_dm.get_vertex_count())
rep.step("truth -> DynamicMesh", truth_ok == SUCCESS,
         "%d verts" % truth_dm.get_vertex_count())
rep.step("test  -> DynamicMesh", test_ok == SUCCESS,
         "%d verts" % test_dm.get_vertex_count())

n_verts = truth_dm.get_vertex_count()
rep.step("truth and test have identical vertex counts",
         n_verts == test_dm.get_vertex_count(),
         "%d vs %d" % (n_verts, test_dm.get_vertex_count()))

# --------------------------------------------------------------- transfer
# A sweep rather than a single setting. The first run's errors clustered at
# joint boundaries and on surfaces that stand off the body -- armour plates, the
# helmet -- which is the signature of the closest-point search failing and the
# result being filled in from somewhere slightly wrong. Both knobs that control
# that search are swept here so the answer is measured instead of argued.
#
#   radius_percentage  search radius as a share of the bbox diagonal. Too small
#                      and a vertex sitting 3cm off the donor's surface finds
#                      nothing. -1 considers every point.
#   normal_threshold   max angle between target and source normals for a match.
#                      -1 ignores normals entirely.
CONFIGS = [
    {"name": "baseline r0.05 n30",  "radius": 0.05, "normal": 30.0, "smooth": (2, 0.25)},
    {"name": "wider   r0.25 n30",   "radius": 0.25, "normal": 30.0, "smooth": (2, 0.25)},
    {"name": "wider   r0.25 n60",   "radius": 0.25, "normal": 60.0, "smooth": (2, 0.25)},
    {"name": "unbounded r-1 n-1",   "radius": -1.0, "normal": -1.0, "smooth": (2, 0.25)},
]

truth_names = index_to_name(truth_dm)
rep.set("truth_bone_count", len(truth_names))


def make_options(cfg):
    o = unreal.GeometryScriptTransferBoneWeightsOptions()
    o.set_editor_property("transfer_method",
                          unreal.TransferBoneWeightsMethod.INPAINT_WEIGHTS)
    o.set_editor_property("output_target_mesh_bones",
                          unreal.OutputTargetMeshBones.SOURCE_BONES)
    o.set_editor_property("radius_percentage", cfg["radius"])
    o.set_editor_property("normal_threshold", cfg["normal"])
    o.set_editor_property("layered_mesh_support", True)
    o.set_editor_property("num_smoothing_iterations", cfg["smooth"][0])
    o.set_editor_property("smoothing_strength", cfg["smooth"][1])
    return o


def evaluate(cfg):
    """Transfer onto a fresh copy of the truth mesh and score it."""
    dm, ok = to_dynamic(truth_asset)
    if ok != SUCCESS:
        return {"name": cfg["name"], "error": "copy failed"}
    dm = GS_WEIGHTS.transfer_bone_weights_from_mesh(donor_dm, dm, make_options(cfg))
    if dm is None:
        return {"name": cfg["name"], "error": "transfer returned None"}

    names = index_to_name(dm)
    stride = max(1, n_verts // MAX_SAMPLES)
    sampled = agree = agree_fam = no_test = 0
    l1_all, l1_fam_all = [], []
    per_region, confusion = {}, {}

    for vid in range(0, n_verts, stride):
        tw = weights_by_name(truth_dm, vid, truth_names)
        xw = weights_by_name(dm, vid, names)
        if not tw:
            continue
        if not xw:
            no_test += 1
            continue
        sampled += 1

        t_dom = max(tw.items(), key=lambda kv: kv[1])[0]
        x_dom = max(xw.items(), key=lambda kv: kv[1])[0]
        hit = (t_dom == x_dom)
        agree += 1 if hit else 0
        if not hit:
            confusion[(t_dom, x_dom)] = confusion.get((t_dom, x_dom), 0) + 1

        l1_all.append(sum(abs(tw.get(k, 0.0) - xw.get(k, 0.0))
                          for k in set(tw) | set(xw)))

        tf, xf = fold(tw), fold(xw)
        if max(tf.items(), key=lambda kv: kv[1])[0] == max(xf.items(), key=lambda kv: kv[1])[0]:
            agree_fam += 1
        l1_fam_all.append(sum(abs(tf.get(k, 0.0) - xf.get(k, 0.0))
                              for k in set(tf) | set(xf)))

        slot = per_region.setdefault(t_dom, [0, 0])
        slot[0 if hit else 1] += 1

    if not sampled:
        return {"name": cfg["name"], "error": "no vertices sampled"}

    l1_all.sort()
    l1_fam_all.sort()
    pct = lambda a, q: a[min(len(a) - 1, int(len(a) * q))]
    cross = [((t, x), n) for (t, x), n in confusion.items() if family(t) != family(x)]
    cross.sort(key=lambda kv: -kv[1])

    return {
        "name": cfg["name"],
        "radius_percentage": cfg["radius"],
        "normal_threshold": cfg["normal"],
        "sampled": sampled,
        "unweighted_vertices": no_test,
        "dominant_agreement_pct": round(100.0 * agree / sampled, 2),
        "dominant_agreement_family_pct": round(100.0 * agree_fam / sampled, 2),
        "l1_mean": round(sum(l1_all) / len(l1_all), 4),
        "l1_median": round(pct(l1_all, 0.5), 4),
        "l1_family_mean": round(sum(l1_fam_all) / len(l1_fam_all), 4),
        "l1_family_median": round(pct(l1_fam_all, 0.5), 4),
        "l1_family_p95": round(pct(l1_fam_all, 0.95), 4),
        # Cross-family only: the substitutions that are actual errors rather
        # than the donor's twist-bone convention showing through.
        "cross_family_errors": sum(n for _, n in cross),
        "top_cross_family": [{"truth": t, "test": x, "n": n} for (t, x), n in cross[:8]],
    }


results = []
for cfg in CONFIGS:
    r = evaluate(cfg)
    results.append(r)
    if "error" in r:
        rep.log("%s -> %s" % (r["name"], r["error"]))
    else:
        rep.log("%-22s dom %5.1f%%  family %5.1f%%  L1fam %.3f  cross-family errors %d"
                % (r["name"], r["dominant_agreement_pct"],
                   r["dominant_agreement_family_pct"], r["l1_family_mean"],
                   r["cross_family_errors"]))

rep.set("configs", results)

ok_results = [r for r in results if "error" not in r]
rep.step("every config produced a result", len(ok_results) == len(CONFIGS),
         "%d/%d" % (len(ok_results), len(CONFIGS)))

# A hole collapses to the origin the moment the mesh is posed, so this is the
# one thing here that is a pass/fail rather than a reading.
rep.step("no config left a vertex unweighted",
         all(r["unweighted_vertices"] == 0 for r in ok_results),
         {r["name"]: r["unweighted_vertices"] for r in ok_results})

if ok_results:
    best = min(ok_results, key=lambda r: r["l1_family_mean"])
    rep.set("best_by_family_l1", best["name"])
    rep.log("best by family L1: %s (%.3f)" % (best["name"], best["l1_family_mean"]))

rep.finish()
