"""Export Sevarog FX source data into engine-neutral files for Unity.

Cascade particle systems and Unreal materials are not portable objects. This
stage therefore exports the reusable source textures and meshes, plus T3D text
references for every particle system/material so the Unity reconstruction is
traceable to the original rather than guessed from asset names.
"""
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report


ROOT = "/Game/ParagonSevarog/FX"
OUT = cfg.pipeline_dir("Output", "Sevarog", "FX")
TEXTURES = os.path.join(OUT, "Textures")
MESHES = os.path.join(OUT, "Meshes")
REFERENCE = os.path.join(OUT, "Reference")

# UE's PNG exporter asserts instead of returning False for this legacy 16-bit
# procedural-noise source. It is a secondary noise input and Unity recreates the
# modulation in shader/particle parameters, so do not crash the whole batch for
# it. Keep the omission explicit in the report.
UNSUPPORTED_TEXTURES = {"T_Voronoi_Cells_01"}

rep = Report("paragon_fxexport")

if os.path.isdir(OUT):
    shutil.rmtree(OUT)
for path in (TEXTURES, MESHES, REFERENCE):
    os.makedirs(path, exist_ok=True)


def class_name(data):
    try:
        return str(data.asset_class_path.asset_name)
    except Exception:  # UE 5.1 compatibility
        return str(data.asset_class)


def relative_parts(data):
    package = str(data.package_name)
    rel = package[len(ROOT):].strip("/")
    parts = rel.split("/")
    return parts[:-1], parts[-1]


def output_path(base, folders, name, extension):
    folder = os.path.join(base, *folders)
    os.makedirs(folder, exist_ok=True)
    return os.path.join(folder, name + extension)


def export_task(asset, filename, exporter, options=None):
    task = unreal.AssetExportTask()
    task.set_editor_property("object", asset)
    task.set_editor_property("filename", filename)
    task.set_editor_property("automated", True)
    task.set_editor_property("prompt", False)
    task.set_editor_property("replace_identical", True)
    task.set_editor_property("exporter", exporter)
    if options is not None:
        task.set_editor_property("options", options)
    try:
        ok = bool(unreal.Exporter.run_asset_export_task(task))
    except Exception as exc:  # noqa: BLE001
        rep.log("export raised %s: %r" % (filename, exc))
        return False
    return ok and os.path.isfile(filename) and os.path.getsize(filename) > 0


fbx_options = unreal.FbxExportOption()
for key, value in (
    ("fbx_export_compatibility", unreal.FbxExportCompatibility.FBX_2020),
    ("ascii", False),
    ("force_front_x_axis", False),
    ("level_of_detail", False),
    ("vertex_color", True),
    ("collision", False),
):
    try:
        fbx_options.set_editor_property(key, value)
    except Exception as exc:  # noqa: BLE001
        rep.log("FBX option %s unavailable: %r" % (key, exc))


registry = unreal.AssetRegistryHelpers.get_asset_registry()
assets = registry.get_assets_by_path(ROOT, recursive=True)
rep.set("asset_count", len(assets))

counts = {}
exported = {"textures": [], "meshes": [], "reference": []}
failed = []

for data in assets:
    kind = class_name(data)
    counts[kind] = counts.get(kind, 0) + 1
    folders, name = relative_parts(data)
    asset = data.get_asset()
    if asset is None:
        failed.append({"asset": str(data.package_name), "reason": "load failed"})
        continue

    ok = None
    if kind == "Texture2D":
        if name in UNSUPPORTED_TEXTURES:
            failed.append({"asset": str(data.package_name), "class": kind,
                           "reason": "legacy source format unsupported by PNG exporter"})
            continue
        path = output_path(TEXTURES, folders, name, ".png")
        unreal.log("NAN_FX_EXPORT texture %s" % str(data.package_name))
        ok = export_task(asset, path, unreal.TextureExporterPNG())
        if ok:
            exported["textures"].append(path)
    elif kind == "StaticMesh":
        path = output_path(MESHES, folders, name, ".fbx")
        unreal.log("NAN_FX_EXPORT mesh %s" % str(data.package_name))
        ok = export_task(asset, path, unreal.StaticMeshExporterFBX(), fbx_options)
        if ok:
            exported["meshes"].append(path)
    elif kind in ("ParticleSystem", "Material", "MaterialInstanceConstant",
                  "MaterialFunction"):
        path = output_path(REFERENCE, folders, name, ".t3d")
        unreal.log("NAN_FX_EXPORT reference %s" % str(data.package_name))
        ok = export_task(asset, path, unreal.ObjectExporterT3D())
        if ok:
            exported["reference"].append(path)

    if ok is False:
        failed.append({"asset": str(data.package_name), "class": kind,
                       "reason": "export failed"})

rep.set("classes", counts)
rep.set("exported", {key: len(value) for key, value in exported.items()})
rep.set("failed", failed)
rep.step("FX assets discovered", len(assets) > 0, "%d assets" % len(assets))
rep.step("textures exported", len(exported["textures"]) > 0,
         "%d files" % len(exported["textures"]))
rep.step("meshes exported", len(exported["meshes"]) > 0,
         "%d files" % len(exported["meshes"]))
rep.step("particle/material references exported", len(exported["reference"]) > 0,
         "%d files" % len(exported["reference"]))
rep.finish()
