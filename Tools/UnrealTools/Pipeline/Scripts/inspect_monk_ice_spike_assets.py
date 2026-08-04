"""Report the source IceSpike material and texture formats without exporting."""

import json
import os

import unreal


REPORT_PATH = (
    r"C:\Users\USER\Desktop\MakeGame\nan2026-game\Library"
    r"\MonkIceSpikeUnrealInspect.json"
)


def name_of(parameter):
    info = parameter.get_editor_property("parameter_info")
    return str(info.get_editor_property("name"))


def inspect_texture(asset_path):
    texture = unreal.EditorAssetLibrary.load_asset(asset_path)
    if texture is None:
        return {"ok": False, "asset": asset_path}
    result = {
        "ok": True,
        "asset": asset_path,
        "class": texture.get_class().get_name(),
        "size": [
            int(texture.blueprint_get_size_x()),
            int(texture.blueprint_get_size_y()),
        ],
    }
    for property_name in (
        "compression_settings",
        "srgb",
        "virtual_texture_streaming",
        "lod_group",
        "filter",
    ):
        try:
            result[property_name] = str(
                texture.get_editor_property(property_name)
            )
        except Exception as error:
            result[property_name] = "ERROR: " + str(error)
    return result


def inspect_material(asset_path):
    material = unreal.EditorAssetLibrary.load_asset(asset_path)
    if material is None:
        return {"ok": False, "asset": asset_path}
    parent = material.get_editor_property("parent")
    result = {
        "ok": True,
        "asset": asset_path,
        "parent": parent.get_path_name() if parent is not None else None,
        "textures": {},
        "scalars": {},
        "vectors": {},
    }
    for value in material.get_editor_property("texture_parameter_values"):
        texture = value.get_editor_property("parameter_value")
        result["textures"][name_of(value)] = (
            texture.get_path_name() if texture is not None else None
        )
    for value in material.get_editor_property("scalar_parameter_values"):
        result["scalars"][name_of(value)] = float(
            value.get_editor_property("parameter_value")
        )
    for value in material.get_editor_property("vector_parameter_values"):
        color = value.get_editor_property("parameter_value")
        result["vectors"][name_of(value)] = [
            float(color.r),
            float(color.g),
            float(color.b),
            float(color.a),
        ]
    return result


report = {
    "engine": unreal.SystemLibrary.get_engine_version(),
    "project": unreal.Paths.project_dir(),
    "exporter_classes": sorted(
        name for name in dir(unreal) if "TextureExporter" in name
    ),
    "material": inspect_material(
        "/Game/Ice_Magic/Materials/Ice/MI_Ice_Magic_Ice2"
    ),
    "height": inspect_texture(
        "/Game/Ice_Magic/Textures/Noise/T_Ice_Magic_Noise_3_height"
    ),
    "normal": inspect_texture(
        "/Game/Ice_Magic/Textures/Noise/T_Ice_Magic_Noise_3_normal"
    ),
}
os.makedirs(os.path.dirname(REPORT_PATH), exist_ok=True)
with open(REPORT_PATH, "w", encoding="utf-8") as output:
    json.dump(report, output, ensure_ascii=False, indent=2)
unreal.log("MONK_ICE_INSPECT_REPORT " + REPORT_PATH)
