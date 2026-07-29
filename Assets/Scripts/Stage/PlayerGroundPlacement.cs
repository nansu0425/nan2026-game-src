using UnityEngine;

/// <summary>
/// <b>지면 좌표를 플레이어 루트 좌표로 옮긴다.</b>
///
/// <para><b>왜 필요한가</b> — 레벨 디자인 데이터(<c>BattleStageLayouts.Layout.PlayerStart</c>)와
/// 그것이 심는 <c>PlayerStart</c> 마커는 <b>발이 닿을 지면의 좌표</b>를 준다(y=0). 그런데
/// 플레이어의 <see cref="CharacterController"/> 는 <c>center = (0,0,0)</c> · <c>height = 2</c>
/// 라 <b>루트가 캡슐 한가운데</b>다. 마커 좌표를 루트에 그대로 넣으면 캡슐 바닥이 −1m 로
/// 가고 모델이 허리까지 바닥에 파묻힌다(실측 — 비주얼 원점 world y = −0.9645).</para>
///
/// <para><b>런타임에서 조용히 넘어가던 이유</b> — <see cref="CharacterController"/> 는
/// <c>Move()</c> 때 겹친 콜라이더를 밀어내므로 <b>플레이어가 조금이라도 움직이면 땅 위로
/// 올라온다</b>(사용자 실측). 그래서 파묻힌 채 시작해도 첫 입력에서 사라지고, 정지한
/// 시작 순간과 에디터 뷰에서만 보였다.</para>
///
/// <para><b>반대 방향으로 고치지 않는 이유</b> — <c>CharacterController.center</c> 를
/// <c>(0,1,0)</c> 으로 바꾸면 이 문제가 사라지지만, 플레이어는
/// <c>BattleStageGreyboxSetup.SyncPlayer</c> 가 <c>SampleSceneChanpago</c> 에서
/// <c>CopySerialized</c> 로 끌어온다 — <b>다음 동기화 때 덮어써지고</b> 원본 씬과 규약이
/// 갈린다. 그래서 컨트롤러는 그대로 두고 <b>배치하는 쪽</b>이 캡슐만큼 띄운다.</para>
///
/// <para><b>배치 경로가 셋이라 여기 모았다</b> — 런타임 구역 전환(<see cref="BattleStageAreas"/>),
/// 에디터 뷰 배치(<c>BattleStageGreyboxSetup.PlacePlayerAndCameraAtStart</c>), play-mode
/// 검증기(<c>BattleStagePlayModeValidator</c>). 셋이 각자 계산하면 하나만 고쳐 놓고
/// 고쳤다고 믿게 된다 — 실제로 검증기만 <c>height * 0.5f</c> 를 손으로 더하고 있었고,
/// 그래서 검증은 통과하는데 게임은 파묻힌 채였다.</para>
/// </summary>
public static class PlayerGroundPlacement
{
    /// <summary>
    /// 캡슐 바닥을 지면에서 이만큼 띄운다.
    ///
    /// <para><b>겹친 상태로 시작하지 않게</b> 하려는 최소 여유다. 1cm 라 눈에 보이지 않고
    /// 중력이 첫 프레임에 흡수한다. 더 크게 잡으면(옛 검증기가 쓰던 5cm 처럼) 에디터
    /// 뷰에서 캐릭터가 떠 있는 것이 보이므로, 이 값은 작게 유지한다.</para>
    /// </summary>
    public const float GroundClearance = 0.01f;

    /// <summary>
    /// 루트가 지면보다 얼마나 위에 있어야 하는지. <paramref name="controller"/> 가 없으면 0 —
    /// 캡슐이 없으면 띄울 근거도 없다.
    /// </summary>
    /// <remarks>
    /// <c>lossyScale.y</c> 를 곱하는 이유는 <see cref="CharacterController"/> 의 높이가
    /// 로컬 단위이기 때문이다. 지금 플레이어는 스케일이 1 이라 값이 같지만, 식에 넣어 두면
    /// 원본 씬에서 스케일이 바뀌어도 따라간다.
    /// </remarks>
    public static float RootHeightAboveGround(CharacterController controller)
    {
        if (controller == null)
            return 0f;

        float capsuleBottomToRoot =
            controller.height * 0.5f - controller.center.y;
        return capsuleBottomToRoot * controller.transform.lossyScale.y +
               GroundClearance;
    }

    /// <summary>
    /// 지면 좌표(<paramref name="groundPosition"/>)에 선 플레이어의 <b>루트</b> 좌표.
    /// x·z 는 그대로고 y 만 캡슐 절반만큼 올라간다.
    /// </summary>
    public static Vector3 RootPositionFor(
        CharacterController controller, Vector3 groundPosition)
    {
        groundPosition.y += RootHeightAboveGround(controller);
        return groundPosition;
    }

    /// <summary>
    /// 루트 좌표에서 거꾸로 <b>캡슐 바닥</b>의 y 를 구한다. 검증이 "발이 지면 위에 있는가"를
    /// 재는 데 쓴다.
    /// </summary>
    public static float CapsuleBottomY(CharacterController controller)
    {
        if (controller == null)
            return 0f;

        float capsuleBottomToRoot =
            controller.height * 0.5f - controller.center.y;
        return controller.transform.position.y -
               capsuleBottomToRoot * controller.transform.lossyScale.y;
    }
}
