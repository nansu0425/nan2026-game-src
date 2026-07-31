"""Standalone FBX binary reader/analyser -- no FBX SDK, no external dependencies.

Used in two places in this pipeline:
  * before import  -- classify the source FBX (skeleton, mesh, clips, units)
  * after export   -- re-parse the produced FBX to verify the retarget really happened

Runs on UE's bundled Python 3.11:
  "<UE>/Engine/Binaries/ThirdParty/Python3/Win64/python.exe" fbx_probe.py <file-or-dir>
"""
import sys, os, struct, zlib, json, glob, math

MAGIC = b"Kaydara FBX Binary  \x00"
FBXTIME = 46186158000  # FBX time units per second


# ---------------------------------------------------------------- node tree
class Node:
    __slots__ = ("name", "props", "children")

    def __init__(self, name, props, children):
        self.name = name
        self.props = props
        self.children = children

    def find_all(self, name):
        return [c for c in self.children if c.name == name]

    def find(self, name):
        for c in self.children:
            if c.name == name:
                return c
        return None


def _read_prop(f):
    t = f.read(1).decode("ascii", "replace")
    if t == "Y":
        return struct.unpack("<h", f.read(2))[0]
    if t == "C":
        return struct.unpack("<b", f.read(1))[0]
    if t == "I":
        return struct.unpack("<i", f.read(4))[0]
    if t == "F":
        return struct.unpack("<f", f.read(4))[0]
    if t == "D":
        return struct.unpack("<d", f.read(8))[0]
    if t == "L":
        return struct.unpack("<q", f.read(8))[0]
    if t in "fdlib":
        n, enc, clen = struct.unpack("<III", f.read(12))
        raw = f.read(clen)
        if enc == 1:
            try:
                raw = zlib.decompress(raw)
            except zlib.error:
                return ("<array>", n)
        fmt = {"f": "f", "d": "d", "l": "q", "i": "i", "b": "b"}[t]
        size = struct.calcsize("<" + fmt)
        if len(raw) < n * size:
            return ("<array>", n)
        return list(struct.unpack("<" + fmt * n, raw[: n * size]))
    if t in "SR":
        (ln,) = struct.unpack("<I", f.read(4))
        data = f.read(ln)
        return data.decode("utf-8", "replace") if t == "S" else data
    raise ValueError("unknown FBX property type %r at offset %d" % (t, f.tell()))


def _read_node(f, wide):
    hdr = f.read(24 if wide else 12)
    if len(hdr) < (24 if wide else 12):
        return None
    end, nprops, plen = struct.unpack("<QQQ" if wide else "<III", hdr)
    (nlen,) = struct.unpack("<B", f.read(1))
    if end == 0 and nprops == 0 and plen == 0 and nlen == 0:
        return None  # null terminator record
    name = f.read(nlen).decode("utf-8", "replace")
    props = [_read_prop(f) for _ in range(nprops)]
    children = []
    while f.tell() < end:
        child = _read_node(f, wide)
        if child is None:
            break
        children.append(child)
    f.seek(end)
    return Node(name, props, children)


def parse(path):
    """Return (fbx_version, root_node) for a binary FBX file."""
    with open(path, "rb") as f:
        if f.read(len(MAGIC)) != MAGIC:
            raise ValueError("not a binary FBX: %s" % path)
        f.read(2)
        (version,) = struct.unpack("<I", f.read(4))
        wide = version >= 7500
        size = os.path.getsize(path)
        kids = []
        while f.tell() < size - (25 if wide else 13):
            n = _read_node(f, wide)
            if n is None:
                break
            kids.append(n)
    return version, Node("<root>", [], kids)


def clean_name(s):
    """FBX object names are stored as 'bone_name\\x00\\x01Model'."""
    if isinstance(s, bytes):
        s = s.decode("utf-8", "replace")
    return s.split("\x00")[0]


def props70(node):
    out = {}
    p = node.find("Properties70")
    if not p:
        return out
    for e in p.find_all("P"):
        if len(e.props) >= 5:
            out[e.props[0]] = e.props[4:]
    return out


# ------------------------------------------------------------------- scene
class Scene:
    """Flattened view of the parts of an FBX we care about."""

    # Model subtypes that represent a joint. UE writes the skeleton root as
    # type "Root" and every other joint as "LimbNode" -- missing "Root" here
    # silently drops the root bone, so keep all four.
    BONE_TYPES = ("Root", "LimbNode", "Limb", "Null")

    def __init__(self, path):
        self.path = path
        self.version, self.root = parse(path)
        objs = self.root.find("Objects")
        self.models = {}      # id -> (name, subtype)
        self.node_of = {}     # id -> Node
        self.geoms, self.deformers, self.stacks, self.layers, self.poses = [], [], [], [], []
        if objs:
            for o in objs.children:
                if o.name == "Model" and len(o.props) >= 3:
                    self.models[o.props[0]] = (clean_name(o.props[1]), o.props[2])
                    self.node_of[o.props[0]] = o
                elif o.name == "Geometry" and len(o.props) >= 3:
                    self.geoms.append((o.props[0], clean_name(o.props[1]), o.props[2]))
                elif o.name == "Deformer" and len(o.props) >= 3:
                    self.deformers.append(o.props[2])
                elif o.name == "AnimationStack" and len(o.props) >= 2:
                    p = props70(o)
                    start = (p.get("LocalStart") or [0])[0] or 0
                    stop = (p.get("LocalStop") or [0])[0] or 0
                    self.stacks.append({
                        "name": clean_name(o.props[1]),
                        "start_sec": round(start / FBXTIME, 4),
                        "stop_sec": round(stop / FBXTIME, 4),
                    })
                elif o.name == "AnimationLayer":
                    self.layers.append(clean_name(o.props[1]) if len(o.props) >= 2 else "?")
                elif o.name == "Pose" and len(o.props) >= 3:
                    self.poses.append(o.props[2])

        self.parent_of, self.animated = {}, set()
        conns = self.root.find("Connections")
        if conns:
            for c in conns.find_all("C"):
                if len(c.props) < 3:
                    continue
                kind, child, parent = c.props[0], c.props[1], c.props[2]
                if kind == "OO" and child in self.models and parent in self.models:
                    self.parent_of[child] = parent
                elif kind == "OP" and parent in self.models:
                    self.animated.add(parent)

        self.bone_ids = {i for i, (_, t) in self.models.items() if t in self.BONE_TYPES}
        self.by_name = {self.models[i][0]: i for i in self.bone_ids}
        self._gcache = {}

    # ---- geometry / animation facts ------------------------------------
    @property
    def bone_names(self):
        return sorted(self.models[i][0] for i in self.bone_ids)

    @property
    def roots(self):
        return [self.models[i][0] for i in self.bone_ids
                if self.parent_of.get(i) not in self.bone_ids]

    @property
    def has_skinned_mesh(self):
        return bool(self.geoms) and any(d == "Skin" for d in self.deformers)

    def depth(self, i):
        d, seen = 0, set()
        while i in self.parent_of and i not in seen:
            seen.add(i)
            i = self.parent_of[i]
            d += 1
        return d

    # ---- FK evaluation of the node-default (bind-ish) pose ---------------
    @staticmethod
    def _mul(a, b):
        return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]

    @staticmethod
    def _euler_xyz(rx, ry, rz):
        rx, ry, rz = map(math.radians, (rx, ry, rz))
        cx, sx = math.cos(rx), math.sin(rx)
        cy, sy = math.cos(ry), math.sin(ry)
        cz, sz = math.cos(rz), math.sin(rz)
        Rx = [[1, 0, 0, 0], [0, cx, -sx, 0], [0, sx, cx, 0], [0, 0, 0, 1]]
        Ry = [[cy, 0, sy, 0], [0, 1, 0, 0], [-sy, 0, cy, 0], [0, 0, 0, 1]]
        Rz = [[cz, -sz, 0, 0], [sz, cz, 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]]
        return Scene._mul(Rz, Scene._mul(Ry, Rx))  # FBX eEulerXYZ => Rz*Ry*Rx

    def local_matrix(self, i):
        p = props70(self.node_of[i])
        g = lambda k, d: [float(x) for x in (p.get(k) or d)[:3]]
        M = self._mul(
            [[1, 0, 0, g("Lcl Translation", [0, 0, 0])[0]],
             [0, 1, 0, g("Lcl Translation", [0, 0, 0])[1]],
             [0, 0, 1, g("Lcl Translation", [0, 0, 0])[2]],
             [0, 0, 0, 1]],
            self._euler_xyz(*g("Lcl Rotation", [0, 0, 0])))
        if p.get("PreRotation"):
            M = self._mul(M, self._euler_xyz(*g("PreRotation", [0, 0, 0])))
        s = g("Lcl Scaling", [1, 1, 1])
        return self._mul(M, [[s[0], 0, 0, 0], [0, s[1], 0, 0], [0, 0, s[2], 0], [0, 0, 0, 1]])

    def global_matrix(self, i):
        if i in self._gcache:
            return self._gcache[i]
        m = self.local_matrix(i)
        par = self.parent_of.get(i)
        if par is not None and par in self.models:
            m = self._mul(self.global_matrix(par), m)
        self._gcache[i] = m
        return m

    def bone_pos(self, name):
        if name not in self.by_name:
            return None
        m = self.global_matrix(self.by_name[name])
        return (m[0][3], m[1][3], m[2][3])

    # ---- animation curves ------------------------------------------------
    def _curve_index(self):
        """Build {(model_id, property): {channel: [values]}} from the anim curves.

        FBX wires animation as AnimationCurve --OP--> AnimationCurveNode --OP-->
        Model, where the connection carries the property ("Lcl Translation")
        and the channel ("d|X").
        """
        if getattr(self, "_curves", None) is not None:
            return self._curves
        objs = self.root.find("Objects")
        curve_values, curve_nodes = {}, {}
        if objs:
            for o in objs.children:
                if o.name == "AnimationCurve" and o.props:
                    kv = o.find("KeyValueFloat")
                    vals = kv.props[0] if kv and kv.props and isinstance(kv.props[0], list) else []
                    curve_values[o.props[0]] = vals
                elif o.name == "AnimationCurveNode" and o.props:
                    curve_nodes[o.props[0]] = {}

        conns = self.root.find("Connections")
        node_to_target = {}
        if conns:
            for c in conns.find_all("C"):
                if len(c.props) < 4 or c.props[0] != "OP":
                    continue
                child, parent, prop = c.props[1], c.props[2], str(c.props[3])
                if child in curve_nodes and parent in self.models:
                    node_to_target[child] = (parent, prop)
                elif child in curve_values and parent in curve_nodes:
                    curve_nodes[parent][prop] = curve_values[child]

        out = {}
        for node_id, channels in curve_nodes.items():
            if node_id in node_to_target:
                out[node_to_target[node_id]] = channels
        self._curves = out
        return out

    def bone_curve(self, bone_name, prop="Lcl Translation"):
        """{'d|X': [...], 'd|Y': [...], 'd|Z': [...]} for a bone, or {}."""
        i = self.by_name.get(bone_name)
        if i is None:
            return {}
        return self._curve_index().get((i, prop), {})

    @property
    def up_axis(self):
        """0/1/2 for X/Y/Z up. UE writes Z-up; Mixamo and Maya write Y-up."""
        gs = self.root.find("GlobalSettings")
        v = (props70(gs).get("UpAxis") or [None])[0] if gs else None
        return int(v) if v in (0, 1, 2) else 2

    def translation_travel(self, bone_name, up=None):
        """Peak-to-peak translation of a bone's animation curve, per axis.

        Used to tell a root-motion clip from an in-place one: an in-place clip
        has ~0 horizontal travel on `root`. `up` defaults to the file's own
        UpAxis, so a Y-up source is measured across X/Z rather than X/Y.
        """
        if up is None:
            up = self.up_axis
        ch = self.bone_curve(bone_name, "Lcl Translation")
        out = {}
        for axis, key in (("x", "d|X"), ("y", "d|Y"), ("z", "d|Z")):
            vals = ch.get(key) or []
            out[axis] = round(max(vals) - min(vals), 4) if vals else 0.0
        out["keys"] = max((len(v) for v in ch.values()), default=0)
        horizontal = [v for i, v in enumerate((out["x"], out["y"], out["z"])) if i != up]
        out["horizontal"] = round(max(horizontal), 4)
        return out

    def pose_report(self):
        """Classify the node-default pose: standing bind pose vs mid-animation."""
        P = {n: self.bone_pos(n) for n in
             ("pelvis", "head", "foot_l", "foot_r", "hand_l", "hand_r")}
        if not (P["pelvis"] and P["head"] and P["foot_l"]):
            return {"evaluated": False, "reason": "missing pelvis/head/foot_l"}
        up = 2  # Z-up
        height = P["head"][up] - P["foot_l"][up]
        upright = P["head"][up] > P["pelvis"][up] > P["foot_l"][up]
        sym = abs(P["foot_l"][up] - P["foot_r"][up]) if P["foot_r"] else None
        arms_down = (P["hand_l"][up] < P["pelvis"][up] + 20) if P["hand_l"] else None
        return {
            "evaluated": True,
            "pelvis_z": round(P["pelvis"][up], 2),
            "head_z": round(P["head"][up], 2),
            "foot_z": round(P["foot_l"][up], 2),
            "approx_height_cm": round(height, 1),
            "upright": upright,
            "foot_height_diff": round(sym, 3) if sym is not None else None,
            "arms_down_a_pose": arms_down,
            "is_standing_bind_pose": bool(upright and (sym is None or sym < 5.0)),
        }


# ---------------------------------------------------- template recognition
# Indicative marker bones for UE's auto-characterize templates
# (IKRigAutoCharacterizer.cpp ships 15 templates; these are the ones we can hit).
TEMPLATE_MARKERS = {
    "UE4": ["pelvis", "spine_01", "spine_02", "spine_03", "clavicle_l", "upperarm_l",
            "lowerarm_l", "hand_l", "thigh_l", "calf_l", "foot_l", "ball_l", "neck_01", "head"],
    "UE5": ["pelvis", "spine_01", "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l",
            "thigh_l", "calf_l", "foot_l", "ball_l", "neck_01", "head"],
    "Mixamo": ["mixamorig:Hips", "mixamorig:Spine", "mixamorig:LeftArm", "mixamorig:LeftForeArm",
               "mixamorig:LeftHand", "mixamorig:LeftUpLeg", "mixamorig:LeftLeg",
               "mixamorig:LeftFoot", "mixamorig:Neck", "mixamorig:Head"],
    "CC4": ["CC_Base_Hip", "CC_Base_Pelvis", "CC_Base_Spine01", "CC_Base_L_Upperarm",
            "CC_Base_L_Forearm", "CC_Base_L_Hand", "CC_Base_L_Thigh", "CC_Base_L_Calf",
            "CC_Base_L_Foot", "CC_Base_Head"],
    "Daz3d": ["hip", "pelvis", "abdomenLower", "lShldrBend", "lForearmBend", "lHand",
              "lThighBend", "lShin", "lFoot", "head"],
    "HumanIK": ["Hips", "Spine", "LeftArm", "LeftForeArm", "LeftHand", "LeftUpLeg",
                "LeftLeg", "LeftFoot", "Neck", "Head"],
    "AdvancedSkeleton": ["Root_M", "RootPart1_M", "Spine1_M", "Shoulder_L", "Elbow_L",
                         "Wrist_L", "Hip_L", "Knee_L", "Ankle_L", "Head_M"],
}

# Bones that exist only in the UE5 mannequin, used to tell UE4 vs UE5 apart
# and -- after export -- to prove the animation now lives on the UE5 skeleton.
UE5_ONLY_BONES = ["spine_04", "spine_05", "neck_02", "upperarm_twist_02_l",
                  "lowerarm_twist_02_l", "thigh_twist_02_l", "calf_twist_02_l"]


def match_templates(bone_names):
    lower = {b.lower() for b in bone_names}
    out = [(t, sum(1 for m in ms if m.lower() in lower), len(ms))
           for t, ms in TEMPLATE_MARKERS.items()]
    return sorted(((t, h, n, round(100.0 * h / n, 1)) for t, h, n in out), key=lambda x: -x[3])


# -------------------------------------------------------------------- probe
def probe(path):
    s = Scene(path)
    gs = s.root.find("GlobalSettings")
    g = props70(gs) if gs else {}
    creator = s.root.find("Creator")
    first = lambda k: (g.get(k) or [None])[0]
    return {
        "file": os.path.basename(path),
        "path": os.path.abspath(path),
        "fbx_version": s.version,
        "creator": creator.props[0] if creator and creator.props else None,
        "up_axis": first("UpAxis"),
        "front_axis": first("FrontAxis"),
        "coord_axis": first("CoordAxis"),
        "unit_scale_factor": first("UnitScaleFactor"),
        "time_mode": first("TimeMode"),
        "skeleton": {
            "bone_count": len(s.bone_ids),
            "roots": s.roots,
            "max_depth": max((s.depth(i) for i in s.bone_ids), default=0),
            "bone_names": s.bone_names,
            "animated_bone_count": len(s.animated & s.bone_ids),
        },
        "mesh": {
            "geometry_count": len(s.geoms),
            "skin_deformer_count": sum(1 for d in s.deformers if d == "Skin"),
            "cluster_count": sum(1 for d in s.deformers if d == "Cluster"),
            "has_skinned_mesh": s.has_skinned_mesh,
        },
        "animation": {
            "stack_count": len(s.stacks),
            "stacks": s.stacks,
            "layer_count": len(s.layers),
            "bind_pose_count": len(s.poses),
        },
        "pose": s.pose_report(),
        "template_match": match_templates(s.bone_names),
        "ue5_only_bones_present": [b for b in UE5_ONLY_BONES
                                   if b in {x.lower() for x in s.bone_names}],
    }


def collect(target):
    if os.path.isdir(target):
        files = glob.glob(os.path.join(target, "*.fbx")) + glob.glob(os.path.join(target, "*.FBX"))
        seen, out = set(), []
        for f in sorted(files):
            k = os.path.normcase(os.path.abspath(f))
            if k not in seen:
                seen.add(k)
                out.append(f)
        return out
    return [target]


def main():
    target = sys.argv[1] if len(sys.argv) > 1 else r"C:\Assets"
    out_json = sys.argv[2] if len(sys.argv) > 2 else None
    results = []
    for p in collect(target):
        try:
            results.append(probe(p))
        except Exception as e:
            results.append({"file": os.path.basename(p), "path": os.path.abspath(p),
                            "error": "%s: %s" % (type(e).__name__, e)})

    print("%-38s %6s %6s %7s %9s  %s" % ("FILE", "BONES", "MESH", "CLIPS", "LEN(s)", "POSE"))
    print("-" * 96)
    for r in results:
        if "error" in r:
            print("%-38s  ERROR: %s" % (r["file"], r["error"]))
            continue
        st = r["animation"]["stacks"]
        print("%-38s %6d %6s %7d %9.3f  %s" % (
            r["file"], r["skeleton"]["bone_count"],
            "YES" if r["mesh"]["has_skinned_mesh"] else "no",
            r["animation"]["stack_count"],
            st[0]["stop_sec"] if st else 0.0,
            "bind" if r["pose"].get("is_standing_bind_pose") else "NON-BIND"))

    ok = [r for r in results if "error" not in r]
    if ok:
        r = ok[0]
        print("\nfirst file: roots=%s  height=%scm  UE5-only bones present: %s" % (
            r["skeleton"]["roots"], r["pose"].get("approx_height_cm"),
            r["ue5_only_bones_present"] or "none"))
        print("template match:", ", ".join("%s %.0f%%" % (t, p) for t, _, _, p in r["template_match"][:3]))

    if out_json:
        os.makedirs(os.path.dirname(os.path.abspath(out_json)), exist_ok=True)
        with open(out_json, "w", encoding="utf-8") as f:
            json.dump({"results": results}, f, indent=1, ensure_ascii=False)
        print("\nwrote %s" % out_json)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
