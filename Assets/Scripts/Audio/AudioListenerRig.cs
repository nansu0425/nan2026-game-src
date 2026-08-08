using UnityEngine;

/// <summary>
/// <see cref="AudioListener"/> 를 <b>플레이어 위치에, 카메라 방향으로</b> 둔다.
/// 이 오브젝트가 귀다.
///
/// <para><b>왜 카메라에 두면 안 되는가</b> — 쿼터뷰 카메라는 플레이어를 오프셋
/// <c>(8.1, 16.4, -8.1)</c> 로 따라다니므로 <b>항상 정확히 20.0m 떨어져 있다</b>. 리스너가
/// 거기 있으면 플레이어 발밑의 적(20.0m)과 5m 밖의 적(20.6m)이 리스너 기준으로
/// <b>거의 같은 거리</b>가 된다 — 거리 감쇠도 좌우 정위도 사실상 죽는다. 가까이
/// 붙은 적과 멀리서 활을 쏘는 적이 같은 크기로 들리면 소리가 정보가 되지 못한다.</para>
///
/// <para><b>왜 플레이어의 자식으로 두면 안 되는가</b> — 그러면 회전까지 따라간다.
/// 플레이어가 뒤를 도는 순간 <b>스테레오 상이 통째로 돌아</b>, 화면 오른쪽에 있는
/// 적이 갑자기 왼쪽에서 들린다. 화면은 안 돌았는데 소리만 도는 것이라 즉시
/// 멀미가 난다. 귀의 <b>방향</b>은 화면(카메라)을 따라야 하고, 카메라 회전은
/// 고정이므로 결과적으로 항상 안정적이다.</para>
///
/// <para>그래서 위치와 회전을 서로 다른 곳에서 가져온다. 이 오브젝트를 어느 것의
/// 자식으로도 두지 않는 이유이기도 하다.</para>
/// </summary>
[RequireComponent(typeof(AudioListener))]
public sealed class AudioListenerRig : MonoBehaviour
{
    [Tooltip("귀가 놓일 자리. 보통 Player")]
    [SerializeField] Transform positionSource;

    [Tooltip("귀가 향할 방향. 보통 Main Camera — 화면과 좌우가 일치해야 한다. " +
             "비워 두면 Camera.main 을 쓴다")]
    [SerializeField] Transform rotationSource;

    [Tooltip("귀 높이(m). 플레이어 발밑이 아니라 머리 높이에서 들어야 지면에 " +
             "붙은 소리와 공중의 소리가 갈린다")]
    [SerializeField] float heightOffset = 1.5f;

    /// <summary>다음 자동 탐색 시각. 배선이 비었을 때만 쓰인다.</summary>
    float nextSearchAt;

    void LateUpdate()
    {
        // LateUpdate 인 이유 — 위치의 출처(플레이어)는 Update 에서 움직이므로 여기서
        // 읽으면 항상 이번 프레임 값이다. 회전의 출처(카메라)도 LateUpdate 라
        // 실행 순서에 따라 한 프레임 늦을 수 있지만, 그 회전은 고정값
        // (WebGLTestPlayerController.GetFixedCameraRotation)이라 결과가 같다.
        if (rotationSource == null && Camera.main != null)
            rotationSource = Camera.main.transform;

        // 위치 출처가 비어 있으면 플레이어를 찾아 붙는다. 배선이 끊긴 채로 두면 귀가
        // 원점에 남아 전투가 통째로 멀리서 들리는데, 그건 카메라에 붙여 둔 것보다도
        // 나쁘다. 매 프레임 찾지 않도록 간격을 둔다.
        if (positionSource == null && Time.unscaledTime >= nextSearchAt)
        {
            nextSearchAt = Time.unscaledTime + 0.5f;
            WebGLTestPlayerController player =
                FindFirstObjectByType<WebGLTestPlayerController>();
            if (player != null)
                positionSource = player.transform;
        }

        if (positionSource != null)
            transform.position = positionSource.position + Vector3.up * heightOffset;

        if (rotationSource != null)
            transform.rotation = rotationSource.rotation;
    }
}
