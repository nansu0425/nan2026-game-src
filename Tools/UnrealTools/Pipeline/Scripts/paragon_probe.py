"""Measure the Paragon Sevarog assets and discover the bake/export API surface.

Run through Pipeline\paragon.ps1 -Stage probe.

Two jobs in one editor launch, because launching UE costs minutes:

* Facts we need before planning the extraction -- does 4.19 content load in 5.8
  at all, how heavy is the mesh, how many material slots, which clips exist.
* The names of the Geometry Script bake entry points and the FBX export options
  on THIS engine build. Guessing them from memory costs a full relaunch per
  wrong guess, so the probe dumps the surface instead and the export stage is
  written against what it reports.

Nothing here modifies an asset.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
from ue_report import Report
import ue_skel

SEVAROG = "/Game/ParagonSevarog/Characters/Heroes/Sevarog"
MESH_PATH = SEVAROG + "/Meshes/Sevarog"
ANIM_PATH = SEVAROG + "/Animations"

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_probe")


def guarded(key, fn, detail=None):
    """Run fn, record the outcome, never let one failure end the probe."""
    try:
        value = fn()
        rep.step(key, True, detail if detail is not None else value)
        return value
    except Exception as exc:                                   # noqa: BLE001
        rep.fail("%s: %r" % (key, exc), exc)
        rep.step(key, False, repr(exc))
        return None


# --------------------------------------------------------------- content scan
registry = unreal.AssetRegistryHelpers.get_asset_registry()


def _scan():
    registry.scan_paths_synchronous(["/Game/ParagonSevarog"], force_rescan=True)
    assets = registry.get_assets_by_path("/Game/ParagonSevarog", recursive=True)
    by_class = {}
    for a in assets:
        name = str(a.asset_class_path.asset_name) if hasattr(a, "asset_class_path") \
            else str(a.asset_class)
        by_class[name] = by_class.get(name, 0) + 1
    rep.set("asset_count", len(assets))
    rep.set("asset_classes", dict(sorted(by_class.items(), key=lambda kv: -kv[1])))
    return "%d assets, %d classes" % (len(assets), len(by_class))


guarded("content_registry_scan", _scan)

# ------------------------------------------------------------------ the mesh
# This is the load-bearing check: UE 4.19 packages in a 5.8 editor. If the
# engine refuses the package version, it fails here and nothing downstream is
# worth attempting.
mesh = guarded("mesh_exists", lambda: EAL.does_asset_exist(MESH_PATH))
mesh = guarded("mesh_loads", lambda: EAL.load_asset(MESH_PATH))

if mesh is not None:
    guarded("mesh_class", lambda: type(mesh).__name__)

    def _skeleton():
        sk = ue_skel.skeleton_of(mesh)
        names = ue_skel.bone_names(sk)
        rep.set("skeleton_path", sk.get_path_name() if sk else None)
        rep.set("bone_count", len(names))
        rep.set("root_bone", names[0] if names else None)
        rep.set("bone_names", names)
        return "%d bones, root=%s" % (len(names), names[0] if names else "?")

    guarded("skeleton", _skeleton)

    def _slots():
        mats = mesh.get_editor_property("materials")
        out = []
        for i, m in enumerate(mats):
            mi = m.get_editor_property("material_interface")
            out.append({
                "index": i,
                "slot_name": str(m.get_editor_property("material_slot_name")),
                "material": mi.get_path_name() if mi else None,
                "material_class": type(mi).__name__ if mi else None,
            })
        rep.set("material_slots", out)
        return "%d slots" % len(out)

    guarded("material_slots", _slots)

    def _lods():
        info = {}
        # Several generations of API ship side by side; take whichever answers.
        try:
            sub = unreal.get_editor_subsystem(unreal.SkeletalMeshEditorSubsystem)
            info["subsystem_lod_count"] = sub.get_lod_count(mesh)
            info["subsystem_api"] = [n for n in dir(sub) if not n.startswith("_")]
        except Exception as exc:                               # noqa: BLE001
            info["subsystem_error"] = repr(exc)
        try:
            lod_info = mesh.get_editor_property("lod_info")
            info["lod_info_len"] = len(lod_info)
        except Exception as exc:                               # noqa: BLE001
            info["lod_info_error"] = repr(exc)
        try:
            info["num_lods_property"] = mesh.get_editor_property("num_lods")
        except Exception:                                      # noqa: BLE001
            pass
        rep.set("lods", info)
        return info.get("subsystem_lod_count", info.get("lod_info_len"))

    guarded("lods", _lods)

    def _counts():
        out = {}
        try:
            sub = unreal.get_editor_subsystem(unreal.SkeletalMeshEditorSubsystem)
            n = sub.get_lod_count(mesh)
            for lod in range(n):
                entry = {}
                for meth, key in (("get_num_verts", "verts"),
                                  ("get_num_triangles", "tris"),
                                  ("get_num_sections", "sections")):
                    if hasattr(sub, meth):
                        try:
                            entry[key] = getattr(sub, meth)(mesh, lod)
                        except Exception as exc:               # noqa: BLE001
                            entry[key + "_error"] = repr(exc)
                out["lod%d" % lod] = entry
        except Exception as exc:                               # noqa: BLE001
            out["error"] = repr(exc)
        rep.set("lod_counts", out)
        return out

    guarded("lod_counts", _counts)

    def _bounds():
        b = mesh.get_bounds()
        box = b.box if hasattr(b, "box") else None
        origin = b.origin if hasattr(b, "origin") else None
        extent = b.box_extent if hasattr(b, "box_extent") else None
        out = {"repr": str(b)}
        if extent is not None:
            out["extent_cm"] = [extent.x, extent.y, extent.z]
            out["size_cm"] = [extent.x * 2, extent.y * 2, extent.z * 2]
            out["height_m"] = round(extent.z * 2 / 100.0, 3)
        if origin is not None:
            out["origin_cm"] = [origin.x, origin.y, origin.z]
        if box is not None:
            out["box"] = str(box)
        rep.set("bounds", out)
        return out.get("height_m", out["repr"])

    guarded("bounds", _bounds)

    def _material_deps():
        """Textures each slot's material pulls in, via package dependencies."""
        out = {}
        mats = mesh.get_editor_property("materials")
        for m in mats:
            mi = m.get_editor_property("material_interface")
            if mi is None:
                continue
            pkg = mi.get_outermost().get_path_name()
            deps = registry.get_dependencies(unreal.Name(pkg))
            names = sorted(str(d) for d in (deps or []))
            out[str(m.get_editor_property("material_slot_name"))] = {
                "material_package": pkg,
                "dependency_count": len(names),
                "dependencies": names,
            }
        rep.set("material_dependencies", out)
        return "%d slots resolved" % len(out)

    guarded("material_dependencies", _material_deps)

# ------------------------------------------------------------------- clips
def _clips():
    assets = registry.get_assets_by_path(ANIM_PATH, recursive=True)
    clips = []
    for a in assets:
        path = str(a.get_editor_property("object_path")) if hasattr(a, "object_path") \
            else str(a.package_name) + "." + str(a.asset_name)
        cls = str(a.asset_class_path.asset_name) if hasattr(a, "asset_class_path") \
            else str(a.asset_class)
        clips.append({"name": str(a.asset_name), "class": cls, "path": path})
    rep.set("clip_asset_count", len(clips))
    rep.set("clip_assets", clips)
    return "%d assets under Animations" % len(clips)


guarded("clip_inventory", _clips)


def _clip_details():
    """Frames/length for the clips the boss actually needs (see plan)."""
    wanted = [
        "Idle", "Walk_Fwd", "Walk_Bwd", "Walk_Left", "Walk_Right", "Jog_Fwd",
        "Turn_Lt_90", "Turn_Rt_90",
        "Swing1_Medium", "Swing2_Medium", "Swing3_Medium",
        "Ultimate_Swing", "Subjugation", "Soul_Siphon",
        "Hitreact_Front", "Hitreact_Back", "Hitreact_Left", "Hitreact_Right",
        "Stun_Start", "Stun_Loop", "Stun_End",
        "Death_front", "Knock_back", "LevelStart",
    ]
    out = {}
    for name in wanted:
        path = "%s/%s" % (ANIM_PATH, name)
        if not EAL.does_asset_exist(path):
            out[name] = {"exists": False}
            continue
        a = EAL.load_asset(path)
        entry = {"exists": True, "class": type(a).__name__}
        try:
            entry["frames"] = a.get_editor_property("number_of_sampled_keys")
        except Exception:                                      # noqa: BLE001
            pass
        try:
            entry["length_sec"] = round(float(a.get_play_length()), 4)
        except Exception:                                      # noqa: BLE001
            pass
        try:
            sk = ue_skel.skeleton_of(a)
            entry["skeleton"] = sk.get_path_name() if sk else None
        except Exception:                                      # noqa: BLE001
            pass
        out[name] = entry
    rep.set("wanted_clips", out)
    missing = [k for k, v in out.items() if not v.get("exists")]
    rep.set("wanted_clips_missing", missing)
    return "%d/%d present" % (len(wanted) - len(missing), len(wanted))


guarded("wanted_clip_details", _clip_details)

# ------------------------------------------------------- API surface discovery
# The base skin is built from shared material layers, so its look has to be
# baked to flat textures rather than copied. Which bake entry points exist is
# engine-build specific; report them instead of guessing.
def _api():
    surface = {}
    surface["unreal_bake_symbols"] = sorted(
        n for n in dir(unreal)
        if ("Bake" in n or "RenderCapture" in n or "GeometryScript" in n))
    for cls_name in ("GeometryScript_Bake", "GeometryScript_RenderCapture",
                     "GeometryScript_Texture", "GeometryScriptBakeTypeOptions",
                     "RenderCaptureOptions", "GeometryScriptBakeRenderCaptureOptions"):
        cls = getattr(unreal, cls_name, None)
        if cls is not None:
            surface[cls_name] = sorted(n for n in dir(cls) if not n.startswith("_"))
    for cls_name in ("FbxExportOption", "AssetExportTask", "Exporter",
                     "SkeletalMeshExporterFBX", "AnimSequenceExporterFBX",
                     "TextureExporterPNG", "TextureExporterTGA"):
        cls = getattr(unreal, cls_name, None)
        surface[cls_name + "__present"] = cls is not None
        if cls is not None and cls_name == "FbxExportOption":
            surface["FbxExportOption_props"] = sorted(
                n for n in dir(cls) if not n.startswith("_"))
    rep.set("api_surface", surface)
    return "%d bake-ish symbols" % len(surface["unreal_bake_symbols"])


guarded("api_surface", _api)


def _plugins():
    out = {}
    for name in ("GeometryScripting", "ModelingToolsEditorMode",
                 "EditorScriptingUtilities", "PythonScriptPlugin"):
        try:
            out[name] = bool(unreal.SystemLibrary.is_valid_class(None))  # placeholder
        except Exception:                                      # noqa: BLE001
            pass
    # is_plugin_enabled is not exposed; presence of the module's symbols is the
    # practical test, and _api() above already reports that.
    rep.set("plugin_check", "see api_surface")
    return "see api_surface"


guarded("plugins", _plugins)

ok = rep.finish()
if not ok:
    unreal.log_warning("[paragon_probe] finished with failures -- see report")
