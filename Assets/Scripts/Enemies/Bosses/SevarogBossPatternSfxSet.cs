using UnityEngine;

[CreateAssetMenu(
    fileName = "BossPatternSfx_Default",
    menuName = "NAN2026/Bosses/Pattern SFX Set")]
public sealed class SevarogBossPatternSfxSet : ScriptableObject
{
    [Header("Melee and dash swings")]
    public EnemySfxSet.Entry meleeSwing1 = new();
    public EnemySfxSet.Entry meleeSwing2 = new();
    public EnemySfxSet.Entry meleeSwing3 = new();

    [Header("Melee playback offsets")]
    [Min(0f)] public float meleeSwing1StartSeconds = 0.2f;
    [Min(0f)] public float meleeSwing2StartSeconds = 0.05f;
    [Min(0f)] public float meleeSwing3StartSeconds = 0.33f;

    [Tooltip("Counter hammer release. Playback starts at the authored impact section.")]
    public EnemySfxSet.Entry counterSwing = new();

    [Min(0f)]
    [Tooltip("Seconds skipped at the beginning of the counter swing clip.")]
    public float counterSwingStartSeconds = 0.5f;

    [Header("Counter opening")]
    public EnemySfxSet.Entry counterStart = new();

    [Header("Sustained charges")]
    public EnemySfxSet.Entry hammerGrowCharge = new();
    [Min(0f)] public float hammerGrowChargeStartSeconds = 2.8f;
    public EnemySfxSet.Entry counterGroundCharge = new();

    [Header("Triple donut and counter ground burst")]
    public EnemySfxSet.Entry donutBurst1 = new();
    public EnemySfxSet.Entry donutBurst2 = new();
    public EnemySfxSet.Entry donutBurst3 = new();

    [Header("Falling smoke marks")]
    public EnemySfxSet.Entry blackSmokeFall = new();
    public EnemySfxSet.Entry blackSmokeImpact = new();

    [Header("Boss vocals")]
    [Tooltip("카운터 근접(F2)이 시작돼 망치를 키우는 동안의 발성. 카운터가 " +
             "성공하면 stunnedVocal 이 이 소리를 끊는다.")]
    public EnemySfxSet.Entry counterChargeVocal = new();

    [Tooltip("소환 패턴 시전 발성.")]
    public EnemySfxSet.Entry summonVocal = new();

    [Tooltip("카운터에 맞아 그로기에 빠질 때의 발성. 클립이 여럿이면 무작위로 " +
             "하나가 나간다.")]
    public EnemySfxSet.Entry stunnedVocal = new();

    [Tooltip("등장 발성. 보스가 지면에서 모습을 드러내는 인트로에 나간다.")]
    public EnemySfxSet.Entry spawnVocal = new();


    [Tooltip("관통 돌진(F8) 예비 발성. 등장 발성과 같은 클립을 써도 좋다 — " +
             "'무언가를 크게 준비한다'는 같은 신호이기 때문이다.")]
    public EnemySfxSet.Entry longChargePrepVocal = new();

    [Tooltip("관통 돌진이 실제로 튀어 나가는 순간의 발성.")]
    public EnemySfxSet.Entry longChargeDashVocal = new();

    [Tooltip("장판 계열(도넛·카운터 장판·소울 사이펀) 시전 발성. 같은 계열이 " +
             "같은 소리를 내야 플레이어가 '바닥을 봐야 한다'를 학습한다.")]
    public EnemySfxSet.Entry areaSkillVocal = new();

    [Tooltip("피격 신음. <b>다른 발성이 나고 있으면 아예 무시된다</b> — 패턴 " +
             "예고 발성이 신음에 잘리면 그 정보를 놓치기 때문이다. 물리 타격음은 " +
             "이것과 별개로 항상 난다.")]
    public EnemySfxSet.Entry hitVocal = new();

    [Header("Attack grunts")]
    [Tooltip("근접 3타의 1·2·3타 기합. 확률을 낮추면 매 타 나지 않아 덜 지친다.")]
    public EnemySfxSet.Entry attackVocal1 = new();
    public EnemySfxSet.Entry attackVocal2 = new();
    public EnemySfxSet.Entry attackVocal3 = new();

    public EnemySfxSet.Entry GetAttackVocal(int zeroBasedIndex) =>
        zeroBasedIndex switch
        {
            0 => attackVocal1,
            1 => attackVocal2,
            _ => attackVocal3,
        };

    [Header("Summon")]
    public EnemySfxSet.Entry summonPortalOpen = new();
    public EnemySfxSet.Entry[] summonGroundEmerges =
        System.Array.Empty<EnemySfxSet.Entry>();

    public EnemySfxSet.Entry GetMeleeSwing(int zeroBasedIndex) =>
        zeroBasedIndex switch
        {
            0 => meleeSwing1,
            1 => meleeSwing2,
            _ => meleeSwing3,
        };

    public float GetMeleeSwingStartSeconds(int zeroBasedIndex) =>
        zeroBasedIndex switch
        {
            0 => meleeSwing1StartSeconds,
            1 => meleeSwing2StartSeconds,
            _ => meleeSwing3StartSeconds,
        };

    public EnemySfxSet.Entry GetDonutBurst(int zeroBasedIndex) =>
        zeroBasedIndex switch
        {
            0 => donutBurst1,
            1 => donutBurst2,
            _ => donutBurst3,
        };
}
