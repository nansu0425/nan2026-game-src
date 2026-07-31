"""Skeleton inspection helpers for UE Python.

`USkeleton::BoneTree` entries expose no readable name from Python
("Property 'Name' ... is protected"), so bone names come from the reference
pose via AnimPoseExtensions instead.
"""
import unreal

EAL = unreal.EditorAssetLibrary


def bone_names(skeleton):
    """Ordered bone names of a USkeleton (index 0 is the root)."""
    if skeleton is None:
        return []
    pose = unreal.AnimPoseExtensions.get_reference_pose(skeleton)
    return [str(n) for n in unreal.AnimPoseExtensions.get_bone_names(pose)]


def bone_count(skeleton):
    if skeleton is None:
        return 0
    tree = skeleton.get_editor_property("bone_tree")
    return len(tree) if tree is not None else 0


def skeleton_of(asset):
    """USkeleton for a SkeletalMesh / AnimSequence / Skeleton."""
    if asset is None:
        return None
    if isinstance(asset, unreal.Skeleton):
        return asset
    return asset.get_editor_property("skeleton")


def describe_asset(path):
    """Summary dict for whatever asset lives at `path` (None if absent)."""
    if not EAL.does_asset_exist(path):
        return None
    a = EAL.load_asset(path)
    info = {"path": path, "class": type(a).__name__}
    if isinstance(a, (unreal.SkeletalMesh, unreal.Skeleton, unreal.AnimSequence)):
        sk = skeleton_of(a)
        info["skeleton"] = sk.get_path_name() if sk else None
        names = bone_names(sk)
        info["bone_count"] = len(names)
        info["root_bone"] = names[0] if names else None
    if isinstance(a, unreal.AnimSequence):
        info["num_frames"] = a.get_editor_property("number_of_sampled_keys")
        info["length_sec"] = round(float(a.get_play_length()), 4)
    return info


def diff_bones(a_names, b_names):
    """(only in a, only in b, common count) -- used to prove a retarget happened."""
    a, b = set(a_names), set(b_names)
    return sorted(a - b), sorted(b - a), len(a & b)
