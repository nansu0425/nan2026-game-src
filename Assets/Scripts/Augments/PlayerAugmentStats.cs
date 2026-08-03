using System;
using UnityEngine;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-740)]
public sealed class PlayerAugmentStats : MonoBehaviour
{
    [SerializeField] AugmentRunState runState;

    public event Action Changed;

    public float MaximumHealthMultiplier { get; private set; } = 1f;
    public float DamageMultiplier { get; private set; } = 1f;
    public float AttackSpeedMultiplier { get; private set; } = 1f;
    public float MoveSpeedMultiplier { get; private set; } = 1f;
    public float SkillCooldownMultiplier { get; private set; } = 1f;
    public float QStunRadiusMultiplier { get; private set; } = 1f;
    public float QStunDurationMultiplier { get; private set; } = 1f;
    public int EWaveStage { get; private set; }
    public int EWaveCount => GetEWaveCount(EWaveStage);
    public float EAuxiliaryWaveDamageMultiplier =>
        GetEAuxiliaryWaveDamageMultiplier(EWaveStage);
    public float SorceressEBurningRadiusMultiplier =>
        EWaveStage >= 1 ? 1.2f : 1f;
    public float SorceressEBurningDurationMultiplier =>
        EWaveStage >= 2 ? 1.5f : 1f;
    public int SorceressEMeteorCount => EWaveStage >= 3 ? 2 : 1;
    public float SorceressESecondaryDamageMultiplier => 0.5f;

    public static int GetEWaveCount(int stage) => stage <= 0
        ? 1
        : stage == 1
            ? 3
            : 5;

    public static float GetEAuxiliaryWaveDamageMultiplier(int stage) =>
        stage >= 3 ? 0.8f : 0.65f;

    void Awake()
    {
        ResolveRunState();
        Recalculate();
    }

    void OnEnable()
    {
        ResolveRunState();
        if (runState != null)
        {
            runState.StackChanged += OnStackChanged;
            runState.RunReset += Recalculate;
        }

        Recalculate();
    }

    void OnDisable()
    {
        if (runState == null)
            return;

        runState.StackChanged -= OnStackChanged;
        runState.RunReset -= Recalculate;
    }

    public void Recalculate()
    {
        float maximumHealthPercent = 0f;
        float damagePercent = 0f;
        float attackSpeedPercent = 0f;
        float moveSpeedPercent = 0f;
        float skillCooldownPercent = 0f;
        float qStunRadiusPercent = 0f;
        float qStunDurationPercent = 0f;
        int eWaveStage = 0;

        if (runState != null && runState.Catalog != null)
        {
            foreach (AugmentDefinition definition in
                     runState.Catalog.Definitions)
            {
                if (definition == null)
                    continue;

                int stack = runState.GetStack(definition);
                if (stack <= 0 || definition.Effects == null)
                    continue;

                foreach (AugmentEffect effect in definition.Effects)
                {
                    if (effect == null)
                        continue;

                    float value = effect.Value * stack;
                    switch (effect.EffectType)
                    {
                        case AugmentEffectType.MaximumHealthPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            maximumHealthPercent += value;
                            break;
                        case AugmentEffectType.DamagePercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            damagePercent += value;
                            break;
                        case AugmentEffectType.AttackSpeedPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            attackSpeedPercent += value;
                            break;
                        case AugmentEffectType.MoveSpeedPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            moveSpeedPercent += value;
                            break;
                        case AugmentEffectType.SkillCooldownPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            skillCooldownPercent += value;
                            break;
                        case AugmentEffectType.QStunRadiusPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            qStunRadiusPercent += value;
                            break;
                        case AugmentEffectType.QStunDurationPercent:
                            if (effect.Operation != AugmentOperation.AddBasePercent)
                                break;
                            qStunDurationPercent += value;
                            break;
                        case AugmentEffectType.EWaveStage:
                            if (effect.Operation != AugmentOperation.AddInteger)
                                break;
                            eWaveStage += Mathf.RoundToInt(value);
                            break;
                    }
                }
            }
        }

        MaximumHealthMultiplier = Mathf.Max(0.01f, 1f + maximumHealthPercent);
        DamageMultiplier = Mathf.Max(0f, 1f + damagePercent);
        AttackSpeedMultiplier = Mathf.Max(0.1f, 1f + attackSpeedPercent);
        MoveSpeedMultiplier = Mathf.Max(0.1f, 1f + moveSpeedPercent);
        SkillCooldownMultiplier = Mathf.Clamp(1f + skillCooldownPercent, 0.1f, 1f);
        QStunRadiusMultiplier = Mathf.Max(0.1f, 1f + qStunRadiusPercent);
        QStunDurationMultiplier = Mathf.Max(0.1f, 1f + qStunDurationPercent);
        EWaveStage = Mathf.Max(0, eWaveStage);
        Changed?.Invoke();
    }

    void ResolveRunState()
    {
        if (runState == null)
            runState = GetComponent<AugmentRunState>() ??
                FindFirstObjectByType<AugmentRunState>();
    }

    void OnStackChanged(AugmentDefinition _, int __)
    {
        Recalculate();
    }
}
