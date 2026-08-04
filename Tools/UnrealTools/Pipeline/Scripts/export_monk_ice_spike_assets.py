"""Export the Monk IceSpike mesh/textures and report MI_Ice_Magic_Ice2.

Run with the source project's matching UnrealEditor-Cmd so virtual /Game paths
resolve against the original Ice Magic content.
"""

import json
import os

import unreal


REPO_ROOT = r"C:\Users\USER\Desktop\MakeGame\nan2026-game"
OUTPUT_ROOT = os.path.join(
    REPO_ROOT,
    "Assets",
    "Monk",
    "Resources",
    "VFX",
    "IceMagic",
    "IceSpike",
)
REPORT_PATH = os.path.join(
    REPO_ROOT,
    "Library",
    "MonkIceSpikeUnrealExport.json",
)


def export_asset(asset_path, filename, exporter_type):
    asset = unreal.EditorAssetLibrary.load_asset(asset_path)
    if asset is None:
        return {"ok": False, "asset": asset_path, "error": "load failed"}

    os.makedirs(os.path.dirname(filename), exist_ok=True)
    task = unreal.AssetExportTask()
    task.object = asset
    task.filename = filename
    task.automated = True
    task.prompt = False
    task.selected = False
    task.replace_identical = True
    task.exporter = exporter_type()
    if exporter_type == unreal.StaticMeshExporterFBX:
        options = unreal.FbxExportOption()
        options.set_editor_property("collision", False)
        options.set_editor_property("level_of_detail", False)
        options.set_editor_property("force_front_x_axis", False)
        task.set_editor_property("options", options)
    ok = bool(unreal.Exporter.run_asset_export_task(task))
    return {
        "ok": ok and os.path.isfile(filename),
        "asset": asset_path,
        "output": filename,
        "size": os.path.getsize(filename) if os.path.isfile(filename) else 0,
    }


def parameter_name(value):
    info = value.get_editor_property("parameter_info")
    return str(info.get_editor_property("name"))


def inspect_material_instance(asset_path):
    material = unreal.EditorAssetLibrary.load_asset(asset_path)
    if material is None:
        return {"ok": False, "asset": asset_path, "error": "load failed"}

    result = {
        "ok": True,
        "asset": asset_path,
        "parent": None,
        "textures": {},
        "scalars": {},
        "vectors": {},
    }
    parent = material.get_editor_property("parent")
    if parent is not None:
        result["parent"] = parent.get_path_name()

    for value in material.get_editor_property("texture_parameter_values"):
        texture = value.get_editor_property("parameter_value")
        result["textures"][parameter_name(value)] = (
            texture.get_path_name() if texture is not None else None
        )
    for value in material.get_editor_property("scalar_parameter_values"):
        result["scalars"][parameter_name(value)] = float(
            value.get_editor_property("parameter_value")
        )
    for value in material.get_editor_property("vector_parameter_values"):
        color = value.get_editor_property("parameter_value")
        result["vectors"][parameter_name(value)] = [
            float(color.r),
            float(color.g),
            float(color.b),
            float(color.a),
        ]
    return result


def main():
    mesh_output = os.path.join(
        OUTPUT_ROOT,
        "Mesh",
        "SM_Ice_Magic_Crystal3.fbx",
    )
    texture_dir = os.path.join(OUTPUT_ROOT, "Textures")
    report = {
        "engine": unreal.SystemLibrary.get_engine_version(),
        "project": unreal.Paths.project_dir(),
        "exports": [],
        "material": inspect_material_instance(
            "/Game/Ice_Magic/Materials/Ice/MI_Ice_Magic_Ice2"
        ),
    }
    report["exports"].append(
        export_asset(
            "/Game/Ice_Magic/Mesh/SM_Ice_Magic_Crystal3",
            mesh_output,
            unreal.StaticMeshExporterFBX,
        )
    )
    report["exports"].append(
        export_asset(
            "/Game/Ice_Magic/Textures/Noise/T_Ice_Magic_Noise_3_height",
            os.path.join(texture_dir, "T_Ice_Magic_Noise_3_height.png"),
            unreal.TextureExporterPNG,
        )
    )
    report["exports"].append(
        export_asset(
            "/Game/Ice_Magic/Textures/Noise/T_Ice_Magic_Noise_3_normal",
            os.path.join(texture_dir, "T_Ice_Magic_Noise_3_normal.png"),
            unreal.TextureExporterPNG,
        )
    )

    os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
    with open(REPORT_PATH, "w", encoding="utf-8") as output:
        json.dump(report, output, ensure_ascii=False, indent=2)
    unreal.log("MONK_ICE_EXPORT_REPORT " + REPORT_PATH)
    unreal.log(json.dumps(report, ensure_ascii=False))


main()
