"""Export lower-LOD variants of the Sevarog mesh, for cloth simulation.

Run through Pipeline\\paragon.ps1 -Stage lod.

WHY THIS EXISTS, separately from -Stage export
----------------------------------------------
`-Stage export` rebuilds everything -- 24 clips plus the material bake attempts.
When the only question is "how big is the dress at each LOD", that is half an
hour of work for one number. This stage touches the mesh and nothing else.

The question it answers: Unity's `Cloth` component simulates the *render* mesh's
vertices, so the vertex count of the dress section is the entire cost driver.
Measured on this project: Dark Knight's working cloth meshes are 520 and 1,064
vertices. Sevarog's dress section at LOD0 is 7,543 -- 7x too heavy for WebGL.
The LOD ladder is 51,034 / 27,224 / 15,105 / 9,319 / 4,821, so a lower LOD is
the obvious source of a cloth-sized dress. **How much each section shrinks is
not necessarily proportional** (UE's reducer is per-section), which is why this
exports the geometry to be measured rather than scaling the LOD0 number.

HOW THE VARIANT IS MADE
-----------------------
Same trick as `_lod_variant()` in paragon_export.py: duplicate the mesh under
/Game/ParagonWork and *remove the LODs above the target* so the target becomes
LOD0 of the duplicate. The FBX exporter then writes that single LOD. Removing
LODs is destructive, hence the duplicate -- the shipped asset is never touched.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_lod")

SEVAROG = "/Game/ParagonSevarog/Characters/Heroes/Sevarog"
MESH_PATH = SEVAROG + "/Meshes/Sevarog"
WORK_PKG = "/Game/ParagonWork"
OUT_DIR = cfg.pipeline_dir("Output", "Sevarog")

# Which LODs to bring over. LOD1 is here for the payload comparison, not for
# cloth -- 27k verts is not a meaningful reduction for a cloth solver.
TARGET_LODS = [1, 2, 3]


def make_options():
    """FBX options for a Unity-bound mesh export. Mirrors paragon_export.py."""
    o = unreal.FbxExportOption()
    wanted = [
        ("fbx_export_compatibility", unreal.FbxExportCompatibility.FBX_2020),
        ("ascii", False),
        ("force_front_x_axis", False),     # keep UE's default -Y front
        ("export_morph_targets", False),
        ("level_of_detail", False),        # the duplicate already has one LOD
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
    rep.set("export_options_failed", failed)
    rep.step("export options", not failed, failed or "%d set" % len(applied))
    return o


def export(asset, path, options):
    task = unreal.AssetExportTask()
    task.set_editor_property("object", asset)
    task.set_editor_property("filename", path)
    task.set_editor_property("automated", True)
    task.set_editor_property("prompt", False)
    task.set_editor_property("replace_identical", True)
    task.set_editor_property("exporter", unreal.SkeletalMeshExporterFBX())
    task.set_editor_property("options", options)
    try:
        return bool(unreal.Exporter.run_asset_export_task(task))
    except Exception as e:                                      # noqa: BLE001
        rep.fail("export raised for %s" % path, e)
        return False


os.makedirs(OUT_DIR, exist_ok=True)
options = make_options()

mesh = EAL.load_asset(MESH_PATH)
rep.step("mesh loaded", mesh is not None, MESH_PATH)
if mesh is None:
    rep.finish()
    raise SystemExit(1)

sub = unreal.get_editor_subsystem(unreal.SkeletalMeshEditorSubsystem)
lod_count = sub.get_lod_count(mesh)
ladder = {}
for i in range(lod_count):
    try:
        ladder[i] = sub.get_num_verts(mesh, i)
    except Exception as e:                                      # noqa: BLE001
        ladder[i] = "?: %s" % e
rep.set("lod_ladder", ladder)
rep.step("lod ladder read", lod_count > 0,
         " / ".join("%s:%s" % kv for kv in sorted(ladder.items())))

# Section-level counts are what actually matter, but the editor subsystem does
# not expose them. Rather than guess at a private API, the exported FBX gets
# measured on the Unity side, where per-submesh counts are one call away.
rep.set("section_counts", "measured in Unity, not here (no UE python API)")


def _variant(target_lod):
    dup_path = "%s/SKM_Sevarog_LOD%d" % (WORK_PKG, target_lod)
    if EAL.does_asset_exist(dup_path):
        EAL.delete_asset(dup_path)
    dup = EAL.duplicate_asset(MESH_PATH, dup_path)
    if dup is None:
        raise RuntimeError("duplicate_asset returned None for %s" % dup_path)

    # Drop every LOD above the target so the target becomes the base mesh.
    drop = list(range(target_lod))
    if drop:
        sub.remove_lods(dup, drop)

    verts = sub.get_num_verts(dup, 0)
    remaining = sub.get_lod_count(dup)
    out = os.path.join(OUT_DIR, "SKM_Sevarog_LOD%d.fbx" % target_lod)
    ok = export(dup, out, options)
    size = os.path.getsize(out) if os.path.isfile(out) else 0
    rep.set("lod%d_fbx" % target_lod,
            {"path": out, "task_ok": ok, "bytes": size,
             "base_verts": verts, "lods_remaining": remaining,
             "dropped": drop})
    return "%d verts, %d LOD(s) left, %.2f MB" % (
        verts, remaining, size / 1048576.0)


for lod in TARGET_LODS:
    if lod >= lod_count:
        rep.step("LOD%d variant" % lod, False, "mesh only has %d LODs" % lod_count)
        continue
    try:
        rep.step("LOD%d variant exported" % lod, True, _variant(lod))
    except Exception as exc:                                    # noqa: BLE001
        rep.fail("LOD%d variant: %r" % (lod, exc), exc)
        rep.step("LOD%d variant exported" % lod, False, repr(exc))

rep.set("out_dir", OUT_DIR)
rep.finish()
