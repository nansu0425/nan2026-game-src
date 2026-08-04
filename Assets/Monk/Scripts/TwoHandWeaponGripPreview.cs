using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

/// <summary>
/// Drives the staff grip preview scene: pick a clip, toggle the solver, and
/// read the off hand's distance to the weapon live.
///
/// It exists because <see cref="TwoHandWeaponGrip"/> runs in LateUpdate, and
/// the animation preview window never ticks MonoBehaviours — play mode is
/// the only place the grip can be judged.
/// </summary>
[DisallowMultipleComponent]
public sealed class TwoHandWeaponGripPreview : MonoBehaviour
{
    [SerializeField] Animator animator;
    [SerializeField] TwoHandWeaponGrip grip;
    [SerializeField] new Camera camera;
    [SerializeField] AnimationClip[] clips;

    [Header("Orbit")]
    [SerializeField] Transform pivot;
    [SerializeField] float pivotHeight = 1.15f;
    [SerializeField] float distance = 2.6f;
    [SerializeField] float yaw = 35f;
    [SerializeField] float pitch = 10f;

    int clipIndex;
    bool paused;
    float speed = 1f;
    float scrub;
    GUIStyle style;
    PlayableGraph previewGraph;
    AnimationClipPlayable previewPlayable;

    void Start()
    {
        Play(0);
    }

    void OnDestroy()
    {
        DestroyPreviewGraph();
    }

    void Update()
    {
        ReadKeys();
        ReadMouse();
        PlaceCamera();
    }

    void ReadKeys()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        for (int index = 0; index < clips.Length && index < 9; index++)
        {
            Key digit = (Key)((int)Key.Digit1 + index);
            if (keyboard[digit].wasPressedThisFrame)
                Play(index);
        }

        if (keyboard.spaceKey.wasPressedThisFrame && grip != null)
            grip.enabled = !grip.enabled;

        if (keyboard.tabKey.wasPressedThisFrame)
        {
            if (!paused)
                CaptureCurrentTime();
            paused = !paused;
            ApplySpeed();
        }

        if (keyboard.leftBracketKey.wasPressedThisFrame)
        {
            speed = Mathf.Max(0.1f, speed * 0.5f);
            ApplySpeed();
        }

        if (keyboard.rightBracketKey.wasPressedThisFrame)
        {
            speed = Mathf.Min(2f, speed * 2f);
            ApplySpeed();
        }

        if (paused)
        {
            if (keyboard.commaKey.wasPressedThisFrame)
                Step(-1);
            if (keyboard.periodKey.wasPressedThisFrame)
                Step(1);
        }

        float turn = 90f * Time.unscaledDeltaTime;
        if (keyboard.leftArrowKey.isPressed) yaw -= turn;
        if (keyboard.rightArrowKey.isPressed) yaw += turn;
        if (keyboard.upArrowKey.isPressed) pitch += turn * 0.6f;
        if (keyboard.downArrowKey.isPressed) pitch -= turn * 0.6f;
        pitch = Mathf.Clamp(pitch, -35f, 70f);
    }

    void ReadMouse()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        if (mouse.rightButton.isPressed)
        {
            Vector2 delta = mouse.delta.ReadValue();
            yaw += delta.x * 0.25f;
            pitch = Mathf.Clamp(pitch - delta.y * 0.2f, -35f, 70f);
        }

        float wheel = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(wheel) > 0.01f)
            distance = Mathf.Clamp(distance - wheel * 0.003f, 0.4f, 8f);
    }

    void PlaceCamera()
    {
        if (camera == null)
            return;

        Vector3 focus = (pivot != null ? pivot.position : Vector3.zero) +
                        Vector3.up * pivotHeight;
        Quaternion angle = Quaternion.Euler(pitch, yaw, 0f);
        camera.transform.position = focus + angle * Vector3.back * distance;
        camera.transform.LookAt(focus);
    }

    void Play(int index)
    {
        if (clips == null || clips.Length == 0 || animator == null)
            return;

        clipIndex = Mathf.Clamp(index, 0, clips.Length - 1);
        AnimationClip clip = Current();
        if (clip == null)
            return;

        scrub = 0f;
        DestroyPreviewGraph();
        previewGraph = PlayableGraph.Create("MonkStaffGripPreview");
        previewGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        previewPlayable = AnimationClipPlayable.Create(previewGraph, clip);
        previewPlayable.SetApplyFootIK(false);
        previewPlayable.SetApplyPlayableIK(false);
        previewPlayable.SetTime(0d);
        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            previewGraph,
            "MonkStaffGripPreviewOutput",
            animator);
        output.SetSourcePlayable(previewPlayable);
        ApplySpeed();
        previewGraph.Play();
        previewGraph.Evaluate(0f);
    }

    void ApplySpeed()
    {
        if (previewPlayable.IsValid())
            previewPlayable.SetSpeed(paused ? 0d : speed);
    }

    void Step(int frames)
    {
        AnimationClip clip = Current();
        if (clip == null || clip.length <= 0f)
            return;

        float frameRate = clip.frameRate > 0f ? clip.frameRate : 30f;
        float currentTime = previewPlayable.IsValid()
            ? (float)previewPlayable.GetTime()
            : scrub * clip.length;
        float nextTime = Mathf.Repeat(
            currentTime + frames / frameRate,
            clip.length);
        scrub = nextTime / clip.length;
        if (previewPlayable.IsValid())
        {
            previewPlayable.SetTime(nextTime);
            previewPlayable.SetDone(false);
            previewGraph.Evaluate(0f);
        }
    }

    void CaptureCurrentTime()
    {
        AnimationClip clip = Current();
        if (clip == null || clip.length <= 0f || !previewPlayable.IsValid())
            return;

        scrub = Mathf.Clamp01(
            (float)(previewPlayable.GetTime() / clip.length));
    }

    void DestroyPreviewGraph()
    {
        if (previewGraph.IsValid())
            previewGraph.Destroy();
        previewPlayable = default;
    }

    AnimationClip Current()
    {
        return clips != null && clips.Length > 0 ? clips[clipIndex] : null;
    }

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label);
            style.fontSize = 15;
            style.richText = true;
        }

        GUILayout.BeginArea(new Rect(14f, 14f, 470f, 250f), GUI.skin.box);

        AnimationClip clip = Current();
        GUILayout.Label(
            "clip   <b>" + (clip != null ? clip.name : "-") + "</b>   " +
            (clipIndex + 1) + " / " + (clips != null ? clips.Length : 0),
            style);

        bool on = grip != null && grip.enabled;
        GUILayout.Label("grip   <b>" + (on ? "ON" : "OFF") + "</b>", style);

        if (grip != null && grip.WeaponSocket != null)
        {
            Vector3 fist = grip.FistCentreWorld;
            Vector3 origin = grip.WeaponSocket.position;
            Vector3 axis = grip.WeaponAxisWorld;
            Vector3 nearest =
                origin + axis * Vector3.Dot(fist - origin, axis);
            GUILayout.Label(
                "off hand to staff   <b>" +
                (Vector3.Distance(fist, nearest) * 100f).ToString("F2") +
                " cm</b>", style);
            GUILayout.Label(
                "weight " + grip.ActiveWeight.ToString("F2") +
                "    stretch " + grip.ActiveStretch.ToString("F2") +
                "    staff aim " + grip.ActiveAimDegrees.ToString("F1") +
                " deg", style);
            GUILayout.Label(
                "balance slide   <b>" +
                (grip.ActiveBalanceSlide * 100f).ToString("F1") +
                " cm</b>", style);
        }

        GUILayout.Space(6f);
        GUILayout.Label(
            "<b>1-" + (clips != null ? clips.Length : 0) + "</b> clip     " +
            "<b>Space</b> grip on/off     " +
            "<b>Tab</b> pause", style);
        GUILayout.Label(
            "<b>, .</b> step frame     <b>[ ]</b> speed (" +
            speed.ToString("F2") + "x)", style);
        GUILayout.Label(
            "<b>arrows</b> or <b>right-drag</b> orbit     " +
            "<b>wheel</b> zoom", style);

        GUILayout.EndArea();
    }
}
