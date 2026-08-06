using UnityEngine;

/// <summary>
/// <see cref="SpringBoneCloth"/> 를 <b>눈으로 비교하기 위한 프리뷰 하네스</b>다.
/// 게임 로직이 아니라 <c>Assets/Scenes/SevarogClothPreview.unity</c> 전용이다.
///
/// <para><b>왜 필요한가.</b> 스프링은 <c>LateUpdate</c> 라 <b>play mode 에서만 돈다</b> —
/// Animation 창 미리보기나 프리팹 편집 화면에서는 아무 일도 일어나지 않아 천이 고정된
/// 것처럼 보인다. 그리고 스프링이 반응하는 것은 <b>본이 월드에서 움직인 양</b>이라,
/// 제자리 재생만으로는 크게 벌어지지 않는다. 캐릭터를 실제로 이동·정지·회전시켜야
/// 차이가 보인다. 이 스크립트가 그 이동을 만든다.</para>
///
/// <para>자식으로 같은 캐릭터를 둘 두고 한쪽만 스프링을 켜서 <b>같은 프레임의
/// 같은 애니메이션</b>을 나란히 비교한다. 부모를 움직이므로 둘은 항상 같은 운동을 받는다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class SpringBoneClothPreview : MonoBehaviour
{
    [Header("Subjects")]
    [SerializeField]
    [Tooltip("오른쪽(ON) 캐릭터의 스프링. 버튼으로 켜고 끈다.")]
    SpringBoneCloth toggledCloth;

    [SerializeField]
    Animator[] animators = new Animator[0];

    [SerializeField]
    [Tooltip("Animator controller 의 state 이름. 버튼 순서와 같다.")]
    string[] stateNames = { "Idle", "Jog_Fwd", "Swing1_Medium" };

    [Header("Camera")]
    [SerializeField]
    Transform cameraRig;

    [SerializeField]
    Vector3 cameraOffset = new(0f, 1.3f, -6.2f);

    [Header("Motion")]
    [SerializeField]
    [Tooltip("EnemyDefinition.moveSpeed 기본값과 같은 3.5 m/s. 스프링 값도 이 속도 기준으로 잡혀 있다.")]
    float moveSpeed = 3.5f;

    [SerializeField]
    bool motionEnabled = true;

    // 이동 → 정지 → 회전 → 정지를 되풀이한다. 정지 구간이 있어야 "원래 자세로
    // 돌아오는가"를 볼 수 있다 — 스프링이 제대로 도는지 판별하는 건 흔들림보다 이쪽이다.
    const float MoveDuration = 2.0f;
    const float SettleDuration = 1.5f;
    const float TurnDuration = 1.0f;

    float phaseTime;
    int phase;
    float yaw;
    int stateIndex;

    void Start()
    {
        PlayState(0);
    }

    void Update()
    {
        FollowCamera();

        if (!motionEnabled)
            return;

        phaseTime += Time.deltaTime;
        switch (phase)
        {
            case 0:
                transform.position += transform.forward * (moveSpeed * Time.deltaTime);
                if (phaseTime >= MoveDuration)
                    NextPhase();
                break;

            case 1:
                if (phaseTime >= SettleDuration)
                    NextPhase();
                break;

            case 2:
                yaw += 180f / TurnDuration * Time.deltaTime;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                if (phaseTime >= TurnDuration)
                {
                    yaw = Mathf.Round(yaw / 180f) * 180f;
                    transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    NextPhase();
                }

                break;

            default:
                if (phaseTime >= SettleDuration)
                    NextPhase();
                break;
        }
    }

    void NextPhase()
    {
        phase = (phase + 1) % 4;
        phaseTime = 0f;
    }

    void FollowCamera()
    {
        if (cameraRig == null)
            return;

        // 위치만 따라가고 회전은 고정한다. 카메라까지 같이 돌면 회전이 보이지 않는다.
        cameraRig.position = transform.position + cameraOffset;
        cameraRig.LookAt(transform.position + new Vector3(0f, 1.8f, 0f));
    }

    void PlayState(int index)
    {
        if (stateNames.Length == 0)
            return;

        stateIndex = Mathf.Clamp(index, 0, stateNames.Length - 1);
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] == null)
                continue;

            animators[i].Play(stateNames[stateIndex], 0, 0f);
        }
    }

    // 새 Input System 활성 여부와 무관하게 동작해야 해서 키가 아니라 GUI 버튼을 쓴다.
    void OnGUI()
    {
        const int width = 260;
        GUILayout.BeginArea(new Rect(12f, 12f, width, 260f), GUI.skin.box);

        GUILayout.Label("Sevarog cloth spring preview");
        GUILayout.Label("왼쪽 = OFF   오른쪽 = " +
                        (toggledCloth != null && toggledCloth.enabled ? "ON" : "OFF"));

        if (toggledCloth != null &&
            GUILayout.Button(toggledCloth.enabled ? "오른쪽 스프링 끄기" : "오른쪽 스프링 켜기"))
        {
            toggledCloth.enabled = !toggledCloth.enabled;
        }

        if (GUILayout.Button(motionEnabled ? "이동 멈추기" : "이동 시작"))
            motionEnabled = !motionEnabled;

        GUILayout.Space(6f);
        GUILayout.Label("Animation");
        for (int i = 0; i < stateNames.Length; i++)
        {
            if (GUILayout.Button((i == stateIndex ? "▶ " : "   ") + stateNames[i]))
                PlayState(i);
        }

        GUILayout.EndArea();
    }
}
