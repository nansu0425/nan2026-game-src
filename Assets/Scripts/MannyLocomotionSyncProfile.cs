using System;
using System.Linq;
using UnityEngine;

public enum MannyFootSide
{
    Left,
    Right
}

[Serializable]
public struct MannyFootSyncMarker
{
    [SerializeField] MannyFootSide side;
    [SerializeField] float time;

    public MannyFootSide Side => side;
    public float Time => time;

    public MannyFootSyncMarker(
        MannyFootSide markerSide,
        float markerTime)
    {
        side = markerSide;
        time = markerTime;
    }
}

[Serializable]
public sealed class MannyLocomotionSyncClip
{
    [SerializeField] string clipId;
    [SerializeField] AnimationClip clip;
    [SerializeField] MannyFootSyncMarker[] markers =
        Array.Empty<MannyFootSyncMarker>();

    public string ClipId => clipId;
    public AnimationClip Clip => clip;
    public MannyFootSyncMarker[] Markers => markers;

    public int LeftContactCount =>
        markers.Count(marker => marker.Side == MannyFootSide.Left);

    public int RightContactCount =>
        markers.Count(marker => marker.Side == MannyFootSide.Right);

    public bool IsValid =>
        clip != null &&
        clip.length > 0.01f &&
        markers.Length >= 4 &&
        LeftContactCount >= 2 &&
        RightContactCount >= 2;

    public void Configure(
        string id,
        AnimationClip animationClip,
        MannyFootSyncMarker[] syncMarkers)
    {
        clipId = id;
        clip = animationClip;
        markers = syncMarkers ?? Array.Empty<MannyFootSyncMarker>();
    }
}

[CreateAssetMenu(
    fileName = "MannyLocomotionSyncProfile",
    menuName = "Nan2026/Manny Locomotion Sync Profile")]
public sealed class MannyLocomotionSyncProfile : ScriptableObject
{
    [SerializeField] AnimationClip idleClip;
    [SerializeField] MannyLocomotionSyncClip[] walkClips =
        Array.Empty<MannyLocomotionSyncClip>();
    [SerializeField] MannyLocomotionSyncClip[] jogClips =
        Array.Empty<MannyLocomotionSyncClip>();

    public AnimationClip IdleClip => idleClip;
    public MannyLocomotionSyncClip[] WalkClips => walkClips;
    public MannyLocomotionSyncClip[] JogClips => jogClips;

    public bool IsValid =>
        idleClip != null &&
        walkClips.Length == 8 &&
        jogClips.Length == 8 &&
        walkClips.All(entry => entry != null && entry.IsValid) &&
        jogClips.All(entry => entry != null && entry.IsValid);

    public void Configure(
        AnimationClip idle,
        MannyLocomotionSyncClip[] walks,
        MannyLocomotionSyncClip[] jogs)
    {
        idleClip = idle;
        walkClips = walks ?? Array.Empty<MannyLocomotionSyncClip>();
        jogClips = jogs ?? Array.Empty<MannyLocomotionSyncClip>();
    }
}
