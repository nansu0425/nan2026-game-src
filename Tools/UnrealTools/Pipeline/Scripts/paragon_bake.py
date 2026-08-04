"""Bake Sevarog's layered base-skin material down to flat textures, per slot.

Run through Pipeline\paragon.ps1 -Stage bake.

⚠ THIS STAGE DOES NOT PRODUCE USABLE TEXTURES. Use -Stage prepbake, then the manual
Bake RC pass in Pipeline/Output/Sevarog/MANUAL_BAKE.md, then -Stage collectbake.

BakeTextureFromRenderCaptures writes the correct UV islands and fills them with
rainbow scanline noise. The islands land exactly right and a normal map's area
OUTSIDE them is the correct neutral blue, so UV handling, slot splitting and the
export path are all fine -- only the sampled pixels are garbage. Ruled out by
measurement, each on its own run:

  * renderer -- identical noise from UnrealEditor-Cmd and from the full editor
    driven by -ExecCmds=py (a real renderer, verified in the log)
  * capture cameras -- an empty `cameras` array produces NO maps at all, so they
    are mandatory; 6 built by MeshSampling.compute_render_capture_cameras_for_box
    produce noise
  * capture resolution -- the cameras' own int `resolution` (default 256) vs the
    bake's GeometryScriptBakeResolution enum; matched at 2048, still noise
  * target mesh construction -- trimmed DynamicMesh, untrimmed whole mesh, and
    per-slot StaticMesh assets built by prepbake (which fixed the separate
    "invalid tangents" refusal and got 4 of 5 slots baking with normal maps)
  * output path -- UE's PNG exporter, UE's HDR exporter decoded by hand, and
    Blender reading the same HDR all render the same noise, so the readers agree
    and the stored data is what is wrong

The code is kept because prepbake shares its findings and because the failure is
worth being able to reproduce.

Why per slot (measured, not assumed):

  * The base skin owns no albedo/normal at all. Each of the 5 visible material
    slots resolves to one 1024 mask plus ~25 tiny 32x32 helpers, and the surface
    comes out of the shared material layers under Characters/Global (457 MB).
    So the look has to be rendered down, not copied (paragon_matprobe.json).
  * All 6 slots occupy the FULL 0-1 range of UV0, and UV1 is a degenerate dummy
    where every vertex sits at (0,1) (measured in Unity). One bake pass over the
    whole mesh would therefore write five different materials into the same
    texels. Baking one slot at a time is what keeps them apart.

Cost of that choice, recorded here so it is not rediscovered later: 5 texture
sets instead of 1, i.e. 5 Unity materials against rule 12's "1, at most 2".
For a single boss instance that is 5 draw calls, which is not the expensive part
-- the textures are, and those are controlled by resolution, not by slot count.

Known limitation: render capture photographs the actor from outside and projects
onto UVs, so surfaces that are hidden in the reference pose (under the robe,
beneath overlapping armour) receive whatever the capture saw instead of their
own material. That is inherent to the technique, not a bug to fix here.

The exported *_MRS.png is UE's packed Metallic/Roughness/Specular. It stays out
of Assets/ on purpose -- Unity wants Metallic in R and Smoothness in A, so a
separate conversion produces the _MS map the importer expects.
"""
import os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unreal
import pipeline_config as cfg
from ue_report import Report

EAL = unreal.EditorAssetLibrary
rep = Report("paragon_bake")

SEVAROG = "/Game/ParagonSevarog/Characters/Heroes/Sevarog"
MESH_PATH = SEVAROG + "/Meshes/Sevarog"
BAKE_PKG = "/Game/ParagonWork/Bake"
OUT_DIR = os.path.join(cfg.pipeline_dir("Output", "Sevarog"), "Bake")
os.makedirs(OUT_DIR, exist_ok=True)

# Clear the folder first. A crashed earlier run left Torso PNGs behind, and the
# next run's size check read them as its own success while four other slots had
# produced nothing -- the report said OK for a slot this run had not written.
_cleared = 0
for _f in os.listdir(OUT_DIR):
    _p = os.path.join(OUT_DIR, _f)
    if os.path.isfile(_p):
        os.remove(_p)
        _cleared += 1
rep.step("cleared %d stale bake files" % _cleared, True, "none" if not _cleared else _cleared)

# Slot index -> short name used in the texture file names. Slot 5 is M_invis, an
# intentionally invisible slot (it is also why LOD4 has 5 sections, not 6), so it
# is not baked.
SLOTS = [(0, "Torso"), (1, "Shoulders"), (2, "Arms"), (3, "Dress"), (4, "Hammer")]

# Total slots on the mesh, invisible one included -- the delete loop has to sweep
# every id, not just the ones being baked.
SLOT_COUNT = 6

# Diagnostic: bake the mesh WHOLE, with no per-slot trimming, and only the first
# slot's file names.
#
# What it decides: every bake so far has written correct UV islands filled with
# scanline noise -- in the commandlet and in the full editor, with invented capture
# cameras and with the tool's own. The one thing common to all of them is that the
# target mesh was built by deleting five sixths of its triangles, and the baker
# already asserted once on exactly that invariant
# (TargetMeshUVCharts->Num() == TargetMesh->TriangleCount(), MeshMapBaker.cpp:221).
# If an untrimmed mesh bakes clean, the trimming is the cause and the fix is to
# split the mesh upstream instead. If it is still noise, render capture does not
# work here at all and the remaining routes are manual or a different skin.
NO_SPLIT = False

# Bake onto the per-slot StaticMesh assets that -Stage prepbake builds, instead of
# trimming a DynamicMesh here.
#
# Two reasons, both from measurement. A StaticMesh asset computes normals and
# tangents at build time, and "TargetMesh has invalid tangents" is what made the
# baker refuse (running recompute_normals/compute_tangents on the DynamicMesh did
# not satisfy it). And the trimming this replaces is the step the baker already
# asserted on once. Those targets are the same meshes the manual Bake RC pass uses,
# and their triangle counts match Unity's per-submesh measurement exactly.
USE_STATIC_TARGETS = True
TARGET_PKG = "/Game/ParagonWork/Targets"

# Request the normal map?
#
# The baker rejects it -- "TargetMesh has invalid tangents so the requested normal
# map cannot be baked" -- and that one complaint aborts the WHOLE bake, base colour
# and packed-MRS included. Running recompute_normals and compute_tangents on the
# extracted mesh first does not satisfy it (both report success; the warning is
# unchanged). Off until that is solved, so the maps that do work can ship: a boss
# at quarter-view distance reads mostly from albedo and roughness.
BAKE_NORMAL = True

BAKE_RES = unreal.GeometryScriptBakeResolution.RESOLUTION1024
SAMPLES = unreal.GeometryScriptBakeSamplesPerPixel.SAMPLE4

# Capture resolution has to be stated twice, in two different types, and the two
# MUST agree: GeometryScriptBakeRenderCaptureOptions.render_capture_resolution is a
# GeometryScriptBakeResolution enum, while each GeometryScriptRenderCaptureCamera
# carries its own plain-int `resolution` (default 256).
#
# Earlier runs set the enum to 2048 and left the cameras at their 256 default. Every
# baked map then came out as correct UV islands filled with rainbow scanlines --
# which is what reading a 256-wide capture with a 2048-wide stride looks like.
CAPTURE_RES_PX = 2048
CAPTURE_RES = unreal.GeometryScriptBakeResolution.RESOLUTION2048


# --------------------------------------------------------------- dispatch help
def pick(candidates, what):
    """First (class, method) pair that exists. Logs the miss list on failure.

    The Geometry Script libraries rename functions between engine builds and a
    wrong guess costs a full editor relaunch, so every call site that is not
    already pinned by paragon_bakeprobe.json goes through here.
    """
    tried = []
    for cls_name, fn_name in candidates:
        cls = getattr(unreal, cls_name, None)
        if cls is None:
            tried.append("%s (no class)" % cls_name)
            continue
        fn = getattr(cls, fn_name, None)
        if fn is None:
            tried.append("%s.%s" % (cls_name, fn_name))
            continue
        rep.log("dispatch %s -> %s.%s" % (what, cls_name, fn_name))
        return fn
    rep.set("dispatch_miss_%s" % what, tried)
    raise RuntimeError("no candidate found for %s; tried %s" % (what, tried))


def dump_surface():
    """Always record the libraries this stage reaches into.

    If a dispatch misses, this is what turns the next attempt into a fix rather
    than another guess.
    """
    surface = {}
    for name in ("GeometryScript_Materials", "GeometryScript_MeshSelection",
                 "GeometryScript_MeshEdits", "GeometryScript_MeshDecomposition",
                 "GeometryScript_AssetUtils", "GeometryScript_NewAssetUtils",
                 "GeometryScript_MeshQueries", "GeometryScript_MeshRepair",
                 "EditorActorSubsystem",
                 "EditorLevelLibrary", "EditorLoadingAndSavingUtils",
                 "LevelEditorSubsystem", "DynamicMeshPool"):
        cls = getattr(unreal, name, None)
        surface[name] = (sorted(n for n in dir(cls) if not n.startswith("_"))
                         if cls is not None else "missing")
    rep.set("library_surface", surface)


dump_surface()


# ------------------------------------------------------------------- the world
# A -run=pythonscript commandlet has no loaded map, and render capture needs
# actors in one.
def ensure_map():
    fn = pick([("EditorLoadingAndSavingUtils", "new_blank_map")], "new_blank_map")
    return fn(False)


def spawn_actor(mesh):
    """Spawn a SkeletalMeshActor and put the mesh on it.

    `spawn_actor_from_object` is the obvious call and it does not work here: it
    picks the actor class from the editor's actor-factory list, which a
    commandlet does not populate, so it returns nothing and only says so in the
    engine log ("LogUtils: Warning: SpawnActorFromObject. No actor was spawned."
    -- measured, both via EditorActorSubsystem and EditorLevelLibrary). Naming
    the class removes the factory from the path.
    """
    sub = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    actor = sub.spawn_actor_from_class(
        unreal.SkeletalMeshActor, unreal.Vector(0, 0, 0), unreal.Rotator(0, 0, 0))
    if actor is None:
        raise RuntimeError("spawn_actor_from_class(SkeletalMeshActor) returned None")

    comp = actor.skeletal_mesh_component
    if comp is None:
        raise RuntimeError("spawned actor has no skeletal_mesh_component")

    assigned = False
    for setter in ("set_skeletal_mesh_asset", "set_skeletal_mesh"):
        fn = getattr(comp, setter, None)
        if fn is None:
            continue
        try:
            fn(mesh)
            assigned = True
            rep.log("mesh assigned via %s" % setter)
            break
        except Exception as e:                                  # noqa: BLE001
            rep.log("%s failed: %s" % (setter, e))
    if not assigned:
        # Last resort: the property itself.
        for prop in ("skeletal_mesh_asset", "skeletal_mesh"):
            try:
                comp.set_editor_property(prop, mesh)
                assigned = True
                rep.log("mesh assigned via property %s" % prop)
                break
            except Exception as e:                              # noqa: BLE001
                rep.log("property %s failed: %s" % (prop, e))
    if not assigned:
        raise RuntimeError("could not put the skeletal mesh on the component")

    # Verify rather than trust -- an actor carrying no mesh would bake a blank
    # texture set and look like a subtle quality problem instead of a failure.
    mats = comp.get_materials() if hasattr(comp, "get_materials") else []
    rep.set("spawned_actor", {
        "name": str(actor.get_name()),
        "material_count": len(mats),
        "materials": [m.get_path_name() if m else None for m in mats],
    })
    if not mats:
        raise RuntimeError("component reports no materials -- mesh not really assigned")
    return actor


def new_dynamic_mesh():
    pool_cls = getattr(unreal, "DynamicMeshPool", None)
    if pool_cls is not None:
        try:
            return pool_cls().request_mesh()
        except Exception as e:                                  # noqa: BLE001
            rep.log("DynamicMeshPool failed: %s" % e)
    return unreal.new_object(unreal.DynamicMesh)


# ------------------------------------------------------------------- run it
mesh = EAL.load_asset(MESH_PATH)
rep.step("mesh loaded", mesh is not None, MESH_PATH)

try:
    ensure_map()
    rep.step("blank map created", True, "ok")
except Exception as exc:                                        # noqa: BLE001
    rep.fail("blank map: %r" % exc, exc)
    rep.step("blank map created", False, repr(exc))

actor = None
try:
    actor = spawn_actor(mesh)
    rep.step("actor spawned", actor is not None, str(actor.get_name()) if actor else "none")
except Exception as exc:                                        # noqa: BLE001
    rep.fail("spawn actor: %r" % exc, exc)
    rep.step("actor spawned", False, repr(exc))


def uv_set_count(dyn):
    for fn_name in ("get_num_uv_sets",):
        fn = getattr(unreal.GeometryScript_MeshQueries, fn_name, None)
        if fn is None:
            continue
        try:
            v = fn(dyn)
            if isinstance(v, tuple):
                ints = [x for x in v if isinstance(x, int) and not isinstance(x, bool)]
                return ints[-1] if ints else -1
            return int(v)
        except Exception:                                       # noqa: BLE001
            pass
    return -1


def read_whole_mesh():
    """Extract the skeletal mesh as a DynamicMesh that still has UVs and material ids.

    The LOD type is searched, not chosen. Forcing RENDER_DATA produced a mesh with
    the right 51,034 vertices and `VtxUVs 0` / no material ids (measured via
    get_mesh_info_string), which silently made every bake a no-op: there were no
    UVs to write into and no ids to split slots by. Both attributes are
    preconditions here, so the extraction is validated instead of assumed.
    """
    fn = pick([("GeometryScript_AssetUtils", "copy_mesh_from_skeletal_mesh")],
              "copy_from_skeletal")
    attempts = []
    for lod_type in (unreal.GeometryScriptLODType.SOURCE_MODEL,
                     unreal.GeometryScriptLODType.MAX_AVAILABLE,
                     unreal.GeometryScriptLODType.HI_RES_SOURCE_MODEL,
                     unreal.GeometryScriptLODType.RENDER_DATA):
        dyn = new_dynamic_mesh()
        opts = unreal.GeometryScriptCopyMeshFromAssetOptions()
        lod = unreal.GeometryScriptMeshReadLOD()
        lod.set_editor_property("lod_type", lod_type)
        lod.set_editor_property("lod_index", 0)
        try:
            dyn = _unwrap(fn(mesh, dyn, opts, lod), dyn)
        except Exception as e:                                  # noqa: BLE001
            attempts.append("%s -> error %s" % (lod_type, e))
            continue
        uvs = uv_set_count(dyn)
        sample = sample_material_ids(dyn)
        attempts.append("%s -> tris=%d uvSets=%s sampledIds=%s"
                        % (lod_type, tri_count(dyn), uvs, sample))
        if uvs > 0 and sample:
            rep.set("lod_extraction_attempts", attempts)
            rep.set("lod_type_used", str(lod_type))
            return dyn
    rep.set("lod_extraction_attempts", attempts)
    raise RuntimeError("no LOD type gave UVs and material ids: %s" % attempts)


def sample_material_ids(dyn):
    """Distinct material ids seen at a few triangles -- a presence check, not a census.

    `get_all_triangle_material_i_ds` returns a GeometryScriptIndexList that reads
    back empty through the Python wrapper, which cost several runs by looking
    exactly like "this mesh has no material ids". The per-triangle query does
    work: it returns (material_id, has_material_ids) and gave 0/1/2/3 across the
    mesh (measured). Nothing downstream needs the full census -- the slot count
    is known -- so this only has to prove the attribute is there.
    """
    fn = getattr(unreal.GeometryScript_Materials, "get_triangle_material_id", None)
    if fn is None:
        return []
    seen = []
    total = tri_count(dyn)
    step = max(1, (total // 12) if total > 0 else 1)
    for tri in range(0, max(total, 1), step):
        try:
            res = fn(dyn, tri)
        except Exception:                                       # noqa: BLE001
            continue
        mid, has = (res[0], res[1]) if isinstance(res, tuple) and len(res) > 1 \
            else (res, True)
        if has and int(mid) not in seen:
            seen.append(int(mid))
    return sorted(seen)


def tri_count(dyn):
    """Triangle count, or -1 if this build names the query something else.

    Used only as a guard, so an unknown name must not stop the bake.
    """
    for cls_name, fn_name in (("GeometryScript_MeshQueries", "get_triangle_count"),
                              ("GeometryScript_MeshQueries", "get_num_triangle_i_ds"),
                              ("GeometryScript_MeshQueries", "get_num_triangle_ids")):
        cls = getattr(unreal, cls_name, None)
        fn = getattr(cls, fn_name, None) if cls is not None else None
        if fn is None:
            continue
        try:
            v = fn(dyn)
            return int(v[0]) if isinstance(v, tuple) else int(v)
        except Exception:                                       # noqa: BLE001
            continue
    return -1


def _unwrap(result, dyn):
    """Geometry Script wrappers return the mesh, or (mesh, out-params...)."""
    if isinstance(result, tuple):
        return result[0] if result and result[0] is not None else dyn
    return result if result is not None else dyn


def keep_only_material(dyn, keep_id, slot_count):
    """Delete every triangle that is not on material slot `keep_id`.

    Signature is pinned from the engine's own docstring:
      delete_triangles_by_material_id(target_mesh, material_id,
          defer_change_notifications=False, debug=None) -> (DynamicMesh, num_deleted)

    No histogram is needed -- the slot count comes from the SkeletalMesh -- and
    `num_deleted` is returned so an ineffective delete cannot pass silently the
    way it did when the id census read back empty.
    """
    delete = pick([("GeometryScript_Materials", "delete_triangles_by_material_id")],
                  "delete_by_material")
    deleted = {}
    for mid in range(slot_count):
        if mid == keep_id:
            continue
        res = delete(dyn, mid)
        if isinstance(res, tuple):
            dyn = res[0] if res[0] is not None else dyn
            deleted[mid] = int(res[1]) if len(res) > 1 else -1
        else:
            dyn = res if res is not None else dyn
            deleted[mid] = -1
    return dyn, deleted


def compact(dyn):
    """Close triangle-id gaps and drop orphaned vertices before baking.

    Required, not hygiene. Deleting triangles leaves id gaps and unreferenced
    vertices, and the baker asserts on exactly that:

      Ensure condition failed: TargetMeshUVCharts->Num() == TargetMesh->TriangleCount()
      [MeshMapBaker.cpp:221]

    which took the whole editor down mid-bake. CopyMeshFromSkeletalMesh already
    warns about unused vertices on this mesh before any deletion, so the source is
    not compact either.
    """
    for cls_name, fn_name in (("GeometryScript_MeshRepair", "compact_mesh"),
                              ("GeometryScript_MeshEdits", "compact_mesh"),
                              ("GeometryScript_MeshRepair", "compact_mesh_vertices")):
        cls = getattr(unreal, cls_name, None)
        fn = getattr(cls, fn_name, None) if cls is not None else None
        if fn is None:
            continue
        try:
            out = _unwrap(fn(dyn), dyn)
            rep.log("compacted via %s.%s" % (cls_name, fn_name))
            return out
        except Exception as e:                                   # noqa: BLE001
            rep.log("%s.%s failed: %s" % (cls_name, fn_name, e))
    rep.log("no compact function found -- baker may assert")
    return dyn


def ensure_tangents(dyn):
    """Compute normals+tangents on the extracted mesh before baking.

    Without this the bake refuses outright and says so once, quietly, in the engine
    log:

      BakeTextureFromRenderCaptures: TargetMesh has invalid tangents so the
      requested normal map cannot be baked

    and then produces NO maps at all -- not just no normal map. CopyMeshFromAsset's
    `request_tangents` defaults to true and is evidently not enough for a skeletal
    mesh, which also arrives carrying vertices no triangle references.
    """
    done = []
    for cls_name, fn_name, opt_cls in (
            ("GeometryScript_Normals", "recompute_normals", "GeometryScriptCalculateNormalsOptions"),
            ("GeometryScript_Normals", "compute_tangents", "GeometryScriptTangentsOptions"),
            ("GeometryScript_Normals", "set_mesh_tangents", "GeometryScriptTangentsOptions")):
        cls = getattr(unreal, cls_name, None)
        fn = getattr(cls, fn_name, None) if cls is not None else None
        if fn is None:
            continue
        opts = None
        oc = getattr(unreal, opt_cls, None)
        if oc is not None:
            opts = oc()
        for args in ((dyn, opts), (dyn,)):
            try:
                dyn = _unwrap(fn(*[a for a in args if a is not None]), dyn)
                done.append("%s.%s" % (cls_name, fn_name))
                break
            except Exception as e:                              # noqa: BLE001
                rep.log("%s.%s(%d args) failed: %s" % (cls_name, fn_name, len(args), e))
    rep.set("tangent_steps", done)
    if not done:
        rep.set("tangent_functions_available",
                sorted(n for n in dir(getattr(unreal, "GeometryScript_Normals", object))
                       if not n.startswith("_")))
    return dyn


def has_id_gaps(dyn):
    fn = getattr(unreal.GeometryScript_MeshQueries, "get_has_triangle_id_gaps", None)
    if fn is None:
        return None
    try:
        v = fn(dyn)
        if isinstance(v, tuple):
            bools = [x for x in v if isinstance(x, bool)]
            return bools[-1] if bools else None
        return bool(v)
    except Exception:                                           # noqa: BLE001
        return None


def camera_makers():
    """Every Geometry Script function that looks like it builds capture cameras.

    `GeometryScriptBakeRenderCaptureOptions.cameras` defaults to an EMPTY array,
    and the previous run produced no maps at all (`has_*` all False) -- consistent
    with "nothing was captured because there was nowhere to capture from". The
    struct `GeometryScriptRenderCaptureCamerasForBoxOptions` exists, so a maker
    should too; its home library is not documented, so find it.
    """
    found = []
    for name in sorted(n for n in dir(unreal) if n.startswith("GeometryScript_")):
        cls = getattr(unreal, name, None)
        if cls is None:
            continue
        for fn_name in dir(cls):
            low = fn_name.lower()
            if "camera" in low or "cameras_for_box" in low:
                found.append("%s.%s" % (name, fn_name))
    rep.set("camera_maker_candidates", found)
    return found


def make_cameras(dyn):
    """Build capture cameras around the mesh, or return [] if this build has none."""
    box_fn = None
    for full in camera_makers():
        cls_name, fn_name = full.split(".", 1)
        if "for_box" in fn_name.lower() or "cameras" in fn_name.lower():
            box_fn = (cls_name, fn_name)
            break
    if box_fn is None:
        rep.log("no camera maker found -- leaving cameras empty")
        return []

    bbox_fn = pick([("GeometryScript_MeshQueries", "get_mesh_bounding_box")], "bbox")
    bbox = bbox_fn(dyn)
    if isinstance(bbox, tuple):
        bbox = bbox[0]

    cls = getattr(unreal, box_fn[0])
    fn = getattr(cls, box_fn[1])
    opts_cls = getattr(unreal, "GeometryScriptRenderCaptureCamerasForBoxOptions", None)
    opts = opts_cls() if opts_cls is not None else None
    if opts is not None:
        # The cameras' own resolution has to match the bake's
        # render_capture_resolution; leaving this at its 256 default while the bake
        # asked for 2048 is what produced scanline noise. See CAPTURE_RES_PX.
        for k, v in (("resolution", CAPTURE_RES_PX),
                     ("field_of_view_degrees", 45.0),
                     ("view_from_box_faces", True)):
            try:
                opts.set_editor_property(k, v)
            except Exception as e:                              # noqa: BLE001
                rep.log("camera option %s rejected: %s" % (k, e))
        rep.set("camera_options", {
            "resolution": opts.get_editor_property("resolution"),
            "fov": opts.get_editor_property("field_of_view_degrees"),
        })
    rep.log("camera maker: %s.%s" % box_fn)
    for args in ((bbox, opts), (bbox,), (opts, bbox)):
        try:
            res = fn(*[a for a in args if a is not None])
            cams = res[0] if isinstance(res, tuple) else res
            n = len(cams) if hasattr(cams, "__len__") else -1
            rep.set("cameras_built", n)
            return cams
        except Exception as e:                                  # noqa: BLE001
            rep.log("camera maker args %s failed: %s" % (len(args), e))
    return []


def bake_options(cameras=None):
    o = unreal.GeometryScriptBakeRenderCaptureOptions()
    if cameras:
        try:
            o.set_editor_property("cameras", cameras)
        except Exception as e:                                  # noqa: BLE001
            rep.log("setting cameras failed: %s" % e)
    for k, v in (("base_color_map", True),
                 ("normal_map", BAKE_NORMAL),
                 ("packed_mrs_map", True),
                 # Emissive stays OFF. Its baked texture is the one whose format
                 # makes TextureExporterPNG call appError, killing the editor
                 # after the rest of the bake has already succeeded. Sevarog's
                 # soul glow can be added as a material constant if the look
                 # needs it -- cheaper than risking the whole run for it.
                 ("emissive_map", False),
                 ("opacity_map", False),
                 ("subsurface_color_map", False),
                 ("metallic_map", False),
                 ("roughness_map", False),
                 ("specular_map", False),
                 ("resolution", BAKE_RES),
                 ("render_capture_resolution", CAPTURE_RES),
                 ("render_capture_anti_aliasing", True),
                 ("samples_per_pixel", SAMPLES)):
        try:
            o.set_editor_property(k, v)
        except Exception as e:                                  # noqa: BLE001
            rep.log("bake option %s rejected: %s" % (k, e))
    return o


def export_texture(tex, stem):
    """Persist the baked texture as an asset, then write it out as a PNG.

    Two dead ends are already ruled out, both by crash:

    * `TextureExporterPNG` on the EMISSIVE map calls appError, not an error
      return -- `Assertion failed: SupportsTexture(Texture)`
      [EditorFactories.cpp:4698] -- and takes the editor down with the finished
      bake. Base colour, normal and packed-MRS export through the same path
      fine, so emissive is simply not baked (see bake_options).
    * `RenderingLibrary.export_texture2d` survives but always writes Radiance
      HDR regardless of the texture's format (verified: the files began
      `#?RADIANCE` and were 1024*1024*4 + 51 bytes), which Unity cannot import
      as a colour/normal map.
    """
    asset_path = "%s/%s" % (BAKE_PKG, stem)
    make = pick([("GeometryScript_NewAssetUtils", "create_new_texture2d_asset")],
                "new_texture_asset")
    opts = unreal.GeometryScriptCreateNewTexture2DAssetOptions()
    opts.set_editor_property("overwrite_if_exists", True)
    made = make(tex, asset_path, opts)
    asset = made[0] if isinstance(made, tuple) else made

    info = {"asset_path": asset_path, "asset_created": asset is not None}
    if asset is None:
        # The transient texture has no source data, which is exactly what the
        # exporter asserts on. Keep the .uasset-less bake and report.
        info["skipped"] = "create_new_texture2d_asset returned None"
        return None, 0, info

    try:
        EAL.save_asset(asset_path)
    except Exception as e:                                       # noqa: BLE001
        info["save_error"] = str(e)

    # Radiance HDR, not PNG. The baked maps are float, and TextureExporterPNG
    # writes them as 8-bit without converting: the file opens, the UV islands land
    # in the right place, and every scanline is rainbow noise (verified by eye on
    # T_Sevarog_Torso_D.png). The emissive map's format makes the same exporter
    # assert outright. export_texture2d always writes HDR, which for float source
    # data is the lossless option -- the 8-bit conversion happens in Unity, where
    # the colour space per map is known.
    fn = getattr(getattr(unreal, "RenderingLibrary", None), "export_texture2d", None)
    if fn is None:
        info["skipped"] = "RenderingLibrary.export_texture2d not available"
        return None, 0, info

    try:
        fn(None, asset, OUT_DIR, stem)
    except Exception as e:                                       # noqa: BLE001
        info["export_error"] = str(e)

    # It writes <file_name> with no extension; name it for what it is.
    raw = os.path.join(OUT_DIR, stem)
    out = raw + ".hdr"
    if os.path.isfile(raw):
        if os.path.isfile(out):
            os.remove(out)
        os.rename(raw, out)

    size = os.path.getsize(out) if os.path.isfile(out) else 0
    info["hdr_bytes"] = size
    return out, size, info


results = {}
if actor is not None:
    bake_fn = None
    try:
        bake_fn = pick([("GeometryScript_Bake", "bake_texture_from_render_captures")],
                       "bake_render_captures")
    except Exception as exc:                                    # noqa: BLE001
        rep.fail("bake dispatch: %r" % exc, exc)

    source_actors = [actor]
    identity = unreal.Transform()
    target_options = unreal.GeometryScriptBakeTargetMeshOptions()
    target_options.set_editor_property("target_uv_layer", 0)

    for slot_id, slot_name in (SLOTS[:1] if NO_SPLIT else SLOTS):
        entry = {"slot_id": slot_id}
        try:
            if USE_STATIC_TARGETS:
                target_path = "%s/SM_Sevarog_%s" % (TARGET_PKG, slot_name)
                sm = EAL.load_asset(target_path)
                if sm is None:
                    raise RuntimeError(
                        "no target at %s -- run -Stage prepbake first" % target_path)
                dyn = new_dynamic_mesh()
                dyn = _unwrap(unreal.GeometryScript_AssetUtils.copy_mesh_from_static_mesh(
                    sm, dyn, unreal.GeometryScriptCopyMeshFromAssetOptions(),
                    unreal.GeometryScriptMeshReadLOD()), dyn)
                entry["target_asset"] = target_path
                entry["tris_after"] = tri_count(dyn)
                entry["uv_sets"] = uv_set_count(dyn)
            else:
                dyn = read_whole_mesh()
                entry["tris_before"] = tri_count(dyn)
                entry["uv_sets"] = uv_set_count(dyn)
            if USE_STATIC_TARGETS:
                pass
            elif NO_SPLIT:
                entry["split"] = "skipped (NO_SPLIT diagnostic)"
                dyn = compact(dyn)
                entry["tris_after"] = tri_count(dyn)
            else:
                dyn, deleted = keep_only_material(dyn, slot_id, SLOT_COUNT)
                entry["deleted_per_slot"] = deleted
                entry["tris_after_delete"] = tri_count(dyn)
                entry["id_gaps_before_compact"] = has_id_gaps(dyn)
                dyn = compact(dyn)
                entry["tris_after"] = tri_count(dyn)
                entry["id_gaps_after_compact"] = has_id_gaps(dyn)
            # An empty target bakes a blank texture set, which reads downstream as
            # a subtle quality problem rather than a failure. Refuse it here.
            if entry["tris_after"] == 0:
                raise RuntimeError("slot %d left 0 triangles after trimming" % slot_id)
            # No camera override. `cameras` defaults to an empty array and the
            # tool builds its own set from render_capture_resolution -- earlier runs
            # filled it by guessing at any Geometry Script function with "camera" in
            # the name, fed it permuted arguments, and got 6 of something back. The
            # bake then wrote correct UV islands full of scanline noise in BOTH the
            # commandlet and the full editor, which rules the renderer out and
            # leaves those invented cameras as the thing never tested at its default.
            # Cameras are NOT optional. Leaving `cameras` empty produced no maps at
            # all (has_* all False, measured) -- the tool does not synthesise a
            # default set. They just have to agree with the bake's capture
            # resolution, which is what CAPTURE_RES_PX now enforces.
            dyn = ensure_tangents(dyn)
            cams = make_cameras(dyn)
            entry["cameras"] = len(cams) if hasattr(cams, "__len__") else -1
            textures = bake_fn(dyn, identity, target_options, source_actors,
                               bake_options(cams))
            files = {}
            wanted_maps = [("base_color_map", "D"), ("packed_mrs_map", "MRS")]
            if BAKE_NORMAL:
                wanted_maps.insert(1, ("normal_map", "BN"))
            for prop, suffix in wanted_maps:
                has = textures.get_editor_property("has_" + prop)
                if not has:
                    files[suffix] = "not produced"
                    continue
                tex = textures.get_editor_property(prop)
                stem = "T_Sevarog_%s_%s" % (slot_name, suffix)
                path, size, info = export_texture(tex, stem)
                files[suffix] = {"file": os.path.basename(path) if path else None,
                                 "bytes": size, "info": info}
            entry["maps"] = files
            ok = any(isinstance(v, dict) and v.get("bytes", 0) > 1024
                     for v in files.values())
            rep.step("bake %s" % slot_name, ok, files)
        except Exception as exc:                                # noqa: BLE001
            rep.fail("bake %s: %r" % (slot_name, exc), exc)
            rep.step("bake %s" % slot_name, False, repr(exc))
            entry["error"] = repr(exc)
        results[slot_name] = entry

rep.set("bakes", results)
rep.set("output_dir", OUT_DIR)
rep.finish()
