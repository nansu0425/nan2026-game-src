using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Isolated controls and live status for EnemyTestSceneTesh.</summary>
[DefaultExecutionOrder(-900)]
public sealed class SevarogBossTestHarness : MonoBehaviour
{
    [SerializeField] SevarogBossController boss;
    [SerializeField] SevarogBossCombat combat;
    [SerializeField] Transform playerTarget;
    [SerializeField] GameObject regularEnemiesRoot;
    [SerializeField] GameObject gameFlowRoot;
    [SerializeField] bool isolateBoss = true;

    [Header("Test Character Switching")]
    [SerializeField] PlayerCharacterHost characterHost;
    [SerializeField] PlayerCharacterId initialTestCharacter =
        PlayerCharacterId.Warrior;
    [SerializeField] bool autoActivate = true;

    GUIStyle panelStyle;
    GUIStyle titleStyle;
    GUIStyle labelStyle;

    void Awake()
    {
        // EnemyTestSceneTesh may use fast enter-play without a scene reload.
        // Always restore the test subject after editor-side visual inspection.
        if (boss != null)
            boss.enabled = true;
        if (!isolateBoss)
            return;
        if (regularEnemiesRoot != null)
            regularEnemiesRoot.SetActive(false);
        if (gameFlowRoot != null)
            gameFlowRoot.SetActive(false);
    }

void Start()
    {
        if (characterHost == null)
            characterHost = FindFirstObjectByType<PlayerCharacterHost>();

        SwitchTestCharacter(initialTestCharacter);

        if (boss == null)
            return;
        if (combat == null)
            combat = boss.GetComponent<SevarogBossCombat>();
        boss.Initialize(playerTarget);
        if (autoActivate)
            boss.Activate(playerTarget);
    }

void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        if (keyboard.digit1Key.wasPressedThisFrame)
            SwitchTestCharacter(PlayerCharacterId.Warrior);
        if (keyboard.digit2Key.wasPressedThisFrame)
            SwitchTestCharacter(PlayerCharacterId.Sorceress);
        if (keyboard.digit3Key.wasPressedThisFrame)
            SwitchTestCharacter(PlayerCharacterId.Monk);

        if (boss == null)
            return;

        if (keyboard.f1Key.wasPressedThisFrame)
            boss.ResetForTesting(playerTarget);
        if (keyboard.f2Key.wasPressedThisFrame)
        {
            boss.StartPatternForTesting(
                SevarogBossController.Pattern.CounterDash);
        }
        if (keyboard.f3Key.wasPressedThisFrame)
        {
            boss.StartPatternForTesting(
                SevarogBossController.Pattern.CounterCast);
        }
        if (keyboard.f4Key.wasPressedThisFrame)
            EnterPhaseTwo();
        if (keyboard.f5Key.wasPressedThisFrame)
            boss.StartPatternForTesting(SevarogBossController.Pattern.MeleeCombo);
        if (keyboard.f6Key.wasPressedThisFrame)
            boss.StartPatternForTesting(SevarogBossController.Pattern.DashSwing);
        if (keyboard.f7Key.wasPressedThisFrame)
            boss.StartPatternForTesting(SevarogBossController.Pattern.SoulSiphon);
        if (keyboard.f8Key.wasPressedThisFrame)
            boss.StartPatternForTesting(SevarogBossController.Pattern.LongCharge);
        if (keyboard.f9Key.wasPressedThisFrame)
            boss.StartPatternForTesting(SevarogBossController.Pattern.TripleDonut);
        if (keyboard.f10Key.wasPressedThisFrame)
        {
            boss.StartPatternForTesting(
                SevarogBossController.Pattern.SummonMinions);
        }
    }

    void EnterPhaseTwo()
    {
        if (boss.Health == null || boss.Health.IsDead)
            return;
        float targetHealth = boss.Health.Max * 0.49f;
        float damage = Mathf.Max(0f, boss.Health.Current - targetHealth);
        if (damage <= 0f)
            return;
        boss.Health.TakeDamage(
            damage,
            new DamageInfo(gameObject, transform.position));
    }

    void OnGUI()
    {
        if (boss == null)
            return;
        BuildStyles();

        const float width = 330f;
        Rect area = new(Screen.width - width - 18f, 18f, width, 320f);
        GUILayout.BeginArea(area, panelStyle);
        GUILayout.Label("SEVAROG BOSS TEST", titleStyle);
        GUILayout.Space(5f);
        GUILayout.Label($"상태: {boss.State}", labelStyle);
        GUILayout.Label($"패턴: {boss.CurrentPattern}", labelStyle);
        GUILayout.Label(
            $"체력: {boss.Health.Current:0} / {boss.Health.Max:0}",
            labelStyle);
        GUILayout.Label(
            $"2페이즈: {(boss.IsPhaseTwo ? "활성" : "비활성")}",
            labelStyle);
        GUILayout.Label(
            $"카운터 창: {(boss.IsCounterWindowOpen ? "Q 가능" : "닫힘")}",
            labelStyle);
        GUILayout.Label(
            $"받는 피해 배율: {boss.Health.DamageTakenMultiplier:0.00}",
            labelStyle);
        GUILayout.Label(
            $"Q 예약/성공: {boss.CounterReservationCount} / " +
            $"{boss.CounterSuccessCount}",
            labelStyle);
        if (combat != null)
        {
            GUILayout.Label(
                $"Boss hits / dodge avoids: {combat.SuccessfulHitCount} / " +
                $"{combat.InvulnerableAvoidCount}", labelStyle);
            GUILayout.Label($"Last damage: {combat.LastDamage:0}", labelStyle);
        }

        string characterName = characterHost?.ActiveCharacter != null
            ? characterHost.ActiveCharacter.DisplayName
            : "None";
        GUILayout.Label(
            $"Character: {characterName} | 1 Knight  2 Sorceress  3 Monk",
            labelStyle);
GUILayout.Space(7f);
        GUILayout.Label("F1 초기화  F2 대공격 창  F3 대시전 창", labelStyle);
        GUILayout.Label("F4 2페이즈  |  Q 카운터 가능 / E 카운터 불가", labelStyle);
        GUILayout.Label(
            "F5 melee | F6 dash | F7 soul | F8 charge | F9 donut",
            labelStyle);
        GUILayout.Label("F10 summon minions", labelStyle);
        GUILayout.EndArea();
    }

    void BuildStyles()
    {
        if (panelStyle != null)
            return;
        panelStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(14, 14, 12, 12),
            normal = { textColor = Color.white },
        };
        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(0.55f, 1f, 0.63f) },
        };
        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            normal = { textColor = new Color(0.9f, 0.92f, 0.94f) },
        };
    }


void SwitchTestCharacter(PlayerCharacterId characterId)
    {
        if (characterHost == null || !characterHost.TrySelect(characterId))
            return;

        playerTarget = characterHost.transform;
        if (boss != null)
            boss.Initialize(playerTarget);
    }
}
