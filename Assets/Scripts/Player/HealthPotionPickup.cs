using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 필드 또는 지정된 적의 사망 위치에 놓이는 체력 물약. 증강 전리품과 달리 F로
/// 획득해 소지량만 늘리며, 가득 찬 경우에는 사라지지 않고 바닥에 남는다.
/// </summary>
[DisallowMultipleComponent]
public sealed class HealthPotionPickup : MonoBehaviour
{
    [SerializeField] GameFlowController flow;
    [SerializeField] GameObject visual;

    /// <summary>
    /// 붉은 글로우 계층(<c>HealthPotionVfxSetup</c>). <see cref="visual"/> 과 형제로
    /// 두는 이유는 <see cref="Update"/> 가 visual 을 흔들고 돌리기 때문이다 — 그 아래
    /// 두면 바닥 번짐 원판이 주기적으로 지면 아래로 파묻힌다. 대신 표시 여부는 함께
    /// 움직여야 하므로(획득한 물약이 계속 빛나면 안 된다) 여기서 같이 토글한다.
    /// </summary>
    [SerializeField] GameObject glow;

    [SerializeField] Key interactKey = Key.F;
    [SerializeField, Min(1)] int amount = 1;

    [Header("Prompt UI")]
    [SerializeField, Min(1f)] float promptReferenceWidth = 1920f;
    [SerializeField] Vector2 promptSize = new(280f, 40f);
    [SerializeField, Range(0f, 1f)] float promptScreenY = 0.72f;
    [SerializeField, Min(1)] int promptFontSize = 18;

    /// <summary>글자 좌우로 남기는 여백. 상자가 글자에 딱 붙으면 답답하다.</summary>
    const float PromptPadding = 36f;

    const float ContactMemorySeconds = 0.2f;
    float lastPlayerContactAt = float.NegativeInfinity;
    Vector3 visualStartPosition;
    bool consumed;
    PlayerHealthPotionInventory nearbyInventory;
    GUIStyle promptStyle;

    public bool Consumed => consumed;

    bool PlayerInRange =>
        Time.time - lastPlayerContactAt <= ContactMemorySeconds;
    bool CanPickUp =>
        !consumed &&
        nearbyInventory != null &&
        !TempStageTrigger.HasLootInteractionPriority &&
        (flow == null || flow.State == GameState.Battle);

    void Awake()
    {
        if (visual != null)
            visualStartPosition = visual.transform.localPosition;
    }

    void OnEnable()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (flow != null)
            flow.StageStarted += OnStageStarted;
        Rearm();
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StageStarted -= OnStageStarted;
        nearbyInventory = null;
    }

    void OnStageStarted(int _) => Rearm();

    void Update()
    {
        if (visual != null && !consumed)
        {
            float bob = Mathf.Sin(Time.time * 2.6f) * 0.08f;
            visual.transform.localPosition = visualStartPosition + Vector3.up * bob;
            visual.transform.Rotate(0f, 42f * Time.deltaTime, 0f, Space.Self);
        }

        if (!PlayerInRange)
            nearbyInventory = null;
        if (!CanPickUp)
            return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard[interactKey].wasPressedThisFrame)
            TryCollect(nearbyInventory);
    }

    void OnTriggerEnter(Collider other) => RememberPlayer(other);
    void OnTriggerStay(Collider other) => RememberPlayer(other);

    void RememberPlayer(Collider other)
    {
        PlayerHealthPotionInventory inventory =
            other.GetComponentInParent<PlayerHealthPotionInventory>();
        if (inventory == null)
            return;

        nearbyInventory = inventory;
        lastPlayerContactAt = Time.time;
    }

    public bool TryCollect(PlayerHealthPotionInventory inventory)
    {
        if (consumed || inventory == null || inventory.TryAddPotions(amount) <= 0)
            return false;

        consumed = true;
        nearbyInventory = null;
        SetVisualsActive(false);
        return true;
    }

    public void Rearm()
    {
        consumed = false;
        nearbyInventory = null;
        lastPlayerContactAt = float.NegativeInfinity;
        SetVisualsActive(true);
        if (visual != null)
            visual.transform.localPosition = visualStartPosition;
    }

    void SetVisualsActive(bool active)
    {
        if (visual != null)
            visual.SetActive(active);
        if (glow != null)
            glow.SetActive(active);
    }

    void OnGUI()
    {
        if (!CanPickUp)
            return;

        promptStyle ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            font = RuntimeUiFont.Get(),
            fontSize = promptFontSize,
            fontStyle = FontStyle.Bold,
            // 한 줄로 못 담으면 줄바꿈 대신 상자를 넓힌다 — 아래에서 실제
            // 글자 폭을 재서 상자 크기를 맞춘다.
            wordWrap = false,
            normal = { textColor = new Color(1f, 0.86f, 0.68f) },
        };

        float uiScale = Mathf.Max(0.01f, Screen.width / Mathf.Max(1f, promptReferenceWidth));
        float virtualWidth = Screen.width / uiScale;
        float virtualHeight = Screen.height / uiScale;

        string message = nearbyInventory.IsFull
            ? "회복 물약 소지량이 가득 찼습니다"
            : $"[{interactKey}]  회복 물약 획득";

        // ⚠ 상자 폭을 고정하면 <b>폰트에 따라</b> 글자가 삐져나와 줄바꿈된다.
        // 실제 렌더 폭을 재서 넓은 쪽을 쓴다 — 폰트를 바꿔도 안 깨진다.
        float textWidth =
            promptStyle.CalcSize(new GUIContent(message)).x + PromptPadding;
        float boxWidth = Mathf.Max(promptSize.x, textWidth);
        Rect box = new(
            (virtualWidth - boxWidth) * 0.5f,
            virtualHeight * promptScreenY,
            boxWidth,
            promptSize.y);

        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));
        Color previousColor = GUI.color;
        GUI.color = new Color(0.05f, 0.015f, 0.02f, 0.88f);
        GUI.Box(box, GUIContent.none);
        GUI.color = previousColor;
        GUI.Label(box, message, promptStyle);
        GUI.matrix = previousMatrix;
    }

    public void RuntimeAssign(GameFlowController flowController)
    {
        if (isActiveAndEnabled && flow != null)
            flow.StageStarted -= OnStageStarted;
        flow = flowController;
        if (isActiveAndEnabled && flow != null)
            flow.StageStarted += OnStageStarted;
    }

#if UNITY_EDITOR
    public void EditorAssign(
        GameFlowController flowController, GameObject visualObject, GameObject glowObject)
    {
        flow = flowController;
        visual = visualObject;
        glow = glowObject;
    }
#endif
}
