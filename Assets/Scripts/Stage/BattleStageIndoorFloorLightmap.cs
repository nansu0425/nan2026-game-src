using UnityEngine;

/// <summary>
/// 이 렌더러를 <b>라이트맵에서 떼어 놓는다.</b> 실내 바닥(경계 폴리곤 모양으로 생성한 메시)에
/// 붙으며, 하는 일은 <c>lightmapIndex</c> 를 −1 로 되돌리는 것 하나뿐이다.
///
/// <para><b>왜 컴포넌트까지 필요한가.</b> 생성기(<c>BattleStageGreyboxSetup.BuildGround</c>)가
/// 이미 −1 을 대입하고 <c>ContributeGI</c> 플래그도 꺼 두지만, 그 값은 <b>씬을 다시 열거나
/// play mode 에 들어가는 순간 <c>LightingData</c> 에셋이 덮어쓴다</b>(실측 2026-08-04 — 씬에
/// 저장된 −1 이 play mode 진입 후 1 로 돌아왔다). 라이트맵 매핑의 진짜 소유자가 씬이 아니라
/// 그 에셋이기 때문이다.</para>
///
/// <para><b>왜 다시 굽지 않는가.</b> 재베이크가 정공법이지만, 이 씬을 현재 설정
/// (Progressive GPU · 40 texels/unit · 프롭 2904개)으로 구우면 라이트맵 아틀라스가
/// <b>166장 · 1.7GB</b> 가 된다(실측). WebGL 배포 예산이 55MB 라 커밋할 수 없는 크기다.
/// 라이트맵을 제대로 다시 굽는 일은 해상도 재조정까지 걸리는 <b>별개의 작업</b>이므로,
/// 그때까지는 이 한 줄로 실내 바닥만 떼어 놓는다.</para>
///
/// <para><b>왜 이래도 어둡지 않은가.</b> 실내는 태양이 rendering layer 로 빠져 있고 등불도
/// 전부 Realtime 이라(<c>BattleStageDressing.LanternBakeType</c>) 라이트맵에 담길 빛이 애초에
/// 없다. 끊어도 등불 웅덩이와 판석 질감이 그대로인 것을 렌더로 확인했다. 오히려 붙여 두면
/// <b>uv2 가 없는 메시</b>가 아틀라스의 남의 자리를 읽어 바닥에 밝은 사각형 조각이 찍힌다 —
/// 그것을 없애려고 떼는 것이다.</para>
/// </summary>
[RequireComponent(typeof(MeshRenderer))]
[ExecuteAlways]
public sealed class BattleStageIndoorFloorLightmap : MonoBehaviour
{
    /// <summary>"라이트맵을 쓰지 않는다"를 뜻하는 인덱스.</summary>
    const int NoLightmap = -1;

    void OnEnable() => Detach();

    /// <summary>
    /// <b>구역이 켜질 때마다 다시 끊는다.</b> <see cref="BattleStageAreas"/> 가 구역을
    /// <c>SetActive</c> 로 켜고 끄므로 그때마다 <c>OnEnable</c> 이 돌아, 씬 로드 시점에
    /// <c>LightingData</c> 가 덮어쓴 값이 남아 있어도 화면에 나오기 전에 되돌려진다.
    /// </summary>
    void Detach()
    {
        MeshRenderer renderer = GetComponent<MeshRenderer>();
        if (renderer == null || renderer.lightmapIndex == NoLightmap)
            return;

        renderer.lightmapIndex = NoLightmap;
        renderer.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
    }
}
