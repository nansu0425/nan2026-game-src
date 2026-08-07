using System.Collections.Generic;
using UnityEngine;

public static class AugmentValuePreview
{
    public static string Build(
        AugmentDefinition definition,
        PlayerAugmentStats stats,
        PlayerHealth health,
        WebGLTestPlayerController controller,
        DarkKnightRoarCombat roarCombat,
        CharacterDefinition activeCharacter,
        SorceressIceNovaSkill iceNova,
        SorceressMeteorSkill meteor)
    {
        if (definition == null || definition.Effects == null)
            return string.Empty;

        List<string> rows = new();
        foreach (AugmentEffect effect in definition.Effects)
        {
            if (effect == null)
                continue;

            AddEffectPreview(
                rows,
                effect,
                stats,
                health,
                controller,
                roarCombat,
                activeCharacter,
                iceNova,
                meteor);
        }

        return string.Join("\n", rows);
    }

    static void AddEffectPreview(
        List<string> rows,
        AugmentEffect effect,
        PlayerAugmentStats stats,
        PlayerHealth health,
        WebGLTestPlayerController controller,
        DarkKnightRoarCombat roarCombat,
        CharacterDefinition activeCharacter,
        SorceressIceNovaSkill iceNova,
        SorceressMeteorSkill meteor)
    {
        float amount = effect.Value;
        switch (effect.EffectType)
        {
            case AugmentEffectType.MaximumHealthPercent:
            {
                float currentMultiplier = stats != null
                    ? stats.MaximumHealthMultiplier
                    : 1f;
                if (health == null)
                {
                    AddPercentRow(
                        rows,
                        "최대 체력",
                        currentMultiplier,
                        currentMultiplier + amount);
                    break;
                }

                float baseValue = health.BaseMax;
                AddRow(
                    rows,
                    "최대 체력",
                    baseValue * currentMultiplier,
                    baseValue * (currentMultiplier + amount));
                break;
            }
            case AugmentEffectType.DamagePercent:
            {
                float current = stats != null ? stats.DamageMultiplier : 1f;
                AddPercentRow(rows, "피해 배율", current, current + amount);
                break;
            }
            case AugmentEffectType.AttackSpeedPercent:
            {
                float current = stats != null
                    ? stats.AttackSpeedMultiplier
                    : 1f;
                AddPercentRow(rows, "공격 속도", current, current + amount);
                break;
            }
            case AugmentEffectType.MoveSpeedPercent:
            {
                float current = stats != null ? stats.MoveSpeedMultiplier : 1f;
                AddPercentRow(rows, "이동 속도", current, current + amount);
                break;
            }
            case AugmentEffectType.SkillCooldownPercent:
            {
                float current = stats != null
                    ? stats.SkillCooldownMultiplier
                    : 1f;
                float next = Mathf.Clamp(current + amount, 0.1f, 1f);
                if (controller == null)
                {
                    AddPercentRow(rows, "재사용 대기시간", current, next);
                    break;
                }

                float baseQ = controller.BaseQCooldown;
                float baseE = controller.BaseECooldown;
                AddSecondsRow(rows, "Q 재사용", baseQ * current, baseQ * next);
                AddSecondsRow(rows, "E 재사용", baseE * current, baseE * next);
                break;
            }
            case AugmentEffectType.QStunRadiusPercent:
            {
                float currentMultiplier = stats != null
                    ? stats.QStunRadiusMultiplier
                    : 1f;
                if (activeCharacter != null &&
                    activeCharacter.Id == PlayerCharacterId.Sorceress &&
                    iceNova != null)
                {
                    AddMetersRow(
                        rows,
                        "빙결 반경",
                        iceNova.BaseEffectRadius * currentMultiplier,
                        iceNova.BaseEffectRadius *
                            (currentMultiplier + amount));
                    break;
                }
                if (roarCombat == null)
                {
                    AddPercentRow(
                        rows,
                        "기절 반경",
                        currentMultiplier,
                        currentMultiplier + amount);
                    break;
                }

                float current = roarCombat.MaximumRadius;
                float next = current *
                    ((currentMultiplier + amount) / currentMultiplier);
                AddMetersRow(rows, "기절 반경", current, next);
                break;
            }
            case AugmentEffectType.QStunDurationPercent:
            {
                float currentMultiplier = stats != null
                    ? stats.QStunDurationMultiplier
                    : 1f;
                if (activeCharacter != null &&
                    activeCharacter.Id == PlayerCharacterId.Sorceress &&
                    iceNova != null)
                {
                    AddSecondsRow(
                        rows,
                        "빙결 시간",
                        iceNova.FreezeDuration * currentMultiplier,
                        iceNova.FreezeDuration *
                            (currentMultiplier + amount));
                    break;
                }
                if (roarCombat == null)
                {
                    AddPercentRow(
                        rows,
                        "기절 시간",
                        currentMultiplier,
                        currentMultiplier + amount);
                    break;
                }

                float current = roarCombat.StunDuration;
                float next = current *
                    ((currentMultiplier + amount) / currentMultiplier);
                AddSecondsRow(rows, "기절 시간", current, next);
                break;
            }
            case AugmentEffectType.EWaveStage:
            {
                int currentStage = stats != null ? stats.EWaveStage : 0;
                int nextStage = currentStage + Mathf.RoundToInt(amount);
                if (activeCharacter != null &&
                    activeCharacter.Id == PlayerCharacterId.Sorceress &&
                    meteor != null)
                {
                    AddSorceressEPreview(
                        rows,
                        meteor,
                        currentStage,
                        nextStage);
                    break;
                }
                int currentCount = PlayerAugmentStats.GetEWaveCount(currentStage);
                int nextCount = PlayerAugmentStats.GetEWaveCount(nextStage);
                if (currentCount != nextCount)
                {
                    rows.Add($"검기 수\n{currentCount} → {nextCount}");
                }
                else
                {
                    float currentDamage = PlayerAugmentStats
                        .GetEAuxiliaryWaveDamageMultiplier(currentStage);
                    float nextDamage = PlayerAugmentStats
                        .GetEAuxiliaryWaveDamageMultiplier(nextStage);
                    AddPercentRow(
                        rows,
                        "측면 검기 피해",
                        currentDamage,
                        nextDamage);
                }
                break;
            }
            case AugmentEffectType.MonkDamageResonanceStage:
            {
                int currentStage = stats != null
                    ? stats.MonkDamageResonanceStage
                    : 0;
                int nextStage = Mathf.Clamp(
                    currentStage + Mathf.RoundToInt(amount),
                    0,
                    5);
                float currentValue = PlayerAugmentStats
                    .GetMonkDamageResonanceValue(currentStage);
                float nextValue = PlayerAugmentStats
                    .GetMonkDamageResonanceValue(nextStage);
                float currentSlow = PlayerAugmentStats
                    .GetMonkIceResonanceSlowValue(currentStage);
                float nextSlow = PlayerAugmentStats
                    .GetMonkIceResonanceSlowValue(nextStage);
                AddPercentRow(
                    rows,
                    "공명 발동 확률",
                    currentValue * 0.01f,
                    nextValue * 0.01f);
                AddRow(rows, "번개 공명 피해", currentValue, nextValue);
                AddPercentRow(
                    rows,
                    "냉기 이동 감속",
                    currentSlow * 0.01f,
                    nextSlow * 0.01f);
                AddPercentRow(
                    rows,
                    "냉기 공격속도 감속",
                    currentSlow * 0.01f,
                    nextSlow * 0.01f);
                break;
            }
            case AugmentEffectType.MonkRushRechargeStage:
            {
                int currentStage = stats != null
                    ? stats.MonkRushRechargeStage
                    : 0;
                int nextStage = Mathf.Clamp(
                    currentStage + Mathf.RoundToInt(amount),
                    0,
                    5);
                float currentChance = PlayerAugmentStats
                    .GetMonkRushRechargeChance(currentStage);
                float nextChance = PlayerAugmentStats
                    .GetMonkRushRechargeChance(nextStage);
                AddPercentRow(
                    rows,
                    "우클릭 사용 시 충전 회복 확률",
                    currentChance * 0.01f,
                    nextChance * 0.01f);
                break;
            }
            case AugmentEffectType.MonkQRangeStage:
            {
                int currentStage = stats != null
                    ? stats.MonkQRangeStage
                    : 0;
                int nextStage = Mathf.Clamp(
                    currentStage + Mathf.RoundToInt(amount),
                    0,
                    3);
                AddPercentRow(
                    rows,
                    "종 충격파 범위",
                    PlayerAugmentStats.GetMonkSkillRangeMultiplier(
                        currentStage),
                    PlayerAugmentStats.GetMonkSkillRangeMultiplier(
                        nextStage));
                break;
            }
            case AugmentEffectType.MonkERangeStage:
            {
                int currentStage = stats != null
                    ? stats.MonkERangeStage
                    : 0;
                int nextStage = Mathf.Clamp(
                    currentStage + Mathf.RoundToInt(amount),
                    0,
                    3);
                AddPercentRow(
                    rows,
                    "E 전진 거리",
                    PlayerAugmentStats.GetMonkSkillRangeMultiplier(
                        currentStage),
                    PlayerAugmentStats.GetMonkSkillRangeMultiplier(
                        nextStage));
                break;
            }
        }
    }

    static void AddSorceressEPreview(
        List<string> rows,
        SorceressMeteorSkill meteor,
        int currentStage,
        int nextStage)
    {
        if (currentStage < 1 && nextStage >= 1)
        {
            AddMetersRow(
                rows,
                "불길 반경",
                meteor.BurningGroundRadius,
                meteor.BurningGroundRadius * 1.2f);
            return;
        }
        if (currentStage < 2 && nextStage >= 2)
        {
            AddSecondsRow(
                rows,
                "불길 지속 시간",
                meteor.BurningGroundDuration,
                meteor.BurningGroundDuration * 1.5f);
            return;
        }

        rows.Add("운석 수\n1 → 2");
    }

    static void AddRow(
        List<string> rows,
        string label,
        float current,
        float next)
    {
        rows.Add($"{label}\n{Format(current)} → {Format(next)}");
    }

    static void AddPercentRow(
        List<string> rows,
        string label,
        float current,
        float next)
    {
        rows.Add(
            $"{label}\n{Format(current * 100f)}% → {Format(next * 100f)}%");
    }

    static void AddSecondsRow(
        List<string> rows,
        string label,
        float current,
        float next)
    {
        rows.Add($"{label}\n{Format(current)}초 → {Format(next)}초");
    }

    static void AddMetersRow(
        List<string> rows,
        string label,
        float current,
        float next)
    {
        rows.Add($"{label}\n{Format(current)}m → {Format(next)}m");
    }

    static string Format(float value)
    {
        return value.ToString("0.#");
    }
}
