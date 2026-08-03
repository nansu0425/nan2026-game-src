using UnityEngine;

/// <summary>
/// Pulls the off hand onto a weapon that is rigidly parented to the main
/// hand, so a two-handed prop reads as gripped by both hands even when the
/// source clips were not authored for that grip.
///
/// Nothing on disk is modified: the clips and the skeleton are untouched.
/// Every LateUpdate this overwrites the current-frame rotations of the off
/// arm, and the weapon socket's transform — its rotation only when the arm
/// cannot otherwise reach — after the Animator has written the sampled pose.
/// Disabling the component restores the authored pose on the next frame.
///
/// The grip point slides to whatever point of the weapon axis is closest to
/// the animated fist, so clips that grip in reverse need no special case.
/// When the target is out of arm reach the effect fades itself out and the
/// clip is left exactly as authored, which is what keeps unarmed-looking
/// clips such as Idle on a natural one-handed hold.
///
/// The weapon then slides along its own axis until its centre sits midway
/// between the two grips. A clip authored for a two-handed grip barely moves
/// it, because the socket was placed to balance those clips already; a
/// reversed-grip clip such as HeavyWeaponSwing, whose off hand grips 27 cm
/// below the main hand instead of 37 cm above it, would otherwise be held by
/// the bottom third of the shaft.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public sealed class TwoHandWeaponGrip : MonoBehaviour
{
    const float Epsilon = 1e-6f;

    [Header("Weapon")]
    [Tooltip("Socket the weapon hangs off. Rotated only when the off arm " +
             "cannot reach the weapon on its own.")]
    [SerializeField] Transform weaponSocket;
    [Tooltip("Length axis of the weapon in socket local space.")]
    [SerializeField] Vector3 weaponAxisLocal = Vector3.up;
    [Tooltip("Range along the weapon axis the off hand may grip, in metres " +
             "from the socket origin.")]
    [SerializeField] float gripSpanMin = -0.68f;
    [SerializeField] float gripSpanMax = 1.05f;
    [Tooltip("Point of the weapon axis the two grips are balanced around, " +
             "in metres from the socket origin. Measured on the mesh: the " +
             "staff's midpoint sits 18.5 cm above the main hand.")]
    [SerializeField] float weaponCentre = 0.185f;

    [Header("Off arm")]
    [SerializeField] Transform upperArm;
    [SerializeField] Transform foreArm;
    [SerializeField] Transform hand;
    [Tooltip("Bones averaged into the fist centre. The weapon is aimed at " +
             "this point, not at the wrist.")]
    [SerializeField] Transform[] fistBones;
    [Tooltip("Direction the weapon runs through the closed hand, in hand " +
             "local space.")]
    [SerializeField] Vector3 handGripAxisLocal = Vector3.right;

    [Header("Tuning")]
    [Range(0f, 1f)]
    [SerializeField] float weight = 1f;
    [Tooltip("How far the weapon may be rotated inside the main hand to " +
             "bring it within the off arm's reach.")]
    [SerializeField] float maxWeaponAimDegrees = 30f;
    [Tooltip("Arm extension, as a fraction of the fully straight arm, that " +
             "the solver keeps below.")]
    [SerializeField] float reachLimit = 0.97f;
    [Tooltip("Arm extension at which the grip releases completely.")]
    [SerializeField] float releaseStretch = 1.05f;
    [Tooltip("Elbow bend the off arm is kept above, in degrees. When the " +
             "nearest grip would fold tighter than this the hand slides out " +
             "along the weapon instead, the way a real grip would.")]
    [SerializeField] float minElbowDegrees = 45f;
    [Range(0f, 1f)]
    [Tooltip("How much the off hand is twisted to wrap the weapon axis.")]
    [SerializeField] float handAlignWeight = 1f;
    [Range(0f, 1f)]
    [Tooltip("How much of the slide that balances the weapon between the two " +
             "grips is applied. At 0 the weapon stays where the socket puts " +
             "it and a reversed-grip clip holds it by one end.")]
    [SerializeField] float balanceWeight = 1f;
    [Tooltip("Largest slide the balance may ask for, in metres.")]
    [SerializeField] float maxBalanceSlide = 0.4f;

    Quaternion socketRestLocalRotation;
    Vector3 socketRestLocalPosition;
    bool restCaptured;

    /// <summary>Blend actually applied on the last solve, for diagnostics.</summary>
    public float ActiveWeight { get; private set; }

    /// <summary>Arm extension the last solve asked for, 1 = straight arm.</summary>
    public float ActiveStretch { get; private set; }

    /// <summary>Degrees the weapon was rotated on the last solve.</summary>
    public float ActiveAimDegrees { get; private set; }

    /// <summary>
    /// Metres the weapon was slid along its own axis on the last solve to
    /// balance it between the grips. Positive runs towards the weapon tip.
    /// </summary>
    public float ActiveBalanceSlide { get; private set; }

    /// <summary>Socket the weapon hangs off, i.e. the main hand's grip.</summary>
    public Transform WeaponSocket => weaponSocket;

    /// <summary>Weapon length axis in world space.</summary>
    public Vector3 WeaponAxisWorld => weaponSocket != null
        ? weaponSocket.TransformDirection(weaponAxisLocal).normalized
        : Vector3.up;

    /// <summary>Off-hand fist centre in world space, as the solver sees it.</summary>
    public Vector3 FistCentreWorld => IsWired() ? FistCentre() : Vector3.zero;

    void Awake() => CaptureRest();

    void OnDisable() => RestoreRest();

    void LateUpdate() => Apply();

    /// <summary>
    /// Reads the weapon socket's authored rotation as the pose to solve from.
    /// Call after re-parenting or re-authoring the socket.
    /// </summary>
    public void CaptureRest()
    {
        if (weaponSocket == null)
            return;

        socketRestLocalRotation = weaponSocket.localRotation;
        socketRestLocalPosition = weaponSocket.localPosition;
        restCaptured = true;
    }

    /// <summary>
    /// Solves and writes the grip for the current frame. Called from
    /// LateUpdate; exposed so editor tooling can measure the exact same
    /// code path against a sampled clip.
    /// </summary>
    public void Apply()
    {
        ActiveWeight = 0f;
        ActiveStretch = 0f;
        ActiveAimDegrees = 0f;
        ActiveBalanceSlide = 0f;

        if (!IsWired())
            return;

        if (!restCaptured)
            CaptureRest();

        // Undo the previous frame's aim and slide: the socket is not
        // animated, so without this they would accumulate.
        weaponSocket.localRotation = socketRestLocalRotation;
        weaponSocket.localPosition = socketRestLocalPosition;

        if (weight <= 0f)
            return;

        Vector3 fist = FistCentre();
        Vector3 origin = weaponSocket.position;
        Vector3 axis =
            weaponSocket.TransformDirection(weaponAxisLocal).normalized;

        Vector3 toFist = fist - origin;
        if (toFist.sqrMagnitude < Epsilon)
            return;

        // The axis is a line, not a ray: aim towards whichever end the fist
        // is already on, which is what makes a reversed grip work.
        float side = Vector3.Dot(toFist, axis) < 0f ? -1f : 1f;
        Vector3 wanted = toFist.normalized * side;
        float fullAim = Vector3.Angle(axis, wanted);

        float aimCap = fullAim > Epsilon
            ? Mathf.Min(1f, maxWeaponAimDegrees / fullAim)
            : 0f;

        // The balance moves the weapon along its own axis, so the axis line
        // — and every solve below — is untouched by it. It is threaded
        // through only because the grip span travels with the weapon.
        float fullSlide = BalanceSlide(Vector3.Dot(toFist, axis));

        // Pass 1: smallest aim that brings the arm within reach, then the
        // blend that extension implies.
        float aim =
            SolveAim(fist, origin, axis, wanted, side, aimCap, fullSlide);
        float stretch =
            StretchFor(fist, origin, axis, wanted, side, aim, fullSlide);
        float blend = weight * Mathf.Clamp01(
            (releaseStretch - stretch) /
            Mathf.Max(releaseStretch - reachLimit, Epsilon));

        ActiveStretch = stretch;
        if (blend <= 0f)
            return;

        // Pass 2: fade the aim out with the blend so the weapon returns to
        // the authored pose continuously, then solve against that aim.
        float appliedAim = aim * blend;
        Vector3 finalAxis = AimedAxis(axis, wanted, appliedAim);
        if (appliedAim > 0f)
        {
            Vector3 aimPivot = Vector3.Cross(axis, wanted);
            if (aimPivot.sqrMagnitude > Epsilon)
            {
                float degrees = fullAim * appliedAim;
                weaponSocket.rotation =
                    Quaternion.AngleAxis(degrees, aimPivot.normalized) *
                    weaponSocket.rotation;
                ActiveAimDegrees = degrees;
            }
        }

        // Fades with the blend for the same reason the aim does: a releasing
        // grip has to hand the weapon back exactly as authored.
        float slide =
            BalanceSlide(Vector3.Dot(fist - origin, finalAxis)) * blend;

        Quaternion handTarget = HandTarget(finalAxis * side,
            blend * handAlignWeight);
        SolveGrip(fist, origin, finalAxis, handTarget, slide,
            out Vector3 wristTarget);

        SolveTwoBoneIK(
            upperArm, foreArm, hand,
            Vector3.Lerp(hand.position, wristTarget, blend));
        hand.rotation = handTarget;

        // Last, so that the aim above still pivots on the main hand's grip
        // rather than on the slid socket.
        weaponSocket.position += finalAxis * slide;

        ActiveWeight = blend;
        ActiveBalanceSlide = slide;
    }

    bool IsWired()
    {
        return weaponSocket != null && upperArm != null && foreArm != null &&
               hand != null && fistBones != null && fistBones.Length > 0;
    }

    void RestoreRest()
    {
        if (restCaptured && weaponSocket != null)
        {
            weaponSocket.localRotation = socketRestLocalRotation;
            weaponSocket.localPosition = socketRestLocalPosition;
        }

        ActiveWeight = 0f;
        ActiveAimDegrees = 0f;
        ActiveBalanceSlide = 0f;
    }

    Vector3 FistCentre()
    {
        Vector3 sum = Vector3.zero;
        int counted = 0;
        for (int index = 0; index < fistBones.Length; index++)
        {
            Transform bone = fistBones[index];
            if (bone == null)
                continue;

            sum += bone.position;
            counted++;
        }

        return counted > 0 ? sum / counted : hand.position;
    }

    /// <summary>
    /// Slide along the weapon axis, in metres, that lands the weapon centre
    /// midway between the two grips. The main hand holds the socket origin,
    /// so that midpoint is simply half the off-hand grip offset.
    /// </summary>
    float BalanceSlide(float along)
    {
        if (balanceWeight <= 0f)
            return 0f;

        return Mathf.Clamp(
            (along * 0.5f - weaponCentre) * balanceWeight,
            -maxBalanceSlide, maxBalanceSlide);
    }

    /// <summary>
    /// Smallest weapon aim in [0, cap] that keeps the arm under
    /// <see cref="reachLimit"/>, or the cap when nothing in range does.
    /// </summary>
    float SolveAim(
        Vector3 fist,
        Vector3 origin,
        Vector3 axis,
        Vector3 wanted,
        float side,
        float cap,
        float slide)
    {
        if (cap <= 0f)
            return 0f;

        if (StretchFor(fist, origin, axis, wanted, side, 0f, slide) <=
            reachLimit)
            return 0f;

        float low = 0f;
        float high = cap;
        float best = cap;
        for (int step = 0; step < 12; step++)
        {
            float mid = (low + high) * 0.5f;
            if (StretchFor(fist, origin, axis, wanted, side, mid, slide) <=
                reachLimit)
            {
                best = mid;
                high = mid;
            }
            else
            {
                low = mid;
            }
        }

        return best;
    }

    float StretchFor(
        Vector3 fist,
        Vector3 origin,
        Vector3 axis,
        Vector3 wanted,
        float side,
        float aim,
        float slide)
    {
        // Estimate at full hand alignment: twisting the hand swings the
        // wrist around the fist by up to the wrist-to-fist offset, which is
        // far too much to leave out of the reach test.
        Vector3 aimed = AimedAxis(axis, wanted, aim);
        SolveGrip(fist, origin, aimed,
            HandTarget(aimed * side, handAlignWeight), slide,
            out Vector3 wristTarget);

        float span = ArmSpan();
        if (span < Epsilon)
            return float.MaxValue;

        return Vector3.Distance(upperArm.position, wristTarget) / span;
    }

    float ArmSpan()
    {
        return Vector3.Distance(upperArm.position, foreArm.position) +
               Vector3.Distance(foreArm.position, hand.position);
    }

    Quaternion HandTarget(Vector3 weaponAxis, float alignBlend)
    {
        return alignBlend <= 0f
            ? hand.rotation
            : Quaternion.Slerp(
                hand.rotation, AlignedHandRotation(weaponAxis), alignBlend);
    }

    /// <summary>
    /// Picks where along the weapon the off hand grips, and the wrist
    /// position that puts the fist centre — not the wrist — on that point
    /// once the hand has been twisted to wrap the weapon. Offsets are
    /// measured from the socket, so the grip span travels with
    /// <paramref name="slide"/>.
    /// </summary>
    Vector3 SolveGrip(
        Vector3 fist,
        Vector3 origin,
        Vector3 axis,
        Quaternion handRotation,
        float slide,
        out Vector3 wristTarget)
    {
        Vector3 fistOffset =
            Quaternion.Inverse(hand.rotation) * (fist - hand.position);

        // Wrist target as a function of the grip offset: a straight line
        // along the weapon, because the hand twist does not depend on it.
        Vector3 wristAtOrigin = origin - handRotation * fistOffset;

        float along = Vector3.Dot(fist - origin, axis);
        along = SlideOutOfFold(wristAtOrigin, axis, along, slide);
        along = Mathf.Clamp(
            along, gripSpanMin + slide, gripSpanMax + slide);

        wristTarget = wristAtOrigin + axis * along;
        return origin + axis * along;
    }

    /// <summary>
    /// Slides the grip outboard until the elbow clears
    /// <see cref="minElbowDegrees"/>. Reaching for the nearest point of the
    /// weapon can fold the arm shut when a clip throws the off hand wide;
    /// a real grip slides along the shaft instead.
    /// </summary>
    float SlideOutOfFold(
        Vector3 wristAtOrigin,
        Vector3 axis,
        float along,
        float slide)
    {
        float upper = Vector3.Distance(upperArm.position, foreArm.position);
        float lower = Vector3.Distance(foreArm.position, hand.position);
        float minReach = Mathf.Sqrt(Mathf.Max(0f,
            upper * upper + lower * lower -
            2f * upper * lower * Mathf.Cos(minElbowDegrees * Mathf.Deg2Rad)));

        // |wristAtOrigin + axis * along - shoulder| >= minReach
        Vector3 toShoulder = wristAtOrigin - upperArm.position;
        float half = Vector3.Dot(toShoulder, axis);
        float constant = toShoulder.sqrMagnitude - minReach * minReach;
        float discriminant = half * half - constant;
        if (discriminant <= 0f)
            return along;

        float spread = Mathf.Sqrt(discriminant);
        float low = -half - spread;
        float high = -half + spread;
        if (along <= low || along >= high)
            return along;

        // Both edges clear the fold; prefer sliding away from the main hand,
        // and only fall back inboard when that runs off the weapon.
        float outboard = along >= 0f ? high : low;
        float inboard = along >= 0f ? low : high;
        return outboard >= gripSpanMin + slide &&
               outboard <= gripSpanMax + slide
            ? outboard
            : inboard;
    }

    static Vector3 AimedAxis(Vector3 axis, Vector3 wanted, float aim)
    {
        return aim <= 0f
            ? axis
            : Vector3.Slerp(axis, wanted, aim).normalized;
    }

    /// <summary>
    /// Minimal twist that lays the hand's grip axis along the weapon, so the
    /// animated finger curl is preserved.
    /// </summary>
    Quaternion AlignedHandRotation(Vector3 weaponAxis)
    {
        Vector3 gripAxis =
            hand.TransformDirection(handGripAxisLocal).normalized;
        if (gripAxis.sqrMagnitude < Epsilon)
            return hand.rotation;

        // The grip axis is a line too — take whichever sign twists less.
        if (Vector3.Dot(gripAxis, weaponAxis) < 0f)
            weaponAxis = -weaponAxis;

        return Quaternion.FromToRotation(gripAxis, weaponAxis) *
               hand.rotation;
    }

    /// <summary>
    /// Analytic two-bone IK that keeps the animated bend plane, so the elbow
    /// stays where the clip put it.
    /// </summary>
    static void SolveTwoBoneIK(
        Transform root,
        Transform mid,
        Transform tip,
        Vector3 target)
    {
        Vector3 rootPos = root.position;
        Vector3 midPos = mid.position;
        Vector3 tipPos = tip.position;

        Vector3 rootToMid = midPos - rootPos;
        Vector3 midToTip = tipPos - midPos;
        Vector3 rootToTip = tipPos - rootPos;
        Vector3 rootToTarget = target - rootPos;

        float upperLength = rootToMid.magnitude;
        float lowerLength = midToTip.magnitude;
        float reach = Mathf.Clamp(
            rootToTarget.magnitude,
            Mathf.Abs(upperLength - lowerLength) + 1e-4f,
            upperLength + lowerLength - 1e-4f);

        float currentBend = TriangleAngle(
            rootToTip.magnitude, upperLength, lowerLength);
        float wantedBend = TriangleAngle(reach, upperLength, lowerLength);

        Vector3 bendAxis = Vector3.Cross(rootToMid, midToTip);
        if (bendAxis.sqrMagnitude < Epsilon)
            bendAxis = Vector3.Cross(rootToTarget, midToTip);
        if (bendAxis.sqrMagnitude < Epsilon)
            return;

        mid.rotation =
            Quaternion.AngleAxis(
                (currentBend - wantedBend) * Mathf.Rad2Deg,
                bendAxis.normalized) *
            mid.rotation;

        // Swing the whole chain onto the target after bending.
        root.rotation =
            Quaternion.FromToRotation(tip.position - rootPos, rootToTarget) *
            root.rotation;
    }

    /// <summary>Angle facing <paramref name="opposite"/> in a triangle.</summary>
    static float TriangleAngle(float opposite, float sideA, float sideB)
    {
        float denominator = 2f * sideA * sideB;
        if (denominator < Epsilon)
            return 0f;

        return Mathf.Acos(Mathf.Clamp(
            (sideA * sideA + sideB * sideB - opposite * opposite) /
            denominator, -1f, 1f));
    }
}
