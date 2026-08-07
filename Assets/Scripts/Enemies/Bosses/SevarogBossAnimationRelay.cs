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
    SevarogBossAudio bossAudio;

    void Awake()
    {
        controller = GetComponentInParent<SevarogBossController>();
        fx = GetComponentInParent<SevarogFxController>();
        bossAudio = GetComponentInParent<SevarogBossAudio>();
    }

    /// <summary>
    /// 인트로에서 <b>보스가 망치를 잡는 프레임</b>에 걸어 둔 이벤트. 등장 발성이
    /// 이 순간에 터져야 "일어나서 무기를 든다"와 소리가 맞는다.
    /// </summary>
    public void SpawnVocal()
    {
        if (bossAudio == null)
            bossAudio = GetComponentInParent<SevarogBossAudio>();
        bossAudio?.PlaySpawnVocal();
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
