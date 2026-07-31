"""Paths, asset names and run options shared by every stage of the pipeline.

Run options come from Pipeline/Work/run_options.json, written by run.ps1.
Environment variables do not reliably reach UE's embedded Python, so a file is
used instead. Options are read once at import so every derived constant below
reflects the current run.
"""
import os, sys, json

DEFAULT_SOURCE_DIR = r"C:\Assets"
DEFAULT_SOURCE_NAME = "RollCombat"

_DEFAULTS = {
    "source_dir": DEFAULT_SOURCE_DIR,
    "source_name": DEFAULT_SOURCE_NAME,
    "with_mesh": False,
    # NOTE: there is deliberately no "in_place" option. Disabling the
    # retargeter's Root Motion op does NOT produce in-place animation -- it
    # only stops `root` moving while the Pelvis Motion op keeps reproducing the
    # source's global pelvis motion, so the travel leaks onto `pelvis`
    # (measured: root 0cm / pelvis 430-498cm). Keep the travel on `root`, where
    # a downstream tool can strip it cleanly.
    # Replacement for the RETARGET_PREFIX on exported *file* names (asset names
    # in UE are unaffected). "" strips it: A_Manny_Roll_Combat_F_0 ->
    # Roll_Combat_F_0. None keeps the asset name as-is.
    "export_prefix": None,
}


def project_dir():
    """Absolute path of the .uproject folder (works inside and outside UE)."""
    try:
        import unreal
        return os.path.abspath(
            unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir()))
    except ImportError:
        return os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))


def pipeline_dir(*parts):
    return os.path.join(project_dir(), "Pipeline", *parts)


def repo_root(*parts):
    """Repository root. This project lives at <repo>/Tools/UnrealTools/.

    The retarget target comes out of the Unity project rather than out of a
    committed .uasset, so the pipeline has to be able to look upwards. If this
    tool is ever moved, this is the one function that has to move with it.
    """
    return os.path.join(os.path.abspath(os.path.join(project_dir(), "..", "..")), *parts)


def options_file():
    return pipeline_dir("Work", "run_options.json")


def load_options():
    opts = dict(_DEFAULTS)
    try:
        with open(options_file(), "r", encoding="utf-8") as f:
            loaded = json.load(f)
        opts.update({k: v for k, v in loaded.items() if v is not None})
    except (OSError, ValueError):
        pass
    return opts


def save_options(**kwargs):
    opts = dict(_DEFAULTS)
    opts.update({k: v for k, v in kwargs.items() if v is not None})
    os.makedirs(pipeline_dir("Work"), exist_ok=True)
    with open(options_file(), "w", encoding="utf-8") as f:
        json.dump(opts, f, indent=1)
    return opts


OPTIONS = load_options()
SOURCE_NAME = OPTIONS["source_name"]
SOURCE_DIR = OPTIONS["source_dir"]
WITH_MESH = bool(OPTIONS["with_mesh"])
EXPORT_PREFIX = OPTIONS.get("export_prefix")   # None = keep asset name, "" = strip


def export_file_name(asset_name):
    """Asset name -> exported file stem, applying the optional prefix swap."""
    if EXPORT_PREFIX is not None and asset_name.startswith(RETARGET_PREFIX):
        return EXPORT_PREFIX + asset_name[len(RETARGET_PREFIX):]
    return asset_name

# ------------------------------------------------------------------- disk
INPUT_DIR = lambda: pipeline_dir("Input")
WORK_DIR = lambda: pipeline_dir("Work")
LOGS_DIR = lambda: pipeline_dir("Logs")
OUTPUT_DIR = lambda: pipeline_dir("Output", SOURCE_NAME)
PROXY_FBX = lambda: os.path.join(WORK_DIR(), "SKM_%s_Proxy.fbx" % SOURCE_NAME)


def source_files():
    """Source FBX files, in stable order. Pipeline/Input wins over source_dir.

    Either location may also be a single .fbx file, which is what makes
    `-Source "C:\\Assets\\Roar.fbx"` pick out one clip from a folder of many.
    """
    for d in (INPUT_DIR(), SOURCE_DIR):
        if not d:
            continue
        if os.path.isfile(d) and d.lower().endswith(".fbx"):
            return [os.path.abspath(d)]
        if os.path.isdir(d):
            files = sorted(f for f in os.listdir(d) if f.lower().endswith(".fbx"))
            if files:
                return [os.path.join(d, f) for f in files]
    return []


_PROFILE = ("unset",)


def source_profile():
    """Measured facts about the source skeleton (see source_profile.py).

    Parsed once per process from the first source FBX: which bone is the root,
    whether the file already carries a skinned mesh, which axis is up. Stages
    branch on these instead of on a hard-coded character shape.
    """
    global _PROFILE
    if _PROFILE == ("unset",):
        here = os.path.dirname(os.path.abspath(__file__))
        if here not in sys.path:
            sys.path.insert(0, here)
        import source_profile as _sp
        _PROFILE = _sp.profile_for(source_files())
    return _PROFILE


# ------------------------------------------------------------- UE content
CONTENT_ROOT = "/Game/Retarget"
SOURCE_PKG = "%s/Source/%s" % (CONTENT_ROOT, SOURCE_NAME)
SOURCE_ANIM_PKG = "%s/Anims" % SOURCE_PKG
RIGS_PKG = "%s/Rigs" % CONTENT_ROOT
RETARGETERS_PKG = "%s/Retargeters" % CONTENT_ROOT
RETARGETED_PKG = "%s/Retargeted/%s" % (CONTENT_ROOT, SOURCE_NAME)

# The SkeletalMesh that hosts the source skeleton. Either a synthesised proxy
# (animation-only source) or the source's own skinned mesh (Mixamo and friends);
# stage 2 decides which, and everything downstream only needs the asset.
SOURCE_MESH_ASSET = "%s/SKM_%s_Source" % (SOURCE_PKG, SOURCE_NAME)

# Scoped by batch name, like IK_SOURCE_ASSET and RTG_ASSET below. An unscoped
# "IK_Mannequin" survives the first batch and is then held by that batch's
# retargeter, so stage 3's delete-then-create fails on the *second* batch:
#   LogAssetTools: Error: The asset 'IK_Mannequin' already exists in package ...
# The rig is cheap to rebuild (auto-characterized from the target mesh), so one
# per batch costs nothing and keeps runs independent.
IK_TARGET_ASSET = "%s/IK_Mannequin_%s" % (RIGS_PKG, SOURCE_NAME)
IK_SOURCE_ASSET = "%s/IK_%s" % (RIGS_PKG, SOURCE_NAME)
RTG_ASSET = "%s/RTG_%s_To_Mannequin" % (RETARGETERS_PKG, SOURCE_NAME)

# --------------------------------------------------------------- target rig
# The target is imported from the Unity project's own mannequin FBX, not from a
# committed .uasset. Two reasons, both measured:
#
# * It is what Unity actually binds. UE's exporter writes only the bones the
#   SkeletalMesh references -- 89 of SK_Mannequin's 161; the 72 it drops are
#   Control Rig correctives (`*_correctiveRoot_*`, `*_twistCor_*`, `bicep`,
#   `knee`, `weapon_*`). Targeting the .uasset leaves an unstated assumption
#   that the export is lossless over those 89. Targeting the FBX removes it.
# * Nothing has to be committed. fbx_probe on the repo file reports 90 nodes
#   (89 bones + the mesh node), MESH=YES, a zero-length stack whose t=0 IS the
#   bind pose, and UE4/UE5 template match 100% -- so it imports directly as a
#   SkeletalMesh with no proxy and none of the frame-0 reference pose trap that
#   forced the proxy on the source side.
TARGET_MESH_FBX = lambda: repo_root(
    "Assets", "Characters", "Manny", "Models", "Default", "SKM_Manny_Simple.fbx")

# Scoped by batch name for the same reason IK_TARGET_ASSET is: an unscoped asset
# survives the first batch, gets held by that batch's retargeter, and makes the
# next batch's delete-then-create fail. One import per batch costs seconds and
# keeps runs independent -- which also means the stale-Skeleton hazard that cost
# two full runs on the source side cannot recur here.
TARGET_PKG = "%s/Target/%s" % (CONTENT_ROOT, SOURCE_NAME)
TARGET_MESH_ASSET = "%s/SKM_Manny_Target" % TARGET_PKG
TARGET_SKELETON_ASSET = "%s_Skeleton" % TARGET_MESH_ASSET   # UE names it on import
TARGET_MESH_FBX_NAME = "SKM_Manny_Simple.fbx"

# ------------------------------------------------------------------ naming
SOURCE_ANIM_PREFIX = "A_Src_"     # imported, still on the source skeleton
RETARGET_PREFIX = "A_Manny_"      # retargeted onto the UE5 mannequin


def clip_name(fbx_filename):
    """'Roll_Combat_F_0_Seq.FBX' -> 'Roll_Combat_F_0'.

    Every source clip is internally named "Unreal Take", so the file name is the
    only thing distinguishing them; asset names must come from here.
    """
    base = os.path.splitext(os.path.basename(fbx_filename))[0]
    for suffix in ("_Seq", "_seq"):
        if base.endswith(suffix):
            base = base[: -len(suffix)]
    return base


# ---------------------------------------------------------------- expected
# Measured from the source set at run time rather than hard-coded, so a
# different character can be pushed through without editing this file.
def expected_source_root():
    """Root bone name the imported source skeleton must have, from the FBX."""
    p = source_profile()
    return p.root_bone if p else None


def expected_clip_count():
    return len(source_files())
