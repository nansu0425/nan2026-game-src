"""Smoke test: confirm the headless editor starts, Python runs, and the
assets/plugins this pipeline depends on are actually present."""
import unreal

print("=== UE PYTHON SMOKE TEST ===")
print("engine version :", unreal.SystemLibrary.get_engine_version())
print("project dir    :", unreal.Paths.project_dir())

# plugin / module availability
for cls in ("IKRigController", "IKRetargeterController", "IKRetargetBatchOperation",
            "AnimSequenceExporterFBX", "SkeletalMeshExporterFBX", "FbxExportOption",
            "AssetImportTask", "FbxImportUI"):
    print("  %-28s %s" % (cls, "OK" if hasattr(unreal, cls) else "MISSING"))

# target mannequin assets
EAL = unreal.EditorAssetLibrary
for path, expect in (("/Game/Characters/Mannequins/Meshes/SK_Mannequin", unreal.Skeleton),
                     ("/Game/Characters/Mannequins/Meshes/SKM_Manny_Simple", unreal.SkeletalMesh),
                     ("/Game/Characters/Mannequins/Meshes/SKM_Quinn_Simple", unreal.SkeletalMesh)):
    if not EAL.does_asset_exist(path):
        print("  %-58s MISSING" % path)
        continue
    a = EAL.load_asset(path)
    print("  %-58s %s %s" % (path, type(a).__name__,
                             "OK" if isinstance(a, expect) else "!! EXPECTED %s" % expect.__name__))

skm = EAL.load_asset("/Game/Characters/Mannequins/Meshes/SKM_Manny_Simple")
if skm:
    sk = skm.get_editor_property("skeleton")
    bones = sk.get_editor_property("bone_tree") if sk else None
    print("SKM_Manny_Simple skeleton:", sk.get_name() if sk else None,
          "| bone_tree entries:", len(bones) if bones is not None else "n/a")

print("=== SMOKE TEST DONE ===")
