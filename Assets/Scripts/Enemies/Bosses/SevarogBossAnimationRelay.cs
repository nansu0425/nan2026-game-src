using UnityEngine;

/// <summary>
/// Animation events are delivered to the Animator GameObject, while gameplay lives
/// on the boss root. This relay keeps imported clips independent of prefab layout.
/// </summary>
[RequireComponent(typeof(Animator))]
public sealed class SevarogBossAnimationRelay : MonoBehaviour
{
    SevarogBossController controller;
    SevarogFxController fx;

    void Awake()
    {
        controller = GetComponentInParent<SevarogBossController>();
        fx = GetComponentInParent<SevarogFxController>();
    }

    public void PatternImpact()
    {
        if (controller == null)
            controller = GetComponentInParent<SevarogBossController>();
        controller?.AnimationEventPatternImpact();
    }

    public void WeaponTrailOn(float lifetime)
    {
        if (controller == null)
            controller = GetComponentInParent<SevarogBossController>();
        controller?.AnimationEventWeaponSwingStarted();
        if (fx == null)
            fx = GetComponentInParent<SevarogFxController>();
        fx?.SetWeaponTrailLifetime(lifetime > 0f ? lifetime : 0.22f);
        fx?.SetWeaponTrail(true);
    }

    public void WeaponTrailOff()
    {
        if (controller == null)
            controller = GetComponentInParent<SevarogBossController>();
        controller?.AnimationEventWeaponSwingEnded();
        if (fx == null)
            fx = GetComponentInParent<SevarogFxController>();
        fx?.SetWeaponTrail(false);
    }
}
