"""Stage 8 -- prove the retarget actually happened, by re-parsing the exported FBX.

The central check is deliberately discriminating: the source and target skeletons
disagree in two mutually exclusive ways, so a file cannot pass both ways round.

  not retargeted -> source cosmetic bones (hair_/scarf_/tail_/earring_) survive
                    and UE5-only bones (spine_04/spine_05/neck_02/*_twist_02_*)
                    are absent
  retargeted     -> exactly the reverse

Bone *count* is not asserted against SK_Mannequin's full 161 bones: UE's FBX
exporter writes only the bones SKM_Manny_Simple actually references (89), and it
does so identically for the mesh and the animations. What matters for Unity is
that every animated bone exists in the mesh FBX at the *same path*, so that is
what gets checked when the mesh FBX is present.

Runs outside UE on the bundled Python:
  python verify_output.py [<output_dir>] [<source_dir>]
"""
import os, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fbx_probe import Scene, probe, collect, UE5_ONLY_BONES

COSMETIC_PREFIXES = ("hair_", "cloth_", "scarf", "tail_", "earring_", "ear_",
                     "breast_", "belt_acs", "shoulder_armor", "scroll_")

MESH_FBX_NAME = "SKM_Manny_Simple.fbx"
EXPECTED_ROOT = "root"
RETARGET_PREFIX = "A_Manny_"   # mirrors pipeline_config.RETARGET_PREFIX
TRAVEL_FLOOR_CM = 20.0     # below this a clip counts as stationary
TRAVEL_KEEP_RATIO = 0.5    # root must keep at least this share of the source travel
TRAVEL_LEAK_RATIO = 0.25   # pelvis must stay under this share of it


def source_paths(src_dir):
    """Source FBX list. `src_dir` may be a folder or a single .fbx file."""
    if not src_dir or not os.path.exists(src_dir):
        return []
    if os.path.isfile(src_dir):
        return [src_dir] if src_dir.lower().endswith(".fbx") else []
    return collect(src_dir)


def output_stem(fbx_path):
    """Source file name -> exported file stem (<clip>_Seq.FBX -> <clip>)."""
    stem = os.path.splitext(os.path.basename(fbx_path))[0]
    for suffix in ("_Seq", "_seq"):
        if stem.endswith(suffix):
            stem = stem[: -len(suffix)]
    return stem


def match_source_key(stem, source_travel):
    """Exported file stem -> its key in the source travel map, or None.

    They are not always the same string. Exports keep the `A_Manny_` asset
    prefix unless `-StripPrefix` is passed, so `Roar.fbx` becomes
    `A_Manny_Roar.fbx` while the source map is still keyed `Roar`. A plain
    dict lookup then misses, and the caller used to fall through to the
    "stationary clip" branch -- which asserts the *opposite* of what a
    travelling clip should do. Measured on Roar: root 34.3 / pelvis 0.0 cm,
    the textbook-correct result, reported as a failure.

    The prefix is literal here rather than imported from pipeline_config so
    this script keeps running outside UE, which is how it is invoked.
    """
    if stem in source_travel:
        return stem
    if stem.startswith(RETARGET_PREFIX):
        stripped = stem[len(RETARGET_PREFIX):]
        if stripped in source_travel:
            return stripped
    # -ExportPrefix can set an arbitrary prefix. Accept a suffix match only when
    # exactly one source could have produced this file; two would be a guess.
    hits = [k for k in source_travel if stem.endswith(k)]
    return hits[0] if len(hits) == 1 else None


def source_travel_map(src_dir):
    """{output stem -> horizontal travel of the source's own root bone}.

    The bone and the up axis both come from the file: a UE4-style source moves
    `root` across X/Y, a Mixamo source moves `mixamorig:Hips` across X/Z.
    """
    out = {}
    for f in source_paths(src_dir):
        s = Scene(f)
        root = s.roots[0] if s.roots else EXPECTED_ROOT
        out[output_stem(f)] = s.translation_travel(root)["horizontal"]
    return out

# Primary retarget chains -- these must survive, or the animation is unusable.
REQUIRED_BONES = [
    "root", "pelvis",
    "spine_01", "spine_02", "spine_03", "spine_04", "spine_05",
    "neck_01", "neck_02", "head",
    "clavicle_l", "upperarm_l", "upperarm_twist_01_l", "lowerarm_l",
    "lowerarm_twist_01_l", "hand_l",
    "clavicle_r", "upperarm_r", "lowerarm_r", "hand_r",
    "thigh_l", "calf_l", "foot_l", "ball_l",
    "thigh_r", "calf_r", "foot_r", "ball_r",
    "index_01_l", "middle_01_l", "ring_01_l", "pinky_01_l", "thumb_01_l",
    "index_01_r", "middle_01_r", "ring_01_r", "pinky_01_r", "thumb_01_r",
]


def bone_paths(scene, rootname=EXPECTED_ROOT):
    """bone name -> '/'-joined chain from `rootname` down to it."""
    out = {}
    for i in scene.bone_ids:
        chain, cur, seen = [], i, set()
        while cur in scene.bone_ids and cur not in seen:
            seen.add(cur)
            n = scene.models[cur][0]
            chain.append(n)
            if n == rootname:
                break
            cur = scene.parent_of.get(cur)
        if chain and chain[-1] == rootname:
            out[scene.models[i][0]] = "/".join(reversed(chain))
    return out


class Check:
    def __init__(self):
        self.rows, self.ok = [], True

    def add(self, name, ok, detail=""):
        self.rows.append((name, bool(ok), detail))
        if not ok:
            self.ok = False

    def report(self):
        width = min(70, max(len(n) for n, _, _ in self.rows))
        for n, ok, d in self.rows:
            print("  %-*s %-5s %s" % (width, n, "PASS" if ok else "FAIL", d))
        return self.ok


def verify(out_dir, src_dir=None):
    source_travel = source_travel_map(src_dir)
    files = [f for f in collect(out_dir) if f.lower().endswith(".fbx")]
    mesh_files = [f for f in files if os.path.basename(f).lower() == MESH_FBX_NAME.lower()]
    anim_files = sorted(f for f in files if f not in mesh_files)

    c = Check()
    print("verifying %d animation FBX (+%d mesh FBX) in %s\n"
          % (len(anim_files), len(mesh_files), out_dir))
    # exact count is asserted against the source set further down
    c.add("animation files present", len(anim_files) > 0, "%d files" % len(anim_files))
    if not anim_files:
        c.report()
        return False, {}

    mesh_paths = None
    if mesh_files:
        ms = Scene(mesh_files[0])
        mesh_paths = bone_paths(ms)
        print("reference mesh FBX: %s (%d bones under '%s')\n"
              % (os.path.basename(mesh_files[0]), len(mesh_paths), EXPECTED_ROOT))

    per_file, lengths, bone_counts = {}, {}, set()
    for f in anim_files:
        s = Scene(f)
        names = set(s.bone_names)
        lower = {n.lower() for n in names}
        base = os.path.basename(f)
        paths = bone_paths(s)

        ue5_present = [b for b in UE5_ONLY_BONES if b in lower]
        cosmetic = sorted(n for n in names if n.lower().startswith(COSMETIC_PREFIXES))
        missing_required = [b for b in REQUIRED_BONES if b not in names]
        length = s.stacks[0]["stop_sec"] if s.stacks else 0.0
        lengths[round(length, 4)] = lengths.get(round(length, 4), 0) + 1
        bone_counts.add(len(names))
        root_animated = EXPECTED_ROOT in s.by_name and s.by_name[EXPECTED_ROOT] in s.animated

        not_in_mesh, path_mismatch = [], {}
        if mesh_paths is not None:
            not_in_mesh = sorted(b for b in paths if b not in mesh_paths)
            path_mismatch = {b: (paths[b], mesh_paths[b])
                             for b in paths if b in mesh_paths and paths[b] != mesh_paths[b]}

        per_file[base] = {
            "bone_count": len(names), "roots": s.roots,
            "ue5_only_present": ue5_present, "cosmetic_leftovers": cosmetic,
            "missing_required": missing_required, "clip_count": len(s.stacks),
            "length": length, "root_animated": root_animated,
            "bones_not_in_mesh_fbx": not_in_mesh,
            "path_mismatches": len(path_mismatch),
            "pose": s.pose_report(),
        }

        c.add("%s: single root '%s'" % (base, EXPECTED_ROOT), s.roots == [EXPECTED_ROOT], s.roots)
        c.add("%s: UE5-only bones present (retarget landed)" % base,
              len(ue5_present) >= 5, ue5_present)
        c.add("%s: source cosmetic bones gone" % base, not cosmetic,
              cosmetic[:6] if cosmetic else "none")
        c.add("%s: all primary chain bones present" % base, not missing_required,
              missing_required or "%d/%d" % (len(REQUIRED_BONES), len(REQUIRED_BONES)))
        c.add("%s: exactly 1 clip" % base, len(s.stacks) == 1, len(s.stacks))
        c.add("%s: root bone animated" % base, root_animated, root_animated)

        # Where the travel sits decides whether a downstream in-place step can
        # work at all: stripping `root` curves only removes motion that is ON
        # `root`. Disabling the retargeter's Root Motion op silently moves the
        # travel to `pelvis`, which looks fine if you only measure `root`.
        root_t = s.translation_travel(EXPECTED_ROOT)["horizontal"]
        pelvis_t = s.translation_travel("pelvis")["horizontal"]
        per_file[base]["root_travel_cm"] = root_t
        per_file[base]["pelvis_travel_cm"] = pelvis_t

        stem = os.path.splitext(base)[0]
        key = match_source_key(stem, source_travel)
        expected = source_travel.get(key) if key else None

        # An unmatched file is its own failure. Falling through to the
        # stationary branch would assert the opposite of what a travelling clip
        # must do, and it would do so silently.
        if source_travel and key is None:
            c.add("%s: matched to a source clip" % base, False,
                  "stem '%s' matches none of %s" % (stem, sorted(source_travel)[:4]))

        if expected is not None and expected > TRAVEL_FLOOR_CM:
            c.add("%s: travel kept on root (>=%.0f%% of source)" % (base, TRAVEL_KEEP_RATIO * 100),
                  root_t >= TRAVEL_KEEP_RATIO * expected,
                  "root %.1f cm vs source %.1f cm" % (root_t, expected))
            c.add("%s: travel did NOT leak onto pelvis" % base,
                  pelvis_t <= TRAVEL_LEAK_RATIO * expected,
                  "pelvis %.1f cm (limit %.1f)" % (pelvis_t, TRAVEL_LEAK_RATIO * expected))
        else:
            c.add("%s: stationary clip stays stationary" % base,
                  root_t < TRAVEL_FLOOR_CM and pelvis_t < TRAVEL_FLOOR_CM,
                  "root %.1f / pelvis %.1f cm" % (root_t, pelvis_t))
        c.add("%s: pose upright" % base, s.pose_report().get("upright"),
              "%s cm" % s.pose_report().get("approx_height_cm"))
        if mesh_paths is not None:
            c.add("%s: every bone exists in mesh FBX" % base, not not_in_mesh, not_in_mesh or "all")
            c.add("%s: bone paths identical to mesh FBX" % base, not path_mismatch,
                  "%d mismatches" % len(path_mismatch) if path_mismatch else "0 mismatches")

    c.add("all animation files share one bone count", len(bone_counts) == 1, sorted(bone_counts))

    srcs = source_paths(src_dir)
    if srcs:
        src_lengths, src_heights = {}, set()
        for f in srcs:
            sc = Scene(f)
            if sc.stacks:
                k = round(sc.stacks[0]["stop_sec"], 4)
                src_lengths[k] = src_lengths.get(k, 0) + 1
            up = sc.up_axis
            zs = [sc.global_matrix(i)[up][3] for i in sc.bone_ids]
            if zs:
                src_heights.add(round(max(zs) - min(zs), 1))
        c.add("animation count matches the source set",
              sum(src_lengths.values()) == len(anim_files),
              "source=%d output=%d" % (sum(src_lengths.values()), len(anim_files)))
        c.add("clip lengths match the source clips", src_lengths == lengths,
              "source=%s output=%s" % (src_lengths, lengths))
        moving = sum(1 for v in source_travel.values() if v > TRAVEL_FLOOR_CM)
        print("\nsource clips with root travel: %d/%d (max %.1f cm)"
              % (moving, len(source_travel), max(source_travel.values() or [0])))
        print("source skeleton height(s): %s cm" % sorted(src_heights))

    ok = c.report()
    heights = sorted({round(v["pose"].get("approx_height_cm") or 0, 1) for v in per_file.values()})
    print("\nbone count per animation file: %s" % sorted(bone_counts))
    print("output skeleton height(s): %s cm" % heights)
    print("travel  root: %s cm" % sorted({round(v["root_travel_cm"], 1) for v in per_file.values()}))
    print("        pelvis: %s cm  (must stay small -- travel belongs on root)"
          % sorted({round(v["pelvis_travel_cm"], 1) for v in per_file.values()}))
    print("VERDICT: %s" % ("ALL CHECKS PASSED" if ok else "FAILURES ABOVE"))
    return ok, per_file


def main():
    here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out_dir = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "Output", "RollCombat")
    src_dir = sys.argv[2] if len(sys.argv) > 2 else r"C:\Assets"
    ok, data = verify(out_dir, src_dir)
    log_dir = os.path.join(here, "Logs")
    os.makedirs(log_dir, exist_ok=True)
    with open(os.path.join(log_dir, "verify_output.json"), "w", encoding="utf-8") as f:
        json.dump({"ok": ok, "files": data}, f, indent=1, ensure_ascii=False)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
