using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Recreates Cascade's ParticleModuleLocationBoneSocket for the Unity version
/// of Sevarog's effects. World-space particles stay behind as the source socket
/// moves, while local-space particles continue to follow the bound bone.
/// </summary>
[DisallowMultipleComponent]
public sealed class SevarogParticleSocketBinding : MonoBehaviour
{
    [SerializeField] string[] sourceSockets = Array.Empty<string>();
    [SerializeField] Vector3 localOffset;
    [SerializeField] bool updateEveryFrame = true;
    [SerializeField] bool cycleSockets;
    [SerializeField] bool applySocketRotation;
    [SerializeField] bool alignToMovement;
    [SerializeField, Min(0.01f)] float socketCycleInterval = 0.06f;

    readonly List<Transform> targets = new();
    Transform visualRoot;
    int targetCursor;
    float nextSocketCycleAt;
    Vector3 previousWorldPosition;
    Quaternion lastMovementRotation;
    bool hasPreviousWorldPosition;
    bool hasMovementRotation;

    public void Configure(
        string[] sockets,
        Vector3 offset,
        bool follow,
        bool randomSelection,
        bool useSocketRotation = false,
        bool useMovementDirection = false)
    {
        sourceSockets = sockets ?? Array.Empty<string>();
        localOffset = offset;
        updateEveryFrame = follow;
        cycleSockets = randomSelection && sourceSockets.Length > 1;
        applySocketRotation = useSocketRotation;
        alignToMovement = useMovementDirection;
    }

    public void Bind(Transform ownerVisualRoot)
    {
        visualRoot = ownerVisualRoot;
        targets.Clear();
        targetCursor = 0;
        hasPreviousWorldPosition = false;
        hasMovementRotation = false;

        if (visualRoot == null)
            return;

        foreach (string sourceSocket in sourceSockets)
        {
            Transform target = FindSocketTarget(visualRoot, sourceSocket);
            if (target != null && !targets.Contains(target))
                targets.Add(target);
        }

        if (targets.Count == 0)
            return;

        ApplyTarget(targets[0]);
        nextSocketCycleAt = Time.time + socketCycleInterval;
    }

    void LateUpdate()
    {
        if (targets.Count == 0 || !updateEveryFrame)
            return;

        if (cycleSockets && Time.time >= nextSocketCycleAt)
        {
            targetCursor = (targetCursor + 1) % targets.Count;
            nextSocketCycleAt = Time.time + socketCycleInterval;
        }

        ApplyTarget(targets[targetCursor]);
    }

    void ApplyTarget(Transform target)
    {
        if (target == null)
            return;

        string sourceSocket = sourceSockets.Length > 0
            ? sourceSockets[Mathf.Min(targetCursor, sourceSockets.Length - 1)]
            : string.Empty;
        SocketPose(sourceSocket, out Vector3 socketPosition,
            out Quaternion socketRotation);
        Vector3 worldPosition = target.TransformPoint(
            socketPosition + localOffset);
        Quaternion worldRotation = target.rotation;
        if (applySocketRotation)
        {
            // The imported face cone's longitudinal mesh axis becomes local
            // up after Cascade's -90-degree mesh rotation. Point that axis
            // along the character's forward direction while the position
            // continues to follow the animated head bone.
            worldRotation = sourceSocket == "FX_Head" && visualRoot != null
                ? visualRoot.rotation * Quaternion.Euler(90f, 0f, 0f)
                : target.rotation * socketRotation;
        }
        if (alignToMovement)
            worldRotation = MovementRotation(worldPosition, worldRotation);
        transform.SetPositionAndRotation(worldPosition, worldRotation);
    }

    Quaternion MovementRotation(
        Vector3 worldPosition,
        Quaternion fallbackRotation)
    {
        if (hasPreviousWorldPosition)
        {
            Vector3 movement = worldPosition - previousWorldPosition;
            if (movement.sqrMagnitude > 0.000001f)
            {
                // The comet mesh's authored bright head points opposite its
                // longest local +Y axis, so face -velocity to make the visible
                // head lead the hammer's actual swing.
                Vector3 tangent = -movement.normalized;
                Vector3 surfaceNormal = visualRoot != null
                    ? visualRoot.up
                    : Vector3.up;
                if (visualRoot != null &&
                    TryGetWorldSocketPose(
                        visualRoot, "Weapon_01", out Vector3 bladeFirst,
                        out _) &&
                    TryGetWorldSocketPose(
                        visualRoot, "Weapon_02", out Vector3 bladeSecond,
                        out _))
                {
                    Vector3 bladeAxis = bladeFirst - bladeSecond;
                    Vector3 candidate = Vector3.Cross(tangent, bladeAxis);
                    if (candidate.sqrMagnitude > 0.000001f)
                        surfaceNormal = candidate.normalized;
                }

                if (Mathf.Abs(Vector3.Dot(surfaceNormal, tangent)) > 0.98f)
                    surfaceNormal = visualRoot != null
                        ? visualRoot.forward
                        : Vector3.forward;
                lastMovementRotation = Quaternion.LookRotation(
                    surfaceNormal, tangent);
                hasMovementRotation = true;
            }
        }

        previousWorldPosition = worldPosition;
        hasPreviousWorldPosition = true;
        return hasMovementRotation ? lastMovementRotation : fallbackRotation;
    }

    static Transform FindSocketTarget(Transform root, string sourceSocket)
    {
        if (string.IsNullOrWhiteSpace(sourceSocket))
            return null;

        string mapped = sourceSocket switch
        {
            "Weapon_01" => "weapon_r",
            "Weapon_02" => "weapon_r",
            "weapon_r" => "weapon_r",
            "Impact" => "spine_03",
            "HammerCenter" => "weapon_r",
            "chest" => "spine_03",
            "FX_Head" => "head",
            "FX_Homescreen_Smoke" => "lowerarm_r",
            _ => sourceSocket,
        };

        foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name.Equals(mapped, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    // Values below are copied from the sockets on Unreal's Sevarog skeletal
    // mesh. Unity's imported weapon_r uses the opposite longitudinal sign, so
    // UE socket Y is negated after centimetres-to-metres conversion. Ordinary
    // BoneSocket particle modules use position only; attachment fallbacks may
    // additionally apply their source socket orientation.
    static void SocketPose(
        string sourceSocket,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        switch (sourceSocket)
        {
            case "HammerCenter":
                position = new Vector3(0f, 0.7360439f, 0f);
                rotation = Quaternion.Euler(0f, 0f, -90f);
                break;
            case "Weapon_01":
                position = new Vector3(0.0112865f, 1.2114568f, -0.0088935f);
                break;
            case "Weapon_02":
                position = new Vector3(0.0184991f, 0.3307495f, -0.0156168f);
                break;
            case "Impact":
                position = new Vector3(-0.0186831f, 0.1490347f, 0.000013f);
                break;
            case "chest":
                position = new Vector3(0.0388782f, 0.1593088f, 0.0000023f);
                break;
            case "FX_Head":
                position = new Vector3(0.0445424f, -0.054943f, 0.0000003f);
                break;
            case "FX_Homescreen_Smoke":
                rotation = Quaternion.Euler(53.3544f, -70.7696f, 8.5417f);
                break;
        }
    }

    public static bool TryGetWorldSocketPose(
        Transform root,
        string sourceSocket,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        Transform target = FindSocketTarget(root, sourceSocket);
        if (target == null)
            return false;

        SocketPose(sourceSocket, out Vector3 localPosition,
            out Quaternion localRotation);
        position = target.TransformPoint(localPosition);
        rotation = target.rotation * localRotation;
        return true;
    }
}
