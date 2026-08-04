"""What the base-skin materials actually reference, plus a mesh+clip FBX to look at.

Run through Pipeline\paragon.ps1 -Stage matprobe.

Two questions this answers, both of which change the material plan:

1. The 6 material slots all occupy the FULL 0-1 UV space (measured in Unity), so
   one render-capture bake pass cannot serve them and the second UV channel is a
   degenerate dummy. Before committing to five per-slot bakes, find out what each
   material really pulls in -- if a slot resolves to a small set of ordinary
   textures, taking those is far cheaper than baking it.

2. paragon_probe's dependency query failed (`get_dependencies` needs a
   dependency_options argument), so that fact is currently unmeasured.

It also writes one FBX containing the mesh AND the Idle clip, which is what
Pipeline\look.ps1 needs to render a posed character -- the separate mesh/clip
files it normally gets can only produce a bind pose.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_matprobe")

SEVAROG = "/Game/ParagonSevarog/Characters/Heroes/Sevarog"
MESH_PATH = SEVAROG + "/Meshes/Sevarog"
OUT_DIR = cfg.pipeline_dir("Output", "Sevarog")
LOOK_DIR = os.path.join(OUT_DIR, "Look")
os.makedirs(LOOK_DIR, exist_ok=True)

registry = unreal.AssetRegistryHelpers.get_asset_registry()
mesh = EAL.load_asset(MESH_PATH)
rep.step("mesh loaded", mesh is not None, MESH_PATH)


# ------------------------------------------------------- texture dependencies
def _deps():
    opts = unreal.AssetRegistryDependencyOptions()
    for k in ("include_soft_package_references", "include_hard_package_references"):
        try:
            opts.set_editor_property(k, True)
        except Exception:                                       # noqa: BLE001
            pass

    def package_deps(pkg, depth, seen):
        """Recursive package dependency walk -- material layers nest several deep."""
        if depth <= 0 or pkg in seen:
            return []
        seen.add(pkg)
        try:
            found = registry.get_dependencies(unreal.Name(pkg), opts) or []
        except Exception as e:                                  # noqa: BLE001
            rep.log("get_dependencies(%s) failed: %s" % (pkg, e))
            return []
        out = []
        for d in found:
            name = str(d)
            out.append(name)
            out.extend(package_deps(name, depth - 1, seen))
        return out

    slots = mesh.get_editor_property("materials")
    summary = {}
    for m in slots:
        mi = m.get_editor_property("material_interface")
        slot = str(m.get_editor_property("material_slot_name"))
        if mi is None:
            summary[slot] = {"material": None}
            continue
        pkg = mi.get_outermost().get_path_name()
        all_deps = sorted(set(package_deps(pkg, 4, set())))
        textures = []
        for name in all_deps:
            # A package path tells us nothing about the asset class, so ask the
            # registry rather than pattern-matching on "T_" prefixes.
            for a in (registry.get_assets_by_package_name(unreal.Name(name)) or []):
                cls = str(a.asset_class_path.asset_name) if hasattr(a, "asset_class_path") \
                    else str(a.asset_class)
                if "Texture" not in cls:
                    continue
                entry = {"package": name, "class": cls}
                try:
                    tex = EAL.load_asset(name + "." + str(a.asset_name))
                    entry["size"] = "%dx%d" % (
                        tex.blueprint_get_size_x(), tex.blueprint_get_size_y())
                    entry["compression"] = str(
                        tex.get_editor_property("compression_settings"))
                except Exception as e:                          # noqa: BLE001
                    entry["load_error"] = str(e)
                textures.append(entry)
        summary[slot] = {
            "material": mi.get_path_name(),
            "dependency_packages": len(all_deps),
            "texture_count": len(textures),
            "textures": textures,
        }
        rep.log("%-24s %d deps, %d textures" % (slot, len(all_deps), len(textures)))
    rep.set("slot_dependencies", summary)
    return ", ".join("%s=%d tex" % (k, v.get("texture_count", 0))
                     for k, v in summary.items())


try:
    rep.step("slot texture dependencies", True, _deps())
except Exception as exc:                                        # noqa: BLE001
    rep.fail("slot texture dependencies: %r" % exc, exc)
    rep.step("slot texture dependencies", False, repr(exc))


# ------------------------------------------------ mesh+clip FBX for look.ps1
def _look_fbx():
    o = unreal.FbxExportOption()
    for k, v in (("fbx_export_compatibility", unreal.FbxExportCompatibility.FBX_2020),
                 ("ascii", False),
                 ("force_front_x_axis", False),
                 ("export_morph_targets", False),
                 ("level_of_detail", False),
                 ("vertex_color", False),
                 ("collision", False),
                 # This is the one that matters: write the skinned mesh into the
                 # animation FBX so a renderer has something to pose.
                 ("export_preview_mesh", True),
                 ("map_skeletal_motion_to_root", False)):
        o.set_editor_property(k, v)

    made = {}
    for clip_name in ("Idle", "Swing1_Medium"):
        anim = EAL.load_asset("%s/Animations/%s" % (SEVAROG, clip_name))
        out = os.path.join(LOOK_DIR, "Sevarog_%s_withmesh.fbx" % clip_name)
        task = unreal.AssetExportTask()
        task.set_editor_property("object", anim)
        task.set_editor_property("filename", out)
        task.set_editor_property("automated", True)
        task.set_editor_property("prompt", False)
        task.set_editor_property("replace_identical", True)
        task.set_editor_property("exporter", unreal.AnimSequenceExporterFBX())
        task.set_editor_property("options", o)
        unreal.Exporter.run_asset_export_task(task)
        n = os.path.getsize(out) if os.path.isfile(out) else 0
        made[clip_name] = {"path": out, "bytes": n}
        rep.step("look fbx %s" % clip_name, n > 1024, "%.2f MB" % (n / 1048576.0))
    rep.set("look_fbx", made)
    return "%d files" % len(made)


try:
    rep.step("mesh+clip FBX for look", True, _look_fbx())
except Exception as exc:                                        # noqa: BLE001
    rep.fail("mesh+clip FBX: %r" % exc, exc)
    rep.step("mesh+clip FBX for look", False, repr(exc))

rep.finish()
