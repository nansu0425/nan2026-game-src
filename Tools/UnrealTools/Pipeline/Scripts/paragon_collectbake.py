"""Collect the textures a MANUAL Bake RC pass produced and write them to disk.

Run through Pipeline\paragon.ps1 -Stage collectbake, after doing the five bakes
described in Pipeline/Output/Sevarog/MANUAL_BAKE.md.

Reads every Texture2D under /Game/ParagonWork/ManualBake/, works out which slot and
which map each one is from its name, and exports it as
Pipeline/Output/Sevarog/Bake/T_Sevarog_<Slot>_<D|BN|MRS>.hdr -- the names Unity's
`Tools/NAN2026/Sevarog/Build Materials From Bake` expects.

Radiance HDR rather than PNG, for two measured reasons: UE's TextureExporterPNG
writes float sources as 8-bit without converting (rainbow scanlines) and calls
appError outright on some formats, while export_texture2d always writes HDR. The
8-bit conversion happens in Unity, where each map's colour space is known.

Naming is matched loosely on purpose. Bake RC names its output after the target mesh
plus the map type, and dictating exact asset names would just be one more thing to
get wrong by hand.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_collectbake")

# Where to look for the manual bake's output. `_GENERATED` is where Modeling Mode
# puts auto-named assets by default, so it is scanned too rather than making the
# textures get moved by hand first. Note they only exist on disk once SAVED -- an
# unsaved Bake RC result lives in memory and vanishes with the editor.
SOURCE_PKGS = [
    "/Game/ParagonWork/ManualBake",
    "/Game/ParagonWork/_GENERATED",
]
OUT_DIR = os.path.join(cfg.pipeline_dir("Output", "Sevarog"), "Bake")

SLOTS = ["Torso", "Shoulders", "Arms", "Dress", "Hammer"]

# Bake RC's own map names, longest first so "BaseColor" cannot be shadowed by a
# shorter accidental match.
MAP_KEYS = [
    ("packedmrs", "MRS"),
    ("packed_mrs", "MRS"),
    ("mrs", "MRS"),
    ("basecolor", "D"),
    ("base_color", "D"),
    ("albedo", "D"),
    ("tangentnormal", "BN"),
    ("normal", "BN"),
    ("emissive", "E"),
]

os.makedirs(OUT_DIR, exist_ok=True)

# Clear first. Leftovers from the scripted bake are garbage (correct UV islands,
# noise inside) and would otherwise be picked up by the Unity step as if they were
# this run's output.
cleared = []
for f in os.listdir(OUT_DIR):
    p = os.path.join(OUT_DIR, f)
    if os.path.isfile(p):
        os.remove(p)
        cleared.append(f)
rep.step("cleared %d stale files" % len(cleared), True, cleared or "none")

roots = [p for p in SOURCE_PKGS if EAL.does_directory_exist(p)]
rep.set("roots_scanned", roots)
if not roots:
    rep.fail("none of %s exist. Bake RC results only reach disk once SAVED -- "
             "select them in the Content Browser and Save, or File > Save All, "
             "before closing the editor." % SOURCE_PKGS)
    rep.step("source folder exists", False, str(SOURCE_PKGS))
    rep.finish()
    raise SystemExit  # noqa: F821  -- report is the signal; ps1 reads it


def classify(name):
    low = name.lower()
    slot = next((s for s in SLOTS if s.lower() in low), None)
    kind = next((k for key, k in MAP_KEYS if key in low), None)
    return slot, kind


def export(asset, stem):
    fn = getattr(getattr(unreal, "RenderingLibrary", None), "export_texture2d", None)
    if fn is None:
        return 0, "RenderingLibrary.export_texture2d not available"
    try:
        fn(None, asset, OUT_DIR, stem)
    except Exception as e:                                       # noqa: BLE001
        return 0, str(e)

    # It writes <stem> with no extension; name it for what it is.
    raw = os.path.join(OUT_DIR, stem)
    out = raw + ".hdr"
    if os.path.isfile(raw):
        if os.path.isfile(out):
            os.remove(out)
        os.rename(raw, out)
    return (os.path.getsize(out) if os.path.isfile(out) else 0), None


found = {}
skipped = []
seen_assets = []
paths = []
for root in roots:
    paths.extend(EAL.list_assets(root, True, False) or [])
for path in paths:
    asset = EAL.load_asset(path.split(".")[0])
    if not isinstance(asset, unreal.Texture2D):
        continue
    name = asset.get_name()
    seen_assets.append(name)
    slot, kind = classify(name)
    if slot is None or kind is None:
        skipped.append({"asset": name, "slot": slot, "map": kind})
        continue
    stem = "T_Sevarog_%s_%s" % (slot, kind)
    size, err = export(asset, stem)
    entry = {"asset": name, "file": stem + ".hdr", "bytes": size}
    if err:
        entry["error"] = err
    found.setdefault(slot, {})[kind] = entry
    rep.step("%s %s" % (slot, kind), size > 1024,
             err or ("%.2f MB" % (size / 1048576.0)))

rep.set("collected", found)
rep.set("skipped", skipped)
rep.set("texture_assets_seen", seen_assets)
if skipped:
    rep.log("이름으로 슬롯/맵을 알 수 없어 건너뛴 것: %s"
            % ", ".join(s["asset"] for s in skipped))

# Every slot needs at least base colour to be worth assembling; the normal map is
# the one Bake RC can legitimately refuse, so it is not required here.
complete = [s for s in SLOTS if "D" in found.get(s, {})]
rep.set("slots_with_base_color", complete)
rep.step("all %d slots have base colour" % len(SLOTS), len(complete) == len(SLOTS),
         "%d/%d: %s" % (len(complete), len(SLOTS), ", ".join(complete) or "none"))

rep.log("다음: Unity 에서 Tools/NAN2026/Sevarog/Build Materials From Bake")
rep.finish()
