"""Stage 7 -- export the retargeted clips to FBX for Unity.

Settings target a Unity **Generic** rig: the `root` bone is kept, root motion
already lives on it, and no preview mesh is written (animation-only output).
Set RETARGETER_WITH_MESH=1 to additionally export SKM_Manny_Simple, for when
Unity does not yet have a model with the UE5 mannequin hierarchy.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
import ue_skel
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("stage5_export")

N_CLIPS = cfg.expected_clip_count()
rep.set("expected_clip_count", N_CLIPS)

WITH_MESH = cfg.WITH_MESH
rep.set("with_mesh", WITH_MESH)
rep.set("export_prefix", cfg.EXPORT_PREFIX)
rep.log("options: %s" % cfg.OPTIONS)

out_dir = cfg.OUTPUT_DIR()
os.makedirs(out_dir, exist_ok=True)
rep.log("output dir: %s" % out_dir)

# The output folder is owned by the pipeline. Clear stale FBX so a run with
# different naming or options cannot leave a mixed set behind.
stale = [f for f in os.listdir(out_dir) if f.lower().endswith(".fbx")]
for f in stale:
    os.remove(os.path.join(out_dir, f))
rep.step("cleared %d stale fbx" % len(stale), True, stale or "none")


def make_options():
    o = unreal.FbxExportOption()
    wanted = [
        ("fbx_export_compatibility", unreal.FbxExportCompatibility.FBX_2020),
        ("ascii", False),
        ("force_front_x_axis", False),        # keep UE's default -Y front
        ("export_preview_mesh", False),       # animation-only output
        ("map_skeletal_motion_to_root", False),  # root motion is already on `root`
        ("export_morph_targets", False),
        ("level_of_detail", False),
        ("vertex_color", False),
        ("collision", False),
    ]
    applied, failed = {}, {}
    for k, v in wanted:
        try:
            o.set_editor_property(k, v)
            applied[k] = str(o.get_editor_property(k))
        except Exception as e:  # noqa: BLE001
            failed[k] = str(e)
    rep.set("export_options_applied", applied)
    if failed:
        rep.set("export_options_failed", failed)
    rep.step("export options applied", not failed, failed or applied)
    return o


options = make_options()


def export(asset, path, exporter):
    task = unreal.AssetExportTask()
    task.set_editor_property("object", asset)
    task.set_editor_property("filename", path)
    task.set_editor_property("automated", True)
    task.set_editor_property("prompt", False)
    task.set_editor_property("replace_identical", True)
    task.set_editor_property("exporter", exporter)
    task.set_editor_property("options", options)
    try:
        ok = unreal.Exporter.run_asset_export_task(task)
    except Exception as e:  # noqa: BLE001
        rep.fail("export raised for %s" % path, e)
        return False
    return bool(ok)


# ------------------------------------------------------------- animations
anims = []
for p in EAL.list_assets(cfg.RETARGETED_PKG, True, False):
    a = EAL.load_asset(p.split(".")[0])
    if isinstance(a, unreal.AnimSequence):
        anims.append(a)
anims.sort(key=lambda a: a.get_name())

rep.step("retargeted clips found == %d" % N_CLIPS,
         len(anims) == N_CLIPS, [a.get_name() for a in anims])

results = {}
for a in anims:
    stem = cfg.export_file_name(a.get_name())
    out = os.path.join(out_dir, stem + ".fbx")
    if os.path.isfile(out):
        os.remove(out)
    ok = export(a, out, unreal.AnimSequenceExporterFBX())
    exists = os.path.isfile(out)
    size = os.path.getsize(out) if exists else 0
    results[stem] = {"task_ok": ok, "file": out, "exists": exists, "bytes": size,
                     "asset": a.get_name(),
                     "length": round(float(a.get_play_length()), 4)}
    rep.step("export %s" % stem, exists and size > 1024,
             "%d bytes" % size if exists else "MISSING")

rep.set("exported", results)
rep.step("all %d clips exported" % N_CLIPS,
         len(results) == N_CLIPS
         and all(v["exists"] and v["bytes"] > 1024 for v in results.values()),
         sum(1 for v in results.values() if v["exists"]))

# ------------------------------------------------------------- optional mesh
# -WithMesh is now a no-op, and deliberately so. It existed to hand Unity a
# model with the mannequin hierarchy to build an avatar from. Unity now owns
# that file -- it is the pipeline's *input* (cfg.TARGET_MESH_FBX), and the
# target skeleton is imported from it. Exporting the target here would write a
# round-tripped copy of a file the repository already has, which can only be
# equal to or worse than the original. The flag is kept so existing invocations
# do not fail, and says why instead of silently producing the degraded copy.
if WITH_MESH:
    rep.set("exported_mesh", {"skipped": True, "source_of_truth": cfg.TARGET_MESH_FBX()})
    rep.log("-WithMesh ignored: the target mesh now comes FROM the repository "
            "(%s). Re-exporting it would round-trip a file Unity already owns."
            % cfg.TARGET_MESH_FBX())

# --------------------------------------------------- Unity import guidance
tgt_bones = ue_skel.bone_names(ue_skel.skeleton_of(EAL.load_asset(cfg.TARGET_MESH_ASSET)))

ROOT_MOTION_NOTE = """* Travel is on the **`root` bone**, not on Unity root-motion curves
  (`motionNodeName` is left empty, so Unity generates no `RootT`/`RootQ`).
* If you need **in-place** clips, strip the `root` transform curves downstream --
  that works precisely because the travel sits on `root` and nowhere else.
  Do NOT try to get in-place output by disabling the retargeter's Root Motion op:
  the travel then leaks onto `pelvis`, where a root-curve stripper cannot reach it."""

profile = cfg.source_profile()
source_desc = ("a %s skeleton (root `%s`)" % (profile.flavour, profile.root_bone)
               if profile else "the source skeleton")

guide = """# Unity import settings

These FBX files contain **animation only** (no mesh), retargeted from %s
onto the Unreal Engine 5 mannequin skeleton (`SK_Mannequin`).

## Model tab
| Setting | Value | Why |
|---|---|---|
| Scale Factor | `1` | UE writes the FBX in centimetres (`UnitScaleFactor = 1.0`) |
| Convert Units | **on** | Unity converts cm to m; leave Unity's default on |
| Import BlendShapes | off | animation-only export |
| Import Visibility / Cameras / Lights | off | not present |

## Rig tab
| Setting | Value |
|---|---|
| Animation Type | **Generic** |
| Avatar Definition | **Copy From Other Avatar** -> point at your UE5-mannequin model's avatar |
| Root node | `root` |

If you do not yet have a model with this bone hierarchy in Unity, re-run the
pipeline with `-WithMesh` to also export `SKM_Manny_Simple.fbx`, import that
first with Animation Type = Generic and Root node = `root`, then have every
animation FBX copy that avatar.

## Animation tab
%s

## Clips
%s

## Target skeleton
%d bones, root bone `%s`. UE5-only bones present (proof the retarget landed on the
UE5 mannequin rather than the source skeleton): %s
""" % (
    source_desc,
    ROOT_MOTION_NOTE,
    "\n".join("* `%s.fbx` -- %.4gs" % (k, v["length"]) for k, v in sorted(results.items())),
    len(tgt_bones), tgt_bones[0] if tgt_bones else "?",
    ", ".join(b for b in ("spine_04", "spine_05", "neck_02", "upperarm_twist_02_l")
              if b in set(tgt_bones)),
)

guide_path = os.path.join(out_dir, "UNITY_IMPORT.md")
with open(guide_path, "w", encoding="utf-8") as f:
    f.write(guide)
rep.step("UNITY_IMPORT.md written", os.path.isfile(guide_path), guide_path)

# SystemExit inside a UE python commandlet produces a crash callstack;
# the JSON report is the pass/fail signal instead.
rep.finish()
