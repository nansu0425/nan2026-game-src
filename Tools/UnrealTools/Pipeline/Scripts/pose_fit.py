"""Bend a generated mesh into the donor's A-pose, so weight transfer can work.

Run headless:
    blender -b --factory-startup --python pose_fit.py -- <donor.fbx> <cand.fbx> <out.fbx>

Prints `FIT_JSON {...}` and `FIT_OK` / `FIT_FAIL`. prep.ps1 runs it between the
alignment step and the pose gate, so the mesh the gate judges is the fitted one.

Why this exists
---------------
prep.ps1 used to reject a mis-posed candidate with "this is fixed at the concept
and generation steps, not here: the mesh has no rig to rotate". The first half is
what monk v2 disproved and the second half is what this script disproves.

Monk v1 was generated with `Elbows straight, palms facing inward`. v2 rewrote that
prompt from the measurement in CHARACTER_PIPELINE.md section 4-3-3 and went through
thirteen concepts. Measured on the prepared meshes:

    palm plane      83.2 deg -> 30.4 deg   (limit 30)     fixed by the prompt
    hand depth      15.2 cm  -> 13.3 cm    (limit 6)      barely moved

The depth comes from the UE A-pose bending the elbow 141 degrees, which swings the
forearm ~19 cm forward. An image generator does not draw that, and no rewording got
it to. The consequence is measurable in Unity: of 38 finger bones, monk v1 carries
weight on 12 and v2 on 14 -- index, middle and ring are empty on both hands, so the
whole hand rides on `hand_l/r` as one rigid lump and every clip that closes a fist
leaves the fingers splayed.

The candidate has no rig, but the *donor* does. Its joints say where the arm has to
go, so the arm can be moved there directly: three segment transforms per side,
blended along the arm, applied to the vertices. No rig on the candidate is needed
because the transform is read off the donor's.

Length is fitted, not just rotation
-----------------------------------
Monk v2's arm is ~3 cm shorter than the donor's. Rotating alone would still leave
the wrist ~7 cm off -- past the 6 cm gate and most of a hand's length -- so each
segment carries a uniform scale as well. That also does part of what section 2-2
lists as fix #2 for the proportion problem ("correct limb length by hand").

How the joints are found
------------------------
The donor's come from its bones. The candidate's cannot, so the arm is described by
its centreline, sampled on shells of constant distance from the shoulder joint.

Distance-from-shoulder, not arc length along the line, is the parameter throughout.
Arc length was tried first and is wrong here: the shell centroids wobble by a few
millimetres each (the hand's especially, where the fingers spread), every wobble
adds to the running total, and the donor's own 0.69 m arm measured 1.30 m. Radius
does not accumulate error -- a wobble moves a sample sideways, not further out --
and it is monotonic along any arm the elbow is not folded double.

The joints then sit at the same radius fractions the donor's own do. That
assumption is checked, not asserted: run the whole measurement on the donor and it
must land on the donor's bones. Reported as `donor_selftest_m`; distrust the result
if it grows. Measured: elbow 4.6 mm, wrist 10.5 mm, identical left and right.

What it bought
--------------
Monk v2 re-run through this step (CHARACTER_PIPELINE.md section 4-3-4):

    hand depth       13.3 cm -> 0.5 / 5.2 cm     gate limit 6, was failing
    palm plane       30.4 -> 23.2 / 24.8 deg     gate limit 30, was failing
    finger bones carrying weight     14/38 -> 32/38
    vertices driven by finger bones  1,065 -> 3,775

The six still empty are the right index and middle. That hand is not a mirror of
the left in the generated mesh -- it fits 2.3x worse (RMS 5.9 vs 2.6 cm) -- and no
rigid transform of a whole hand can fix fingers posed differently one from another.
That is a generation-step problem again, but a far smaller one than the elbow was.

Note what did NOT change: edge stretch under a clip went 1.34 to 1.46 (p99), i.e.
slightly worse, not better. Counting which bones sit at the ends of the stretched
edges says why, and it is neither of the two causes section 4-3-2 was weighing:
`pelvis | thumb_02_r` 360 edges, `lowerarm_twist_01_r | thigh_twist_01_r` 348 with a
worst edge of 189x. Torso cloth is bound to the HAND. The A-pose puts the hand right
beside the thigh and the transfer takes the nearest donor surface, so the sash finds
the hand instead of the hip.

That is a property of nearest-surface transfer, not of the mannequin, and it is why
the project is now trying generator auto-rigs for the monk (CHARACTER_PIPELINE.md
section 4-3-5). This script stays useful only on the mannequin path; if that path is
abandoned, so is this file.
"""
import json
import math
import os
import sys

import bpy
import mathutils

V = mathutils.Vector
M = mathutils.Matrix

# Centreline sampling: shells of this thickness, stepped at half their width so
# consecutive samples overlap and the line comes out smooth.
SHELL = 0.024
# Vertices used to BUILD the centreline are gated hard on x, because the torso sits
# right next to the shoulder and its centroid would drag the line inboard. Which
# vertices then MOVE is a separate, generous test (BELONG), so sleeves and wraps
# still come along.
TRACK_X_MARGIN = 0.02
# A vertex belongs to the arm if it is within this multiple of the local tube radius.
BELONG = 2.6
# Percentile of vertex radius taken as the arm's reach.
REACH_PCT = 0.995
# Hand cluster width for the palm measurement. Same value pose_probe.py uses, and
# it has to stay the same value -- see hand_frame.
HAND_SPAN = 0.18
# The pose gate's own hard limits, used here to normalise the hand-fit score.
# Keep in step with LIMIT_PALM_DEG / LIMIT_HAND_DEPTH_M in pose_probe.py.
LIMIT_PALM_DEG = 30.0
LIMIT_DEPTH_M = 0.06
# Steps in the hand-rotation search. Cheap (a few seconds) and the optimum is
# shallow, so sample it finely: at 20 steps the monk landed on 31.7 deg of palm
# against a 30 deg limit purely from grid coarseness.
HAND_BLEND_STEPS = 60
# Radius over which the deformation fades in from the shoulder, so the chest and
# the shoulder cap are not dragged with the arm.
SHOULDER_FADE = 0.13
# Blend half-width across a joint, in radius.
JOINT_BLEND = 0.05

SIDES = ("l", "r")


# ---------------------------------------------------------------- scene io
def load(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    else:
        bpy.ops.import_scene.fbx(filepath=path)


def meshes():
    return [o for o in bpy.data.objects if o.type == "MESH"]


def world_verts():
    out = []
    for o in meshes():
        mw = o.matrix_world
        for v in o.data.vertices:
            out.append(mw @ v.co)
    return out


def donor_joints():
    """Shoulder / elbow / wrist / fingertip and the palm normal, from the rig."""
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not arms:
        raise SystemExit("donor has no armature")
    a = arms[0]
    mw = a.matrix_world
    head = {b.name: mw @ b.head_local for b in a.data.bones}
    tail = {b.name: mw @ b.tail_local for b in a.data.bones}
    out = {}
    for s in SIDES:
        need = ["upperarm_%s" % s, "lowerarm_%s" % s, "hand_%s" % s,
                "index_01_%s" % s, "middle_01_%s" % s, "pinky_01_%s" % s,
                "middle_03_%s" % s]
        missing = [n for n in need if n not in head]
        if missing:
            raise SystemExit("donor is missing bones: %s" % ",".join(missing))
        across = head["index_01_%s" % s] - head["pinky_01_%s" % s]
        along = head["middle_03_%s" % s] - head["hand_%s" % s]
        # No fingertip here on purpose. `middle_03`'s tail is not a landmark: with
        # no leaf bones in the file Blender's importer invents a length for every
        # terminal bone, and it invents different ones left and right (0.65 vs
        # 0.69 m of reach on a symmetric donor). The fingertip is read off the
        # donor's own mesh instead, the same way the candidate's is.
        out[s] = {
            "shoulder": head["upperarm_%s" % s],
            "elbow": head["lowerarm_%s" % s],
            "wrist": head["hand_%s" % s],
            "palm_n": across.cross(along).normalized(),
        }
    return out


# ------------------------------------------------------------- centreline
def arm_candidates(verts, sgn, shoulder):
    """Cheap pre-filter so the per-vertex work does not walk the whole body.

    Everything outboard of a little inside the shoulder and not down at the legs.
    Generous on purpose -- this only has to be a superset of the arm.
    """
    out = []
    for i, v in enumerate(verts):
        if v.x * sgn < shoulder.x * sgn - 0.09:
            continue
        if v.z < shoulder.z - 0.75:
            continue
        out.append((i, v))
    return out


class Centreline(object):
    """Arm centre and arm radius as functions of distance from the shoulder."""

    def __init__(self, verts, shoulder):
        self.shoulder = shoulder.copy()
        rs = sorted((v - shoulder).length for v in verts)
        # Reach is a high percentile, not the maximum: one stray vertex must not
        # define where the hand ends, and the two meshes being compared have very
        # different densities (donor 48.7k, monk 26.8k).
        self.reach = rs[min(len(rs) - 1, int(len(rs) * REACH_PCT))]
        # The fingertip is taken from the vertices out there directly rather than
        # from the last centreline sample. Sampling thins out among the fingers,
        # so the last sample can sit well short of the tip -- which showed up as a
        # hand segment scaled 3.19x.
        tipv = [v for v in verts if (v - shoulder).length >= self.reach - SHELL]
        c = V((0.0, 0.0, 0.0))
        for v in tipv:
            c += v
        self.tip = c / max(1, len(tipv))

        rr_all = [(v, (v - shoulder).length) for v in verts]
        step = SHELL * 0.5
        pts = []
        r = step
        while r <= self.reach:
            sl = [v for v, rr in rr_all if abs(rr - r) <= SHELL * 0.5]
            if len(sl) >= 6:
                c = V((0.0, 0.0, 0.0))
                for v in sl:
                    c += v
                c /= len(sl)
                rad = sum((v - c).length for v in sl) / len(sl)
                pts.append([r, c, rad])
            r += step
        if len(pts) < 8:
            raise SystemExit("centreline has only %d samples" % len(pts))
        # One pass of 1-2-1 smoothing. The shells overlap already; this takes out
        # what is left, which matters because the segment transforms are built
        # from single samples.
        sm = [list(p) for p in pts]
        for i in range(1, len(pts) - 1):
            sm[i][1] = (pts[i - 1][1] + pts[i][1] * 2.0 + pts[i + 1][1]) / 4.0
            sm[i][2] = (pts[i - 1][2] + pts[i][2] * 2.0 + pts[i + 1][2]) / 4.0
        self.pts = sm

    def _lerp(self, r, col):
        p = self.pts
        if r <= p[0][0]:
            return p[0][col]
        if r >= p[-1][0]:
            return p[-1][col]
        for i in range(1, len(p)):
            if p[i][0] >= r:
                t = (r - p[i - 1][0]) / max(1e-9, p[i][0] - p[i - 1][0])
                a, b = p[i - 1][col], p[i][col]
                return a + (b - a) * t
        return p[-1][col]

    def centre(self, r):
        c = self._lerp(r, 1)
        return c.copy() if hasattr(c, "copy") else c

    def radius(self, r):
        return self._lerp(r, 2)


def arm_verts(cand, cl, shoulder):
    """(vertex index, radius) for everything that belongs to this arm."""
    out = []
    for i, v in cand:
        r = (v - shoulder).length
        if (v - cl.centre(r)).length > BELONG * cl.radius(r):
            continue
        out.append((i, r))
    return out


def measure_arm(cand, side, sgn, shoulder):
    strict = [v for _i, v in cand if v.x * sgn >= shoulder.x * sgn - TRACK_X_MARGIN]
    if len(strict) < 200:
        raise SystemExit("%s arm: only %d vertices outboard of the shoulder"
                         % (side, len(strict)))
    return Centreline(strict, shoulder)


# ---------------------------------------------------------------- fitting
def segment_xform(a0, a1, b0, b1):
    """Similarity taking segment a0->a1 onto b0->b1 (rotate, uniform scale, move).

    Defined only up to a spin about the segment axis; `rotation_difference` picks
    the shortest one. For the two arm segments that is what is wanted. For the hand
    the spin matters and `best_roll` supplies it.
    """
    u, w = (a1 - a0), (b1 - b0)
    lu, lw = u.length, w.length
    if lu < 1e-9 or lw < 1e-9:
        raise SystemExit("degenerate segment")
    u, w = u / lu, w / lw
    s = lw / lu
    return (M.Translation(b0) @ u.rotation_difference(w).to_matrix().to_4x4()
            @ M.Diagonal((s, s, s, 1.0)) @ M.Translation(-a0))


def blend(mats, weights):
    out = M.Diagonal((0.0, 0.0, 0.0, 0.0))
    for m, w in zip(mats, weights):
        if w <= 0.0:
            continue
        for i in range(4):
            for j in range(4):
                out[i][j] += m[i][j] * w
    return out


def ramp(x, lo, hi):
    if hi <= lo:
        return 1.0 if x >= hi else 0.0
    t = max(0.0, min(1.0, (x - lo) / (hi - lo)))
    return t * t * (3.0 - 2.0 * t)


def eigen3(cov):
    """Symmetric 3x3 eigen decomposition, ascending. Jacobi, dependency-free."""
    A = [row[:] for row in cov]
    Qm = [[1.0 if i == j else 0.0 for j in range(3)] for i in range(3)]
    for _ in range(60):
        p, q, best = 0, 1, 0.0
        for i in range(3):
            for j in range(i + 1, 3):
                if abs(A[i][j]) > best:
                    best, p, q = abs(A[i][j]), i, j
        if best < 1e-14:
            break
        th = 0.5 * math.atan2(2 * A[p][q], A[q][q] - A[p][p])
        c, s = math.cos(th), math.sin(th)
        for k in range(3):
            akp, akq = c * A[k][p] - s * A[k][q], s * A[k][p] + c * A[k][q]
            A[k][p], A[k][q] = akp, akq
        for k in range(3):
            apk, aqk = c * A[p][k] - s * A[q][k], s * A[p][k] + c * A[q][k]
            A[p][k], A[q][k] = apk, aqk
        for k in range(3):
            qkp, qkq = c * Qm[k][p] - s * Qm[k][q], s * Qm[k][p] + c * Qm[k][q]
            Qm[k][p], Qm[k][q] = qkp, qkq
    e = [(A[i][i], V((Qm[0][i], Qm[1][i], Qm[2][i])).normalized()) for i in range(3)]
    e.sort(key=lambda x: x[0])
    return [x[1] for x in e]


def hand_frame(pts, sgn):
    """Palm normal and hand centre, measured exactly the way the pose gate does.

    Cluster = the outermost HAND_SPAN along x, then the thinnest principal axis.
    Two other cluster definitions were tried and both are worse: past the wrist
    plane reads 84 degrees off the donor's own bones, and a radius shell 85. This
    one -- which drags in the end of the forearm, and looks sloppier for it --
    lands within 16, because in the A-pose the forearm and the hand lie in roughly
    the same plane and a longer slab fits a plane better than a curled-up hand does.

    Using the gate's own estimator is deliberate. It is the one whose error against
    the donor's bones has been measured, and the donor is measured with it too, so
    whatever bias it has cancels in the comparison.
    """
    ext = max(p.x * sgn for p in pts)
    hand = [p for p in pts if p.x * sgn >= ext - HAND_SPAN]
    if len(hand) < 40:
        raise SystemExit("hand cluster too small (%d)" % len(hand))
    c = V((0.0, 0.0, 0.0))
    for p in hand:
        c += p
    c /= len(hand)
    cov = [[0.0] * 3 for _ in range(3)]
    for p in hand:
        d = p - c
        for i in range(3):
            for j in range(3):
                cov[i][j] += d[i] * d[j]
    n = float(len(hand))
    return eigen3([[cov[i][j] / n for j in range(3)] for i in range(3)])[0], c


def hand_cluster(cand, wrist, tip):
    """Vertices past the wrist plane -- the hand, without any of the forearm."""
    d = (tip - wrist).normalized()
    out = [v for _i, v in cand if (v - wrist).dot(d) > 0.015]
    if len(out) < 40:
        raise SystemExit("hand cluster too small (%d)" % len(out))
    return out


def thin(pts, target):
    """Deterministic subsample -- every nth vertex, never random."""
    if len(pts) <= target:
        return pts
    step = len(pts) / float(target)
    return [pts[int(i * step)] for i in range(target)]


def axis_angle(a, b):
    """Angle between two undirected axes, 0..90. A PCA sign means nothing."""
    return math.degrees(math.acos(max(-1.0, min(1.0, abs(a.normalized().dot(b.normalized()))))))


def basis(u, n):
    """Orthonormal frame with u as its first axis and n orthogonalised against it."""
    u = u.normalized()
    n = (n - u * n.dot(u))
    if n.length < 1e-6:
        raise SystemExit("hand frame is degenerate")
    n = n.normalized()
    w = u.cross(n)
    m = M.Identity(3)
    for r in range(3):
        m[r][0], m[r][1], m[r][2] = u[r], n[r], w[r]
    return m


def frame_rotation(u0, n0, u1, n1):
    """Rotation taking the frame (u0, n0) onto (u1, n1)."""
    return basis(u1, n1) @ basis(u0, n0).inverted()


def surface_rms(src, dst):
    """RMS distance from each src point to the nearest dst point."""
    total = 0.0
    for p in src:
        total += min((p - t).length_squared for t in dst)
    return math.sqrt(total / max(1, len(src)))


# ------------------------------------------------------------------- main
def donor_reference(donor_fbx, dj):
    """Joint radii from the bones, reach and fingertip from the donor's own mesh.

    Also the self-test: the candidate's joints are placed at the donor's radius
    fractions, so the same placement run on the donor has to land on the donor's
    bones. If it does not, the centreline is not following the arm and nothing
    downstream means anything.
    """
    load(donor_fbx)
    wv = world_verts()
    out = {}
    for s in SIDES:
        sgn = 1.0 if s == "l" else -1.0
        j, sh = dj[s], dj[s]["shoulder"]
        cand = arm_candidates(wv, sgn, sh)
        cl = measure_arm(cand, s, sgn, sh)
        r_el, r_wr = (j["elbow"] - sh).length, (j["wrist"] - sh).length
        n_geom, hand_c = hand_frame([v for _i, v in cand], sgn)
        if n_geom.dot(j["palm_n"]) < 0:      # PCA sign is arbitrary
            n_geom = -n_geom
        out[s] = {
            "elbow": r_el, "wrist": r_wr, "reach": cl.reach, "tip_pt": cl.tip,
            "hand": hand_cluster(cand, j["wrist"], cl.tip), "palm": n_geom,
            "hand_centre": hand_c,
            "palm_vs_bone_deg": math.degrees(math.acos(
                max(-1.0, min(1.0, abs(n_geom.dot(j["palm_n"])))))),
            "selftest": {"elbow_m": (cl.centre(r_el) - j["elbow"]).length,
                         "wrist_m": (cl.centre(r_wr) - j["wrist"]).length},
        }
    return out


def main():
    if "--" not in sys.argv:
        raise SystemExit("usage: blender -b --python pose_fit.py -- "
                         "<donor.fbx> <cand.fbx> <out.fbx>")
    argv = sys.argv[sys.argv.index("--") + 1:]
    donor_fbx, cand_fbx, out_fbx = argv[0], argv[1], argv[2]

    load(donor_fbx)
    dj = donor_joints()
    dr = donor_reference(donor_fbx, dj)
    report = {"donor": os.path.basename(donor_fbx),
              "candidate": os.path.basename(cand_fbx), "sides": {},
              "donor_selftest_m": {s: dr[s]["selftest"] for s in SIDES},
              "donor_palm_vs_bone_deg": {s: dr[s]["palm_vs_bone_deg"] for s in SIDES}}

    load(cand_fbx)
    objs = meshes()
    if not objs:
        raise SystemExit("no mesh in %s" % cand_fbx)
    wv = world_verts()
    moved = [None] * len(wv)

    for s in SIDES:
        sgn = 1.0 if s == "l" else -1.0
        j, sh = dj[s], dj[s]["shoulder"]
        cand = arm_candidates(wv, sgn, sh)
        cl = measure_arm(cand, s, sgn, sh)

        # Same joint proportions as the donor, scaled to this arm's reach.
        k = cl.reach / dr[s]["reach"]
        r_el, r_wr = dr[s]["elbow"] * k, dr[s]["wrist"] * k
        c_el, c_wr, c_tip = cl.centre(r_el), cl.centre(r_wr), cl.tip

        T_up = segment_xform(sh, c_el, sh, j["elbow"])
        T_lo = segment_xform(c_el, c_wr, j["elbow"], j["wrist"])
        T_base = segment_xform(c_wr, c_tip, j["wrist"], dr[s]["tip_pt"])

        weights = []
        for i, r in arm_verts(cand, cl, sh):
            w_up = 1.0 - ramp(r, r_el - JOINT_BLEND, r_el + JOINT_BLEND)
            w_hd = ramp(r, r_wr - JOINT_BLEND, r_wr + JOINT_BLEND)
            weights.append((i, ramp(r, 0.0, SHOULDER_FADE), w_up,
                            max(0.0, 1.0 - w_up - w_hd), w_hd))

        def apply(T_hand):
            out = {}
            for i, w_arm, w_up, w_lo, w_hd in weights:
                p = wv[i]
                out[i] = p.lerp(blend((T_up, T_lo, T_hand), (w_up, w_lo, w_hd)) @ p,
                                w_arm)
            return out

        # --- the hand's orientation, which is a compromise and is searched as one.
        #
        # Two things are wanted from the hand and they pull against each other.
        # Overlap: the monk's fingers have to sit on the donor's, or the transfer
        # finds no finger to bind them to. Facing: the palm has to point where the
        # donor's does, or the monk's index binds to something across the hand.
        #
        # The two extremes were both measured and both are bad on their own. Lining
        # up only the wrist-to-fingertip axis (leaving the spin to whatever scores
        # best) gives depth 1.7 cm and palm 60 deg. Rotating the whole (axis, palm)
        # frame onto the donor's gives palm 37-42 deg but throws the hand 6.9 cm off
        # and the surface RMS to 13 cm. Sweeping only the spin cannot reach the
        # middle: a spin changes the palm normal perpendicular to the axis, and the
        # monk's differs from the donor's along it as well.
        #
        # So interpolate between the two rotations and score the result. The score
        # is each quantity over its own gate limit, squared, so no single one can
        # be blown out to buy a little on another -- which is what a plain weighted
        # sum did: it traded depth up to 7.0 cm (limit 6) for a few degrees of palm.
        #
        # This optimises what the gate measures, which is a proxy. Whether the
        # proxy was the right thing to chase is settled downstream, by counting how
        # many finger bones end up carrying weight.
        u_c, u_d = (c_tip - c_wr), (dr[s]["tip_pt"] - j["wrist"])
        n_c, _ = hand_frame([v for _i, v in cand], sgn)
        scale = u_d.length / max(1e-9, u_c.length)
        donor_hand = thin(dr[s]["hand"], 300)
        q_axis = u_c.rotation_difference(u_d)          # overlap end

        best = None
        for flip in (1.0, -1.0):
            # A palm normal is an axis, so its sign is arbitrary and the two signs
            # give frames a half turn apart -- palm-out and palm-in. The palm angle
            # is 0..90 and cannot tell them apart; surface overlap can.
            q_frame = frame_rotation(u_c, n_c * flip, u_d, dr[s]["palm"]).to_quaternion()
            for step in range(HAND_BLEND_STEPS + 1):
                t = step / float(HAND_BLEND_STEPS)
                R = q_axis.slerp(q_frame, t).to_matrix().to_4x4()
                T_hand = (M.Translation(j["wrist"]) @ R
                          @ M.Diagonal((scale, scale, scale, 1.0))
                          @ M.Translation(-c_wr))
                res = apply(T_hand)
                hand_pts = [res[i] for i, _wa, _wu, _wl, w_hd in weights if w_hd > 0.5]
                n_after, c_after = hand_frame(list(res.values()), sgn)
                palm_deg = axis_angle(n_after, dr[s]["palm"])
                depth = abs(c_after.y - dr[s]["hand_centre"].y)
                rms = surface_rms(thin(hand_pts, 60), donor_hand)
                cost = ((palm_deg / LIMIT_PALM_DEG) ** 2
                        + (depth / LIMIT_DEPTH_M) ** 2 + (rms / 0.10) ** 2)
                if best is None or cost < best[0]:
                    best = (cost, flip, t, palm_deg, depth, rms, res)
        _cost, flip_used, t_used, palm_after, depth_after, fit_rms, final = best
        for i, p in final.items():
            moved[i] = p

        report["sides"][s] = {
            "reach_m": cl.reach, "donor_reach_m": dr[s]["reach"], "ratio": k,
            "elbow_move_m": (j["elbow"] - c_el).length,
            "wrist_move_m": (j["wrist"] - c_wr).length,
            "scale_upper": (j["elbow"] - sh).length / max(1e-9, (c_el - sh).length),
            "scale_lower": (j["wrist"] - j["elbow"]).length / max(1e-9, (c_wr - c_el).length),
            "scale_hand": scale, "palm_flip": flip_used, "hand_blend_t": t_used,
            "hand_fit_rms_m": fit_rms, "palm_deg_after": palm_after,
            "depth_m_after": depth_after, "arm_verts": len(weights),
        }

    k = 0
    for o in objs:
        inv = o.matrix_world.inverted()
        for v in o.data.vertices:
            if moved[k] is not None:
                v.co = inv @ moved[k]
            k += 1
        o.data.update()

    d = os.path.dirname(out_fbx)
    if d and not os.path.isdir(d):
        os.makedirs(d)
    for o in bpy.data.objects:
        o.select_set(o.type == "MESH")
    bpy.ops.export_scene.fbx(
        filepath=out_fbx,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_NONE",
        axis_forward="-Z",
        axis_up="Y",
        object_types={"MESH"},
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="COPY",
        embed_textures=True,
    )

    report["moved_verts"] = sum(1 for m in moved if m is not None)
    report["total_verts"] = len(wv)
    print("FIT_JSON " + json.dumps(report, separators=(",", ":"), default=float))
    for s in SIDES:
        t = report["donor_selftest_m"][s]
        print("FIT  selftest %s   elbow %.4f m   wrist %.4f m" % (s, t["elbow_m"], t["wrist_m"]))
    for s in SIDES:
        r = report["sides"][s]
        print("FIT  %s  reach %.4f -> %.4f m   wrist moves %.4f m   "
              "scale %.3f/%.3f/%.3f   palm %.1f deg   depth %.4f m   "
              "hand rms %.4f m   verts %d"
              % (s, r["reach_m"], r["donor_reach_m"], r["wrist_move_m"],
                 r["scale_upper"], r["scale_lower"], r["scale_hand"],
                 r["palm_deg_after"], r["depth_m_after"], r["hand_fit_rms_m"],
                 r["arm_verts"]))
    print("FIT_OK %s" % out_fbx)


main()
