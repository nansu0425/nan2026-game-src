"""Dump the exact signatures needed to bake Sevarog's layered material.

Run through Pipeline\paragon.ps1 -Stage bakeprobe.

Why this exists: the FBX exporter's own material baking does nothing for a
skeletal mesh (measured -- paragon_export.json records 0 side files and a baked
FBX the same size as the plain one), so the look has to come out through
GeometryScript's render-capture bake instead. Those entry points take typed
structs whose members differ between engine builds, and a wrong guess costs a
full editor relaunch. UE generates Python docstrings that carry the real
signature, so this reads them instead of guessing.

Modifies nothing.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
from ue_report import Report

rep = Report("paragon_bakeprobe")

# Callables whose signature the bake stage needs.
FUNCS = [
    ("GeometryScript_Bake", "bake_texture_from_render_captures"),
    ("GeometryScript_Bake", "bake_texture"),
    ("GeometryScript_Bake", "convert_bake_resolution_to_int"),
    ("GeometryScript_Bake", "make_bake_type_texture"),
    ("GeometryScript_Bake", "make_bake_type_multi_texture"),
    ("GeometryScript_Bake", "make_bake_type_tangent_normal"),
    # Getting a DynamicMesh out of the SkeletalMesh, and assets back out.
    ("GeometryScript_AssetUtils", "copy_mesh_from_skeletal_mesh"),
    ("GeometryScript_AssetUtils", "copy_mesh_from_static_mesh"),
    ("GeometryScript_NewAssetUtils", "create_new_texture2d_asset"),
    ("GeometryScript_NewAssetUtils", "create_new_static_mesh_asset"),
    ("GeometryScript_SceneUtils", "copy_mesh_from_component"),
    ("GeometryScript_UVs", "get_mesh_uv_size_info"),
]

# Structs the calls above consume; their member list is what the stage has to fill.
STRUCTS = [
    "GeometryScriptBakeRenderCaptureOptions",
    "GeometryScriptBakeTargetMeshOptions",
    "GeometryScriptBakeSourceMeshOptions",
    "GeometryScriptBakeTextureOptions",
    "GeometryScriptBakeTypeOptions",
    "GeometryScriptRenderCaptureTextures",
    "GeometryScriptRenderCaptureCamera",
    "GeometryScriptRenderCaptureCamerasForBoxOptions",
    "GeometryScriptCopyMeshFromAssetOptions",
    "GeometryScriptMeshReadLOD",
    "GeometryScriptCreateNewTexture2DAssetOptions",
    "GeometryScriptDebug",
]

# Enums whose members the stage has to name.
ENUMS = [
    "GeometryScriptBakeResolution",
    "GeometryScriptBakeSamplesPerPixel",
    "GeometryScriptBakeFilteringType",
    "GeometryScriptBakeBitDepth",
    "GeometryScriptBakeNormalSpace",
    "GeometryScriptBakeOutputMode",
    "GeometryScriptBakeOutputType",
    "GeometryScriptLODType",
]


def _funcs():
    out = {}
    for cls_name, fn_name in FUNCS:
        cls = getattr(unreal, cls_name, None)
        key = "%s.%s" % (cls_name, fn_name)
        if cls is None:
            out[key] = "class missing"
            continue
        fn = getattr(cls, fn_name, None)
        if fn is None:
            out[key] = "function missing"
            continue
        doc = (fn.__doc__ or "").strip()
        out[key] = doc
    rep.set("function_docs", out)
    return "%d functions" % len(out)


def _structs():
    out = {}
    for name in STRUCTS:
        cls = getattr(unreal, name, None)
        if cls is None:
            out[name] = {"present": False}
            continue
        entry = {
            "present": True,
            "doc": (cls.__doc__ or "").strip(),
            "members": sorted(n for n in dir(cls) if not n.startswith("_")),
        }
        # An instance reveals each member's default and concrete type, which is
        # what tells a struct field apart from an enum field.
        try:
            inst = cls()
            defaults = {}
            for m in entry["members"]:
                if m in ("assign", "cast", "copy", "export_text", "import_text",
                         "get_editor_property", "set_editor_property",
                         "set_editor_properties", "static_struct", "to_dict",
                         "to_tuple"):
                    continue
                try:
                    v = getattr(inst, m)
                    defaults[m] = "%s = %s" % (type(v).__name__, v)
                except Exception as e:                          # noqa: BLE001
                    defaults[m] = "unreadable: %s" % e
            entry["defaults"] = defaults
        except Exception as e:                                   # noqa: BLE001
            entry["instantiate_error"] = str(e)
        out[name] = entry
    rep.set("struct_docs", out)
    return "%d structs" % len(out)


def _enums():
    out = {}
    for name in ENUMS:
        cls = getattr(unreal, name, None)
        out[name] = ([m for m in dir(cls) if m.isupper()] if cls is not None
                     else "missing")
    rep.set("enum_members", out)
    return "%d enums" % len(out)


for key, fn in (("function signatures", _funcs),
                ("struct members", _structs),
                ("enum members", _enums)):
    try:
        rep.step(key, True, fn())
    except Exception as exc:                                     # noqa: BLE001
        rep.fail("%s: %r" % (key, exc), exc)
        rep.step(key, False, repr(exc))

rep.finish()
