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
                    if (effect == null ||
                        effect.Operation != AugmentOperation.AddBasePercent)
                    {
                        continue;
                    }

                    float value = effect.Value * stack;
                    switch (effect.EffectType)
                    {
                        case AugmentEffectType.MaximumHealthPercent:
                            maximumHealthPercent += value;
                            break;
                        case AugmentEffectType.DamagePercent:
                            damagePercent += value;
                            break;
                        case AugmentEffectType.AttackSpeedPercent:
                            attackSpeedPercent += value;
                            break;
                        case AugmentEffectType.MoveSpeedPercent:
                            moveSpeedPercent += value;
                            break;
                        case AugmentEffectType.SkillCooldownPercent:
                            skillCooldownPercent += value;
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
