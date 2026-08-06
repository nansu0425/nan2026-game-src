using System;
using UnityEngine;

/// <summary>
/// Adds restrained exertion tremor on top of the exact final wind-up pose.
/// This avoids looping backwards through animation frames just to create shake.
/// </summary>
[DefaultExecutionOrder(1000)]
[DisallowMultipleComponent]
public sealed class SevarogBossChargeTremor : MonoBehaviour
{
    [SerializeField] float upperArmDegrees = 0.55f;
    [SerializeField] float forearmDegrees = 0.8f;
    [SerializeField] float primaryFrequency = 10.5f;

    Transform upperArm;
    Transform forearm;
    Quaternion upperBase;
    Quaternion forearmBase;
    bool active;

    public void SetActive(bool value)
    {
        if (active == value)
            return;
        active = value;
        if (active)
        {
            ResolveBones();
            if (upperArm != null) upperBase = upperArm.localRotation;
            if (forearm != null) forearmBase = forearm.localRotation;
        }
        else
        {
            if (upperArm != null) upperArm.localRotation = upperBase;
            if (forearm != null) forearm.localRotation = forearmBase;
        }
    }

    void OnDisable() => SetActive(false);

    void LateUpdate()
    {
        if (!active)
            return;
        float wave = Mathf.Sin(Time.time * primaryFrequency * Mathf.PI * 2f);
        float cross = Mathf.Sin(Time.time * primaryFrequency * 1.37f * Mathf.PI * 2f);
        if (upperArm != null)
            upperArm.localRotation = upperBase * Quaternion.Euler(
                wave * upperArmDegrees, 0f, cross * upperArmDegrees * 0.4f);
        if (forearm != null)
            forearm.localRotation = forearmBase * Quaternion.Euler(
                cross * forearmDegrees, wave * forearmDegrees * 0.3f, 0f);
    }

    void ResolveBones()
    {
        if (upperArm != null && forearm != null)
            return;
        foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
        {
            if (upperArm == null && candidate.name.Equals(
                    "upperarm_r", StringComparison.OrdinalIgnoreCase))
                upperArm = candidate;
            else if (forearm == null && candidate.name.Equals(
                         "lowerarm_r", StringComparison.OrdinalIgnoreCase))
                forearm = candidate;
        }
    }
}
