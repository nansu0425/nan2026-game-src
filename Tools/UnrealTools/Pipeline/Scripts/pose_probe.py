"""Does the candidate stand in the donor's A-pose? Measure, do not eyeball.

Run headless:
    blender -b --factory-startup --python pose_probe.py -- <donor.fbx> <candidate.fbx>

Prints a `POSE_JSON {...}` line and `POSE_OK` / `POSE_FAIL`. prep.ps1 calls it on the
mesh it just prepared, so a candidate in the wrong pose is caught in seconds instead
of after skinning, importing and playing a clip.

Why this check exists
---------------------
Weight transfer picks the nearest donor surface. If the candidate's arm is not where
the donor's arm is, the vertices there bind to whatever else is nearby and the joint
tears when it moves -- and none of it shows in the bind pose. The monk v1 pilot
measured (CHARACTER_PIPELINE.md section 4-3-3):

    palm plane rotated 83.2 deg (L) / 81.1 deg (R) from the donor's
    hand centre 15.2 cm behind the donor's
    arm 9.8 / 13.9 deg steeper than the donor's
    shoulder-to-hand length within 1.2%   <- proportions were fine, the pose was not

and the result was 26 finger bones carrying no weight plus a torn elbow.

Two things about the UE A-pose that a generator will not produce by default:
the palms face the thighs (not the camera), and the elbow is bent 141 deg so the
forearm swings ~19 cm forward. A mesh with straight arms in the frontal plane is
wrong on both counts.

How it measures
---------------
The candidate has no rig, so the palm has to come out of the geometry: fit a plane to
the vertices at the far end of each arm and take the thinnest principal axis. To show
that this is sound, the donor is measured BOTH ways -- geometrically and from its
`hand/index_01/middle_01/pinky_01` bones -- and the two agree within ~16 deg. That
cross-check is reported as `donor_method_agreement_deg`; if it ever grows, this
script is measuring the wrong thing and the thresholds are meaningless.

Where the thresholds come from
------------------------------
Measured against the two meshes whose behaviour is already known, so the limits are
not invented: the warrior is the only mesh in the repo authored on this skeleton that
deforms correctly (edge stretch p99 1.15, 0 edges over 3x), and monk v1 is the known
failure.

    metric              donor  warrior   monk v1
    palm plane          0.000    4.885    83.253
    hand depth (m)      0.000    0.014     0.152
    arm slope           0.000    6.450    13.937

Palm and depth separate the failure from the good mesh by more than ten times, so
they are hard failures. **Arm slope only separates them by 2.2x**, and it is the one
read from a crude vertex cluster rather than a fitted plane, so it warns and never
fails -- rejecting a usable mesh on that margin would cost more than it saves.
"""
import json
import math
import os
import sys

import bpy
import mathutils

V = mathutils.Vector

# Hand cluster: the outermost 18 cm along the arm's spread axis, which is a hand
# plus fingers on a 1.8 m figure.
HAND_SPAN = 0.18
# Arm cluster for the slope fit: outboard of the ribcage, above the hips.
ARM_X_MIN = 0.16
ARM_Z_FRAC = 0.55

# (warn, fail, hard). See the threshold table above: warn sits ~2x the warrior,
# fail ~5x, and the slope check is advisory because its margin is too thin to judge.
LIMIT_PALM_DEG = (15.0, 30.0, True)
LIMIT_HAND_DEPTH_M = (0.03, 0.06, True)
LIMIT_ARM_SLOPE_DEG = (9.0, 14.0, False)


# ------------------------------------------------------------------ geometry
def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)


def world_verts():
    out = []
    for o in bpy.data.objects:
        if o.type != "MESH":
            continue
        mw = o.matrix_world
        for v in o.data.vertices:
            out.append(mw @ v.co)
    return out


def axis_angle(a, b):
    """Angle between two undirected axes, 0..90. PCA signs are arbitrary."""
    d = abs(max(-1.0, min(1.0, a.normalized().dot(b.normalized()))))
    return math.degrees(math.acos(d))


def eigen_sym3(cov):
    """Jacobi eigen decomposition, ascending. Small and dependency-free."""
    A = [row[:] for row in cov]
    Q = [[1.0 if i == j else 0.0 for j in range(3)] for i in range(3)]
    for _ in range(60):
        p, q, best = 0, 1, 0.0
        for i in range(3):
            for j in range(i + 1, 3):
                if abs(A[i][j]) > best:
                    best, p, q = abs(A[i][j]), i, j
        if best < 1e-14:
            break
        theta = 0.5 * math.atan2(2 * A[p][q], A[q][q] - A[p][p])
        c, s = math.cos(theta), math.sin(theta)
        for k in range(3):
            akp, akq = c * A[k][p] - s * A[k][q], s * A[k][p] + c * A[k][q]
            A[k][p], A[k][q] = akp, akq
        for k in range(3):
            apk, aqk = c * A[p][k] - s * A[q][k], s * A[p][k] + c * A[q][k]
            A[p][k], A[q][k] = apk, aqk
        for k in range(3):
            qkp, qkq = c * Q[k][p] - s * Q[k][q], s * Q[k][p] + c * Q[k][q]
            Q[k][p], Q[k][q] = qkp, qkq
    out = [(A[i][i], V((Q[0][i], Q[1][i], Q[2][i])).normalized()) for i in range(3)]
    out.sort(key=lambda e: e[0])
    return out


def pca(points):
    n = len(points)
    c = V((0.0, 0.0, 0.0))
    for p in points:
        c += p
    c /= n
    cov = [[0.0] * 3 for _ in range(3)]
    for p in points:
        d = p - c
        for i in range(3):
            for j in range(3):
                cov[i][j] += d[i] * d[j]
    return c, eigen_sym3([[cov[i][j] / n for j in range(3)] for i in range(3)])


def measure(path):
    """Pose descriptors read from geometry alone -- works on an unrigged mesh."""
    load(path)
    wv = world_verts()
    if not wv:
        raise SystemExit("no mesh in %s" % path)
    zs = [v.z for v in wv]
    zmin, height = min(zs), max(zs) - min(zs)

    out = {"file": os.path.basename(path), "verts": len(wv), "height": height,
           "sides": {}}
    for side, sgn in (("l", 1.0), ("r", -1.0)):
        ext = max(v.x * sgn for v in wv)
        hand = [v for v in wv if v.x * sgn >= ext - HAND_SPAN]
        arm = [v for v in wv
               if v.x * sgn > ARM_X_MIN and v.z > zmin + ARM_Z_FRAC * height]
        if len(hand) < 40 or len(arm) < 100:
            raise SystemExit("%s: %s arm has too little geometry to measure "
                             "(hand %d, arm %d)" % (path, side, len(hand), len(arm)))
        hc, heig = pca(hand)
        _, aeig = pca(arm)
        adir = aeig[2][1]
        if adir.x * sgn < 0:
            adir = -adir
        out["sides"][side] = {
            "palm_normal": list(heig[0][1]),      # thinnest spread across the hand
            "hand_centre": list(hc),
            "arm_slope_deg": math.degrees(math.asin(max(-1.0, min(1.0, -adir.z)))),
        }
    return out


def donor_palm_from_bones():
    """Same quantity read from the rig, to show the geometric read is sound."""
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not arms:
        return None
    mw = arms[0].matrix_world
    B = {b.name: mw @ b.head_local for b in arms[0].data.bones}
    out = {}
    for side in ("l", "r"):
        need = ["hand_%s" % side, "index_01_%s" % side,
                "middle_01_%s" % side, "pinky_01_%s" % side]
        if any(k not in B for k in need):
            return None
        across = B["index_01_%s" % side] - B["pinky_01_%s" % side]
        along = B["middle_01_%s" % side] - B["hand_%s" % side]
        out[side] = list(across.cross(along).normalized())
    return out


# --------------------------------------------------------------------- main
def main():
    if "--" not in sys.argv:
        raise SystemExit("usage: blender -b --python pose_probe.py -- "
                         "<donor.fbx> <candidate>")
    argv = sys.argv[sys.argv.index("--") + 1:]
    donor_path, cand_path = argv[0], argv[1]

    donor = measure(donor_path)
    bones = donor_palm_from_bones()      # the donor scene is still loaded
    cand = measure(cand_path)

    report = {"donor": donor, "candidate": cand, "sides": {}, "worst": {}, "fail": []}

    if bones:
        agree = max(axis_angle(V(bones[s]), V(donor["sides"][s]["palm_normal"]))
                    for s in ("l", "r"))
        report["donor_method_agreement_deg"] = agree

    for side in ("l", "r"):
        d, c = donor["sides"][side], cand["sides"][side]
        report["sides"][side] = {
            "palm_deg": axis_angle(V(d["palm_normal"]), V(c["palm_normal"])),
            # forward is -Y; positive means the candidate's hand sits behind.
            "hand_depth_m": c["hand_centre"][1] - d["hand_centre"][1],
            "arm_slope_deg": c["arm_slope_deg"] - d["arm_slope_deg"],
        }

    checks = (("palm_deg", LIMIT_PALM_DEG, "deg", "palm plane vs donor"),
              ("hand_depth_m", LIMIT_HAND_DEPTH_M, "m", "hand depth vs donor"),
              ("arm_slope_deg", LIMIT_ARM_SLOPE_DEG, "deg", "arm slope vs donor"))
    for key, (warn, fail, hard), unit, label in checks:
        worst = max(abs(report["sides"][s][key]) for s in ("l", "r"))
        report["worst"][key] = worst
        over = worst > fail
        state = ("FAIL" if hard else "WARN") if over else ("WARN" if worst > warn else "ok")
        print("POSE %-4s %-22s %8.3f %-3s (warn %.2f, fail %.2f%s)"
              % (state, label, worst, unit, warn, fail,
                 "" if hard else ", advisory"))
        if over and hard:
            report["fail"].append(label)

    print("POSE_JSON " + json.dumps(report, separators=(",", ":")))
    print("POSE_FAIL" if report["fail"] else "POSE_OK")


main()
