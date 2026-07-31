"""Facts about the source FBX set, measured once and shared by every stage.

The pipeline started out assuming one shape of input (an animation-only FBX on a
UE4-style skeleton with a `root` bone at the ground). A Mixamo download breaks
both halves of that assumption: it ships its own skinned mesh, and its root bone
is `mixamorig:Hips`, sitting at hip height. Rather than branch on a hard-coded
character name, every stage asks here and the answers come from parsing the FBX.

Runs outside UE too -- fbx_probe.py has no dependencies beyond the stdlib.
"""
import os

from fbx_probe import Scene, match_templates

# Source flavours we recognise. The name is informational; behaviour is driven
# by the measured fields below, not by this string.
FLAVOUR_UNKNOWN = "Unknown"


def strip_namespace(name):
    """'mixamorig:Hips' -> 'Hips'.

    Measured, not assumed: UE 5.8 drops the namespace when importing, so the
    skeleton ends up with `Hips` where the FBX said `mixamorig:Hips`. Any
    comparison between FBX bone names and imported ones has to go through here.
    """
    return str(name).rsplit(":", 1)[-1]


class SourceProfile:
    """What the stages need to know about a source skeleton.

    root_bone        first bone with no bone parent, as written in the FBX
    has_skinned_mesh the FBX carries geometry with a Skin deformer, so UE can
                     import a SkeletalMesh from it directly
    needs_proxy      the inverse: a proxy mesh has to be synthesised first
    has_ground_root  there is a dedicated root bone at the ground, separate from
                     the pelvis -- the only case where root motion can be copied
                     straight off the source root
    up_axis_index    0/1/2 for X/Y/Z up, from the FBX GlobalSettings
    """

    def __init__(self, path):
        s = Scene(path)
        self.path = os.path.abspath(path)
        self.fbx_version = s.version
        self.bone_names = s.bone_names
        self.bone_count = len(s.bone_ids)
        roots = s.roots
        self.root_bone = roots[0] if roots else None
        self.roots = roots
        self.has_skinned_mesh = s.has_skinned_mesh
        self.has_animation = bool(s.stacks)
        self.up_axis_index = s.up_axis

        matches = match_templates(self.bone_names)
        self.flavour = matches[0][0] if matches and matches[0][3] >= 50.0 else FLAVOUR_UNKNOWN
        self.template_match = matches[:3]

        # A ground root is a root bone that is not itself the pelvis. Mixamo's
        # root *is* the pelvis (mixamorig:Hips), so root motion cannot be copied
        # from it -- doing so would put hip height and hip bob on `root`.
        lower = (self.root_bone or "").lower()
        self.has_ground_root = bool(self.root_bone) and not (
            lower.endswith("hips") or lower.endswith("hip") or lower.endswith("pelvis"))

        # Height, measured along whichever axis the file calls up. Used as a
        # sanity check on the imported reference pose, not to rescale anything.
        self.height = _height(s, self.up_axis_index)

    @property
    def needs_proxy(self):
        """Whether a proxy mesh has to be synthesised to get a usable Skeleton.

        Two independent reasons, both measured:

        * no skinned mesh -- neither UE import path will make a SkeletalMesh
          from a geometry-less FBX (Pipeline/Logs/stage2_probe.json).
        * the file carries animation -- UE takes the imported reference pose
          from the node transforms *evaluated at t=0*, so an FBX with an
          AnimStack imports frame 0 as its reference pose even when the file
          states a BindPose. Measured on Mutant_Roaring.fbx: BindPose says
          hips 92.6 / head 162.9 (T-pose), the import gave 80.5 / 130.0, which
          is frame 0 to the millimetre. The proxy carries no animation, so its
          reference pose can only be the bind pose.
        """
        return not self.has_skinned_mesh or self.has_animation

    @property
    def clean_bone_names(self):
        return [strip_namespace(b) for b in self.bone_names]

    @property
    def clean_root_bone(self):
        return strip_namespace(self.root_bone) if self.root_bone else None

    def as_dict(self):
        return {
            "path": self.path,
            "fbx_version": self.fbx_version,
            "flavour": self.flavour,
            "template_match": self.template_match,
            "bone_count": self.bone_count,
            "root_bone": self.root_bone,
            "clean_root_bone": self.clean_root_bone,
            "roots": self.roots,
            "has_skinned_mesh": self.has_skinned_mesh,
            "has_animation": self.has_animation,
            "needs_proxy": self.needs_proxy,
            "has_ground_root": self.has_ground_root,
            "up_axis_index": self.up_axis_index,
            "source_height": self.height,
        }


def _height(scene, up):
    """Tallest bone minus lowest bone in the FBX's node-default pose, or None."""
    zs = []
    for i in scene.bone_ids:
        m = scene.global_matrix(i)
        zs.append(m[up][3])
    if not zs:
        return None
    return round(max(zs) - min(zs), 2)


def profile_for(paths):
    """Profile the first readable FBX in `paths` (None if there is none)."""
    for p in paths:
        try:
            return SourceProfile(p)
        except Exception:  # noqa: BLE001 - a bad file must not kill the stage
            continue
    return None


def skeleton_groups(paths):
    """Group `paths` by skeleton, as {signature: [file names]}.

    One batch produces one source Skeleton, so every clip in it has to sit on
    the same skeleton. Mixing them is silent: UE imports each clip against the
    batch's skeleton and simply drops the tracks whose bone names are not in it,
    so the odd clips out come through the retarget as a static pose. Measured on
    a mixed C:\\Assets: 8 UE4 clips against a Mixamo skeleton exported with 0cm
    of root travel and every check but the travel one passing.
    """
    groups = {}
    for p in paths:
        try:
            prof = SourceProfile(p)
            sig = (prof.clean_root_bone, len(prof.bone_names),
                   tuple(sorted(prof.clean_bone_names)))
        except Exception as e:  # noqa: BLE001
            sig = ("<unreadable: %s>" % type(e).__name__, 0, ())
        groups.setdefault(sig, []).append(os.path.basename(p))
    return groups
