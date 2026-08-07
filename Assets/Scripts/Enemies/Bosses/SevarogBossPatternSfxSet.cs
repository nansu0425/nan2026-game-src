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
