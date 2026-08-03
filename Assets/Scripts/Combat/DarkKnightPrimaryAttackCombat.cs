using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Applies primary-attack damage from the blade's actual animated path.
/// Each query samples a capsule from the sword base to its tip, subdivided
/// between the previous and current animation poses so fast swings cannot
/// skip a target.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(600)]
public sealed class DarkKnightPrimaryAttackCombat : MonoBehaviour
{
    const int PrimaryAttackIndex = 0;
    const int QSkillAttackIndex = 1;
    const int HitBufferSize = 32;

    [Header("Primary attack animation frames")]
    [SerializeField, Min(1f)] float attackFrameRate = 30f;
    [SerializeField, Min(0)] int firstHitStartFrame = 16;
    [SerializeField, Min(1)] int firstHitEndFrame = 21;
    [SerializeField, Min(0)] int secondHitStartFrame = 30;
    [SerializeField, Min(1)] int secondHitEndFrame = 34;

    [Header("Per-hit damage")]
    [SerializeField, Min(0f)] float firstHitDamage = 12f;
    [SerializeField, Min(0f)] float secondHitDamage = 14f;

    [Header("Q normalized hit window")]
    [SerializeField, Range(0f, 0.99f)]
    float qHitStartNormalized = 28f / 70f;
    [SerializeField, Range(0.01f, 1f)]
    float qHitEndNormalized = 46f / 70f;
    [SerializeField, Min(0f)] float qHitDamage = 26f;

    [Header("Animated sword hit shape")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 bladeBaseLocalPosition =
        new(0f, 0f, 0.2f);
    [SerializeField] Vector3 bladeTipLocalPosition =
        new(0f, 0f, 1.2f);
    [SerializeField, Min(0.01f)] float bladeHitRadius = 0.14f;
    [SerializeField, Min(0.01f)] float maximumSweepStep = 0.08f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 8;

    [Header("PIE debug")]
    [SerializeField] bool showAttackHitboxes = true;
    [SerializeField] Color firstHitDebugColor =
        new(0.1f, 0.8f, 1f, 1f);
    [SerializeField] Color secondHitDebugColor =
        new(1f, 0.32f, 0.08f, 1f);
    [SerializeField] Color qHitDebugColor =
        new(1f, 0.04f, 0.04f, 1f);

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> hitEnemies = new();
    readonly List<Vector3> debugBaseSamples = new();
    readonly List<Vector3> debugTipSamples = new();

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    DarkKnightDarkSlashVfx slashVfx;
    Transform sword;
    CombatArcDebugRenderer debugRenderer;
    bool wasSupportedAttack;
    float previousAttackElapsed;
    int previousAttackIndex = -1;
    int activeHitWindow = -1;
    bool hasPreviousBladePose;
    Vector3 previousBladeBase;
    Vector3 previousBladeTip;

    /// <summary>
    /// 실제 칼날 판정 구간이 시작된 순간. 입력 시점이 아니라 검이 휘둘러지는
    /// 프레임에 효과음 같은 피드백을 맞추기 위한 이벤트다.
    /// </summary>
    public event Action<int, int> SwingStarted;

    public float QHitStartNormalized =>
        qHitStartNormalized;
    public float QHitEndNormalized =>
        qHitEndNormalized;
    public float QHitDamage => qHitDamage;

    void OnValidate()
    {
        qHitStartNormalized =
            Mathf.Clamp(
                qHitStartNormalized,
                0f,
                0.99f);
        qHitEndNormalized =
            Mathf.Clamp(
                qHitEndNormalized,
                qHitStartNormalized + 0.001f,
                1f);
    }

    void Awake()
    {
        ResolveDependencies();
    }

    void LateUpdate()
    {
        ResolveDependencies();
        if (attackSource == null || playerController == null || sword == null)
        {
            HideDebugSweep();
            return;
        }

        int attackIndex =
            attackSource.CurrentAttackIndex;
        bool supportedAttack =
            attackSource.IsAttacking &&
            (attackIndex == PrimaryAttackIndex ||
             attackIndex == QSkillAttackIndex);
        if (!supportedAttack)
        {
            EndAttack();
            return;
        }

        float attackNormalized =
            attackSource.AttackNormalizedTime;
        float attackElapsed = attackSource.CurrentAttackSourceTime;
        if (!wasSupportedAttack ||
            attackIndex != previousAttackIndex ||
            attackElapsed + 0.0001f < previousAttackElapsed)
        {
            activeHitWindow = -1;
            hitEnemies.Clear();
            hasPreviousBladePose = false;
            ClearDebugSweepTrail();
        }

        int hitWindow =
            GetHitWindow(
                attackIndex,
                attackElapsed,
                attackNormalized);
        if (hitWindow != activeHitWindow)
        {
            activeHitWindow = hitWindow;
            hitEnemies.Clear();
            hasPreviousBladePose = false;
            ClearDebugSweepTrail();

            if (hitWindow >= 0)
                SwingStarted?.Invoke(attackIndex, hitWindow);
        }

        if (hitWindow < 0)
        {
            hasPreviousBladePose = false;
            ClearDebugSweepTrail();
            HideDebugSweep();
        }
        else
        {
            Vector3 currentBase =
                sword.TransformPoint(bladeBaseLocalPosition);
            Vector3 currentTip =
                sword.TransformPoint(bladeTipLocalPosition);
            Color debugColor =
                attackIndex == QSkillAttackIndex
                    ? qHitDebugColor
                    : hitWindow == 0
                        ? firstHitDebugColor
                        : secondHitDebugColor;
            float damage =
                attackIndex == QSkillAttackIndex
                    ? qHitDamage
                    : hitWindow == 0
                        ? firstHitDamage
                        : secondHitDamage;
            damage = playerController.ScaleOutgoingDamage(damage);

            if (hasPreviousBladePose)
            {
                ApplyBladeSweep(
                    previousBladeBase,
                    previousBladeTip,
                    currentBase,
                    currentTip,
                    damage);
            }
            else
            {
                // The first hit-frame has no earlier in-window pose. Draw the
                // blade itself, then begin sweeping on the following sample.
                ApplyBladeSweep(
                    currentBase,
                    currentTip,
                    currentBase,
                    currentTip,
                    damage);
            }

            AddDebugSweepSample(currentBase, currentTip);
            ShowDebugSweep(debugColor);
            previousBladeBase = currentBase;
            previousBladeTip = currentTip;
            hasPreviousBladePose = true;
        }

        previousAttackElapsed = attackElapsed;
        previousAttackIndex = attackIndex;
        wasSupportedAttack = true;
    }

    void OnDisable()
    {
        EndAttack();
    }

    void ResolveDependencies()
    {
        if (attackSource == null)
            attackSource = GetComponent<MannyMarkerSyncedLocomotion>();
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        if (slashVfx == null)
            slashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (sword == null && slashVfx != null)
            sword = slashVfx.SwordTransform;
        if (sword == null)
            sword = FindDescendantByName(transform, swordObjectName);
    }

    int GetHitWindow(
        int attackIndex,
        float attackElapsed,
        float attackNormalized)
    {
        if (attackIndex == QSkillAttackIndex)
        {
            return
                attackNormalized >= qHitStartNormalized &&
                attackNormalized < qHitEndNormalized
                    ? 0
                    : -1;
        }

        float frame = attackElapsed * Mathf.Max(attackFrameRate, 1f);
        if (frame >= firstHitStartFrame && frame <= firstHitEndFrame)
            return 0;
        if (frame >= secondHitStartFrame && frame <= secondHitEndFrame)
            return 1;
        return -1;
    }

    void ApplyBladeSweep(
        Vector3 previousBase,
        Vector3 previousTip,
        Vector3 currentBase,
        Vector3 currentTip,
        float damage)
    {
        float greatestMotion = Mathf.Max(
            Vector3.Distance(previousBase, currentBase),
            Vector3.Distance(previousTip, currentTip));
        int sampleCount = Mathf.Clamp(
            Mathf.CeilToInt(
                greatestMotion / Mathf.Max(maximumSweepStep, 0.01f)),
            1,
            48);

        for (int sampleIndex = 1;
             sampleIndex <= sampleCount;
             sampleIndex++)
        {
            float interpolation = sampleIndex / (float)sampleCount;
            Vector3 bladeBase = Vector3.Lerp(
                previousBase,
                currentBase,
                interpolation);
            Vector3 bladeTip = Vector3.Lerp(
                previousTip,
                currentTip,
                interpolation);
            int hitCount = Physics.OverlapCapsuleNonAlloc(
                bladeBase,
                bladeTip,
                bladeHitRadius,
                hitBuffer,
                targetLayers,
                QueryTriggerInteraction.Ignore);

            for (int index = 0; index < hitCount; index++)
            {
                Collider candidate = hitBuffer[index];
                hitBuffer[index] = null;
                if (candidate == null)
                    continue;

                EnemyHealth enemy =
                    candidate.GetComponentInParent<EnemyHealth>();
                if (enemy == null || hitEnemies.Contains(enemy))
                    continue;

                hitEnemies.Add(enemy);

                // 타격 이펙트가 몸에서 튀려면 <b>닿은 자리</b>가 필요하다. 칼끝은
                // 적을 지나쳐 허공에 있을 수 있으므로, 맞은 콜라이더에서 칼끝에
                // 가장 가까운 표면점을 뽑아 함께 넘긴다.
                //
                // 방향은 표면 법선이 아니라 <b>칼이 지나간 방향</b>이다 — 스파크가
                // 휘두른 쪽으로 흩어져야 벤 것처럼 보인다.
                enemy.TakeDamage(
                    damage,
                    new DamageInfo(
                        playerController.gameObject,
                        bladeTip,
                        candidate.ClosestPoint(bladeTip),
                        currentTip - previousTip));
            }
        }
    }

    void ShowDebugSweep(Color color)
    {
#if UNITY_EDITOR
        if (!showAttackHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes)
        {
            HideDebugSweep();
            return;
        }

        if (debugRenderer == null)
        {
            debugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "PlayerAttackHitboxDebug");
        }

        debugRenderer.ShowSweepTrail(
            debugBaseSamples,
            debugTipSamples,
            color);
#endif
    }

    void AddDebugSweepSample(Vector3 bladeBase, Vector3 bladeTip)
    {
        const int maximumDebugSamples = 32;
        if (debugBaseSamples.Count >= maximumDebugSamples)
        {
            debugBaseSamples.RemoveAt(0);
            debugTipSamples.RemoveAt(0);
        }

        debugBaseSamples.Add(bladeBase);
        debugTipSamples.Add(bladeTip);
    }

    void ClearDebugSweepTrail()
    {
        debugBaseSamples.Clear();
        debugTipSamples.Clear();
    }

    void HideDebugSweep()
    {
        debugRenderer?.Hide();
    }

    void EndAttack()
    {
        wasSupportedAttack = false;
        previousAttackElapsed = 0f;
        previousAttackIndex = -1;
        activeHitWindow = -1;
        hasPreviousBladePose = false;
        hitEnemies.Clear();
        ClearDebugSweepTrail();
        HideDebugSweep();
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform match = FindDescendantByName(
                root.GetChild(index),
                objectName);
            if (match != null)
                return match;
        }

        return null;
    }
}
