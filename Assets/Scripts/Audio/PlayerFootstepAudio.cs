using System.Collections;
using UnityEngine;

/// <summary>
/// 마커 동기화 로코모션의 좌·우 착지 위상에 플레이어 발소리를 맞춘다.
/// 걷기와 달리기는 같은 원본 클립을 쓰되 각자 볼륨과 피치를 조절한다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MannyMarkerSyncedLocomotion))]
public sealed class PlayerFootstepAudio : MonoBehaviour
{
    const float RightFootPhase = 0.5f;
    const float MinimumMovementSpeed = 0.05f;
    const float SourceHeight = 0.15f;

    [SerializeField] PlayerSfxSet sfx;
    [SerializeField] SorceressSfxSet sorceressSfx;

    MannyMarkerSyncedLocomotion locomotion;
    WebGLTestPlayerController controller;
    AudioClip previousFootstep;
    AudioClip previousArmor;
    AudioClip previousDodge;
    float previousPhase;
    bool wasStepping;
    int armorSilentStepsRemaining;

    void Awake()
    {
        locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
    }

    public void ConfigureAudio(PlayerSfxSet sfxSet)
    {
        sfx = sfxSet;
        sorceressSfx = null;
    }

    public void ConfigureAudio(SorceressSfxSet sfxSet)
    {
        sorceressSfx = sfxSet;
        sfx = null;
    }

    void OnEnable()
    {
        wasStepping = false;
        previousFootstep = null;
        previousArmor = null;
        previousDodge = null;
        armorSilentStepsRemaining = 0;
        CacheController();
    }

    void OnDisable()
    {
        StopAllCoroutines();
        wasStepping = false;

        if (controller != null)
            controller.RollStarted -= OnRollStarted;

        controller = null;
    }

    void LateUpdate()
    {
        if (controller == null)
            CacheController();

        float phase = locomotion.CurrentMarkerPhase;
        if (!CanPlayFootstep())
        {
            previousPhase = phase;
            wasStepping = false;
            return;
        }

        if (!wasStepping)
        {
            previousPhase = phase;
            wasStepping = true;
            return;
        }

        bool crossedRight = CrossedPhase(previousPhase, phase, RightFootPhase);
        bool crossedLeft = phase < previousPhase;
        previousPhase = phase;

        if (crossedLeft || crossedRight)
            PlayFootstep(controller.IsRunning);
    }

    bool CanPlayFootstep()
    {
        return (sfx != null || sorceressSfx != null) &&
               controller != null &&
               controller.IsLocomotionMoving &&
               controller.CurrentPlanarSpeed > MinimumMovementSpeed &&
               controller.HasGroundContact &&
               !controller.IsRolling &&
               !controller.IsAttacking &&
               !controller.IsRoaring &&
               locomotion.CurrentLocomotionWeight > 0.01f;
    }

    void PlayFootstep(bool running)
    {
        if (sorceressSfx != null)
        {
            SorceressSfxSet.Entry sorceressFootstep = running
                ? sorceressSfx.runFootstep
                : sorceressSfx.walkFootstep;
            AudioClip clip =
                sorceressFootstep?.PickExcluding(previousFootstep);
            if (clip == null)
                return;

            previousFootstep = clip;
            Play(sorceressFootstep, clip);
            return;
        }

        PlayerSfxSet.Entry footstep =
            running ? sfx.runFootstep : sfx.walkFootstep;
        PlayerSfxSet.Entry armor =
            running ? sfx.runArmor : sfx.walkArmor;

        AudioClip footstepClip = footstep?.PickExcluding(previousFootstep);
        if (footstepClip != null)
        {
            previousFootstep = footstepClip;
            Play(footstep, footstepClip);
        }

        if (armorSilentStepsRemaining > 0)
        {
            armorSilentStepsRemaining--;
            return;
        }

        if (armor == null ||
            armor.chance <= 0f ||
            Random.value > armor.chance)
        {
            return;
        }

        AudioClip armorClip = armor.PickExcluding(previousArmor);
        if (armorClip == null)
            return;

        previousArmor = armorClip;
        armorSilentStepsRemaining = running
            ? sfx.runArmorSilentSteps
            : sfx.walkArmorSilentSteps;
        StartCoroutine(PlayArmorAfterDelay(armor, armorClip));
    }

    IEnumerator PlayArmorAfterDelay(
        PlayerSfxSet.Entry entry,
        AudioClip clip)
    {
        if (sfx.armorDelay > 0f)
            yield return new WaitForSeconds(sfx.armorDelay);

        Play(entry, clip);
    }

    void Play(PlayerSfxSet.Entry entry, AudioClip clip)
    {
        SfxPlayer.Play(
            clip,
            transform.position + Vector3.up * SourceHeight,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    void Play(SorceressSfxSet.Entry entry, AudioClip clip)
    {
        SfxPlayer.Play(
            clip,
            transform.position + Vector3.up * SourceHeight,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    void CacheController()
    {
        if (controller != null)
            return;

        controller = GetComponentInParent<WebGLTestPlayerController>();
        if (controller != null)
            controller.RollStarted += OnRollStarted;
    }

    void OnRollStarted()
    {
        if (sorceressSfx != null)
        {
            SorceressSfxSet.Entry sorceressDodge = sorceressSfx.dodge;
            AudioClip sorceressClip =
                sorceressDodge?.PickExcluding(previousDodge);
            if (sorceressClip == null)
                return;

            previousDodge = sorceressClip;
            Play(sorceressDodge, sorceressClip);
            return;
        }

        PlayerSfxSet.Entry dodge = sfx != null ? sfx.dodge : null;
        AudioClip clip = dodge?.PickExcluding(previousDodge);
        if (clip == null)
            return;

        previousDodge = clip;
        Play(dodge, clip);
    }

    static bool CrossedPhase(float previous, float current, float target)
    {
        if (current >= previous)
            return previous < target && current >= target;

        return previous < target || current >= target;
    }
}
