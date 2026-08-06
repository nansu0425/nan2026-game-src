using UnityEngine;
using UnityEngine.Serialization;

[CreateAssetMenu(
    fileName = "Boss_Sevarog",
    menuName = "NAN2026/Bosses/Sevarog Definition")]
public sealed class SevarogBossDefinition : ScriptableObject
{
    [Header("Core")]
    [Min(1f)] public float maxHealth = 3500f;
    [Min(0f)] public float moveSpeed = 2.8f;
    [Min(0f)] public float turnSpeed = 420f;
    [Min(0.1f)] public float meleeRange = 3.4f;
    [Min(0f)] public float patternRecovery = 1.1f;

    [Header("Movement patterns")]
    [Min(0f)] public float dashSpeed = 10f;
    [Min(0.05f)] public float dashDuration = 0.42f;
    [Tooltip("Gap kept between the boss center and the player's nearest collider point after F2/F6 dashes.")]
    [Min(0f)] public float dashStoppingDistance = 0.8f;
    [Min(0f)] public float chargeSpeed = 12f;
    [Range(1f, 4f)] public float chargeUpperBodyAnimationSpeed = 2.1f;
    [Min(0.1f)] public float chargeDuration = 2.2f;
    [Min(0.1f)] public float chargeWarning = 1.05f;

    [Header("Combat damage")]
    [Min(0f)] public float meleeDamage = 14f;
    [Min(0f)] public float dashDamage = 22f;
    [Min(0f)] public float soulSiphonDamage = 16f;
    [Min(0f)] public float longChargeDamage = 26f;
    [Min(0f)] public float tripleDonutDamage = 24f;
    [Min(0f)] public float counterDashDamage = 32f;
    [Min(0f)] public float counterCastDamage = 38f;

    [Header("Combat areas")]
    [Min(0.1f)] public float meleeHitRadius = 4f;
    [Range(1f, 360f)] public float meleeHitAngle = 120f;
    [Tooltip("F5 third hit: the narrower downward hammer slam.")]
    [Min(0.1f)] public float meleeFinisherHitRadius = 3f;
    [Tooltip("F5 third hit sector angle. Kept narrow because it is a downward slam.")]
    [Range(1f, 360f)] public float meleeFinisherHitAngle = 55f;
    [Min(0.1f)] public float dashHitRadius = 4.2f;
    [Range(1f, 360f)] public float dashHitAngle = 140f;
    [Min(0.1f)] public float chargeContactRadius = 1.6f;
    [Min(0.1f)] public float soulSiphonRadius = 2.1f;
    [Min(0.1f)] public float donutInnerRadius = 3f;
    [Min(0.1f)] public float donutMiddleRadius = 6f;
    [Min(0.1f)] public float donutOuterRadius = 9f;
    [Min(0.1f)] public float counterDashHitRadius = 6.5f;
    [Range(1f, 360f)] public float counterDashHitAngle = 170f;
    [Min(0.1f)] public float counterCastHitRadius = 9f;

    [Header("Combat timing")]
    [Min(1)] public int soulSiphonPulseCount = 3;
    [Min(0.05f)] public float soulSiphonWarning = 0.9f;
    [Min(0f)] public float soulSiphonPulseInterval = 0.16f;
    [FormerlySerializedAs("soulSiphonHandHeight")]
    [Min(0.1f)] public float soulSiphonStrikeHeight = 5.5f;
    [Min(0.05f)] public float donutWarning = 0.45f;
    [Min(0f)] public float donutRingInterval = 0.12f;

    [Header("Counter and groggy")]
    [Tooltip("F5 turns toward the player only between hammer swings.")]
    [Min(0f)] public float meleeComboReaimTurnSpeed = 100f;
    [Min(0.1f)] public float ultimateCounterWindow = 1.2f;
    [Tooltip("How quickly F2 follows the player during its counter preparation.")]
    [Min(0f)] public float counterTrackingTurnSpeed = 160f;
    [Tooltip("F2 stops tracking this many seconds before its counter window ends.")]
    [Min(0f)] public float counterDirectionLockLeadTime = 0.28f;
    [Min(0.1f)] public float castCounterWindow = 1.5f;
    [Tooltip("Extra hold after Q starts inside an open counter window.")]
    [Min(0.1f)] public float counterResolveGrace = 2.6f;
    [Min(0.1f)] public float groggyDuration = 4f;
    [Min(1f)] public float groggyDamageMultiplier = 1.3f;
    [Range(0.05f, 0.95f)] public float phaseTwoHealthRatio = 0.5f;
    [Min(1)] public int patternsBetweenCounters = 4;

    [Header("Prototype")]
    [Tooltip("Useful only in isolated prefab previews. Stage flow should call Activate.")]
    public bool activateOnEnable;
}
