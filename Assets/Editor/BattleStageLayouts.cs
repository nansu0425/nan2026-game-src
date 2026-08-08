using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 씬 세 구역의 <b>지형 설계 데이터</b>. 생성 코드(<see cref="BattleStageGreyboxSetup"/>)와
/// 분리해 둔 이유는 하나다 — <b>레벨 디자인은 숫자를 계속 고치는 작업</b>이고, 그때마다
/// 생성 로직을 읽을 필요가 없어야 하기 때문이다. 여기만 고치면 지형이 바뀐다.
///
/// <para><b>세 구역은 같은 성의 다른 깊이다.</b> 스테이지 1은 성 바깥 진입로, 2는 성벽 안뜰,
/// 3은 본성 내부다. GAME_DESIGN.md §7-3 은 "같은 지형 베이스 + 프롭·조명 변형"을 규정하지만
/// 그 근거는 <i>"Addressables 가 없어 에셋이 전부 초기 다운로드에 들어간다"</i>였다. 세 맵이
/// <b>같은 MedCastle 프리팹 세트를 공유하면 다운로드 증가가 0</b>이고(mesh·texture 는 한 벌),
/// 늘어나는 것은 씬의 transform 데이터 수백 KB 와 제작 시간뿐이다. 그래서 레이아웃만
/// 다르게 간다.</para>
///
/// <para><b>모든 좌표는 stage root 로컬</b>이며 원점이 맵 중앙이다. 세 root 는 X 로 500m 씩
/// 떨어져 있어 서로 절대 보이지 않는다.</para>
///
/// <para><b>세 맵 모두 완전한 평면이다.</b> 예전에는 성문 앞 단(2.5m) · 성벽 순찰로(3.5m) ·
/// 서쪽 상단 뜰(3m)이 있었지만 전부 걷어냈다. 높이차가 하던 일 셋은 평면 수단으로 옮겼다 —
/// <b>공간 분할</b>은 1.2m 엄폐물이(카메라를 절대 가리지 않는 유일한 높이대라 어디에나 놓을
/// 수 있다), <b>구역 진입감</b>은 좌우 담이 만드는 <b>문턱</b>이, <b>깊이 진행</b>은 경계
/// 폴리곤의 폭과 지면 재질(흙 → 거친 돌 → 정돈된 석재)이 맡는다.</para>
///
/// <para>이 전제는 <see cref="Validate"/> 의 규칙 ⑧ 이 기계로 지킨다 — 단·경사로가 하나라도
/// 다시 들어오면 생성이 실패한다.</para>
/// </summary>
public static class BattleStageLayouts
{
    // ---- 측정에서 유도한 상수 (근거는 각주) --------------------------------

    /// <summary>
    /// 인접 구역 중심 사이의 최소 거리.
    ///
    /// <para><c>EnemyDefinition.aggroRange</c> 가 8m 이고 <c>EnemyController</c> 는
    /// <b>평면 거리만</b> 본다(시야·벽 무관). 구역 반경을 9m 로 보면 플레이어가 A 구역의
    /// B 쪽 끝에 섰을 때 B 의 가장 가까운 적까지가 <c>D − 18</c> 이므로, 이것이 8 이상이려면
    /// <c>D ≥ 24</c> 다. 이 값을 지켜야 "어느 무리와 언제 싸울지를 플레이어가 정한다"는
    /// 개정 3 의 전제가 성립한다.</para>
    ///
    /// <para><b>인접 쌍만이 아니라 모든 쌍에 적용된다</b> — 어그로는 연결 관계를 모르고
    /// 거리만 보기 때문이다.</para>
    /// </summary>
    public const float MinZoneSeparation = 24f;

    /// <summary>
    /// 카메라가 플레이어 기준으로 놓이는 자리. <c>WebGLTestPlayerController.cameraOffset</c> 과
    /// 같은 값이어야 하고, <b>가림에 관한 모든 수치가 이 하나에서 나온다.</b> 예전에는 여기서
    /// 유도한 값들이 상수로 흩어져 있어서, 카메라를 건드리면 어디를 같이 고쳐야 하는지가
    /// 주석에만 남아 있었다.
    /// </summary>
    public static readonly Vector3 CameraOffset = new(8.1f, 16.4f, -8.1f);

    /// <summary>
    /// 플레이어를 화면 정중앙에서 <b>위로</b> 얼마나 올리는가(화면 높이 대비 비율).
    /// <c>WebGLTestPlayerController.cameraFramingOffset</c> 과 같아야 한다.
    ///
    /// <para><b>이것도 가림과 시야를 바꾼다</b> — 프레이밍은 카메라를 자기 up 축으로 미는
    /// 것이라, 플레이어에서 본 카메라의 자리가 <see cref="CameraOffset"/> 이 아니라
    /// <see cref="CameraEye"/> 가 된다. 아래 계산은 전부 눈의 자리를 쓴다.</para>
    /// </summary>
    public const float CameraFramingOffset = 0.1f;

    /// <summary>
    /// 프레이밍이 카메라를 미는 양. 시선(up 축)에 수직이라 <b>깊이는 그대로</b>이고 화면만
    /// 미끄러진다. 부호가 음수인 이유는 플레이어를 위로 올리려면 겨누는 점이 플레이어보다
    /// 아래여야 하기 때문이다.
    /// </summary>
    public static readonly Vector3 CameraFramingShift =
        Quaternion.LookRotation(-CameraOffset, Vector3.up) * Vector3.up *
        (-2f * CameraFramingOffset * CameraOffset.magnitude *
         Mathf.Tan(CameraFieldOfView * 0.5f * Mathf.Deg2Rad));

    /// <summary>
    /// 플레이어에서 본 <b>눈의 자리</b>. 가림·시야 계산의 실제 기준이다 —
    /// <see cref="CameraOffset"/> 은 프레이밍 전의 자리라 그대로 쓰면 안 된다.
    /// </summary>
    public static readonly Vector3 CameraEye = CameraOffset + CameraFramingShift;

    /// <summary>카메라가 있는 방향(정규화). 남동 = <c>+X / −Z</c>.</summary>
    public static readonly Vector2 CameraDirection =
        new Vector2(CameraEye.x, CameraEye.z).normalized;

    /// <summary>
    /// 카메라가 플레이어를 가리기 시작하는 기울기.
    ///
    /// <para>눈의 지면 투영은 플레이어의 남동쪽 <c>√(8.72² + 8.72²) = 12.33m</c> 지점이고
    /// 높이는 15.79m 다. 카메라→플레이어 시선이 <b>카메라 방향으로</b> <c>d</c> 만큼 간
    /// 자리에서 갖는 높이는 <c>15.79 · d / 12.33 = 1.28 d</c> 이므로, 그보다 높은 것이 거기
    /// 있으면 플레이어를 덮는다.</para>
    ///
    /// <para><b>이 값은 "남동 대각선 위의 점"에만 맞는다.</b> 축에 나란히 길게 뻗은 벽처럼
    /// 카메라 방향과 비스듬한 면에는 그대로 쓰면 안 된다 — 시선이 그 면에 닿기까지 실제로는
    /// 더 멀리 가므로 √2배까지 보수적으로 나온다. 면에 대한 정확한 값은
    /// <see cref="SightSlopeTowardFace"/> 가 준다.</para>
    /// </summary>
    public static readonly float OcclusionSlope =
        CameraEye.y / new Vector2(CameraEye.x, CameraEye.z).magnitude;

    /// <summary>
    /// 안쪽 법선이 <paramref name="inward"/> 인 <b>면</b>을 향할 때, 그 면과의 수직 거리 1m 당
    /// 시선이 올라가는 높이.
    ///
    /// <para>시선은 카메라 방향 <see cref="CameraDirection"/> 으로 나아가므로 수직 거리 <c>d</c>
    /// 인 면에 닿기까지 <c>d / (−n·u)</c> 만큼 간다. 거기서의 높이가
    /// <c>OcclusionSlope · d / (−n·u)</c> 이므로 기울기는 <c>OcclusionSlope / (−n·u)</c> 다.</para>
    ///
    /// <para>0 이하를 돌려주면 <b>그 면은 카메라 반대쪽</b>이라 아무리 높아도 가릴 수 없다.</para>
    /// </summary>
    public static float SightSlopeTowardFace(Vector2 inward)
    {
        float facing = -Vector2.Dot(inward, CameraDirection);
        if (facing <= 0.0001f)
            return 0f;

        return OcclusionSlope / facing;
    }

    /// <summary>
    /// 카메라 세로 시야각. <c>WebGLTestPlayerController.cameraFieldOfView</c> 와 같아야 한다.
    /// </summary>
    public const float CameraFieldOfView = 30f;

    /// <summary>
    /// 카메라가 무는 초점이 플레이어 발보다 높은 만큼 —
    /// <c>WebGLTestPlayerController</c> 는 <c>transform.position + up * 0.8</c> 를 따라간다.
    /// <b>여기가 높으면 카메라도 그만큼 높아져 지면을 더 멀리까지 본다.</b>
    /// </summary>
    public const float CameraFocusLift = 0.8f;

    /// <summary>
    /// 설계가 감당하기로 한 <b>가장 넓은 창 비율</b>. 카메라 FOV 는 세로 기준이라
    /// 창이 옆으로 넓어질수록 가로로 더 멀리 본다. WebGL 은 캔버스 비율이 정해져 있지 않으므로
    /// 21:9(2.33)보다 넉넉한 값을 전제로 못 박는다 — 이보다 넓은 창에서는 맵 끝이 보일 수 있다.
    /// </summary>
    public const float WidestAspect = 2.4f;

    /// <summary>
    /// 플레이어를 원점으로 봤을 때 <b>지면이 화면에 들어오는 사각형</b>(x = X, y = Z).
    ///
    /// <para>이것이 필요한 이유 — 카메라가 남동 위에서 내려다보므로 <b>플레이어보다 한참
    /// 북서쪽 지면까지 프레임에 들어온다</b>. 지금 값으로 서·북 16.5m, 동·남 12.2m 다.
    /// 지면이 거기까지 깔려 있지 않으면 <b>지면의 가장자리가 화면 안에서 끊겨</b> 맵이
    /// 덜 만들어진 것으로 보인다(실측 — 경계선을 79곳 훑어 62곳에서 샜고 최악은 화면의 23.6%).
    /// <see cref="Layout.TerrainMin"/>·<see cref="Layout.TerrainMax"/> 가 이 범위를 덮어야 하고,
    /// 규칙 ⑩ 이 그것을 기계로 지킨다.</para>
    ///
    /// <para><b>네 모서리만 보면 된다</b> — 시야 사각뿔이 지면을 자른 단면은 볼록사각형이라
    /// 축 방향 최대·최소가 반드시 모서리에서 난다.</para>
    /// </summary>
    public static Rect CameraGroundReach()
    {
        float cameraHeight = CameraEye.y + CameraFocusLift;
        float tanVertical = Mathf.Tan(CameraFieldOfView * 0.5f * Mathf.Deg2Rad);
        float tanHorizontal = tanVertical * WidestAspect;

        // 방향은 −CameraOffset 이다 — 프레이밍은 카메라를 up 축으로 밀 뿐 회전은 안 건드린다.
        // 그래서 <b>겨누는 점은 플레이어가 아니고</b>, 눈의 자리도 CameraEye 로 밀려 있다.
        Quaternion rotation = Quaternion.LookRotation(-CameraOffset, Vector3.up);
        Vector3 forward = rotation * Vector3.forward;
        Vector3 up = rotation * Vector3.up;
        Vector3 right = rotation * Vector3.right;

        float minX = 0f, maxX = 0f, minZ = 0f, maxZ = 0f;
        for (int corner = 0; corner < 4; corner++)
        {
            float vertical = (corner & 1) == 0 ? 1f : -1f;
            float horizontal = (corner & 2) == 0 ? -1f : 1f;
            Vector3 ray =
                forward + up * (tanVertical * vertical) + right * (tanHorizontal * horizontal);

            // 위를 향하는 모서리가 하나라도 있으면 지면이 무한히 멀리까지 보이므로
            // "덮을 수 있는 범위"가 성립하지 않는다. 조용히 넘어가면 규칙 ⑩ 이
            // 아무 뜻 없는 수를 검사하게 되므로 여기서 멈춘다.
            if (ray.y >= -0.0001f)
            {
                throw new System.InvalidOperationException(
                    "카메라 시야의 윗변이 수평 위를 향한다 — 지면 범위를 정의할 수 없다. " +
                    $"CameraOffset({CameraOffset}) · FOV({CameraFieldOfView}°) 를 확인하라.");
            }

            float travel = cameraHeight / -ray.y;
            Vector2 hit = new(
                CameraEye.x + ray.x * travel,
                CameraEye.z + ray.z * travel);

            minX = Mathf.Min(minX, hit.x);
            maxX = Mathf.Max(maxX, hit.x);
            minZ = Mathf.Min(minZ, hit.y);
            maxZ = Mathf.Max(maxZ, hit.y);
        }

        return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
    }

    /// <summary>
    /// <see cref="CameraGroundReach"/> 위에 더 두는 지면 여유. 카메라 흔들림
    /// (<c>WebGLTestPlayerController.EvaluateCameraShakeOffset</c>)과 좌표를 정수로 맞추는
    /// 반올림을 흡수한다. <b>규칙 ⑩ 은 이 여유를 요구하지 않는다</b> — 여유는 데이터를 적는
    /// 사람의 몫이고, 규칙은 진짜 최소선만 지킨다.
    /// </summary>
    public const float TerrainReachSlack = 2.5f;

    /// <summary>
    /// 경사로 각도. <c>CharacterController.slopeLimit</c>(50°)와 NavMesh 기본 에이전트의
    /// <c>maxSlope</c>(45°) <b>양쪽 아래</b>여야 사람과 적이 같은 지형을 같게 읽는다.
    /// </summary>
    public const float RampAngleDegrees = 20f;

    /// <summary>경계 greybox 박스의 높이. <b>막기만 하고 그려지지 않는다</b> — 겉모습은 드레싱이 맡는다.</summary>
    public const float WallHeight = 4f;

    public const float WallThickness = 1f;

    /// <summary>
    /// 세로로 선 것이 카메라를 정면으로 보는 yaw. 카메라가 고정 쿼터뷰라
    /// (<see cref="WebGLTestPlayerController"/> 의 <c>cameraOffset (8.1, 16.4, −8.1)</c> 이 시선을
    /// <c>(−1, 0, +1)</c> 로 못 박는다) 이 각 하나로 정해진다.
    ///
    /// <para><see cref="Layout.PortalYaw"/> 의 기본값으로 쓴다 — 상수를 이름으로 두는 이유는
    /// 새 구역을 만들 때 <b>무엇을 적어야 하는지가 보이게</b> 하기 위해서다. 값을 잊으면
    /// yaw 0 이 되어 원반이 모서리만 보인다.</para>
    /// </summary>
    public const float CameraFacingYaw = 315f;

    /// <summary>
    /// 플레이어 중심이 경계선에 다가갈 수 있는 최소 거리.
    /// <c>CharacterController.radius</c>(0.5) + 경계 박스 두께의 절반(0.5).
    /// </summary>
    public const float PlayerMinCenterDistance = WallThickness * 0.5f + 0.5f;

    /// <summary>
    /// <c>SM_CastleWall</c> 단면에서 <b>가림을 지배하는 지점</b>(Unity 에서 메시 실측).
    /// 안쪽 면에서 깊이 0.10m 자리가 5.85m 로 가장 높고, 바깥으로 갈수록 낮아진다.
    /// </summary>
    public const float CastleWallCrestHeight = 5.85f;

    public const float CastleWallCrestDepth = 0.10f;

    /// <summary>
    /// <c>SM_CastleWall</c> 한 장이 덮는 길이. pivot 이 <b>+X 끝</b>에 있고 벽이 −X 로 뻗는다.
    /// </summary>
    public const float CastleWallLength = 14.23f;

    /// <summary>두께. 회전을 맞추면 <b>저절로 폴리곤 바깥</b>을 향한다.</summary>
    public const float CastleWallThickness = 4.18f;

    /// <summary>
    /// 성벽이 끝나는 자리에서 <b>직각으로 꺾어 맵 밖으로 내보내는 팔</b>의 길이.
    /// (건축에서 벽이 이렇게 꺾여 나가는 부분을 return 이라 부른다.)
    ///
    /// <para>둘레의 성벽은 폴리곤의 변에서만 나오므로 <b>변이 끝나는 곳에서 벽도 끝난다</b>.
    /// 그 자리가 다른 어휘(능선)와 만나면 그 단면이 그대로 드러나 <b>성벽이 뚝 끊긴 것으로
    /// 보인다</b>(실측 — 스테이지 1 의 Wall_06 · Wall_10 남쪽 끝). 앞서 실패한 두 방법:
    /// 종단 기둥은 "여기가 끝"을 또박또박 말해 끊김을 <b>강조</b>했고, 같은 직선으로 연장하는
    /// 것은 두 변의 벌어지는 기울기가 11° 뿐이라 <b>이웃 능선을 비스듬히 12~18m 관통</b>했다.</para>
    ///
    /// <para><b>직각으로 꺾으면 셋이 한 번에 풀린다.</b> ① 모서리는 끝이 아니라 "저쪽으로
    /// 계속 간다"는 뜻이다. ② 90° 로 나가면 능선 띠를 <b>두께 하나 만큼에</b> 벗어난다.
    /// ③ 꺾이는 점이 부모 벽의 끝점 그대로라 이음매에 틈이 없다.</para>
    ///
    /// <para><b>10m 면 충분하다.</b> 팔의 일은 모서리를 보여 주는 것이고 그 끝은 프레임
    /// 밖이다. 더 길게 뻗으면 바깥 면이 지면을 넘어 밑동이 허공에 뜬다
    /// (<c>AddWallReturn</c> 이 그걸 기계로 잡는다).</para>
    /// </summary>
    public const float WallReturnLength = 10f;

    /// <summary>
    /// 성벽을 세울 최소 변 길이. 이보다 짧은 변에 한 장을 밀어 넣으면 X 스케일이 0.5 아래로
    /// 떨어져 <b>돌 무늬가 눈에 띄게 찌그러진다.</b> 예전에는 짧은 변을 그냥 greybox 로
    /// 두었는데 그게 곧 민짜 상자 노출이었으므로, 이제는 <b>레이아웃이 그런 변을 만들지
    /// 못하게</b> 검증에서 막는다(규칙 ⑨).
    /// </summary>
    public const float MinRampartRun = 8f;

    /// <summary>
    /// 이격에 더하는 여유. <b>0 이다</b> — 그리고 0 인 것이 의도다.
    ///
    /// <para>처음에는 0.5 를 넣었다. 플레이어 캡슐이 반지름 0.5 라 중심이 아니라 <b>몸통
    /// 앞면</b>이 먼저 벽에 가까워지므로, 그만큼 더 물러나면 캡슐 어느 점도 안 잘린다.
    /// 그런데 그 값으로 세워 보니 <b>벽에서 한참 앞인데 갑자기 멈추는</b> 느낌이 났다 —
    /// 막는 선이 눈에 안 보이는데 벽까지 4.8m 나 남아 있으니 이유를 알 수가 없다.</para>
    ///
    /// <para>그래서 기준을 "한 점도 안 잘린다"에서 <b>"가려지기 시작하는 자리에서 멈춘다"</b>로
    /// 옮겼다. 0 이면 플레이어 중심이 정확히 <see cref="RampartClearance"/> 에서 멈추고,
    /// 그 자리에서 발끝과 벽 쪽 옆면 아래쪽(y &lt; 0.6 근처)이 <b>막 잘리기 시작한다.</b>
    /// 더 다가가면 더 잘리지만 다가갈 수가 없다 — 멈추는 이유가 화면에 보인다.</para>
    /// </summary>
    public const float RampartSafetyMargin = 0f;

    /// <summary>
    /// 이 변의 성벽이 <b>플레이어를 조금도 가리지 않으려면</b> 플레이어에게서 얼마나 떨어져야
    /// 하는가. 벽 단면의 어느 깊이에서든 시선이 그 높이를 넘어야 하므로
    /// <c>max(profile(z) − k·z) / k</c> 인데, 실측상 가장 높은 지점이 안쪽 면 바로 뒤
    /// (깊이 0.10m)라 그 하나가 지배한다.
    ///
    /// <para>카메라 반대쪽 변이면 0 이다 — 가릴 수가 없다.</para>
    /// </summary>
    public static float RampartClearance(Wall wall)
    {
        float slope = SightSlopeTowardFace(-wall.Outward);
        if (slope <= 0.0001f)
            return 0f;

        return CastleWallCrestHeight / slope - CastleWallCrestDepth;
    }

    /// <summary>
    /// 그래서 이 변의 성벽을 <b>경계선에서 바깥으로 얼마나 밀어야 하는가.</b>
    ///
    /// <para><b>낮추는 대신 미는 것이 이 설계의 핵심이다.</b> 벽 높이를 깎으면 둘레가 변마다
    /// 다른 높이가 되어 "이어진 성벽"이 깨진다. 대신 카메라 쪽 변만 뒤로 물리면 높이는 한
    /// 종류로 유지되고, 밀어서 생긴 띠는 <b>막는 선(greybox)과 성벽 사이의 드레싱 공간</b>이
    /// 된다 — 플레이어에게는 "잡동사니에 막혀 못 간다"로 읽힌다.</para>
    ///
    /// <para>플레이어 중심이 경계선에서 <see cref="PlayerMinCenterDistance"/> 안으로 못 들어오므로
    /// 그만큼은 이미 벌어 둔 셈이고, 나머지를 민다.</para>
    /// </summary>
    public static float RampartOffset(Wall wall)
    {
        float clearance = RampartClearance(wall);
        if (clearance <= 0f)
            return 0f;

        return Mathf.Max(
            0f, clearance - PlayerMinCenterDistance + RampartSafetyMargin);
    }

    // ---- 성 밖 둘레 — 바위 능선 · 목책 ----------------------------------------

    /// <summary>
    /// <c>SM_Rock9</c> 원본 크기(Unity 에서 메시 실측). pivot 이 밑동이고 <b>Z 로 길다</b> —
    /// 능선을 이을 때 담류와 같은 식으로 그 축을 변 방향에 맞춘다.
    /// </summary>
    public const float RockHeight = 3.55f;

    public const float RockLength = 4.99f;

    public const float RockWidth = 3.36f;

    /// <summary>
    /// 능선 바위의 배율. <b>둘레 전체가 한 값이다</b> — 그리고 한 값인 것이 핵심이다.
    ///
    /// <para>처음에는 변마다 시선에서 배율을 유도했다(카메라 쪽은 작게, 반대쪽은 크게).
    /// 계산은 맞았지만 화면에서는 <b>같은 능선의 크기가 변마다 달라져 조잡해 보였다</b> —
    /// 성벽이 "한 종류 한 높이"인 이유(<see cref="CastleWallCrestHeight"/>)가 능선에도
    /// 그대로 적용된다. 둘레는 사람이 <b>한 바퀴 이어진 것</b>으로 읽고, 그 읽기를 깨는 것은
    /// 종류가 섞이는 것만이 아니라 <b>같은 종류의 크기가 흔들리는 것</b>이기도 하다.</para>
    ///
    /// <para>원본 씬은 <c>SM_Rock9</c> 를 중간값 4.2배로 키워 절벽을 만들지만(실측),
    /// 그 크기는 높이 14.9m 라 카메라 쪽 변에서 플레이어를 덮는다. 1.55 배(높이 5.50m)는
    /// 카메라 쪽 변의 시선 한계(5.72m — 규칙 ⑨-d 가 검사한다) 아래에서 가장 큰 값이고,
    /// 마침 성벽 crest(5.85m)와도 비슷해 둘이 만나는 자리가 튀지 않는다.</para>
    /// </summary>
    public const float CragScale = 1.55f;

    /// <summary>능선의 높이. 가림 계산의 입력이다.</summary>
    public const float CragHeight = RockHeight * CragScale;

    /// <summary>능선 몸통의 반폭. pivot 이 몸통 가운데라 이 값이 안팎으로 똑같이 나간다.</summary>
    public const float CragHalfWidth = RockWidth * CragScale * 0.5f;

    /// <summary>능선을 세울 최소 변 길이. 바위 한 덩이가 들어갈 만큼(<see cref="RockLength"/>).</summary>
    public const float MinCragRun = 5f;

    /// <summary>
    /// <c>SM_WallWoodB</c> 실측. pivot 이 <b>−Z 끝·밑동</b>이고 +Z 로 8.29m 뻗는다
    /// (<see cref="WallKind.Railing"/> 이 쓰는 <c>SM_FenceWoodRopeS</c> 와 같은 축이라
    /// <c>AddFenceRun</c> 을 그대로 쓸 수 있다). 원본 씬도 이 프리팹을 8.3~8.4m 간격으로
    /// 이어 붙여 성 밖 아래 외곽을 둘렀다(실측 15장).
    ///
    /// <para>높이는 <b>지면 위로 나온 4.75m</b> 를 쓴다 — 메시 bounds 의 Y 크기(5.04m)에는
    /// 밑동이 지면 아래로 0.29m 들어간 만큼이 섞여 있어 가림 계산에 쓰면 과대평가된다.</para>
    /// </summary>
    public const float PalisadeHeight = 4.75f;

    public const float PalisadeLength = 8.29f;

    /// <summary>pivot 에서 안쪽 면까지. 이만큼 밀면 <b>안쪽 면이 경계선에 정확히 붙는다</b>.</summary>
    public const float PalisadeInnerHalf = 2.65f;

    /// <summary>pivot 에서 바깥 면까지. 버팀목이 바깥으로 나가므로 안쪽보다 조금 두껍다.</summary>
    public const float PalisadeOuterHalf = 2.68f;

    // ---- 성 밖 둘레 — 숲 -------------------------------------------------------

    /// <summary><c>SM_TreeOak</c> 실측 — 높이 8.24m, 캐노피가 줄기에서 −X 로 4.19m 나간다.</summary>
    public const float TreeHeight = 8.24f;

    public const float TreeCanopyReach = 4.19f;

    /// <summary>
    /// 배율 1 인 나무가 <b>시선에 대해 갖는 유효 두께</b>. 높이만으로 재면 안 된다 —
    /// 카메라 쪽 나무는 <b>캐노피가 줄기보다 먼저</b> 시선에 걸리기 때문이다. 캐노피의 가장
    /// 바깥은 꼭대기보다 낮으므로 그 몫을 2/3 로 깎아 더한다(8.24 + 4.19×0.66 = 11.00).
    ///
    /// <para><b>드레싱이 아니라 여기 있는 이유</b>: 이 값은 프리팹 실측이고, 이 파일이
    /// 실측을 모으는 곳이다(<see cref="CastleWallCrestHeight"/> · <see cref="RockHeight"/> ·
    /// <see cref="PalisadeHeight"/> 와 같은 자리). <see cref="WoodsScaleAt"/> 와
    /// <c>MaxTreeScale</c> 이 둘 다 이 하나를 읽는다.</para>
    /// </summary>
    public static readonly float TreeOcclusionMass = TreeHeight + TreeCanopyReach * 0.66f;

    /// <summary>
    /// 숲 둘레의 <b>줄 깊이</b> — 이격선에서 바깥으로 얼마나 더 미는가.
    ///
    /// <para><b>여러 줄인 것이 이 종류의 핵심이다.</b> 성벽·능선·목책은 한 줄이면 끝난다 —
    /// 그것들은 <b>면</b>이라 한 겹으로 막힌다. 숲은 <b>점의 모임</b>이라 한 줄로는 사이가
    /// 비어 보이고, 무엇보다 <b>카메라 쪽 변에서 키가 주저앉는다</b>: 첫 줄은 플레이어에게
    /// 가까워 시선 한계가 5m 안팎이므로 그 줄만 심으면 <b>키 작은 관목 울타리</b>가 된다.</para>
    ///
    /// <para>뒤로 갈수록 한계가 풀리므로(<see cref="WoodsScaleAt"/>) 세 줄이면
    /// <b>앞이 낮고 뒤가 높은 숲 가장자리</b>가 저절로 생긴다 — 성벽 아래 띠가 깊이로
    /// 쐐기를 만드는 것(<c>AddRampartApron</c>)과 같은 원리다.</para>
    ///
    /// <para>첫 줄이 0 이 아니라 0.8 인 것은 <b>이격이 0 인 변</b>(카메라 반대쪽) 때문이다.
    /// 거기서 0 이면 줄기가 경계 greybox 박스(두께 1m) 한복판에 선다.</para>
    ///
    /// <para><b>셋에서 넷으로 늘렸다.</b> 세 줄로 세워 보니 둘레가 숲이 된 것은 맞았지만
    /// <b>깊이가 얕아 나무 뒤로 하늘과 빈 지면이 비쳤다</b> — 숲은 뒤가 보이지 않아야 숲이다.
    /// 넷째 줄(9.2m)의 바깥 면이 남쪽에서 z=−49.5 라 지면(−53) 안에 그대로 들어간다.</para>
    /// </summary>
    public static readonly float[] WoodsRowPush = { 0.8f, 3.6f, 6.4f, 9.2f };

    /// <summary>
    /// 가장 바깥 줄기에서 더 두는 여유. 규칙 ⑨-b 가 "밑동이 지면 안인가"를 이 값으로 본다.
    /// <b>캐노피는 세지 않는다</b> — 지면을 넘어가도 되는 것은 밑동이 아니라 가지다
    /// (드레싱 ② 주석의 감시탑 사례와 같은 기준).
    /// </summary>
    public const float WoodsTrunkMargin = 1f;

    /// <summary>
    /// 한 줄 안에서 나무 사이의 간격.
    ///
    /// <para><b>캐노피 지름의 절반보다 좁아야 한다.</b> 참나무 캐노피가 8.0m 폭이므로 4m 면
    /// 이웃과 절반씩 겹쳐 <b>끊기지 않는 지붕</b>이 된다. 여기가 성기면 나무 사이로 맵
    /// 바깥이 보이고, 그 순간 둘레가 "숲"이 아니라 "나무 몇 그루"가 된다.</para>
    ///
    /// <para>줄이 넷이고 서로 반 칸씩 어긋나므로(<c>AddWoodsRun</c>) 실효 간격은 1.7m 다.</para>
    /// </summary>
    public const float WoodsSpacing = 3.4f;

    /// <summary>
    /// 이 변의 이격선에서 <paramref name="push"/> 만큼 더 민 자리에 설 수 있는
    /// <b>가장 큰 나무의 배율.</b>
    ///
    /// <para>계산은 <c>AddGrove</c> 의 <c>MaxTreeScale</c> 과 같은 것을 <b>거꾸로</b> 한 것이다.
    /// 거기서는 자리를 주고 북서로 광선을 쏴 갈 수 있는 곳까지의 거리를 재지만, 둘레는
    /// <b>플레이어가 어디까지 오는지가 이미 정해져 있다</b> — 경계선에서
    /// <see cref="PlayerMinCenterDistance"/> 안이다. 그래서 거리를 바로 쓴다.</para>
    ///
    /// <para>카메라 반대쪽 변이면 1 이다 — 그쪽은 아무리 커도 가릴 수 없다.</para>
    /// </summary>
    public static float WoodsScaleAt(Wall wall, float push)
    {
        float slope = SightSlopeTowardFace(-wall.Outward);
        if (slope <= 0.0001f)
            return 1f;

        float distance = PlayerMinCenterDistance + RampartOffset(wall) + push;
        return Mathf.Clamp01(slope * distance / TreeOcclusionMass);
    }

    /// <summary>
    /// 능선의 <b>기준선</b>을 경계선에서 바깥으로 얼마나 미는가. <b>성벽과 정확히 같다</b> —
    /// 그리고 같아야 한다.
    ///
    /// <para><c>BuildOffsetPolygon</c> 은 이웃한 변의 밀린 직선끼리 교점을 잡아 새 꼭짓점을
    /// 만든다. 그래서 <b>이격이 다른 두 변이 만나면 그 사이의 변이 늘어나거나 잡아먹힌다</b> —
    /// 특히 대각 변에서 심하다. 실측한 것 둘: ① 좁아지는 대각(Wall_06)을 능선으로 바꾸면
    /// 성문 앞 성벽(Wall_07)이 13m 에서 1.0m 로 줄어 <see cref="MinRampartRun"/> 아래로
    /// 떨어진다. ② 서쪽 마당(Wall_11)의 이격만 2.7m 올리면 그 위 대각(Wall_10)이
    /// 10.4m 에서 21.9m 로 늘어나 성벽이 마당 서쪽으로 삐져 나온다.</para>
    ///
    /// <para>그래서 종류가 이격을 바꾸지 않게 한다. 이격이 종류와 무관하면
    /// <b>둘레 어디를 어떤 종류로 바꿔도 폴리곤이 그대로 남는다</b> — 종류 배치를
    /// 기하 걱정 없이 뜻(§어디가 성 밖인가)만 보고 정할 수 있게 되는 것이 이 결정의 값이다.</para>
    /// </summary>
    public static float CragOffset(Wall wall) => RampartOffset(wall);

    /// <summary>
    /// 기준선에서 <b>바위 하나하나를</b> 추가로 더 밀어내는 거리.
    ///
    /// <para>바위는 pivot 이 몸통 가운데라, 이격이 0 인 변(카메라 반대쪽)에서 기준선 위에
    /// 그대로 놓으면 <b>몸통의 절반이 경계선을 넘어 안쪽으로 들어온다</b> — 플레이어가
    /// 바위 실루엣 <b>안</b>에서 멈추게 되므로 명백히 깨져 보인다. 이격을 올려 해결하면
    /// 위(<see cref="CragOffset"/>)의 모서리 문제가 생기므로, <b>폴리곤을 건드리지 않고
    /// 배치 단계에서만</b> 밀어낸다.</para>
    ///
    /// <para>이격이 이미 반폭보다 크면(카메라 쪽 변) 0 이다 — 그쪽은 기준선 위에 놓아야
    /// 시선 계산과 맞는다.</para>
    /// </summary>
    public static float CragPush(Wall wall)
    {
        return Mathf.Max(0f, CragHalfWidth - CragOffset(wall));
    }

    /// <summary>
    /// 목책의 <b>pivot 선</b>을 얼마나 미는가. 안쪽 면이 경계선에 붙도록
    /// <see cref="PalisadeInnerHalf"/> 를 항상 더하고, 카메라 쪽 변이면 그 위에
    /// 가림을 피할 만큼을 더 민다.
    /// </summary>
    public static float PalisadeOffset(Wall wall)
    {
        float slope = SightSlopeTowardFace(-wall.Outward);
        float crest = slope <= 0.0001f
            ? 0f
            : Mathf.Max(0f, PalisadeHeight / slope - PlayerMinCenterDistance);

        return crest + PalisadeInnerHalf;
    }

    // ---- 성 안쪽 둘레 — 실내 석벽 --------------------------------------------

    /// <summary>
    /// <c>SM_Wall1VerVBarsBricks</c> 실측 — 두께 0.39m · 높이 4.07m · 길이 4.05m.
    /// pivot 이 <b>−Z 끝·밑동</b>이고 +Z 로 뻗으므로 담류의 공통 축이다
    /// (<c>AddFenceRun</c> 을 그대로 쓴다).
    ///
    /// <para><b>두께가 −X 쪽으로 치우쳐 있다</b>(pivot 에서 안쪽 0.335m · 바깥 0.055m).
    /// yaw 를 담류 식으로 잡으면 그 두께가 폴리곤 <b>안쪽</b>으로 들어오는데, 경계 greybox
    /// 박스(두께 1m)가 이미 그만큼을 차지하고 있어 플레이어가 벽에 파묻힐 일은 없다.</para>
    /// </summary>
    public const float KeepWallHeight = 4.07f;

    public const float KeepWallLength = 4.05f;

    /// <summary>pivot 에서 <b>바깥</b> 면까지. 규칙 ⑨-b 가 지면 여유를 이 값으로 본다.</summary>
    public const float KeepWallOuterHalf = 0.4f;

    /// <summary>
    /// 실내 석벽을 세울 최소 변 길이. 한 장(4.05m)이 들어갈 만큼이다 —
    /// <see cref="MinRampartRun"/>(8m)보다 훨씬 짧아도 되는 이유는 성벽 한 장이 14.23m 인
    /// 반면 이쪽은 4.05m 라, 같은 "한 장이 찌그러지지 않을 길이"가 그만큼 작아서다.
    ///
    /// <para><b>이 값이 방을 가능하게 한다.</b> 방을 통로로 이으려면 폴리곤에 6m 짜리 변이
    /// 잔뜩 생기는데(문 옆 벽 조각), 성벽 하한 8m 로는 그런 변을 만들 수가 없다.</para>
    /// </summary>
    public const float MinKeepWallRun = 4f;

    /// <summary>
    /// 실내 석벽 한 변을 만든다. <b>높이를 사람이 적지 않는다</b> — 둘레 44 변이 전부
    /// <see cref="KeepWallHeight"/> 한 값이라 적을 것이 없다.
    ///
    /// <para><b>예전에는 카메라 쪽(남·동) 변을 1.2m 로 주저앉혔다</b>(<c>KeepWallReveal</c>).
    /// 성벽은 높이를 지키고 뒤로 <b>밀어서</b> 가림을 피하는데(<see cref="RampartOffset"/>)
    /// 방을 통로로 이은 폴리곤에서는 그 수를 쓸 수 없어서(6m 짜리 변을 4m 씩 밀면 이웃한
    /// 변의 밀린 직선끼리 교점이 뒤집혀 폴리곤이 자기를 가로지른다) 높이 쪽을 깎은 것이다.</para>
    ///
    /// <para><b>그 대가가 한 맵 안에서 벽이 두 키로 갈리는 것이었다.</b> 스테이지 1·2 는
    /// 둘레 높이가 한 값이라 여기만 이질적으로 보였다. 카메라 쪽 벽이 그 앞의 플레이어를
    /// 얼마나 덮는지는 <b>따로 다룰 문제</b>이고, 벽 어휘를 쪼개서 풀지 않는다.</para>
    /// </summary>
    public static Wall Keep(Vector2 a, Vector2 b)
    {
        return new Wall(a, b, KeepWallHeight, WallKind.KeepWall);
    }

    /// <summary>
    /// 이 변의 드레싱을 경계선에서 바깥으로 얼마나 미는가. <b>드레싱과 검증이 같은 수를
    /// 쓰게 하는 단일 출처</b>다 — 예전에 이격을 두 곳에서 따로 계산했다가 규칙 ⑨-b 가
    /// 실제로 세워지는 자리와 다른 자리를 검사한 적이 있다.
    /// </summary>
    public static float PerimeterOffset(Wall wall)
    {
        switch (wall.Kind)
        {
            case WallKind.Rampart: return RampartOffset(wall);
            case WallKind.Crag: return CragOffset(wall);
            case WallKind.Palisade: return PalisadeOffset(wall);

            // 숲도 <b>성벽과 같은 이격</b>이다. 종류가 이격을 바꾸지 않아야 어느 변의 종류를
            // 바꿔도 폴리곤이 그대로 남는다(<see cref="CragOffset"/> 주석) — 야영지 세 변을
            // 능선에서 숲으로 바꿀 때 그 성질이 실제로 값을 했다.
            case WallKind.Woods: return RampartOffset(wall);

            // KeepWall — <b>밀지 않는다.</b> 방을 통로로 이은 폴리곤은 6m 짜리 변이 많아
            // 미는 순간 이웃 변의 교점이 뒤집힌다. 그래서 카메라 쪽 변의 가림은 이격으로
            // 풀 수 없다 — 예전에는 높이를 1.2m 로 깎아서 풀었지만 그건 벽을 두 키로
            // 갈랐고, 지금은 44 변이 한 키다(<see cref="Keep"/>).
            case WallKind.KeepWall: return 0f;

            default: return 0f;   // Railing — 낭떠러지 가장자리라 밀면 뜻이 흐려진다.
        }
    }

    /// <summary>
    /// 이 변의 드레싱 <b>바깥 면</b>이 경계선에서 얼마나 나가는가. 규칙 ⑨-b 가
    /// "밑동이 지면 밖으로 나가 허공에 뜨는가"를 이 값으로 본다.
    /// </summary>
    public static float PerimeterReach(Wall wall)
    {
        switch (wall.Kind)
        {
            case WallKind.Rampart:
                return RampartOffset(wall) + CastleWallThickness;
            case WallKind.Crag:
                return CragOffset(wall) + CragPush(wall) + CragHalfWidth;
            case WallKind.Palisade:
                return PalisadeOffset(wall) + PalisadeOuterHalf;

            // 숲은 <b>가장 바깥 줄기</b>까지다. 캐노피는 세지 않는다 — 지면 밖으로 나가도
            // 되는 것은 가지이고, 허공에 뜨면 안 되는 것은 밑동이다.
            case WallKind.Woods:
                return RampartOffset(wall)
                    + WoodsRowPush[WoodsRowPush.Length - 1] + WoodsTrunkMargin;

            case WallKind.KeepWall:
                return KeepWallOuterHalf;
            default:
                return 0f;
        }
    }

    /// <summary>이 변에 드레싱을 세울 수 있는 최소 길이. 종류마다 한 장/한 덩이의 크기가 다르다.</summary>
    public static float MinPerimeterRun(WallKind kind)
    {
        switch (kind)
        {
            case WallKind.Rampart: return MinRampartRun;
            case WallKind.Crag: return MinCragRun;
            case WallKind.Palisade: return MinCragRun;

            // 숲은 나무 한 그루가 <b>점</b>이라 짧은 변에도 설 수 있다 — 무늬가 찌그러질
            // 한 장이 없기 때문이다. 그래도 두 그루는 들어가야 "줄"로 읽히므로 간격의
            // 두 배를 하한으로 둔다.
            case WallKind.Woods: return WoodsSpacing * 2f;

            case WallKind.KeepWall: return MinKeepWallRun;
            default: return 0f;   // Railing — 짧아도 타일이 자연스럽게 줄어든다.
        }
    }

    // ---- 타입 --------------------------------------------------------------

    /// <summary>
    /// 이 변을 <b>무엇으로 지을지</b>. greybox 는 어느 쪽이든 같은 박스를 세우지만
    /// (막는 일은 박스가 한다), 드레싱이 그 위에 올릴 물건이 갈린다.
    ///
    /// <para><b>규칙은 하나다 — 이 변 바깥이 무엇인지가 종류를 정한다.</b> 성이 두른 곳은
    /// 성벽, 낭떠러지 가장자리는 난간, <b>성 밖의 들판은 암반 능선, 우리가 세운 진영은
    /// 목책</b>이다. 이 구분이 있어야 "구역에 맞는 벽이 이어져 있다"가 성립한다. 예전에는
    /// 같은 둘레에 성벽 · 돌난간 · 민짜 greybox · 베이지 턱 네 가지가 번갈아 나왔는데,
    /// 그건 변마다 사람이 손으로 골랐기 때문이고 고를 때 쓴 기준이 코드에 남아 있지 않았다.</para>
    ///
    /// <para><b>성벽만으로 둘레를 두르면 어느 맵이든 "성 안"이 된다.</b> 스테이지 1 은
    /// 제목부터 "성 바깥 진입로"인데 둘레 16 변 중 10 변이 성벽이었고, 그래서 시작 지점에서
    /// 성벽 상판이 화면 좌하단을 통째로 채워 <b>이미 성에 들어와 있는 것으로 읽혔다</b>.
    /// 원본 씬(<c>MedievalCastle.unity</c>)은 이 구분을 명확히 지킨다 — <c>SM_CastleWall</c>
    /// 23장은 전부 성 본체에만 있고, 성 밖에는 <c>SM_Rock9</c> 324개와
    /// <c>SM_WallWoodB</c> 15장·<c>SM_WatchC</c> 6기가 있다(실측).</para>
    /// </summary>
    public enum WallKind
    {
        /// <summary>
        /// 성벽(<c>SM_CastleWall</c>). <b>높이를 절대 깎지 않는다</b> — 둘레가 한 종류
        /// 한 높이로 이어지는 것이 이 구분의 존재 이유다. 카메라 쪽이라 가릴 위험이 있으면
        /// 낮추는 대신 <see cref="RampartClearance"/> 만큼 바깥으로 민다.
        ///
        /// <para><b>성 자체인 곳에만 쓴다.</b> "여기가 성이다"를 말하는 유일한 어휘이므로
        /// 성 밖 변에까지 두르면 그 말이 아무 뜻도 갖지 못한다.</para>
        /// </summary>
        Rampart,

        /// <summary>
        /// 난간(<c>SM_FenceWoodRopeS</c> — 나무기둥에 밧줄). 협곡·다리처럼 <b>벽이 아니라
        /// 떨어지는 가장자리</b>인 곳에만 쓴다. 1.03m 라 가릴 일이 없어 이격 없이 경계선
        /// 위에 그대로 선다.
        ///
        /// <para><b>돌난간이었다가 나무로 바꿨다.</b> 이 종류가 서는 곳은 스테이지 1 의
        /// 협곡뿐이고 거기는 성 <b>바깥</b>인데, 석재 난간은 성벽과 같은 재질이라 성의
        /// 어휘를 성 밖 들판에 흩뿌리는 셈이었다 — 이 열거형이 존재하는 이유(§어디가
        /// 성 밖인가) 자체가 그것을 금한다.</para>
        /// </summary>
        Railing,

        /// <summary>
        /// 암반 능선(<c>SM_Rock9</c>). <b>성 밖에서 길을 죄는 지형</b>이다 — 방어 시설이
        /// 아니므로 "갇혔다"가 아니라 "지형이 여기서 끝난다"로 읽힌다.
        ///
        /// <para>배율을 <see cref="CragScale"/> 이 변마다 유도한다. 성벽처럼 한 크기로 묶지
        /// 않는 이유는 <b>크기가 달라도 한 종류로 읽히는 것이 암반의 성질</b>이기 때문이고,
        /// 그래서 카메라 쪽 변은 낮은 능선, 반대쪽 변은 큰 암반이 되어도 둘레가 갈라지지 않는다.</para>
        /// </summary>
        Crag,

        /// <summary>
        /// 목책(<c>SM_WallWoodB</c>). <b>성을 치러 온 쪽이 세운 임시 방벽</b>이다.
        /// 성벽과 같은 "벽"이지만 재질이 나무라 돌과 한눈에 갈리고, 그 대비가 거꾸로
        /// 성벽을 <b>진짜 성</b>으로 만든다 — 원본 씬이 성 밖 아래 외곽에 쓴 어휘가 이것이다.
        ///
        /// <para>4.75m 라 성벽(5.85m)과 높이가 비슷하므로 <b>카메라 쪽 변에는 쓰지 않는다.</b>
        /// 밀어서 피할 수는 있지만, 그러면 목책이 야영지에서 한참 떨어져 서게 되어
        /// "우리가 세운 것"으로 안 읽힌다.</para>
        /// </summary>
        Palisade,

        /// <summary>
        /// 숲(<c>SM_TreeOak</c> 여러 줄 + 밑동 수풀). <b>이 변 바깥이 숲</b>일 때 쓴다.
        ///
        /// <para><b>능선을 대신하려고 만들었다.</b> 야영지 둘레 세 변이 <see cref="Crag"/>
        /// 였는데, 그것이 5.50m 짜리 바위를 시작 지점 사방에 둘러 세운다 — 빌드 화면에서
        /// <b>"숲에 있다"가 아니라 "엄청 큰 바위로 둘러싸였다"</b>로 읽혔다(플레이 확인).
        /// 바닥에 풀을 아무리 심어도 <b>둘레가 바위면 그곳은 채석장</b>이다. 이 열거형이
        /// 존재하는 이유(§이 변 바깥이 무엇인가)에 정확히 해당하는 문제였고, 그 규칙대로면
        /// 성 밖 숲을 두른 변에는 숲이 서야 한다.</para>
        ///
        /// <para><b>다른 종류와 결정적으로 다른 점: 한 줄이 아니라 여러 줄이다.</b>
        /// 나머지는 전부 <b>면</b>이라 한 겹으로 막히지만 숲은 <b>점의 모임</b>이고, 특히
        /// 카메라 쪽 변에서는 첫 줄의 키가 시선 한계에 눌린다. 그래서
        /// <see cref="WoodsRowPush"/> 가 세 줄을 두고 <see cref="WoodsScaleAt"/> 가
        /// 줄마다 배율을 따로 준다 — 앞이 낮고 뒤가 높은 <b>숲 가장자리</b>가 데이터가 아니라
        /// 기하에서 나온다.</para>
        ///
        /// <para><b>이격은 성벽과 같다</b>(<see cref="PerimeterOffset"/>). 그래야 경계 폴리곤이
        /// 한 점도 안 움직인다 — <see cref="CragOffset"/> 주석의 이유가 여기에도 그대로
        /// 적용된다: 종류가 이격을 바꾸면 이웃 변의 길이가 흔들린다.</para>
        ///
        /// <para><b>높이를 사람이 적지 않는다.</b> <see cref="Keep"/> 가 실내 석벽의 높이를
        /// 변의 방향에서 유도하는 것과 같은 이유다 — 변마다 손으로 적게 두면 하나를 틀려도
        /// 눈에 안 띈다.</para>
        /// </summary>
        Woods,

        /// <summary>
        /// 성 <b>안쪽</b>의 석벽(<c>SM_Wall1VerVBarsBricks</c>). 지붕 아래의 방을 두르는 벽이라
        /// 성벽과 뜻이 다르다 — 성벽은 "여기까지가 성이다"를 밖에다 말하지만, 이쪽은
        /// <b>"여기가 방이다"를 안에다 말한다.</b> 그래서 총안도 순찰로도 없고, 높이도 성벽
        /// (5.85m)의 3분의 2 다.
        ///
        /// <para><b>다른 종류와 결정적으로 다른 점: 가림을 이격으로 못 푼다.</b> 나머지
        /// 종류는 높이를 지키고 뒤로 밀어 가림을 피하는데, 실내는 방을 통로로 잇느라
        /// 폴리곤에 6m 짜리 변이 잔뜩 생겨 미는 수를 쓸 수가 없다(밀린 직선끼리의 교점이
        /// 뒤집힌다).</para>
        ///
        /// <para><b>그래도 높이는 44 변이 한 값이다</b>(<see cref="Keep"/>). 한때 카메라 쪽
        /// 변만 1.2m 로 낮춰 가림을 피했는데, 그러면 같은 맵 안에서 벽이 두 키로 갈려
        /// 둘레 높이가 한 값인 스테이지 1·2 와 어긋난다. 카메라 쪽 벽이 그 앞의 플레이어를
        /// 얼마나 덮는지는 따로 다룰 문제다.</para>
        /// </summary>
        KeepWall,
    }

    public readonly struct Wall
    {
        public Wall(Vector2 a, Vector2 b, float height = WallHeight,
            WallKind kind = WallKind.Rampart)
        {
            A = a;
            B = b;
            Height = height;
            Kind = kind;
        }

        public Vector2 A { get; }
        public Vector2 B { get; }

        /// <summary>
        /// 막는 박스의 높이. <b>겉모습과 무관하다</b> — 이 박스는 그려지지 않고, 보이는 것은
        /// 드레싱이 올리는 성벽·난간이다.
        /// </summary>
        public float Height { get; }

        public WallKind Kind { get; }

        public float Length => (B - A).magnitude;

        /// <summary>바깥 법선. 폴리곤이 시계 반대 방향이므로 진행 방향을 −90° 돌린 것이다.</summary>
        public Vector2 Outward
        {
            get
            {
                Vector2 delta = B - A;
                float length = delta.magnitude;
                if (length < 0.0001f)
                    return Vector2.zero;

                Vector2 direction = delta / length;
                return new Vector2(direction.y, -direction.x);
            }
        }
    }

    /// <summary>
    /// 적 한 무리가 배치되는 영역(개정 3 의 "배치 구역"). 중심 사이 거리가
    /// <see cref="MinZoneSeparation"/> 이상이어야 무리 단위 어그로가 성립한다.
    /// </summary>
    public readonly struct Zone
    {
        public Zone(string name, Vector2 center, Vector2 size, float height = 0f,
            EnemyDefinition.Archetype[] squad = null, Vector2[] pattern = null)
        {
            Name = name;
            Center = center;
            Size = size;
            Height = height;
            Squad = squad ?? ChaserTrio;
            Pattern = pattern ?? SpawnPattern;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }

        /// <summary>
        /// 이 구역 바닥의 y. <b>지금은 세 맵 모두 0 이다</b> — 평면 전제를
        /// <see cref="Validate"/> 규칙 ⑧ 이 강제한다.
        /// </summary>
        public float Height { get; }

        /// <summary>
        /// 이 구역에 서는 적의 <b>유형 목록</b>. index 가 곧
        /// <see cref="SpawnPattern"/> 의 자리 번호라, <c>Squad[2]</c> 는
        /// <c>Spawn_03</c> 에 선다.
        ///
        /// <para><b>앞 세 자리는 어느 구역에서도 추격형이다.</b> 그것이 씬에 이미 서 있는
        /// 36기의 자리이고, 유형이 바뀌면 그 인스턴스를 지우고 다시 만들어야 해서
        /// (<c>BattleStageGreyboxSetup.EnsureEnemy</c>) 씬 diff 가 통째로 난다. 새 유형은
        /// 언제나 <b>뒤에 덧붙인다</b> — 그래서 §7-1 의 "수를 늘려 어렵게 한다"가
        /// 데이터 한 줄로 끝난다.</para>
        /// </summary>
        public EnemyDefinition.Archetype[] Squad { get; }

        /// <summary>
        /// 이 구역이 쓰는 배치 자리(구역 크기에 대한 비율). 비워 두면 공유
        /// <see cref="SpawnPattern"/> 이다.
        ///
        /// <para><b>진입 구역만 자기 자리를 갖는다</b> — 세 맵 모두 <c>PlayerStart</c> 가
        /// 1번 구역 <b>안</b>에 있어서, 공유 자리를 쓰면 도착하는 순간 어그로 반경(8m)
        /// 안에 적이 들어 있다(실측: 스테이지 1 = 2.98m · 2 = 1.57m · 3 = 1.84m).
        /// 그러면 "어느 무리와 언제 싸울지를 플레이어가 정한다"는 개정 3 의 전제가
        /// 진입 구역에서만 성립하지 않는다. 구역이나 시작점을 옮기면
        /// <see cref="MinZoneSeparation"/> 이나 진입 연출이 무너지므로(시작점은 어느 맵에서도
        /// 13m 이상 움직여야 한다), <b>그 구역 안에서 자리만 반대쪽으로</b> 옮긴다.
        /// 규칙 ⑪ 이 이 거리를 지킨다.</para>
        /// </summary>
        public Vector2[] Pattern { get; }
    }

    /// <summary>
    /// 유형을 지정하지 않은 구역의 기본 편성 — 추격형 3(개정 3 이 정한 원래 배치).
    /// 스테이지 1 세 구역이 이것을 쓴다(§7-1 — "추격형만").
    /// </summary>
    static readonly EnemyDefinition.Archetype[] ChaserTrio =
        { Chaser, Chaser, Chaser };

    /// <summary>
    /// 숲길 매복이 붙은 <c>Zone2_OuterYard</c> 의 편성 — 추격형 7(다리 목 3 + 매복 4).
    /// <b>유형은 늘리지 않았다</b> — §7-1 이 스테이지 1 을 "추격형만"으로 못 박았고,
    /// "수를 늘려 어렵게 한다"가 그 문장이 허용하는 유일한 손잡이다. 늘어난 넷이 서는
    /// 자리는 <see cref="Stage1YardSpawns"/> 뒤쪽 넷이다.
    /// </summary>
    static readonly EnemyDefinition.Archetype[] ChaserSeven =
        { Chaser, Chaser, Chaser, Chaser, Chaser, Chaser, Chaser };

    // 편성을 한 줄로 적기 위한 별칭. `EnemyDefinition.Archetype.Shooter` 를 그대로 쓰면
    // 한 줄에 두 개만 들어가 표처럼 읽히지 않는다.
    const EnemyDefinition.Archetype Chaser = EnemyDefinition.Archetype.Chaser;
    const EnemyDefinition.Archetype Shooter = EnemyDefinition.Archetype.Shooter;
    const EnemyDefinition.Archetype Charger = EnemyDefinition.Archetype.Charger;

    /// <summary>
    /// 지면보다 올라간 단. 윗면이 <see cref="Height"/> 다.
    ///
    /// <para><b>지금은 어느 맵도 쓰지 않는다.</b> 타입과 생성 코드를 남겨 둔 것은 높이차를
    /// 되살릴 여지를 없애지 않으려는 것뿐이고, 데이터가 비어 있는지는
    /// <see cref="Validate"/> 규칙 ⑧ 이 지킨다.</para>
    /// </summary>
    public readonly struct Platform
    {
        public Platform(string name, Vector2 center, Vector2 size, float height)
        {
            Name = name;
            Center = center;
            Size = size;
            Height = height;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }
        public float Height { get; }
    }

    /// <summary>
    /// 낮은 엄폐물·칸막이. <b>구역의 경계를 눈에 보이게 만드는 것이 주 임무</b>다 — 어그로는
    /// 거리로만 걸리므로 시야를 끊을 필요가 없고(<c>EnemyController</c>), 따라서 높은 벽 대신
    /// 낮은 것으로 "여기가 다른 마당"이라고만 말하면 된다.
    ///
    /// <para>높이를 1.2m 로 고정한 이유는 오클루전이다 — <c>1.28 × 거리</c> 규칙에서 1.2m 는
    /// 남동 0.9m 밖이면 절대 못 가린다. 즉 <b>어디에 놓아도 안전한 유일한 높이대</b>이고,
    /// 그래서 지상 구조는 전부 이 높이로 만든다.</para>
    /// </summary>
    /// <summary>
    /// 이 엄폐물을 <b>무엇으로 덮을지</b>. <see cref="WallKind"/> 와 같은 자리의 개념이다 —
    /// greybox 는 어느 쪽이든 같은 1.2m 박스를 세우지만(막는 일은 박스가 한다) 드레싱이
    /// 그 위에 올릴 물건이 갈린다.
    ///
    /// <para><b>기본이 <see cref="Auto"/> 인 것이 이 열거형의 요점이다.</b>
    /// <c>AddInteriorBlockers</c> 는 원래 <b>길쭉함 하나로</b> 석벽과 짐더미를 갈랐다 —
    /// 사람이 엄폐물마다 고르게 두었더니 같은 기능이 네 어휘로 갈라졌기 때문이다. 그 규칙은
    /// 그대로 남고, 여기서 종류를 적는 것은 <b>모양만 봐서는 알 수 없는 것</b>뿐이다:
    /// "이 담은 돌이 아니라 나무다" · "이 줄은 담이 아니라 숲이다". 그 판단의 기준은
    /// <see cref="WallKind"/> 와 같다 — <b>이 바깥이 무엇인가.</b></para>
    /// </summary>
    public enum CoverKind
    {
        /// <summary>모양이 정한다 — 길쭉하면 석벽, 뭉툭하면 짐더미.</summary>
        Auto,

        /// <summary>
        /// 목책(<c>SM_WallWoodB</c>). <b>성 밖</b>의 칸막이다 — 돌기둥으로 세우면 성벽과
        /// 같은 재질이라 "여기도 성"으로 읽히는데, 스테이지 1 은 제목부터 성 바깥이다.
        /// <see cref="WallKind.Palisade"/> 와 <b>같은 프리팹·같은 뜻</b>이고, 둘레가 아니라
        /// 맵 안쪽 칸막이로 선다는 것만 다르다.
        ///
        /// <para><b>키를 누르지 않는다 — 이것이 다른 <see cref="CoverKind"/> 와 다른 점이다.</b>
        /// 나머지는 <c>Cover</c> 박스(1.2m)에 보이는 높이를 맞추지만, 목책은 4.75m 짜리를
        /// 4배로 누르면 통나무 결이 뭉개져 <b>바닥에 누운 판</b>이 된다(성벽으로 저벽을
        /// 만들려다 실패한 것과 같은 이유 — <c>AddLowWall</c> 주석). 막는 일은 여전히 박스가
        /// 하고, 보이는 것이 그보다 <b>높은</b> 것은 어긋남이 아니다 — 어느 쪽이든 못 지나간다.</para>
        ///
        /// <para><b>값이 공짜는 아니다.</b> 4.75m 는 남동 5.0m 안쪽을 가리므로, 이 담 <b>북쪽</b>
        /// 5m 띠에 선 플레이어는 담 뒤로 들어간다. 성문 문턱처럼 <b>지나가고 마는 자리</b>에는
        /// 그 띠에 머물 이유가 없어 감수할 만하다.</para>
        /// </summary>
        Palisade,

        /// <summary>
        /// 숲의 밑동(덤불·통나무·풀). <b>길을 죄는 것이 담이 아니라 숲</b>일 때 쓴다.
        /// 위에 서는 나무는 <c>AddGrove</c> 가 따로 심는다 — 여기는 <b>발이 못 들어가는 선</b>만
        /// 맡는다.
        /// </summary>
        Thicket,

        /// <summary>
        /// 석관(<c>SM_FenceStoneSingleS</c> 를 낮게 눌러 이은 것). 성 안 <b>무덤방의 관</b>이고,
        /// 실내에서 바닥을 채우는 주 어휘다.
        ///
        /// <para><b>모양만 봐서는 짐더미와 구분되지 않아 종류를 적는다.</b> 석관은 2.4×1.2m
        /// 안팎이라 길쭉함이 2.0 배뿐이고(<c>WallAspect</c> 2.5 미만), 그대로 두면
        /// <see cref="CoverKind.Auto"/> 가 <b>덩어리로 판정해 상자·통을 쌓는다</b> — 성 안
        /// 무덤방에 나무 궤짝이 굴러다니게 된다. 이 열거형이 존재하는 이유(§모양만 봐서는
        /// 알 수 없는 것)에 정확히 해당한다.</para>
        ///
        /// <para>새 프리팹을 들이지 않는 것이 요점이다 — 낮은 담과 <b>같은 돌기둥</b>을 쓰되
        /// 짧게 끊으면 관이 된다. 어휘가 늘지 않으므로 같은 방에 담과 관이 함께 서도
        /// 재질이 어긋나지 않는다.</para>
        /// </summary>
        Tomb,

        /// <summary>
        /// 잔해 — <b>싸움이 끝난 자리</b>다. 벽에서 떨어진 널판 · 부서진 격자 · 깨진 바닥판 ·
        /// 부러진 들보 · 무너진 석재가 바닥에 눕고, 그 사이로 잡초가 자란다.
        ///
        /// <para><b>짐더미와 모양이 같아서 종류를 적는다</b> — 이 열거형이 존재하는 이유
        /// (§모양만 봐서는 알 수 없는 것)에 <see cref="Tomb"/> 과 똑같이 해당한다. 성문 앞
        /// 물자 띠는 2.4×1.33m 라 뭉툭하고, 숲길 담은 14×3m 라 길쭉하다. 모양으로 가르면
        /// 하나는 궤짝 더미가 되고 하나는 돌기둥 담이 되는데, <b>둘 다 멀쩡한 물건</b>이라
        /// 점령당한 성이 <b>잘 굴러가는 창고</b>로 읽힌다(실측 — 성문 앞 렌더에서 통·궤짝이
        /// 줄 맞춰 쌓여 있었다).</para>
        ///
        /// <para><b>새 어휘를 들이지 않는다.</b> 쓰는 프리팹은 협곡의 "뚫린 방어선"이 이미
        /// 쓰던 것 그대로다(<c>SM_WoodFromWall</c> · <c>SM_WoodenBars</c> ·
        /// <c>SM_WoodenAngle_B</c> · <c>SM_Floor</c>). 같은 물건이 협곡에서 성문까지 이어져야
        /// 맵 전체가 <b>한 사건</b>으로 읽힌다 — 어휘가 갈리면 구간마다 다른 일이 있었던 것이
        /// 된다.</para>
        ///
        /// <para><b>잡초를 소수 섞는 것이 핵심이다.</b> 잔해만 깔면 방금 부서진 공사장이 되고,
        /// 잡초가 사이로 자라면 <b>버려진 지 오래된 전장</b>이 된다. 초록이 남는 것이 폐허를
        /// 지우는 것이 아니라 오히려 강화한다.</para>
        /// </summary>
        Rubble,

        /// <summary>
        /// 석재 잔해 — <see cref="Rubble"/> 과 <b>같은 사건에 다른 재료</b>다. 성 <b>안</b>에서
        /// 무너진 것이라 부재가 돌이다: 부러진 석주 · 뜯긴 포석 · 무너진 담 조각이 눕고,
        /// 그 위로 창고에서 쏟아진 물자가 섞인다.
        ///
        /// <para><b>모양이 아니라 재료가 갈리므로 종류를 적는다</b> — 이 열거형이 존재하는
        /// 이유(§모양만 봐서는 알 수 없는 것)에 <see cref="Palisade"/> 와 똑같이 해당한다.
        /// <see cref="Rubble"/> 의 어휘는 <b>성 밖</b>의 것이다: 널판 · 목재 격자 · 삭은 들보 ·
        /// 그 사이의 잡초. 그것을 안뜰에 깔면 성벽 안이 <b>숲에서 실어 온 나무 야적장</b>이
        /// 되고, 스테이지 2 가 스테이지 1 과 다른 곳이라는 것이 바닥에서 부정된다 —
        /// 안뜰 바닥을 포장한 이유(<see cref="Layout.BaseLayer"/> 의 <c>CourtyardStone</c>)와
        /// 같은 판단이다.</para>
        ///
        /// <para><b>잡초를 넣지 않는 것도 그래서다.</b> 성 밖 폐허에서는 초록이 "버려진 지
        /// 오래"를 더하지만, 포석 깔린 안뜰에서는 그 초록이 <b>포장을 지운다</b>. 여기서 시간을
        /// 말하는 것은 풀이 아니라 <b>쓰러진 채로 남은 석재</b>다.</para>
        /// </summary>
        Debris,

        /// <summary>
        /// 겉모습을 <b>드레싱의 다른 곳이 이미 세운다</b> — 여기서는 아무것도 얹지 않고
        /// greybox 렌더러만 끈다. 나머지 종류가 "무엇으로 덮을까"를 고르는 자리에서
        /// 이것만 <b>"덮지 마라"</b>를 말한다.
        ///
        /// <para><b>왜 필요한가 — 한 자리에 겉모습이 둘이 되는 것을 막는다.</b> 보스 홀
        /// 불기둥 여섯이 그랬다: <c>AddBossHallFires</c> 가 받침(<c>SM_BridgeCol</c>
        /// 1.12×1.09m)을 세우는 자리에 막는 <see cref="Cover"/> 도 서는데, 그 커버가
        /// <see cref="Tomb"/> 이라 <c>AddInteriorBlockers</c> 가 돌기둥 저벽을 한 겹 더
        /// 둘렀다. 받침을 감싼 돌 테두리가 되어 사람이 씬에서 여섯 개를 지웠고(2026-08-07),
        /// 그 판단을 데이터로 옮긴 것이 이 값이다.</para>
        ///
        /// <para><b>종류를 빼는 것으로는 안 된다.</b> <see cref="Auto"/> 로 되돌리면 1.5×1.5m
        /// 는 뭉툭하다고 판정돼 짐더미가 쌓이고, 아예 드레싱을 안 거치게 하면 <c>AddLowWall</c>
        /// 이 하던 <c>HiddenGreybox</c> 등록까지 빠져 <b>회색 박스 여섯이 드러난다.</b>
        /// 숨기는 일만 남기는 자리가 따로 있어야 하는 이유다.</para>
        /// </summary>
        Bare,
    }

    public readonly struct Cover
    {
        public Cover(string name, Vector2 center, Vector2 size, float ground = 0f,
            CoverKind kind = CoverKind.Auto)
        {
            Name = name;
            Center = center;
            Size = size;
            Ground = ground;
            Kind = kind;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }

        public CoverKind Kind { get; }

        /// <summary>
        /// 이 엄폐물이 서 있는 바닥의 y. <b>지금은 전부 0 이다</b>(<see cref="Validate"/> ⑧).
        /// </summary>
        public float Ground { get; }
    }

    public const float CoverHeight = 1.2f;

    /// <summary>
    /// 구역 안 적 배치 지점의 상대 위치(구역 크기에 대한 비율). <b>레이아웃 데이터로 둔 이유</b>는
    /// 검증이 이걸 알아야 하기 때문이다 — 엄폐물이 배치 지점을 덮으면 적이 벽 안에 갇히는데,
    /// 그건 눈으로 보이지 않고 NavMesh 를 구운 뒤에야 드러난다.
    ///
    /// <para><b>자리는 여섯이지만 구역마다 쓰는 개수가 다르다</b> —
    /// <see cref="Zone.Squad"/> 의 길이가 그 구역이 앞에서부터 몇 자리를 쓰는지다.
    /// 자리를 공유하는 이유는 검산을 한 번만 하면 되기 때문이다: 아래 여섯 자리는
    /// 쓰는 구역 전부에서 엄폐물 여유 1.2m(규칙 ③)와 경계벽 1.5m 를 통과하고,
    /// 자리 사이 최소 간격이 3.38m 이상이다.</para>
    ///
    /// <para><b>지금 이 자리를 쓰는 것은 스테이지 3 의 구역 넷뿐이다.</b> 진입 구역 셋은
    /// 시작점이 그 구역 안에 있어 어그로 반경에 걸리므로 자기
    /// <see cref="Zone.Pattern"/> 을 갖고(규칙 ⑪), 스테이지 1·2 의 나머지는
    /// <b>무리를 뭉쳐 세워야</b> 해서 갖는다 — 넓적한 구역에서 비율로 흩으면 좌우로
    /// 12~16m 벌어져 한 무리인데 따로 걸린다(<see cref="Stage1YardSpawns"/> ·
    /// <see cref="Stage2NorthboundSquad"/>).</para>
    ///
    /// <para><b>앞 세 자리의 값과 순서를 고치지 않는다.</b> 씬에 이미 서 있는 추격형 36기가
    /// 그 좌표에 있고, 이름(<c>Enemy_01</c>~)이 자리 번호에서 나오므로 순서를 흔들면
    /// 36기가 전부 옮겨 앉은 diff 가 난다. 늘릴 때는 뒤에 붙인다.</para>
    /// </summary>
    public static readonly Vector2[] SpawnPattern =
    {
        // ---- 원래의 세 자리 (추격형 무리) ----
        new(-0.26f, -0.20f),
        new(0.26f, -0.08f),
        new(0.02f, 0.27f),

        // ---- 늘린 세 자리 (사격형·돌진형) ----
        // 앞 셋보다 <b>구역 가장자리 쪽</b>이다. 사격형은 어차피 스스로 사거리(7m)까지
        // 걸어 나오지만 첫 교전이 무리 뒤에서 시작되는 편이 읽기 쉽고, 돌진형은 직선
        // 9m 를 달리므로 가장자리에서 출발할 때 무리를 뚫고 나오지 않는다.
        new(0.14f, -0.28f),
        new(0.20f, 0.16f),
        new(-0.14f, 0.08f),
    };

    /// <summary>
    /// 진입 구역 전용 자리 — <see cref="Zone.Pattern"/> 의 설명이 이유다. 세 배열의 공통
    /// 조건: 그 스테이지 <c>PlayerStart</c> 에서 <see cref="PlayerStartClearance"/> 이상,
    /// 엄폐물에서 1.6m·경계벽에서 2.0m 이상, 자리 사이 2.6m 이상, 구역 중심에서 7.56m 이내
    /// (<see cref="MinZoneSeparation"/> 이 전제하는 구역 반경 9m 안).
    ///
    /// <para>순서는 <b>시작점에서 가까운 자리부터</b>다 — 편성의 뒷자리(사격형·돌진형)가
    /// 자연히 무리 뒤에 서므로, 플레이어는 근접형을 먼저 만나고 돌진형은 직선 9m 를
    /// 달릴 자리를 얻는다.</para>
    /// </summary>
    /// <remarks>
    /// 야영지는 <b>드레싱 프롭까지 피해야</b> 했다. 서쪽이 시작점에서 가장 먼 쪽이지만
    /// 거기에 천막(<c>SM_Shelter</c>)이 서 있어서, 처음 고른 자리에서는 적 둘이 천막 안에
    /// 들어가 버렸다(실측 0.00m). 프롭은 콜라이더가 없어 검증기·NavMesh 는 통과하므로
    /// <b>눈으로만 드러나는 문제</b>다 — 그래서 자리는 씬의 실제 프롭 형상을 재서 골랐다
    /// (프롭 여유 2.0m 이상). 야영지 북쪽, 다리 목을 지키는 자리다.
    ///
    /// <para><b>깔때기가 생기면서 자리를 목 앞으로 올렸다</b>(<c>CampBay</c> 참조). 예전
    /// 자리(z −22.1 ~ −25.5, 축에서 ±2.34m)는 야영지가 폭 30m 통짜이던 때 <b>넓은 마당
    /// 한가운데</b>였고, 그래서 무리가 "어디로 가라"를 아무것도 말하지 않았다. 지금은
    /// <b>셋 다 다리 목(z −21, 폭 9m) 바로 앞</b>이라 <b>무리가 서 있는 자리가 곧 문의
    /// 표지</b>다 — 스테이지 1 의 나머지 두 구역이 병목 출구에 서는 것
    /// (<see cref="Stage1YardSpawns"/>)과 같은 수법을 진입 구역에도 쓴 것이다.</para>
    ///
    /// <para><b>무리가 야영지를 떠나 다리 목 위로 올라갔다.</b> 시작점이 다리 목
    /// (<c>z −21</c>)에서 8m 인 <c>(0, −29)</c> 로 오면서, 목 앞을 지키던 예전 자리
    /// (<c>z −21.8 ~ −23.5</c>)가 전부 <see cref="PlayerStartClearance"/>(10m) 안으로
    /// 들어왔기 때문이다. 목 <b>남쪽</b>에서 10m 를 벌 방법은 없다 — 목이 8m 앞이므로
    /// 그 사이의 어떤 자리도 10m 가 안 된다.</para>
    ///
    /// <para><b>그래서 목 북쪽, 다리 위로 옮겼다.</b> 셋 다 시작점에서 10.7 ~ 11.4m 라
    /// 규칙 ⑪ 을 지키고, 폭 9m 다리 위에 서므로 <b>일렬로 밀려 들어온다</b>는 이 맵의
    /// 의도(<see cref="Stage1YardSpawns"/> 의 병목 논리)가 오히려 더 선명해진다.
    /// 대가는 첫 전투가 야영지 안이 아니라 <b>다리 목</b>에서 벌어진다는 것이다.</para>
    /// </remarks>
    static readonly Vector2[] Stage1EntrySpawns =
    {
        new(-0.07692308f, 0.42857143f),   // (−2.0, −18.5) — 10.69m
        new(0.07692308f, 0.42857143f),    // ( 2.0, −18.5) — 10.69m
        new(0.00f, 0.49285714f),          // ( 0.0, −17.6) — 11.40m
    };

    /// <summary>
    /// 스테이지 1 의 나머지 두 구역 — <b>병목 바로 뒤에 뭉쳐 선다.</b>
    ///
    /// <para>공유 자리를 쓰면 이 두 구역만 유독 흩어져 보였다. 자리가 <b>구역 크기에 대한
    /// 비율</b>이라 30×14 · 24×14 처럼 넓적한 구역에서는 좌우로 각각 15.7m · 12.6m 까지
    /// 벌어지는데, 어그로 반경이 8m 이므로 <b>한 무리인데 따로 걸린다</b> — 가까운 하나만
    /// 달려오고 나머지는 서 있다. 한 변 3m 짜리 삼각형으로 묶으면 보기에도 무리이고
    /// 어그로도 함께 걸린다.</para>
    ///
    /// <para><b>자리는 동선의 병목이다.</b> 이 맵의 통로는 둘뿐이다 — 협곡을 건너는 다리
    /// (폭 9m)와 성문 문턱이 남긴 7m. 무리를 그 <b>출구 쪽 2~5m</b>에 세우면 지나가려면
    /// 반드시 상대해야 하고, 적이 다가올 때는 좁은 목으로 <b>일렬로</b> 밀려 들어온다 —
    /// 스테이지 1 요약이 말하는 "일렬 접근 → 지진 파동(스킬 3)"의 자리가 이렇게 생긴다.</para>
    /// </summary>
    /// <remarks>
    /// <b>뒤의 넷은 숲길 매복이다</b> — 앞 셋과 하는 일이 다르다. 앞 셋이 다리 목을 <b>막고
    /// 서서</b> 지나가려면 상대하게 만드는 무리라면, 뒤 넷은 <b>길 양옆 숲의 트인 자리에
    /// 숨어</b> 있다가 지나갈 때 나온다. 자리는 길 축(x=−1)에서 좌우로 <b>정확히 4m</b>씩,
    /// 트인 자리 두 칸의 한가운데(z 5.25 · 11.25)다 — 좌우가 축에 대해 완전 대칭이라
    /// 한쪽에서만 나오는 일이 없다.
    ///
    /// <para>월드 (−5.00, 5.25) · (3.00, 5.25) · (−5.00, 11.25) · (3.00, 11.25).
    /// <b>4m 는 트인 자리의 반폭(5.5)에서 규칙 ③ 여유(1.2)를 뺀 값 안이다</b> — 그보다
    /// 밖에 세우면 그 적이 숲 담 안에 갇힌다. 덤으로 길 <b>반대쪽 가장자리</b>(3.5m 건너)를
    /// 걷는 플레이어에게서도 7.5m 라 어그로(8m) 안이므로, 길 어디로 지나가도
    /// <b>양쪽이 함께</b> 걸린다.</para>
    ///
    /// <para><b>구역 중심에서 최대 12.3m 라 다른 자리들이 지키는 "구역 반경 9m" 관례를
    /// 넘고, 그 대가가 실제로 있다.</b> 도달 가능 영역을 0.25m 격자로 훑으면(경계 폴리곤에서
    /// 엄폐물을 빼고 시작점에서 flood fill) <b>43.9m²</b> 에서 뒤 매복 한 쌍과
    /// <c>Zone3_GateField</c> 를 <b>동시에</b> 어그로 반경 8m 안에 넣을 수 있다 — 가장 가까운
    /// 적끼리 8.91m 이기 때문이다.</para>
    ///
    /// <para>그래도 두는 이유: 그 겹치는 자리가 <b>트인 자리 2 의 북쪽 끝</b>, 즉 매복을 이미
    /// 만난 뒤 성문으로 밀고 올라가는 구간이다. 개정 3 이 지키려던 "어느 무리와 언제 싸울지를
    /// 플레이어가 정한다"는 여기서도 성립한다 — 물러서면 안 걸리고, <b>더 갈지 말지가 곧 그
    /// 선택</b>이다. 구역 중심끼리는 24.08m 로 <see cref="MinZoneSeparation"/> 을 지킨다.</para>
    ///
    /// <para>런타임은 구역 반경을 쓰지 않는다 — 구역은 생성 시 이름 묶음일 뿐이고 적은
    /// 절대 좌표에 선다.</para>
    /// </remarks>
    static readonly Vector2[] Stage1YardSpawns =
    {
        // 다리 목(x −4.5~4.5)에서 북쪽 2~5m. 월드 (−1.50,−5.32) · (1.50,−5.32) · (0,−2.38)
        new(-0.05f, -0.38f),
        new(0.05f, -0.38f),
        new(0.00f, -0.17f),

        // ---- 숲길 매복 (트인 자리 두 칸 × 좌우) ----
        new(-0.16666667f, 0.375f),
        new(0.1f, 0.375f),
        new(-0.16666667f, 0.80357143f),
        new(0.1f, 0.80357143f),
    };

    static readonly Vector2[] Stage1GateFieldSpawns =
    {
        // 문턱이 열어 둔 7m(x −4.5~2.5, z=17)에서 북쪽 3~5m, 포탈(−6,29)로 가는 선 위.
        // 월드 (−2.48,19.80) · (0.40,19.80) · (−1.04,22.46)
        new(-0.02f, -0.30f),
        new(0.10f, -0.30f),
        new(0.04f, -0.11f),
    };

    /// <summary>
    /// 스테이지 2 의 무리 — <b>넷 다 자기 자리를 갖는다.</b> 공유
    /// <see cref="SpawnPattern"/> 을 쓰지 않는 이유는 이 맵이 <b>동선을 강제하는 맵</b>이기
    /// 때문이다: 무리가 지나는 다리(마당)의 <b>단면을 어그로로 덮어야</b> 지나치면서 안
    /// 만나는 일이 없는데, 공유 자리는 구역 크기의 비율이라 16×16 구역에서 좌우로 9m 까지
    /// 벌어져 <b>한 무리인데 따로 걸린다</b>(스테이지 1 의 <see cref="Stage1YardSpawns"/> 가
    /// 같은 이유로 자기 자리를 갖는다).
    ///
    /// <para>대신 <b>4×5m 안에 뭉친다.</b> 뭉치면 어그로 8m 의 합집합이 폭 20m 를 덮어
    /// 다리 폭(17.5m · 띠 14m)을 통째로 가리고, 무리가 <b>함께</b> 걸린다.</para>
    ///
    /// <para><b>진행 방향에 따라 두 벌이다.</b> 뒷자리(사격형)가 언제나 <b>플레이어 반대쪽</b>
    /// 에 서야 근접형을 먼저 만나고 사격형이 무리 뒤에서 쏘는 그림이 되는데, 북상하는
    /// 다리와 동진하는 띠는 그 "반대쪽"이 서로 90° 다르다.</para>
    /// </summary>
    static readonly Vector2[] Stage2NorthboundSquad =
    {
        new(-0.125f, -0.09375f),    // (−2, −1.5) 남쪽 면 — 먼저 만난다
        new(0.125f, -0.09375f),     // ( 2, −1.5)
        new(0f, 0.03125f),          // ( 0,  0.5)
        new(0f, 0.21875f),          // ( 0,  3.5) — 사격형, 무리 뒤
    };

    /// <summary>
    /// ① 성문 마당 전용. <see cref="Stage2NorthboundSquad"/> 를 <b>북으로 3m</b> 민 것이다.
    ///
    /// <para>시작점이 성문 축 위로 올라오면서(<c>PlayerStart</c> 주석) 앞줄이 어그로 8m 안에
    /// 들어와 규칙 ⑪(시작점에서 최소 10m)을 어겼다 — 가장 가까운 자리가 7.5m 였다.</para>
    ///
    /// <para><b>구역 중심이 아니라 자리를 민다.</b> 중심을 북으로 옮기면 ② 와의 이격이
    /// 무너진다 — 24.2m 에 여유가 0.2m 뿐이라 1m 만 올려도 23.4m 로 규칙 ① 밖이다. 자리만
    /// 옮기면 이격은 중심 기준이라 그대로다. 검증 경고가 권하는 방법이기도 하다.</para>
    ///
    /// <para>앞줄이 시작점 북쪽 10.5m 에 서고, 사격형은 z −12.5 로 구역 상자(z −27~−11)
    /// 안에 남는다. 앞 3자리 순서는 그대로다(규칙상 고정).</para>
    /// </summary>
    static readonly Vector2[] Stage2GateYardSquad =
    {
        new(-0.125f, 0.09375f),     // (−2,  1.5) 남쪽 면 — 먼저 만난다
        new(0.125f, 0.09375f),      // ( 2,  1.5)
        new(0f, 0.21875f),          // ( 0,  3.5)
        new(0f, 0.40625f),          // ( 0,  6.5) — 사격형, 무리 뒤
    };

    /// <summary>동진하는 다리용. <see cref="Stage2NorthboundSquad"/> 를 90° 돌린 것이다.</summary>
    static readonly Vector2[] Stage2EastboundSquad =
    {
        new(-0.09375f, -0.125f),    // (−1.5, −2) 서쪽 면 — 먼저 만난다
        new(-0.09375f, 0.125f),     // (−1.5,  2)
        new(0.03125f, 0f),          // ( 0.5,  0)
        new(0.21875f, 0f),          // ( 3.5,  0) — 사격형
        new(0.21875f, 0.15625f),    // ( 3.5, 2.5) — 사격형 (다섯 자리를 쓰는 구역만)
    };

    /// <summary>
    /// 스테이지 3 의 배치 자리 — <b>여섯 구역이 모두 자기 방의 출구 앞에 선다.</b>
    /// 아래 여섯 배열이 공유하는 근거를 여기 한 번만 적는다.
    ///
    /// <para><b>왜 출구인가.</b> 이 맵의 포탈은 전멸 전까지 잠겨 있고
    /// (<c>TempStageTrigger.startsLocked</c> 를 <c>PlacedEnemyManager</c> 의 전멸 판정이
    /// 연다), 어그로는 <b>적마다 따로</b> 걸린다 — <c>EnemyController.UpdateIdle</c> 이 제
    /// 거리만 보고, <c>Aggroed</c> 를 듣는 것은 발성뿐이라 <b>전파가 없다.</b> 그래서 인식되지
    /// 못한 적이 <b>한 기라도</b> 남으면 포탈을 밟아도 아무 일이 없고, 플레이어는 지나온 방을
    /// 되짚어 그 한 기를 찾아다녀야 한다. 방마다 무리를 놓아 두는 것만으로는 그 일이 막히지
    /// 않는다 — 방이 18×18m 인데 어그로가 8m 다.</para>
    ///
    /// <para><b>기준은 "출구 단면을 덮는가"다.</b> 방을 나가려면 반드시 통로를 지나므로,
    /// 적의 어그로 원이 그 통로의 <b>지날 수 있는 폭 전부</b>를 덮으면 <b>어떤 경로로
    /// 나가든</b> 그 적이 걸린다. 실제로 쓴 반경은 8m 가 아니라 <b>7.4m</b> 다 — 배치 좌표가
    /// NavMesh 면으로 스냅되며 최대 1m 밀리므로(<c>NavMeshEnemyMover.Warp</c>) 0.6m 를 뺐다.
    /// ⑥ 은 출구가 통로가 아니라 <b>포탈 자신</b>이다(원형 아레나에는 문 말고 잘록한 데가
    /// 없다). 그래서 여섯 자리가 포탈 반경 안에 든다.</para>
    ///
    /// <para><b>측정(2026-08-07).</b> 경계 폴리곤에서 엄폐물 100장과 벽을 뺀 도달 영역을
    /// 0.25m 격자로 훑어, <b>적 한 기의 8m 원을 막고</b> 시작점에서 포탈까지 길이 남는지
    /// 세었다. 옮기기 전에는 <b>28기 중 15기</b>가 그렇게 우회 가능했고(⑥ 은 여섯 전부),
    /// 곧장 포탈로 가는 최단 경로(133m)만 타면 <b>7기</b>가 어그로 밖이었다 — ① 3기 ③ 1기
    /// ⑤ 2기, 최악 13.04m. 옮긴 뒤는 <b>0기</b>다.</para>
    ///
    /// <para><b>순서는 입구에서 가까운 자리부터</b>다 — 그래야 앞 세 자리(추격형, 규약상
    /// 고정)가 플레이어 쪽에 서고 사격형·돌진형이 출구 쪽 뒷줄이 된다.
    /// <see cref="Stage1EntrySpawns"/> 가 같은 순서 규약을 쓴다.</para>
    ///
    /// <para><b>고칠 때 함께 지킬 것</b> — 자리는 ① 방 안(문턱에서 1.5m 안쪽) ② 엄폐물
    /// 1.2m · 경계벽 2.0m 여유 ③ 자리 사이 2.9m 이상 ④ <see cref="PlayerStartClearance"/>
    /// 를 모두 통과한다. 한 자리만 옮겨도 그 적이 우회 가능해질 수 있고, 그것은
    /// <b>눈으로도 검증기로도 보이지 않는다</b> — 위의 격자 계산을 다시 돌려야 안다.</para>
    /// </summary>
    /// <remarks>
    /// 문지기 홀(①) 전용. <b>대가를 하나 치렀다</b> — 예전에는 무리가 방 <b>북쪽</b>에 서서,
    /// 성문으로 들어와 북을 보는 플레이어의 정면에 한 덩어리로 들어왔다. 출구가 <b>서벽</b>
    /// 이라 그 연출이 화면 왼쪽으로 옮겨 간다. 피할 방법이 없다: 방이 20×24m 인데 서문 앞
    /// 7.4m 와 <see cref="PlayerStartClearance"/> 10m 가 함께 남기는 자리가 x 23.5~28 ·
    /// z −18~−12 뿐이고, 시작점(31, −25)에서 보면 그쪽이 왼쪽이다.
    /// </remarks>
    static readonly Vector2[] Stage3EntrySpawns =
    {
        // 서문(x 22, z −20~−14) 기준 최원 거리 · 시작점 거리
        new(-0.531250f, -0.093750f),   // (23.50, −17.50) — 문 2.75m · 시작점 10.6m
        new(-0.250000f, 0.078125f),    // (28.00, −14.75) — 문 7.24m · 시작점 10.7m
        new(-0.437500f, 0.062500f),    // (25.00, −15.00) — 문 4.84m · 시작점 11.7m
        new(-0.453125f, 0.250000f),    // (24.75, −12.00) — 문 7.34m · 시작점 14.4m · 돌진형
    };

    /// <summary>② 대회랑 — 동에서 서로 지나는 방이라 서문(x −3, z −20~−14) 앞에 선다.</summary>
    static readonly Vector2[] Stage3CloisterSpawns =
    {
        new(-0.140625f, -0.062500f),   // ( 3.75, −18.00) — 문 7.31m
        new(-0.218750f, 0.187500f),    // ( 2.50, −14.00) — 문 7.30m
        new(-0.296875f, -0.265625f),   // ( 1.25, −21.25) — 문 7.39m
        new(-0.406250f, -0.031250f),   // (−0.50, −17.50) — 문 3.40m · 사격형
    };

    /// <summary>③ 모서리 방 — 여기서 동선이 북으로 꺾인다. 북문(z −8, x −21~−15) 앞.</summary>
    static readonly Vector2[] Stage3CornerSpawns =
    {
        new(0.234375f, 0.265625f),     // (−14.25, −12.75) — 문 7.31m
        new(-0.031250f, 0.125000f),    // (−18.50, −15.00) — 문 7.37m
        new(0.015625f, 0.468750f),     // (−17.75,  −9.50) — 문 2.54m
        new(-0.250000f, 0.328125f),    // (−22.00, −11.75) — 문 6.91m · 돌진형
    };

    /// <summary>④ 석관실 — 남에서 북으로 곧게 지난다. 북문(z 16, x −21~−15) 앞.</summary>
    static readonly Vector2[] Stage3TombSpawns =
    {
        new(-0.125000f, 0.171875f),    // (−20.00,  9.75) — 문 7.31m
        new(0.125000f, 0.187500f),     // (−16.00, 10.00) — 문 7.10m
        new(-0.296875f, 0.375000f),    // (−22.75, 13.00) — 문 7.20m
        new(0.296875f, 0.375000f),     // (−13.25, 13.00) — 문 7.20m · 사격형
        new(-0.015625f, 0.468750f),    // (−18.25, 14.50) — 문 2.54m · 돌진형
    };

    /// <summary>
    /// ⑤ 예배당 — 서문(x −27, z 28~34) 앞. <b>여기가 가장 빡빡하다</b> — 문 좌우 밑동을
    /// 닫는 잔해 둘(<c>Cover_ChapelRuinWS·WN</c>)이 문 앞 x −27~−24 를 위아래로 먹어,
    /// 남는 것이 x −25.5~−20 의 좁은 목이다.
    /// </summary>
    static readonly Vector2[] Stage3ChapelSpawns =
    {
        new(-0.234375f, -0.203125f),   // (−21.75, 27.75) — 문 7.28m
        new(-0.125000f, 0.000000f),    // (−20.00, 31.00) — 문 7.23m
        new(-0.421875f, -0.109375f),   // (−24.75, 29.25) — 문 4.20m
        new(-0.406250f, 0.093750f),    // (−24.50, 32.50) — 문 4.14m · 사격형
        new(-0.296875f, 0.265625f),    // (−22.75, 35.25) — 문 7.39m · 돌진형
    };

    /// <summary>
    /// ⑥ 보스 홀 — 출구가 <b>포탈 자신</b>(−60, 31)이라 여섯이 그 앞을 지킨다. 거리는
    /// 포탈까지다. 원형 아레나에는 통로 같은 잘록한 데가 없어 <b>목적지를 에워싸는 것</b>이
    /// 유일한 방법이다. 성문 앞 ±20°는 띠가 비어 있어(<see cref="BossHallGateHalfAngle"/>)
    /// 여섯이 다 들어간다.
    /// </summary>
    static readonly Vector2[] Stage3BossHallSpawns =
    {
        new(-0.468750f, 0.203125f),    // (−53.50, 34.25) — 포탈 7.27m
        new(-0.468750f, -0.203125f),   // (−53.50, 27.75) — 포탈 7.27m
        new(-0.546875f, 0.000000f),    // (−54.75, 31.00) — 포탈 5.25m
        new(-0.703125f, 0.234375f),    // (−57.25, 34.75) — 포탈 4.65m · 돌진형
        new(-0.734375f, -0.218750f),   // (−57.75, 27.50) — 포탈 4.16m · 돌진형
        new(-0.765625f, 0.015625f),    // (−58.25, 31.25) — 포탈 1.77m · 사격형
    };

    /// <summary>
    /// 배치 지점이 <c>PlayerStart</c> 에서 떨어져 있어야 하는 최소 거리.
    ///
    /// <para><c>EnemyDefinition.aggroRange</c> 가 8m 이므로 그보다 멀어야 <b>도착하는
    /// 순간에는 아무도 쫓아오지 않는다.</b> 2m 를 더 두는 이유는 두 가지다 — 배치 좌표가
    /// NavMesh 면으로 스냅되며 최대 1m 밀릴 수 있고(<c>NavMeshEnemyMover.Warp</c>),
    /// 구역 전환 직후 카메라가 자리를 잡는 동안 플레이어가 조금 미끄러진다.</para>
    /// </summary>
    public const float PlayerStartClearance = 10f;

    /// <summary>구역 안 <paramref name="index"/> 번째 배치 지점의 로컬 좌표.</summary>
    public static Vector3 SpawnPosition(Zone zone, int index)
    {
        Vector2 offset = zone.Pattern[index];
        return new Vector3(
            zone.Center.x + offset.x * zone.Size.x,
            zone.Height,
            zone.Center.y + offset.y * zone.Size.y);
    }

    /// <summary>
    /// 단을 오르내리는 경사로. <b>지금은 어느 맵도 쓰지 않는다</b> —
    /// <see cref="Platform"/> 과 같은 이유로 타입만 남겨 두었다.
    /// </summary>
    public readonly struct Ramp
    {
        public Ramp(string name, Vector3 low, Vector3 high, float width = 5f)
        {
            Name = name;
            Low = low;
            High = high;
            Width = width;
        }

        public string Name { get; }
        public Vector3 Low { get; }
        public Vector3 High { get; }
        public float Width { get; }
    }

    public sealed class Layout
    {
        public int Index;
        public string Title;

        /// <summary>Terrain 이 덮는 범위(맵 경계보다 약간 넓게).</summary>
        public Vector2 TerrainMin;
        public Vector2 TerrainMax;

        public Wall[] Walls;
        public Zone[] Zones;
        public Platform[] Platforms;
        public Cover[] Covers;
        public Ramp[] Ramps;

        /// <summary>
        /// 구역 사이 이동 경로. 지면이 Terrain 이던 동안에는 이 선분을 따라 흙길 splat 을
        /// 칠했지만, 지면이 mesh 가 되면서 <b>그리는 쪽은 사라졌다.</b> 값은 설계 데이터로
        /// 남겨 둔다 — 어느 구역이 어느 구역과 이어지는지가 레벨 디자인의 전제다.
        /// </summary>
        public (int From, int To)[] Paths;

        public Vector3 PlayerStart;
        public float PlayerStartYaw;
        public Vector3 Portal;

        /// <summary>
        /// 포탈이 바라보는 방향(도). 포탈 겉모습이 <b>세로로 선 원반</b>이라 이 각이
        /// 어긋나면 모서리만 보여 사라진다. 기본값 315° 는 고정 쿼터뷰 카메라
        /// (<see cref="WebGLTestPlayerController"/> 의 <c>cameraOffset (8.1, 16.4, −8.1)</c>)을
        /// 정면으로 보는 각이다 — 카메라가 고정이라 그 각도 하나로 정해진다.
        ///
        /// <para><b>상수가 아니라 데이터인 이유</b>: 씬에서 포탈을 돌린 손편집을
        /// <see cref="BattleStageSceneDiff"/> 가 되돌려 적을 자리가 있어야 한다.
        /// 되돌릴 자리가 없으면 그 손편집은 백포트할 수 없어 조용히 사라진다.</para>
        /// </summary>
        public float PortalYaw;

        /// <summary>
        /// 밟으면 게임 오버로 가는 위험 지대. <b>없는 구역은 <c>null</c></b> — 게임 오버
        /// 화면을 걸어서 확인하려고 둔 임시 오브젝트라 한 구역이면 충분하다.
        ///
        /// <para>좌표가 <see cref="BattleStageGreyboxSetup"/> 안 리터럴이 아니라 여기
        /// 있는 이유는 <see cref="PortalYaw"/> 와 같다 — 감시·백포트 대상이 되려면
        /// 데이터에 자리가 있어야 한다.</para>
        /// </summary>
        public Vector3? Hazard;

        /// <summary>
        /// 이 구역에서 전리품을 들고 있는 적의 수(§7-1 — 3 / 3 / 4). 필드에 미리
        /// 깔아 두던 <c>Loot[]</c> 좌표를 <b>대체한다</b> — §5-2 의 사전 배정은 원래
        /// "몬스터가 죽으며 떨군다"이고, 필드 배치는 적이 없던 동안의 임시였다.
        /// 어느 적이 드는지는 <see cref="PlacedEnemyManager"/> 가 스테이지 시작 시
        /// 무작위로 뽑으므로 여기서는 개수만 정한다.
        /// </summary>
        public int LootDropCount;

        /// <summary>
        /// 전투 중 발견할 수 있는 고정 체력 물약 위치. 증강 전리품과 달리 숫자만 정하지
        /// 않고 진행 동선의 회복 지점이라는 의미가 있으므로 좌표를 설계 데이터로 둔다.
        /// </summary>
        public Vector3[] HealthPotionPickups = System.Array.Empty<Vector3>();

        /// <summary>
        /// 이 스테이지에서 체력 물약을 확정 드롭할 적의 평탄화된 배치 순번.
        /// -1이면 지정 적 드롭이 없다.
        /// </summary>
        public int PotionCarrierIndex = -1;

        /// <summary>
        /// 이 맵에 배치되는 적의 총 수 — 구역마다 <see cref="Zone.Squad"/> 길이만큼이다.
        /// <b>구역 수의 배수가 아니다</b>(옛 계산이 그랬다) — 구역별로 편성이 다르다.
        /// </summary>
        public int EnemyCount
        {
            get
            {
                int total = 0;
                foreach (Zone zone in Zones)
                    total += zone.Squad.Length;

                return total;
            }
        }

        /// <summary>
        /// 이 구역 지면의 재질 이름 — <c>Grass</c>·<c>BrownMud</c>·<c>RockyPath</c>·
        /// <c>Cobblestone</c>. <c>BattleStageGreyboxSetup.GroundSurfaceFor</c> 가 텍스처와
        /// 밝기로 옮긴다 — 거기 없는 이름을 쓰면 던진다.
        /// (Terrain 시절 terrain layer 이름이었고, 값은 그대로 이어받았다.)
        /// </summary>
        public string BaseLayer;

        /// <summary>
        /// 이 구역의 <b>낮은 담이 얼마나 성했는가</b>. 0 이면 반듯하게 서 있고, 1 이면
        /// 무너져 내려 조각이 빠지고 남은 것도 기울어 있다.
        ///
        /// <para><b>왜 데이터인가.</b> <c>AddLowWall</c> 은 세 구역이 전부 쓰는 한 함수인데,
        /// 담이 성했는지는 <b>구역마다 다른 사실</b>이다 — 스테이지 2 는 함락된 안뜰이고
        /// 스테이지 3 은 아직 적이 지키고 선 성 내부다. 함수 안에서 <c>Index == 2</c> 를
        /// 보게 하면 그 사실이 로직에 숨는다(데이터와 로직을 나눈 이유 그대로).</para>
        ///
        /// <para><b>막는 일은 그대로 <c>Cover</c> 박스가 한다.</b> 조각이 빠진 자리에는
        /// 무너진 돌이 쌓이므로 "뚫린 구멍"이 아니라 "무너져 막힌 자리"로 읽힌다 —
        /// 스테이지 1 이 문턱 목책을 쓰러뜨리고도 게임플레이를 그대로 둔 것과 같은 수법
        /// (<c>Gate_ThresholdWreck</c>).</para>
        /// </summary>
        public float WallRuin;

        /// <summary>
        /// <b>지붕 아래인가.</b> 참이면 이 구역은 실내로 다뤄지고 세 가지가 달라진다 —
        /// ① 지면을 사각 평면이 아니라 <b>경계 폴리곤 모양</b>으로만 깐다
        /// (<c>BattleStageGreyboxSetup.BuildGround</c>), ② 벽 바깥면·윗면에 빛을 받지 않는
        /// 껍질을 씌운다(<c>BuildWallShell</c>), ③ 규칙 ⑩(지면이 카메라 시야를 덮는가)에서
        /// 빠진다.
        ///
        /// <para><b>왜 이렇게까지 하나.</b> 실내는 <b>벽 밖이 보이지 않아야</b> 실내다.
        /// 그런데 이 씬의 등불은 전부 <c>shadows = None</c> 이라(point light 그림자는 하나당
        /// shadow map 6장이라 켤 수가 없다 — <c>BattleStageDressing.ConfigureLights</c>)
        /// <b>벽을 그대로 통과해</b> 바깥 지면과 벽 바깥면을 밝힌다. 실측 2026-08-04:
        /// 태양을 layer 로 빼고 ambient 를 0 으로 만들어도 벽 밖이 환했고, 지면 렌더러를
        /// 끄자 비로소 검어졌다. 빛을 막을 수 없으니 <b>빛이 닿을 표면을 없앤다</b>가 이
        /// 플래그의 뜻이다.</para>
        ///
        /// <para>ambient 는 이 문제와 거의 무관했다(0 으로 해도 화면이 그대로였다). 대신
        /// 환경 반사가 <c>Default-Skybox</c> 로 켜져 있어 광원이 하나도 없는 표면까지
        /// 밝은 회색으로 들어올리고 있었다 — 그쪽은 <c>ApplyAtmosphere</c> 가 끈다.</para>
        /// </summary>
        public bool Indoor;

        public Vector2 TerrainSize => TerrainMax - TerrainMin;
    }

    /// <summary>
    /// 실내 지면을 경계 폴리곤 밖으로 얼마나 더 내미는가. <b>벽 밑동을 덮는 데 필요한
    /// 최소치</b>로 잡은 값이다.
    ///
    /// <para><b>넉넉히 잡으면 안 된다.</b> 이 값이 곧 "등불빛을 받을 수 있는 벽 밖 바닥의
    /// 폭"이다. 넓히면 실내가 다시 새기 시작한다. 반대로 좁히면 <see cref="WallShellOutset"/>
    /// 도 같이 좁혀야 한다 — 바깥면 판은 이 띠의 <b>가장자리 안쪽</b>에 서서 띠를 가린다.</para>
    /// </summary>
    public const float IndoorFloorOutset = 1f;

    /// <summary>
    /// 껍질 <b>바깥면 판</b>이 경계선에서 바깥으로 서는 거리. 벽 몸통 밖에 서되
    /// <see cref="IndoorFloorOutset"/> 의 바닥 띠는 가려야 하므로 그 안쪽에 붙인다.
    ///
    /// <para><b>벽 두께에 맞춘 값이 아니다.</b> 2026-08-09 실측 성벽 프롭 몸통은
    /// 폴리곤선 기준 <b>안쪽 0.29m · 바깥 0.29m(두께 0.58m) · 높이 4.05m</b> 다
    /// (2026-08-04 기록의 0.86/0.88 은 지금 벽과 맞지 않는다). 그래서 이 판은 벽면에서
    /// 0.66m 떨어져 서지만, 벽 <b>바깥</b>이라 방에서는 보이지 않는다.</para>
    /// </summary>
    public const float WallShellOutset = 0.95f;

    /// <summary>
    /// 껍질 윗판이 경계선 <b>안쪽</b>으로 뻗는 깊이. <b>벽 몸통 안쪽 면(실측 0.29m)보다
    /// 얕아야 한다</b> — 넘으면 벽 꼭대기에 검은 처마가 걸려 방에서 그대로 보인다.
    ///
    /// <para>예전에는 윗판이 경계선을 가운데 둔 폭 2m(= 안쪽 1.0m)라 <b>0.71m 가 방 안으로
    /// 튀어나와 있었다</b>(2026-08-09 실측, 55변 중 44변). 벽이 1.74m 두께이던 시절 값이
    /// 벽만 얇아진 뒤로 남아 있던 것이다.</para>
    ///
    /// <para>남는 0.04m 의 벽 윗면 안쪽 띠는 <b>덮지 않는 것이 맞다</b> — 그쪽은 방 안이라
    /// 등불을 받아야 한다.</para>
    /// </summary>
    public const float WallShellCapInset = 0.25f;

    /// <summary>
    /// 껍질 윗판이 경계선 <b>바깥</b>으로 뻗는 깊이. 벽 윗면부터
    /// <see cref="WallShellOutset"/> 의 바깥면 판까지 이어 덮어, 그 사이 틈으로 비스듬한
    /// 카메라가 벽 밖 바닥을 보지 못하게 한다. 예전 폭 2m 의 바깥쪽 절반과 같은 값이다.
    /// </summary>
    public const float WallShellCapReach = 1f;

    /// <summary>
    /// 껍질 옆판이 서는 높이. 성벽 프롭 꼭대기(실측 4.05m) 바로 위에서 끝나야
    /// <b>윗판과 맞물려 틈이 남지 않는다</b> — 틈이 있으면 비스듬한 카메라가 그 사이로
    /// 등불 받은 벽 윗면을 본다.
    /// </summary>
    public const float WallShellHeight = 4.06f;

    /// <summary>껍질 판의 두께. 얇을수록 좋지만 너무 얇으면 비스듬한 각도에서 새 보인다.</summary>
    public const float WallShellThickness = 0.1f;

    /// <summary>
    /// 껍질을 변 양 끝으로 늘리는 <b>최대치</b>. 모서리에서 이웃 껍질과 만나 <b>틈이 남지
    /// 않게</b> 하는 몫이고, 겹쳐도 검정끼리라 해가 없다.
    ///
    /// <para><b>끝마다 이만큼 늘어나지는 않는다.</b> 늘린 끝이 방 안으로 들어가면 그것이 곧
    /// 높이 4.06m 짜리 검은 기둥이 된다 — 2026-08-09 실측에서 55변 중 28변이 0.31m 씩
    /// 방 안에 서 있었다. 그래서 <c>BuildWallShell</c> 이 끝마다 <b>방에 안 들어가는
    /// 만큼으로 깎는다</b>(안 들어가는 끝은 이 값 그대로).</para>
    /// </summary>
    public const float WallShellCornerOverlap = 0.6f;

    // ---- 스테이지 1 — 성 바깥 진입로 ----------------------------------------

    /// <summary>
    /// <b>선형이라 길을 잃지 않는다 = 튜토리얼.</b> 구역 3개가 남→북 일렬이고 사이를 돌다리
    /// 목과 성문 문턱이 잇는다. 적이 길목에서 일렬로 오므로 지진 파동(스킬 3)의 자리가
    /// 자연히 생긴다.
    ///
    /// <para>북쪽 끝은 <b>닫힌 성문</b>이다 — <c>SM_Gate</c> 가 9.2m 라 통과용으로 쓰면
    /// 9.8m 이내를 가리지만, 맵 끝에 두고 지나가지 않으면 배경 실루엣으로만 작동한다.</para>
    ///
    /// <para><b>성문 앞은 단이 아니라 문턱이다.</b> 예전에는 2.5m 단을 경사로로 올라가며
    /// "성에 다다랐다"를 만들었는데, 평면이 된 지금은 <b>폭</b>이 그 일을 한다 — 좌우 담이
    /// <c>z=17</c> 을 막고 가운데 7m 만 열려 있다. 넓은 마당에서 좁은 문으로 빨려 들어가는
    /// 압축이 곧 진입 연출이고, 열린 폭이 옛 경사로의 폭(7m)과 같아 동선도 그대로다.</para>
    /// </summary>
    static Layout BuildStage1()
    {
        const float ravineFrom = -21f;   // 다리가 걸치는 구간
        const float ravineTo = -7f;
        const float bridgeHalfWidth = 4.5f;

        // ---- 야영지 깔때기 — <b>첫 화면이 다리 목을 가리키게 한다</b> ----------
        //
        // <b>여기가 플레이어가 이 게임에서 처음 보는 화면이고, 거기서 길을 잃고 있었다.</b>
        // 예전 야영지는 폭 30m 통짜였고 덤불이 좌우에 <b>서로 다른 크기로</b> 세 덩이
        // 붙어 있었다(<c>Cover_CampStoreWest</c> 7m · <c>East_0</c> 5.75m · <c>East_1</c> 5m).
        // 시작점이 <c>(6, −32)</c> 였으므로 화면에 들어오는 지면
        // (<see cref="CameraGroundReach"/> — 서·북 16.5m / 동·남 12.2m)은 <c>x −10.5 ~ 18.2</c>
        // 인데, <b>서쪽 덤불선(x −8)이 그 왼쪽 끝에 겨우 걸치고 서쪽 절반은 화면 밖</b>이었다.
        // 오른쪽만 막히고 왼쪽은 열린 바닥이면 그것은 깔때기가 아니라 <b>벽 하나</b>다 —
        // 어디로 가야 하는지를 알려면 실제로 걸어 다녀 봐야 했다(플레이 확인 2026-08-05).
        //
        // 지금은 <b>다리 목과 같은 축(x=0)에 대해 좌우 대칭인 네 칸</b>이다. 열린 폭이
        // <b>18 → 15 → 12 → 9m</b> 로 죄어들고 <b>마지막 칸이 다리 목 폭 그대로</b>라
        // (아래에서 <see cref="bridgeHalfWidth"/> 를 그대로 읽는다) 야영지가 다리로
        // 끊김 없이 이어진다.
        //
        // ---- <b>칸 경계는 야영지 길이가 아니라 화면이 정한다</b> ----
        //
        // 처음에는 네 칸을 야영지 전체 길이(15m)에 고르게 폈다(경계 −36/−30/−26/−23,
        // 반폭 10/8/6.5/4.5). 세워 놓고 보니 <b>시작 화면이 여전히 빈터였다</b>(실측
        // 2026-08-05 렌더) — 이유는 하나다: <b>진행 방향으로 화면에 들어오는 것은 10m 뿐</b>인데
        // (아래 PlayerStart 주석의 실측), 좁아지는 구간이 대부분 그 너머라 화면 안에서는
        // 20 → 16m 로 <b>한 단계</b>밖에 안 죄었다. 20m 짜리 완만한 깔때기는 길이 아니라 빈터다.
        //
        // 그래서 <b>좁아지는 구간을 앞으로 당겼다.</b> 지금 경계로는 시작점에서 보이는
        // z −22 까지에 <b>15 → 12 → 9m 세 단계가 전부</b> 들어온다. 첫 칸(z −36~−33)은
        // 시작점 뒤라 화면에 거의 안 나오므로 넓어도 값을 치르지 않는다.
        //
        // <b>이 대비를 실제로 그리는 것은 엄폐물이 아니라 드레싱이다</b> —
        // <c>BattleStageDressingLayouts</c> 의 <c>AddUndergrowth</c> 가 이 칸들의 <b>열린 폭
        // 안쪽에는 수풀을 깔지 않는다.</b> 그래야 좌우는 수풀, 가운데는 맨 흙이 되어
        // 밟아 다져진 길이 보인다. 여기 반폭을 고치면 그 회랑도 따라 움직인다.
        //
        // <b>새 어휘가 아니다.</b> 마당 어귀(<c>YardMouth</c> 22→18→13)와 무너진 방어선
        // (<c>BreachBay</c>)이 쓰던 "좌우를 부호 하나로 갈라 대칭을 데이터에서 보장한다"를
        // 그대로 야영지까지 앞당긴 것이라, 맵 전체가 <b>같은 리듬으로 한 번 더</b> 죈다.
        //
        // 칸 경계와 반폭만 적는다 — <b>폭·중심·크기는 전부 여기서 유도</b>하므로 한 줄을
        // 고치면 좌우가 함께 움직이고, 손으로 맞춘 두 벌이 어긋날 자리가 없다.
        const float campOuterHalf = 15f;   // 야영지 경계벽 x (Wall_00 · 01 · 15)
        float[] campBandZ = { -36f, -33f, -29f, -25f, ravineFrom };
        float[] campBandHalf = { 9f, 7.5f, 6f, bridgeHalfWidth };

        Cover CampBay(string side, int band, float sign) => new Cover(
            $"Cover_CampBay{side}_{band}",
            new Vector2(
                sign * (campBandHalf[band] + campOuterHalf) * 0.5f,
                (campBandZ[band] + campBandZ[band + 1]) * 0.5f),
            new Vector2(
                campOuterHalf - campBandHalf[band],
                campBandZ[band + 1] - campBandZ[band]),
            0f,
            CoverKind.Thicket);

        // 성문 문턱이 서는 z. 좌우 담이 여기서 마당을 끊는다.
        const float gateThresholdZ = 17f;

        // 문턱 담이 <b>실제로 차지하는 깊이</b> — 목책 프리팹(<c>SM_WallWoodB</c>)의 두께
        // 그대로다. 콜라이더가 이보다 얇으면 플레이어가 통나무 안으로 들어가고, 두꺼우면
        // 보이지 않는 벽에 막힌다. 프리팹을 바꾸면 이 값이 따라오게 상수에서 유도한다.
        const float gateThresholdDepth = PalisadeInnerHalf + PalisadeOuterHalf;

        // 마당(폭 34m)에서 성문 앞(폭 28m)으로 좁아지는 구간. 좌우가 여기서 대각으로
        // 3m 씩 죈다. 문턱(z=17)이 이 구간 안에 있어 <b>좁아지는 도중에 문을 지나게</b> 된다.
        const float yardNarrowFromZ = 10f;
        const float yardNarrowToZ = 20f;

        // 문턱이 서는 z 에서의 좌우 경계 x. 대각선 위의 점이라 손으로 적지 않고 보간한다 —
        // 위 두 상수를 고치면 문턱 담 길이가 따라온다.
        float narrowT = (gateThresholdZ - yardNarrowFromZ) / (yardNarrowToZ - yardNarrowFromZ);
        float thresholdEastX = Mathf.Lerp(16f, 13f, narrowT);
        float thresholdWestX = Mathf.Lerp(-18f, -15f, narrowT);

        // ---- 무너진 방어선 — 마당에서 성문까지 -----------------------------------
        //
        // <b>여기는 숲길이었다.</b> 같은 자리를 덤불이 죄고 그 위에 참나무가 서 있었고,
        // 실제로 이 맵에서 가장 잘 나온 화면이었다(실측 — 개편 전 숲길 렌더). 그런데
        // <b>이야기가 맞지 않았다</b>: 성이 점령당해 폐허가 된 맵인데 성문 바로 앞 24m 가
        // 손 타지 않은 숲이면, 싸움은 성벽 안에서만 있었던 것이 된다.
        //
        // 그래서 <b>숲을 남으로 내리고 이 구간을 전장으로 바꿨다.</b> 숲이 하던 일
        // (시작 화면의 성 바깥 연출)은 야영지가 맡고(<c>Cover_CampBay*</c> 의 Thicket 과
        // <c>CampBackdrop*</c>), 여기서는 <b>같은 박스를 잔해가 덮는다</b>.
        //
        // <b>좌표는 한 글자도 바뀌지 않았다.</b> 죄는 리듬(22 → 18 → 13 → 7m)도, 매복 넷이
        // 숨는 트인 자리 두 칸도, 문턱으로 빨려 드는 압축도 그대로다 — 바뀐 것은
        // <see cref="CoverKind"/> 하나뿐이라 <see cref="Stage1YardSpawns"/> 와 검증 규칙
        // ③·⑧ 이 손댈 것 없이 통과한다. 매복은 이제 숲이 아니라 <b>무너진 방어선의 틈</b>에
        // 숨는다.
        //
        // <b>축은 x = −1 이다.</b> 이 맵의 대칭축이 거기다 — 경계 폴리곤(−18~16 · −15~13),
        // 북벽(−15~13), 성문 문턱이 열어 둔 7m(−4.5~2.5) 가 전부 그 선을 가운데 둔다.
        // 그래서 아래 수는 <b>전부 축에서의 거리</b>로 적고, 좌우는 부호만 바꿔 만든다 —
        // 대칭을 지키려고 두 벌을 손으로 맞추는 것이 아니라 <b>애초에 한 벌만 적는다.</b>
        const float pathAxisX = -1f;

        // 좁은 길의 반폭 — <b>성문 문턱이 열어 둔 7m 과 같다.</b> 숲길과 문의 폭이 같아
        // 길이 문으로 그대로 이어지고, 문턱이 새 병목을 만들지 않는다.
        const float pathHalfWidth = 3.5f;

        // 트인 자리(매복)의 반폭. 좁은 길보다 2m 넓어 "무너진 선이 벌어졌다"가 읽히는 폭이다.
        //
        // <b>이 값은 숲이었을 때 나무 키가 정했다.</b> 7.0 이면 동쪽 숲이 x=11 까지 덤불로
        // 주저앉았고 5.5 로 줄이자 같은 자리에 나무가 섰다 — 트인 자리 1.5m 가 나무 한 줄
        // 값이었다. 지금은 그 자리에 나무가 없으므로 <b>넓힐 수는 있게 됐지만 넓히지 않는다</b>:
        // 매복 넷의 자리(<see cref="Stage1YardSpawns"/>)가 축에서 정확히 4m 인 것이 이 반폭에서
        // 나온 값이라(5.5 − 규칙 ③ 여유 1.2), 넓히면 그 근거가 흔들린다.
        const float gladeHalfWidth = 5.5f;

        // 잔해 띠가 바깥으로 닿는 곳. 경계 폴리곤(±16~18)을 <b>넘겨서</b> 닫는다 — 넘긴 부분은
        // 경계벽·능선 몸통 안이라 보이지 않고, 대신 띠 옆으로 새어 나갈 틈이 남지 않는다.
        const float forestOuterHalf = 17.5f;

        // z 리듬 — <b>같은 길이로 다섯 칸.</b> 좁음·트임·좁음·트임·좁음이라 양 끝이 좁고
        // 매복 두 자리가 그 사이에 고르게 놓인다. 남쪽 끝은 마당(구역 2 의 전투 자리 z≈−5)을
        // 비워 두고, 북쪽 끝(0.75 + 5×3 = 15.75)은 <b>성문 문턱 담의 남쪽 면에 정확히 닿는다.</b>
        const float forestFromZ = 0.75f;
        const float forestBay = 3f;

        // 잔해 띠 한 자락. 안쪽 반폭과 부호만 주면 좌우 대칭인 짝이 나온다.
        //
        // <b>z 구간을 밖에서 받는다</b> — 띠가 두 리듬으로 쓰이기 때문이다. 길은 같은 길이
        // 다섯 칸이고(<see cref="BreachBay"/>), 마당 어귀는 <b>폭이 줄어드는</b> 세 칸이다
        // (<c>YardMouth</c>). 한 함수가 둘을 다 만들어야 좌우 대칭이 한 곳에서만 보장된다.
        Cover BreachSpan(string name, float innerHalf, float sign, float fromZ, float toZ) =>
            new Cover(
                name,
                new Vector2(
                    pathAxisX + sign * (innerHalf + forestOuterHalf) * 0.5f,
                    (fromZ + toZ) * 0.5f),
                new Vector2(forestOuterHalf - innerHalf, toZ - fromZ),
                0f,
                CoverKind.Rubble);

        // <b>이름을 Forest 에서 Breach 로 바꿨다.</b> 씬 오브젝트 이름이 바뀌어 diff 가 크게
        // 나지만, 이 컨테이너는 생성이 소유하므로(CLAUDE.md §생성이 소유하는 것) 안전하고,
        // <b>이름이 거짓말을 하는 쪽이 훨씬 비싸다</b> — 다음에 이 파일을 여는 사람이
        // <c>Cover_ForestWest_2</c> 를 보고 숲을 찾으러 간다.
        Cover BreachBay(string side, int bay, float innerHalf, float sign) => BreachSpan(
            $"Cover_Breach{side}_{bay}", innerHalf, sign,
            forestFromZ + bay * forestBay, forestFromZ + (bay + 1) * forestBay);

        // ---- 마당 어귀 — 무너진 선이 마당을 감싸며 죈다 --------------------------
        //
        // <b>다리에서 나온 마당의 좌우가 비어 있었다.</b> 폭이 34m 인데 무리는 한가운데
        // (z −5.3~−2.4)에 서고 플레이어는 그대로 북쪽 길로 들어가므로, 옆구리 194m² 는
        // 감시탑 두 기 말고 아무것도 없는 맨바닥이었다 — 갈 이유도 싸울 이유도 없다.
        //
        // 그래서 <b>띠를 남쪽으로 세 칸 연장한다.</b> 반폭이 11 → 9 → 6.5 로 줄고 그
        // 다음이 첫 칸(3.5)이라 폭이 <b>22 → 18 → 13 → 7m</b> 로 네 번 죄어든다.
        // 여기가 <b>협곡의 뚫린 방어선과 성문 앞 폐허를 잇는 이음매</b>다 — 다리를 건너자마자
        // 같은 잔해가 좌우에서 다시 시작되므로, 협곡에서 본 것이 여기서 끝난 것이 아니라
        // <b>성문까지 이어진다</b>가 읽힌다.
        //
        // <b>칸 경계를 손으로 적지 않는다.</b> 남쪽 끝은 협곡 북쪽 가장자리이고 북쪽 끝은
        // 길이 시작하는 z 라, 둘 중 하나를 옮기면 어귀가 따라온다.
        //
        // 감시탑 두 기(<c>Yard_WatchTower*</c>, z≈−3.4)는 이제 <b>잔해 선 안쪽 2m</b> 에
        // 선다. 옮기지 않은 이유는 그게 오히려 맞아서다 — 숲 어귀의 문설주였던 것이 이제
        // <b>무너진 방어선 뒤에 남은 망루</b>가 되고, 10.95m 라 1.2m 짜리 잔해에 가려지지 않는다.
        float[] yardMouthEdges = { ravineTo, -4.5f, -2f, forestFromZ };

        Cover YardMouth(string side, int step, float innerHalf, float sign) => BreachSpan(
            $"Cover_YardMouth{side}_{step}", innerHalf, sign,
            yardMouthEdges[step], yardMouthEdges[step + 1]);

        // ---- 성문 앞 — 무너진 것이 쌓여서 막는다 --------------------------------
        //
        // 성문 앞마당은 372m² 인데 상자 더미 하나뿐이었다. <b>담을 세우지 않는다</b> —
        // 성문 앞에 담이 하나 서 있을 이유가 없고, 이 맵에서 막는 것은 언제나 <b>그 자리에
        // 있을 물건</b>이 해 왔다(야영지의 수레·장작, 길의 잔해). 저벽을 한 줄 그으면
        // 막히기는 하지만 <b>왜 거기 있는지를 설명할 수 없는 물건</b>이 하나 생긴다.
        //
        // 대신 좌우에 <b>뭉툭한 <c>Cover</c> 를 열 칸씩</b> 이어 놓고
        // <see cref="CoverKind.Rubble"/> 로 덮는다.
        //
        // ---- <b>물자 띠였다가 잔해 띠가 됐다</b> ----
        //
        // 예전에는 종류를 적지 않아 <see cref="CoverKind.Auto"/> 가 뭉툭함을 보고
        // <c>AddCoverPile</c> 로 보냈고, 스무 칸이 전부 궤짝·통·자루로 채워졌다. 그런데
        // 이 맵은 <b>성이 점령당한 뒤</b>이고 여기 서 있는 것은 수비대가 아니라 적이다 —
        // 그런 자리에 <b>줄 맞춰 쌓인 멀쩡한 보급품</b>이 있으면 성문 앞이
        // <b>잘 굴러가는 창고</b>로 읽힌다(실측 — 개편 전 성문 앞 렌더).
        //
        // <b>좌표와 칸 수는 한 글자도 안 바뀌었다.</b> 아래 두께·칸 수의 근거는 물자 시절에
        // 렌더를 보고 잡은 것인데, 잔해도 <b>같은 일</b>(막는 선을 눈에 보이게)을 하므로
        // 그대로 유효하다. 다만 채우는 함수가 <c>AddCoverPile</c>(넓이 비례·상한 8)에서
        // <c>AddRubble</c>(막는 선 + 앞 띠)로 바뀌어 한 칸이 3개에서 5개가 된다 —
        // 띠가 그만큼 촘촘해진다.
        //
        // ---- 두께·칸 수의 근거(물자 시절에 잡은 값, 그대로 유효) ----
        //
        // 처음에는 두께 3m · 네 칸이었는데, 세워 놓고 보니 <b>막히는 선이 아니라 바닥에
        // 흩어진 잡동사니</b>였다(렌더 확인). 이유가 둘이다: ① <c>AddCoverPile</c> 은 넓이에
        // 비례해 개수를 잡되 상한이 8 이라 한 칸(3×3.3m)에 셋뿐이었고 — 1m 당 0.9개 —
        // ② 그 셋을 <c>Size − 1</c> 만큼 흩으므로 두꺼운 띠일수록 <b>깊이 방향으로도 벌어져</b>
        // 줄로 안 보인다.
        //
        // 그래서 <b>얇게 만들고 잘게 썬다.</b> 두께 2.4m · 열 칸이면 한 칸이 2.4×1.33m 라
        // 조각이 <b>폭 방향 한 줄</b>로 서고, 그 줄이 1.33m 마다 반복된다.
        // 막는 일은 어차피 박스가 하므로 두께를 줄여도 잃는 것이 없고, 얇아진 만큼 띠 뒤의
        // 마당이 넓어져 큰 소품(천막·수레)을 놓을 자리가 생긴다.
        //
        // 두께의 하한은 <b>길쭉함</b>이 정한다 — 2.5배를 넘으면 종류를 안 적었을 때
        // <c>AddInteriorBlockers</c> 가 <c>AddLowWall</c> 로 보내 돌기둥 담이 된다.
        // 지금은 종류를 명시하므로 그 갈림 자체가 없지만, 값(1.80 배)은 어느 쪽이든 여유가 있다.
        //
        // <b>동쪽 띠의 안쪽 면이 x=3 인 것은 문턱에서 온다</b> — 문턱 목책이 열어 둔 7m 의
        // 동쪽 끝이 x=2.5 이므로, 그 선을 그대로 북쪽으로 이으면 <b>문에서 나온 폭이 그대로
        // 차선</b>이 된다. 서쪽 띠의 안쪽 면(−10.7)은 성문(<c>SM_Gate</c>, x −10.6~−1.4)의
        // 서쪽 끝에 닿아 문설주에서 끊긴다 — 띠와 문 사이에 틈이 남으면 그리로 새어 들어간다.
        //
        // 남쪽 끝이 문턱 담의 <b>북쪽 면</b>이고 북쪽 끝이 북벽이라 띠 뒤가 통째로 닫힌다.
        const float gateStoreFromZ = gateThresholdZ + gateThresholdDepth * 0.5f;
        const float gateStoreToZ = 33f;
        const int gateStoreBays = 10;
        const float gateStoreDepth = 2.4f;
        const float gateStoreBay = (gateStoreToZ - gateStoreFromZ) / gateStoreBays;

        // 이름을 <c>GateStore</c> 에서 <c>GateWreck</c> 으로 바꿨다 — <c>Cover_Breach*</c> 와
        // 같은 이유로, 이름이 "물자 창고"라고 말하면 다음에 이 파일을 여는 사람이 틀린 그림을
        // 갖는다.
        Cover GateWreck(string side, int bay, float innerX, float outward) => new Cover(
            $"Cover_GateWreck{side}_{bay}",
            new Vector2(
                innerX + outward * gateStoreDepth * 0.5f,
                gateStoreFromZ + (bay + 0.5f) * gateStoreBay),
            new Vector2(gateStoreDepth, gateStoreBay),
            0f,
            CoverKind.Rubble);

        return new Layout
        {
            Index = 1,
            Title = "성 바깥 진입로",

            // 카메라 쪽(남·동) 변은 드레싱이 3.29m 밀려 서므로 그 바깥에 여유가 필요하다.
            // 예전 값(남 5m · 동 6m)으로는 밑동이 지면을 벗어나 허공에 떴다. 지금 그 변들은
            // 성벽(3.29 + 두께 4.18 = 7.47m)이 아니라 능선(3.29 + 반폭 2.60 = 5.89m)이라
            // 요건이 오히려 줄었고, 남은 여유는 능선 뒤 배경이 된다.
            //
            // 능선 자체는 −24 · 24 면 들어간다(카메라 반대쪽 변의 능선은 이격이 0 이라
            // 바위를 반폭 2.60m 밀어야 하고, 그러면 바깥 면이 서쪽 마당에서 −23.21m 가 된다).
            // 검증 규칙 ⑨-b 가 이 계산을 기계로 지킨다 — 종류를 바꿀 때 손으로 다시 세지 않는다.
            //
            // <b>좌우로 넓힌 것은 꺾여 나가는 성벽 때문이다</b>
            // (<see cref="WallReturnLength"/>). 끊긴 성벽을 이어 보이게 하려고 Wall_06 ·
            // Wall_10 의 끝에서 직각으로 10m 씩 내보내는데, 그 팔의 바깥 면이 동쪽 29.9m ·
            // 서쪽 −27.6m 까지 간다. 밑동이 지면을 벗어나면 <b>허공에 뜬 성벽</b>이 되므로
            // 지면이 거기까지 있어야 한다 — <c>AddWallReturn</c> 이 이 관계를 기계로 확인한다
            // (규칙 ⑨-b 는 경계 변만 보므로 거기서는 안 걸린다. 예전에 같은 직선으로 18m
            // 뻗었을 때 30.6m 로 넘쳐 거기서 잡혔다).
            //
            // <b>넓어진 띠가 화면에 빈 땅으로 남지는 않는다.</b> 카메라가 남동에서 북서를
            // 보므로 성벽의 <b>안쪽 면</b>이 보이고, 그 바깥의 지면은 성벽과 능선이 가린다.
            // 플레이어가 갈 수 있는 범위는 경계 박스가 정하므로 바뀌지 않는다.
            //
            // ---- 지금 값을 정하는 것은 드레싱이 아니라 <b>카메라</b>다 ----
            //
            // 위의 계산은 전부 "밑동이 지면을 벗어나지 않는가"였고, 그 요건은 5~15m 면
            // 충분했다. 그런데 그렇게 정한 지면은 <b>플레이 중 가장자리가 화면 안에 들어온다</b> —
            // 카메라가 남동 위에서 내려다보므로 플레이어보다 서·북 앞의 지면까지 프레임에
            // 있는데(<see cref="CameraGroundReach"/>), 여유가 13~15m 뿐이었다.
            // 실측: 경계선을 79곳 훑어 62곳에서 지면 밖이 보였고 최악은 화면의 23.65% 였다.
            //
            // 그래서 지금 값은 <b>경계 폴리곤 bbox + 카메라 도달 범위 + 여유</b>다.
            // x[−18, 16] · z[−36, 33] 에 당시 도달 범위(서·북 38.20 / 동·남 14.05)를 더하고
            // <see cref="TerrainReachSlack"/> 만큼 더 둔 뒤 정수로 맞췄다. 규칙 ⑩ 이 지킨다.
            //
            // <b>카메라를 세운 뒤로는 크게 남는다</b> — 지금 도달 범위는 서·북 16.5 / 동·남
            // 12.2m 뿐이라 이 지면은 필요한 것보다 훨씬 넓다. 규칙은 여유롭게 통과하지만
            // 그만큼 <b>화면 밖 클러터 프롭을 깔고 있다</b>. 줄이려면 경계·구역까지 같이
            // 움직여야 하므로 카메라 작업과 분리해 두었다.
            //
            // <b>넓어진 띠가 화면에 빈 땅으로 남지는 않는다</b> — 카메라가 남동에서 북서를
            // 보므로 성벽의 안쪽 면이 보이고 그 바깥의 지면은 성벽과 능선이 가린다. 플레이어가
            // 갈 수 있는 범위는 경계 박스가 정하므로 바뀌지 않는다.
            //
            // <b>텍스처가 늘어나 흐려지지 않는다</b> — tiling 이 <c>TerrainSize / BigCoverMeters</c>
            // 라 월드 반복 주기(40m)가 크기와 무관하다. 지면을 62×82 → 92×127 로 키우고 같은
            // 카메라 5곳을 렌더해 고주파 에너지를 재 봤을 때 −1.1% ~ +7.6% 로 변화가 없었다.
            TerrainMin = new Vector2(-59f, -53f),
            TerrainMax = new Vector2(33f, 74f),

            // Terrain 이던 동안 이 값은 <b>길 밑에 깔린 바탕</b>이었고, 실제로 화면을 채운
            // 것은 그 위에 칠한 흙길과 자갈 얼룩이었다. 지면이 mesh 가 되며 재질이 한 장으로
            // 줄었으므로, 바탕이 아니라 <b>실제로 보이던 쪽</b>인 흙을 고른다 —
            // Grass(밝기 0.283)를 그대로 쓰면 성 바깥이 디테일 없는 검은 바닥이 된다.
            BaseLayer = "BrownMud",

            // 경계는 사각형이 아니라 다리 목에서 9m 로 좁아지는 폴리곤이다.
            // 시계 반대 방향으로 돌며, 바깥 법선이 카메라 쪽(+X/−Z)이면 자동으로 숨는다.
            //
            // <b>마당에서 성문 앞으로 좁아지는 자리는 대각선이다.</b> 예전에는 z=16 에서
            // 직각으로 3m 씩 꺾였는데, 3m 는 SM_CastleWall 한 장(14.2m)의 5분의 1이라
            // 성벽을 세우면 돌 무늬가 찌그러지고 안 세우면 <b>민짜 greybox 상자 두 개가
            // 그대로 노출</b>됐다(실측 — Wall_06 · Wall_10). 대각으로 바꾸면 두 변이 각각
            // 10.4m · 13.3m 라 성벽이 온전히 서고, 마당 34m → 성문 앞 26m 의 깔때기도
            // 그대로 남는다. 스테이지 2 가 네 모서리를 대각으로 자른 것과 같은 어휘다.
            //
            // ---- 종류 배치 — <b>z 의 띠로 정한다. 변마다 고르지 않는다</b> ----
            //
            // 예전에는 16 변 중 10 변이 성벽이었고, 그래서 "성 바깥 진입로"라는 제목과 달리
            // <b>사방이 성벽인 닫힌 석조 마당</b>으로 읽혔다(시작 지점에서 성벽 상판이 화면
            // 좌하단을 통째로 채웠다 — 실측).
            //
            // 그걸 고치면서 <b>변마다 종류를 골랐다가 더 나빠졌다.</b> 남·동은 능선, 서쪽
            // 야영지는 목책, 서쪽 마당은 성벽이 되어 <b>같은 z 에서 좌우가 다른 종류</b>가
            // 됐고, 종류가 바뀌는 지점도 좌우가 서로 달랐다. 그래서 어디를 봐도 벽이
            // "뚝 끊긴" 것으로 보였다 — 이 맵은 남에서 북으로 가는 통로이므로 플레이어는
            // <b>좌우를 한 쌍으로</b> 본다.
            //
            // 지금은 <b>z 의 띠</b>가 종류를 정한다. 띠 안에서는 좌우가 반드시 같고,
            // 종류가 바뀌는 z 는 좌우가 하나뿐이며 그 자리에 뜻이 있다:
            //
            //   z −41 ~ −21  성 밖 숲 · 야영지     → 숲     (Wall_00 남 · 01 동 · 15 서)
            //   z −21 ~  −7  협곡                 → 난간   (Wall_02~04 동 · 12~14 서)
            //   z  −7 ~  10  성 밖 마당           → 능선   (Wall_05 동 · 11 서)
            //   z  10 ~  33  성 — 깔때기·성문      → 성벽   (Wall_06·07 동 · 08 북 · 09·10 서)
            //
            // <b>야영지 띠가 능선에서 숲으로 바뀐 이유</b>는 그 변들의 주석에 있다 —
            // 요약하면 시작 화면이 "숲"이 아니라 "바위"로 읽혔다. 협곡·마당이 능선인 것은
            // 그대로다: 거기는 낭떠러지와 그 어깨라 <b>실제로 암반</b>이고, 숲은 그 너머
            // 배경 줄(<c>Backdrop</c>)이 맡는다.
            //
            // <b>성 밖에서 성으로 넘어가는 곳은 z=10 한 군데뿐</b>이고, 그 자리가 마당에서
            // 성문 앞으로 좁아지기 시작하는 목이다. "좁아지는 데서 성이 시작된다"가 곧
            // 진입 연출이므로 어휘가 바뀌는 이유가 화면에 있다. 협곡의 난간은 성 밖 안에서
            // <b>지형이 낭떠러지인 구간</b>이라 갈리는 것이고, 좌우가 같은 z 에서 갈린다.
            //
            // 어휘가 맞닿는 자리(능선↔난간 4곳 · 능선↔성벽 2곳)는 <c>AddPerimeter</c> 가
            // 이음매로 인식해 <b>양쪽에서 마감을 넣는다</b> — 성벽 쪽은 종단 기둥,
            // 능선 쪽은 이웃으로 넘어가며 잦아드는 덩이. 없으면 벽이 허공에서 잘려 보인다.
            //
            // 이렇게 자유롭게 배치할 수 있는 것은 <see cref="CragOffset"/> 이 성벽과 같은
            // 이격을 쓰기 때문이다 — 이격이 종류와 무관하므로 어느 변의 종류를 바꿔도
            // 오프셋 폴리곤이 그대로 남는다. 그 이유는 그 함수의 주석에 있다.
            Walls = new[]
            {
                // ---- 야영지 세 변 — <b>숲이다.</b> 여기가 플레이어의 첫 화면이다 ----
                //
                // 예전에는 능선(<see cref="WallKind.Crag"/>)이었다. 성벽을 걷어내면서
                // "성 밖 들판"을 말할 어휘로 고른 것인데, 빌드로 서서 보니
                // <b>5.50m 짜리 바위가 시작 지점 사방을 두르고</b> 있었다 — 화면이
                // "숲에 있다"가 아니라 <b>"엄청 큰 바위로 둘러싸였다"</b>였다(플레이 확인).
                // 바닥에 수풀을 89개 깔아도 <b>둘레가 바위면 그곳은 채석장</b>이다.
                //
                // 이 열거형의 규칙(§이 변 바깥이 무엇인가)이 답을 이미 갖고 있었다 —
                // 야영지 바깥은 성 외곽 <b>숲</b>이므로 둘레도 숲이어야 한다.
                //
                // <b>남쪽 변이 특히 그렇다.</b> 카메라가 남동 위 고정이라 시작 지점에서
                // 화면 왼쪽 3분의 1을 이 변이 채우는데(카메라에서 10.9m — 실측), 그 뒤에는
                // 아무것도 놓을 수 없다. 카메라가 이 변보다 남쪽이라 <b>뒤가 곧 카메라 뒤</b>다.
                // 그러니 이 변 <b>자체</b>가 숲이 되는 것 말고는 방법이 없었다.
                //
                // 이격은 성벽과 같으므로(<see cref="PerimeterOffset"/>) 경계 폴리곤은
                // 한 점도 안 움직인다.
                new Wall(new Vector2(-15f, -36f), new Vector2(15f, -36f),
                    WallHeight, WallKind.Woods),
                // 동쪽 야영지 구간 — 서쪽(Wall_15)과 <b>같은 종류여야 한다</b>.
                new Wall(new Vector2(15f, -36f), new Vector2(15f, ravineFrom),
                    WallHeight, WallKind.Woods),

                // ---- 협곡 구간 — 여기는 성벽이 아니라 난간이다 ----
                // 다리 목으로 좁아지는 어깨. 아래가 낭떠러지라는 설정이라 벽이 아니라
                // 가장자리 표시다. 성벽(5.85m)을 세우면 다리 위 플레이어를 덮기도 한다.
                new Wall(new Vector2(15f, ravineFrom), new Vector2(bridgeHalfWidth, ravineFrom),
                    WallHeight, WallKind.Railing),
                // 다리 난간(동) — 1.2m 라 6.4m 밖이면 못 가린다. 양쪽 다 그린다.
                new Wall(new Vector2(bridgeHalfWidth, ravineFrom), new Vector2(bridgeHalfWidth, ravineTo),
                    1.2f, WallKind.Railing),
                // 협곡 북쪽 가장자리(동)
                new Wall(new Vector2(bridgeHalfWidth, ravineTo), new Vector2(16f, ravineTo),
                    WallHeight, WallKind.Railing),

                // ---- 동쪽 마당 — 능선. 여기까지가 성 밖이다 ----
                new Wall(new Vector2(16f, ravineTo), new Vector2(16f, yardNarrowFromZ),
                    WallHeight, WallKind.Crag),

                // ---- z=10 부터 성벽 — 좁아지는 깔때기가 곧 성문 앞이다 ----
                // <b>어휘가 바뀌는 유일한 z 이고, 좌우가 같은 z 에서 바뀐다</b>
                // (동 Wall_06 · 서 Wall_10 이 둘 다 여기서 시작한다).
                new Wall(new Vector2(16f, yardNarrowFromZ), new Vector2(13f, yardNarrowToZ)),
                new Wall(new Vector2(13f, yardNarrowToZ), new Vector2(13f, 33f)),

                // 북쪽 — 성문·성벽이 서는 자리
                new Wall(new Vector2(13f, 33f), new Vector2(-15f, 33f)),

                // ---- 서쪽 성벽 — 성문 앞에서 깔때기까지 (동쪽과 대칭) ----
                new Wall(new Vector2(-15f, 33f), new Vector2(-15f, yardNarrowToZ)),
                new Wall(new Vector2(-15f, yardNarrowToZ), new Vector2(-18f, yardNarrowFromZ)),

                // ---- 서쪽 마당 — 능선. 동쪽(Wall_05)과 같은 z 띠다 ----
                new Wall(new Vector2(-18f, yardNarrowFromZ), new Vector2(-18f, ravineTo),
                    WallHeight, WallKind.Crag),

                // ---- 협곡 구간(서) ----
                new Wall(new Vector2(-18f, ravineTo), new Vector2(-bridgeHalfWidth, ravineTo),
                    WallHeight, WallKind.Railing),
                new Wall(new Vector2(-bridgeHalfWidth, ravineTo), new Vector2(-bridgeHalfWidth, ravineFrom),
                    1.2f, WallKind.Railing),
                new Wall(new Vector2(-bridgeHalfWidth, ravineFrom), new Vector2(-15f, ravineFrom),
                    WallHeight, WallKind.Railing),

                // 서쪽 야영지 구간 — 동쪽(Wall_01)과 같은 z 띠라 <b>같은 숲</b>이다.
                //
                // 여기에 목책(<see cref="WallKind.Palisade"/>)을 세워 봤다 — 야영지가 우리
                // 진영이므로 둘레도 우리가 세운 것이라는 뜻은 맞았고 목책 자체도 잘 보였지만,
                // <b>동쪽이 능선이라 좌우가 갈렸다.</b> 대칭으로 만들려면 동쪽(카메라 쪽)에도
                // 세워야 하는데 4.75m 는 규칙 ⑨-c 에 걸려 5.21m 를 밀어야 하고, 그러면 서쪽
                // 목책은 2.65m 인 채라 <b>좌우가 서로 다른 거리에</b> 서면서 동쪽에는 5m 짜리
                // 빈 띠가 생긴다. 어휘를 하나 더 얹는 값보다 좌우가 갈리는 손해가 크다 —
                // 진영이라는 말은 목책 대신 감시탑과 천막·짐수레가 한다.
                //
                // <b>지금 숲인 것이 그 문제까지 함께 푼다.</b> 숲은 카메라 쪽·반대쪽 어느
                // 변에나 설 수 있고(<see cref="WoodsScaleAt"/> 가 줄마다 키를 유도한다)
                // 이격이 성벽과 같아 좌우가 같은 거리에 선다.
                new Wall(new Vector2(-15f, ravineFrom), new Vector2(-15f, -36f),
                    WallHeight, WallKind.Woods),
            },

            // 편성을 적지 않으므로 세 구역 모두 <see cref="ChaserTrio"/> 다 —
            // §7-1 이 스테이지 1 을 "추격형만"으로 못 박았기 때문이다. 여기서 종류가 늘면
            // 튜토리얼이 신규 요소 등장 순서(추격형 → 사격형 → 돌진형)를 앞질러 버린다.
            //
            // <b>세 구역 모두 자기 자리를 갖는다.</b> 야영지는 시작점이 그 안에 있어서
            // (규칙 ⑪), 나머지 둘은 구역이 넓적해 공유 비율이 무리를 15m 까지 벌려서다.
            // 셋 다 동선의 목 — 야영지 북쪽(다리 진입) · 다리 출구 · 성문 문턱 뒤 — 을
            // 지키고 서 있고, 그래서 남에서 북으로 가는 길에 세 번 막힌다.
            Zones = new[]
            {
                // 중심이 다리 목을 물고 있다 — 배치 셋이 목 <b>북쪽</b>(다리 위)이라
                // 상자가 거기까지 닿아야 한다. Zone2 와 24.5m 라 규칙 ① 을 지킨다.
                new Zone("Zone1_Camp", new Vector2(0f, -24.5f), new Vector2(26f, 14f),
                    pattern: Stage1EntrySpawns),
                // 다리 목 3 + 숲길 매복 4. 매복이 이 구역에 붙는 이유는 <b>붙일 데가 여기뿐</b>
                // 이어서다 — 매복 자리(z 5.25·11.25)는 구역 2 와 3 사이의 길이고, 그 사이에
                // 구역을 새로 두면 MinZoneSeparation(24m) 이 어느 쪽과도 안 맞는다
                // (구역 2 와 3 의 중심 거리 자체가 24.08m 다).
                new Zone("Zone2_OuterYard", new Vector2(0f, 0f), new Vector2(30f, 14f),
                    squad: ChaserSeven, pattern: Stage1YardSpawns),
                new Zone("Zone3_GateField", new Vector2(-2f, 24f), new Vector2(24f, 14f),
                    pattern: Stage1GateFieldSpawns),
            },

            Platforms = System.Array.Empty<Platform>(),

            // 야영지의 짐더미와 <b>마당을 감싸며 죄는 숲.</b> 튜토리얼 구역이라 <b>동선 위는
            // 일부러 성기게</b> 둔다 — 첫 30초에 조작을 익혀야 하는데 장애물이 많으면 이동이
            // 답답해진다.
            //
            // <b>그 "성기게"가 동선 <i>밖</i>까지 성기라는 뜻은 아니었다.</b> 예전에는 마당
            // 좌우 194m² · 성문 앞 좌우 185m² · 야영지 구석 111m² 가 갈 이유도 싸울 이유도
            // 없는 맨바닥으로 남아 있었다(적 13기가 전부 동선 위에 서므로 그 땅에는 아무도
            // 없다). 지금은 세 곳 다 <b>막고 채운다</b> — 좁아지는 것은 동선 밖뿐이라
            // 무리 셋이 붙을 자리는 그대로다(야영지 339 · 마당 135 · 성문 앞 187m²).
            //
            // <b>마당의 낮은 돌담 셋(YardWest·YardEast·YardNorth)은 걷어냈다.</b> 이 맵은
            // 제목부터 성 <b>바깥</b> 진입로인데, 그 담들은 성벽과 같은 석재라 마당을
            // "성 안뜰"로 읽히게 하고 있었다(둘레를 능선·목책으로 바꾼 것과 같은 이유 —
            // <see cref="WallKind"/> 주석 참조). 같은 자리에서 같은 일(공간 분할)을
            // <b>숲</b>이 대신한다.
            Covers = new[]
            {
                // 진영이라는 말은 이 두 자리가 맡는다 — 그 위에 수레·장작·천막이 서 있고,
                // 숲에 둘러싸인 짐수레가 곧 <b>숲 속 야영지</b>다. 둘 다 <b>덤불선에 딱 붙여</b>
                // 두는 것이 중요하다: 사이에 1~2m 틈을 남기면 <b>어디로도 이어지지 않는
                // 슬롯</b>이 생겨 NavMesh 가 거기까지 깔린다.
                // 수레는 <b>첫 칸</b>(시작점 뒤), 장작은 <b>셋째 칸</b>(허리) 담 선에 붙인다 —
                // 칸 경계를 당기면서 둘 다 새 담 선에 걸쳤다.
                new Cover("Cover_CampWagon", new Vector2(-7f, -34.25f), new Vector2(4f, 2.5f)),
                new Cover("Cover_CampWood", new Vector2(4.75f, -27f), new Vector2(2.5f, 4f)),

                // ---- 야영지의 남는 구석 — <b>숲이 야영지를 다리 목으로 몬다</b> ----
                //
                // 예전에는 <b>구석을 메우는</b> 덩이 셋이었다(<c>Cover_CampStore*</c>). 뜻은
                // 맞았다 — 동선이 닿지 않는 땅을 없앤다. 그런데 셋의 크기가 제각각이라
                // <b>좌우가 대칭이 아니었고</b>, 그게 첫 화면에서 그대로 드러났다: 화면에
                // 들어오는 범위가 <c>x −10.5 ~ 18.2</c> 인데 서쪽 덤불선은 <c>x −8</c> 이라
                // <b>왼쪽 끝에 겨우 걸치고</b>, 동쪽은 <c>x 9.25</c> 부터 두껍게 막혀 있었다.
                // 한쪽만 보이는 벽은 깔때기로 읽히지 않는다.
                //
                // 지금은 <c>CampBay</c> 가 <b>축 하나·부호 하나</b>로 여덟 칸을 만든다 —
                // 죄는 리듬이 <b>20 → 16 → 13 → 9m</b> 이고 마지막이 다리 목 폭 그대로다.
                // 구석을 메우는 일은 그대로 하면서(오히려 더 많이 메운다) <b>메우는 모양이
                // 방향을 갖게</b> 된 것이 바뀐 전부다. 자세한 사정은 <c>CampBay</c> 위 주석.
                //
                // <b>종류는 그대로 <see cref="CoverKind.Thicket"/> 이다.</b> 이 맵은 제목부터
                // 성 <b>바깥</b>이고 플레이어가 처음 보는 화면이 여기다 — 좌우가 궤짝·통이면
                // 진영이 아니라 채석장으로 읽힌다(실측). 같은 박스를 <c>AddThicket</c> 이
                // 덤불·삭정이·풀로 덮고, 그 위에 <c>Tree_Camp*</c> 다섯 그루가 이미 서 있다.
                CampBay("West", 0, -1f), CampBay("East", 0, 1f),
                CampBay("West", 1, -1f), CampBay("East", 1, 1f),
                CampBay("West", 2, -1f), CampBay("East", 2, 1f),
                CampBay("West", 3, -1f), CampBay("East", 3, 1f),

                // ---- 마당 어귀 — 22 → 18 → 13m 로 죄어드는 숲 ----
                // 좌우가 부호 하나로 갈리므로 대칭이 데이터에서 보장된다(숲길과 같은 식).
                YardMouth("West", 0, 11f, -1f),
                YardMouth("East", 0, 11f, 1f),
                YardMouth("West", 1, 9f, -1f),
                YardMouth("East", 1, 9f, 1f),
                YardMouth("West", 2, 6.5f, -1f),
                YardMouth("East", 2, 6.5f, 1f),

                // ---- 무너진 방어선 — 좁음 · 트임 · 좁음 · 트임 · 좁음 ----
                // 좌우가 부호 하나로 갈리므로 대칭이 데이터에서 보장된다.
                BreachBay("West", 0, pathHalfWidth, -1f),
                BreachBay("East", 0, pathHalfWidth, 1f),
                BreachBay("West", 1, gladeHalfWidth, -1f),
                BreachBay("East", 1, gladeHalfWidth, 1f),
                BreachBay("West", 2, pathHalfWidth, -1f),
                BreachBay("East", 2, pathHalfWidth, 1f),
                BreachBay("West", 3, gladeHalfWidth, -1f),
                BreachBay("East", 3, gladeHalfWidth, 1f),
                BreachBay("West", 4, pathHalfWidth, -1f),
                BreachBay("East", 4, pathHalfWidth, 1f),

                // 성문 문턱 — 옛 단(2.5m)과 경사로를 대신한다. 그 z 에서의 경계
                // (좁아지는 대각선 위라 −15.9 ~ 13.9)를 좌우에서 막고 <b>x −4.5~2.5 의
                // 7m 만 연다.</b> 열린 자리가 옛 경사로가 지나던 축(x=−1)에 걸쳐 있어
                // 동선이 바뀌지 않는다. 폭은 경계에서 유도하므로 대각선을 고치면 따라온다.
                //
                // <b>돌기둥이 아니라 목책이다.</b> 여기는 성문 <b>앞</b>, 즉 아직 성
                // 바깥이다. 석재로 세우면 성벽과 같은 재질이 문 앞까지 내려와 어디부터가
                // 성인지가 흐려지는데, 그 경계를 세우는 것이 이 맵의 일이다.
                //
                // <b>엮은 가지(SM_WickerFence, 1.2m)에서 통나무 목책(SM_WallWoodB, 4.75m)으로
                // 올렸다.</b> 1.2m 짜리는 성문 바로 앞에서 <b>텃밭 울타리</b>로 보였다 —
                // 뒤에 5.85m 성벽이 서 있어서 낮은 것이 더 낮아 보인다. 목책은 성벽과 높이가
                // 비슷해(4.75 vs 5.85) 재질 대비가 그대로 <b>돌 ↔ 나무 = 성 ↔ 성 밖</b>으로
                // 읽히고, 그 대비가 이 문턱의 일이다. 값은 <see cref="CoverKind.Palisade"/> 의
                // 주석에 적은 가림(북쪽 5m 띠)이다.
                //
                // <b>깊이는 프리팹 실측에서 나온다.</b> 2.5m 로 두었더니 목책 메시(두께
                // 5.33m)가 박스 밖으로 1.4m 씩 삐져나와 <b>플레이어가 통나무 안으로 걸어
                // 들어갔다</b>(실측 — 성문 앞 (7, 19) 에서 캡슐이 통째로 버팀목에 묻혔다).
                // 위커(0.22m)일 때는 박스가 넉넉해서 안 드러나던 문제고, 두꺼운 프리팹으로
                // 바꾼 이상 <b>막는 넓이도 그 프리팹이 정해야</b> 한다.
                new Cover("Cover_GateThresholdWest",
                    new Vector2((thresholdWestX - 4.5f) * 0.5f, gateThresholdZ),
                    new Vector2(-4.5f - thresholdWestX, gateThresholdDepth),
                    0f, CoverKind.Palisade),
                new Cover("Cover_GateThresholdEast",
                    new Vector2((2.5f + thresholdEastX) * 0.5f, gateThresholdZ),
                    new Vector2(thresholdEastX - 2.5f, gateThresholdDepth),
                    0f, CoverKind.Palisade),

                // ---- 성문 앞 좌우 — 잔해 띠가 막는다 ----
                // 안쪽 면 x=3 · −10.7 의 근거는 위 GateWreck 주석에 있다.
                // 옛 <c>Cover_GateCrates</c>(6, 30)는 이 띠에 흡수됐다 — 같은 자리를
                // <c>_2</c>·<c>_3</c> 칸이 지나므로 두면 더미가 두 벌 겹친다.
                GateWreck("East", 0, 3f, 1f), GateWreck("West", 0, -10.7f, -1f),
                GateWreck("East", 1, 3f, 1f), GateWreck("West", 1, -10.7f, -1f),
                GateWreck("East", 2, 3f, 1f), GateWreck("West", 2, -10.7f, -1f),
                GateWreck("East", 3, 3f, 1f), GateWreck("West", 3, -10.7f, -1f),
                GateWreck("East", 4, 3f, 1f), GateWreck("West", 4, -10.7f, -1f),
                GateWreck("East", 5, 3f, 1f), GateWreck("West", 5, -10.7f, -1f),
                GateWreck("East", 6, 3f, 1f), GateWreck("West", 6, -10.7f, -1f),
                GateWreck("East", 7, 3f, 1f), GateWreck("West", 7, -10.7f, -1f),
                GateWreck("East", 8, 3f, 1f), GateWreck("West", 8, -10.7f, -1f),
                GateWreck("East", 9, 3f, 1f), GateWreck("West", 9, -10.7f, -1f),
            },

            Ramps = System.Array.Empty<Ramp>(),

            Paths = new[] { (0, 1), (1, 2) },

            // ---- <b>목이 화면에 들어오는 자리다. 그것이 이 좌표의 전부다.</b> ----
            //
            // 이 맵의 요구는 하나였다 — <b>시작하는 순간 어디로 갈지 보여야 한다.</b>
            // 그런데 <c>(6, −32)</c> 도 <c>(4, −32)</c> 도 그걸 못 했고, 깔때기를 세우고
            // 수풀을 치워도 못 했다. 이유는 배치가 아니라 <b>거리</b>였다.
            //
            // <b>실측(2026-08-05)</b>: 카메라를 실제로 세우고 축 위를 짚어 보면 진행
            // 방향으로 화면에 들어오는 것은 <b>10m 뿐</b>이다. <see cref="CameraGroundReach"/>
            // 가 주는 "서·북 16.5m" 는 <b>바운딩 사각형</b>이라 모서리에서만 닿는 값이고,
            // 정면으로는 그 절반을 조금 넘는다. 다리 목은 <c>z −21</c> 이므로 <c>z −32</c>
            // 에서는 <b>11m — 딱 1m 밖</b>이었다. 화면 맨 위에서 잘리고 있었던 것이다.
            //
            // 그래서 <b>목이 8m 앞이 되는 자리</b>로 옮겼다. 축(x=0) 위에 두어 목이 정면에
            // 오고, 좌우 덤불선도 대칭으로 들어온다. 등 뒤 4m 는 야영지(천막·수레·짐)가
            // 남아 <b>떠나온 곳</b>으로 읽힌다 — 시작 화면의 아래쪽은 원래 그 몫이다.
            //
            // <b>이 자리는 규칙 ⑪ 과 정면으로 부딪혔고, 그래서 무리를 옮겼다.</b>
            // 목을 화면에 넣으면 목을 지키던 무리가 10m 안으로 들어온다 — 둘 다 같은
            // 8~11m 띠에 있기 때문이다. 무리를 목 <b>북쪽</b>(다리 위)으로 넘겨 풀었다
            // (<see cref="Stage1EntrySpawns"/>).
            PlayerStart = new Vector3(0f, 0f, -29f),
            PlayerStartYaw = 0f,   // 북(+Z)을 본다 = 화면 안쪽
            // 씬에서 눈으로 잡은 자리를 그대로 받아쓴 값이다(백포트, 2026-08-03).
            // yaw 가 <see cref="CameraFacingYaw"/>(315°) 가 아니라 거의 정남(0°)인 것은
            // 실수가 아니다 — 이 포탈은 성문 아치 안에 서 있어서 아치와 나란한 각이
            // 따로 있다. 카메라 정면보다 15% 쯤 좁게 보이는 대신 문틀 안에 반듯하게
            // 담긴다. 되돌리지 말 것.
            Portal = new Vector3(-5.943f, 0f, 28.632f),
            PortalYaw = 0.15f,
            // <b>위험 지대를 두지 않는다</b>(<c>Hazard</c> 는 null 이 기본이다). 예전에는
            // 게임 오버 화면을 걸어서 확인하려고 (11, −32) 에 빨간 발판을 뒀는데, 그건
            // 개발용 임시였고 두 값을 치렀다 — 성 밖 진입로 한복판에 <b>설명할 수 없는
            // 빨간 사각형</b>이 있었고, 거기로 걸어가려고 <b>야영지 동쪽 구석을 열어 둬야</b>
            // 했다. 지금 그 자리는 깔때기 첫 칸의 덤불이다(<c>Cover_CampBayEast_0</c>).
            //
            // 대가는 <b>게임 오버를 걸어서 확인할 수 없다</b>는 것 — 실제로 죽어야 본다.
            // 되살리려면 여기 좌표 한 줄을 다시 적으면 되고, <c>BuildInteractions</c> 가
            // <c>PruneChildren</c> 으로 씬 오브젝트를 붙였다 뗀다(스테이지 2·3 이 이미
            // null 로 돈다).
            LootDropCount = 3,
            // <b>첫 전투 뒤 다리 위.</b> 예전에는 <c>z −18</c> 이었는데, 무리가 다리 목
            // (<c>z −18.5</c>)으로 올라오면서 <b>적 발밑</b>이 됐다. 다리 한가운데로 옮겨
            // "싸움이 끝난 뒤 건너면서 줍는다"는 원래 뜻을 지킨다.
            HealthPotionPickups = new[] { new Vector3(0f, 0f, -13f) },
        };
    }

    // ---- 스테이지 2 — 성벽 안뜰 ---------------------------------------------

    /// <summary>
    /// <b>동선이 강제되는 첫 맵.</b> 안뜰 한가운데를 <b>낮은 담으로 두른 마당 둘</b>
    /// (남동 창고 · 북서 마구간)이 차지해, 성문에서 내성 문까지 가는 길이
    /// <b>서쪽 마당 북상 → 가운데 띠 동진 → 동쪽 마당 북상</b> 하나로 접힌다. 구역 넷이
    /// 그 세 다리 위에 차례로 서므로 <b>적을 찾아다닐 일이 없다</b> — 지나가려면 만난다.
    ///
    /// <para><b>왜 바꿨나.</b> 예전에는 구역 넷이 열린 안뜰의 네 구석에 있었다. 포탈은
    /// 전멸 전까지 잠기므로(§4-3) 플레이어는 동선 밖 두 구역을 <b>찾으러 되돌아가야</b>
    /// 했고, 그것이 재미가 아니라 심부름이었다. 스테이지 1 이 그렇지 않은 이유는 무리가
    /// <b>병목의 출구 쪽</b>에 서 있어서다 — 그 원리를 이 맵의 크기로 옮긴 것이 지금 형태다.</para>
    ///
    /// <para><b>막는 것이 성벽이 아니라 낮은 담(1.2m)인 것이 스테이지 3 과의 갈림이다.</b>
    /// 담 너머가 다 보이므로 안뜰이 <b>한 공간</b>으로 읽히고, 내성 문(출구)이 시작부터
    /// 보인다. 스테이지 3 은 반대로 <b>높은 벽으로 끊긴 방</b>이라 들어서야 보인다.
    /// 같은 "꺾인 동선"이어도 손에 남는 것이 달라진다.</para>
    ///
    /// <para><b>화면에서 왼쪽 → 오른쪽으로 흐른다.</b> 카메라가 남동 고정이라 화면 오른쪽이
    /// 북동(<see cref="CameraDirection"/>)이고, 세 다리가 전부 북 아니면 동이다. 스테이지 1
    /// 이 북(+Z)으로 흐르므로 <b>같은 방향으로 이어진다</b> — 성문을 남벽에 북향으로 둔
    /// 것도 그래서다(<c>BattleStageDressingLayouts.BuildStage2</c> ①).</para>
    /// </summary>
    static Layout BuildStage2()
    {
        // 내성이 차지하는 두 마당의 경계. 이 넷이 이 맵의 <b>동선 그 자체</b>라
        // 상수로 둔다 — 담(Covers)과 구역 좌표가 전부 여기서 나온다.
        // ---- <b>이 넷이 다리 셋의 폭을 정한다</b> ----
        //
        // 예전 값(−14 · 14)에서는 서쪽 다리가 14m, 동쪽이 15m 였다. 그런데 <b>전투 구역
        // 상자가 16×16m</b> 이라 길과 방의 폭이 사실상 같았고, 그래서 "여기는 지나가는 곳"
        // 이라는 신호가 아예 없었다 — 넓은 안뜰에 무리가 흩어져 있는 것으로만 보인다.
        //
        // <b>담을 안으로 밀어 셋 다 10m 로 맞춘다.</b> 가운데 띠가 이미 10m 이므로
        // (잔해 띠 두 줄이 14 → 10m 로 죄고 있다) 이제 <b>동선 전체가 한 폭</b>이 된다.
        //
        // <b>10m 의 근거는 카메라다.</b> 실측(2026-08-05)한 가시 조건은 "북서 성분 ≤ 7m ·
        // 북동 성분 ≤ 9m" 인데, 폭 14m 이면 좌우 담이 축에서 7m 라 북서 성분이 4.95m 로
        // 한계에 가깝다. 10m 면 5m → 3.54m 라 <b>좌우 담이 둘 다 넉넉히 화면에 들어온다.</b>
        // 남북으로 가는 다리 둘이 특히 그렇다 — 그 방향은 9.9m 밖에 못 본다(동진은 12.7m).
        //
        // 대가는 <b>마당이 그만큼 커진다</b>는 것인데, 마당은 담으로 닫혀 있어 갈 수 없는
        // 땅이다. 즉 <b>걸을 수 있는 면적이 곧 동선</b>이 되는 쪽으로 움직인다.
        // <b>창고 담은 한 직선이다.</b> 한때 <c>z −21.5</c> 에서 꺾어 성문 마당만 넓게
        // 두려 했는데(광장 → 문 → 복도), 씬에서 보니 <b>꺾인 자리가 그냥 어긋난 담</b>으로
        // 보였다 — 폐허의 담이 직각으로 한 번 접히면 무너진 것이 아니라 <b>잘못 지은 것</b>
        // 처럼 읽힌다. 좁은 쪽(−18)에 맞춰 전 구간을 한 선으로 편다.
        //
        // 그래서 성문 마당도 복도와 같은 10m 다. 시작 지점이 광장이 아니게 되는 대신
        // <b>맵 전체가 한 폭</b>이 되고, 그것이 이 개편의 목적이다.
        const float storeYardWestX = -18f;    // 창고 마당(남동)의 서쪽 면
        const float storeYardNorthZ = -7f;    // 〃 북쪽 면
        const float stableYardEastX = 19f;    // 마구간 마당(북서)의 동쪽 면
        const float stableYardSouthZ = 7f;    // 〃 남쪽 면

        // 담 두께. 스테이지 1·3 의 칸막이와 같은 값이라 안뜰의 담이 같은 물건으로 읽힌다.
        const float yardWallThickness = 2.5f;
        const float half = yardWallThickness * 0.5f;

        // 경계벽 안쪽 면 — 담이 여기까지 닿아야 옆으로 새는 틈이 없다.
        const float inner = WallThickness * 0.5f;

        return new Layout
        {
            Index = 2,
            Title = "성벽 안뜰",

            // 경계 폴리곤 bbox x[−32, 32] · z[−38, 36] 에 카메라 도달 범위
            // (당시 서·북 38.20 / 동·남 14.05, <see cref="CameraGroundReach"/>)와
            // <see cref="TerrainReachSlack"/> 을 더한 뒤 정수로 맞췄다. 규칙 ⑩ 이 지킨다.
            // 카메라를 세운 뒤 도달 범위가 서·북 16.5 / 동·남 12.2m 로 줄어 크게 남는다.
            //
            // <b>예전(54×54)보다 커진 것은 구역 이격 24m 때문이다.</b> 구역 넷을 한 동선에
            // 꿰면 인접 쌍이 24m 씩 벌어져야 하고(규칙 ①), 꺾이는 자리에서 플레이어가
            // 안쪽으로 질러 가므로 <b>직선거리가 동선 길이보다 짧다</b> — 실제로 놓아 보면
            // 동선 88m 짜리 맵에서 넷째가 들어가지 않았다. 지금 크기가 그 하한이다.
            TerrainMin = new Vector2(-73f, -55f),
            TerrainMax = new Vector2(49f, 77f),

            // <b>성벽 안쪽은 포장된 안뜰이다.</b> 성벽·건물이 전부 석재인데 바닥만 흙이면
            // (예전 <c>RockyPath</c>) 성 안에 들어왔다는 것이 바닥에서 부정된다 — 성벽과
            // 같은 계열의 돌을 깔아야 실제 성의 안뜰처럼 읽힌다.
            //
            // <b>스테이지 3 과 지금 같은 재질인 것은 의도된 임시다.</b> 예전에는 "셋이 같은
            // 재질이면 한 겹 더 들어왔다가 안 읽힌다"를 이유로 2 를 흙 계열로 벌려 두었는데,
            // 그 구분은 앞으로 <b>3 을 실외 뜰에서 성 내부(실내)로 바꾸는 것</b>이 맡는다.
            // 바닥 재질로 억지로 벌리면 2 가 안뜰답지 않아지므로 그 대가를 치르지 않는다.
            BaseLayer = "CourtyardStone",

            // <b>담이 무너져 있다.</b> 이 안뜰은 함락됐고 마당·띠가 전부 잔해인데 담만
            // 자로 그은 듯 반듯하면 <b>그 담만 어제 쌓은 것</b>이 된다(렌더 확인 —
            // 폐허 한복판을 새 담이 가르고 있었다). 0.55 는 조각 여섯 중 하나쯤이 빠지고
            // 남은 것이 눈에 띄게 기우는 정도다.
            WallRuin = 0.55f,

            // 팔각형 — 네 모서리를 8m 씩 대각으로 자른 직사각형이다. <b>둘레는 단순하게
            // 두고 안뜰을 나누는 일은 담이 한다</b>(아래 <see cref="Layout.Covers"/>) —
            // 둘레까지 들쭉날쭉하면 성벽이 어디서 끊기는지가 안 읽히고, 모서리 타워를
            // 세울 자리도 사라진다.
            //
            // 자른 모서리는 실제 성의 모서리 타워 자리를 흉내 낸 것이고, 성문(남)과
            // 내성 문(북)이 서는 두 변을 40m 이상으로 남긴다.
            Walls = new[]
            {
                new Wall(new Vector2(-24f, -38f), new Vector2(24f, -38f)),   // 남 (성문이 선다)
                new Wall(new Vector2(24f, -38f), new Vector2(32f, -30f)),    // 남동 모서리
                new Wall(new Vector2(32f, -30f), new Vector2(32f, 28f)),     // 동 (카메라 쪽)
                new Wall(new Vector2(32f, 28f), new Vector2(24f, 36f)),      // 북동 모서리
                new Wall(new Vector2(24f, 36f), new Vector2(-24f, 36f)),     // 북 (내성 문이 선다)
                new Wall(new Vector2(-24f, 36f), new Vector2(-32f, 28f)),    // 북서 모서리
                new Wall(new Vector2(-32f, 28f), new Vector2(-32f, -30f)),   // 서 (보인다)
                new Wall(new Vector2(-32f, -30f), new Vector2(-24f, -38f)),  // 남서 모서리
            },

            // <b>넷이 동선 위에 차례로 선다</b> — 구역 번호가 곧 만나는 순서다. 자리는
            // 각 다리(마당)의 <b>폭 한가운데</b>이고, 무리가 4×5m 로 뭉쳐 있어 어그로 8m 의
            // 합집합이 폭 20m 를 덮는다. 다리 폭이 10m(마당)·8.8m(띠)이므로 <b>어느 쪽
            // 가장자리로 지나가도 걸린다</b> — 이 맵이 "적을 찾아다니지 않는다"를 지키는 방법.
            // 다리를 10m 로 죄면서 이 여유는 오히려 두 배로 늘었다.
            //
            // 인접 쌍 이격은 24.2 / 31.0 / 25.0m 로 규칙 ① 을 지킨다. <b>①-② 의 여유가
            // 0.2m 뿐</b>인 것은 우연이 아니라 <b>이 맵 크기가 그 하한</b>이어서다
            // (TerrainMin 주석 참조) — 그 둘을 옮길 때는 함께 옮겨야 한다. ②-③ 만 31m 로
            // 넉넉한데, ③ 이 동쪽 복도 축(x 23)으로 물러난 몫이다.
            //
            // <b>사격형이 등장하는 맵이다</b>(§7-1). 추격형 3 을 그대로 두고 그 뒤에 얹는다 —
            // 난이도를 "적의 수와 종류 조합"으로 올리라는 §7-1 의 지시가 곧 이 형태다.
            Zones = new[]
            {
                // ① 성문 마당 — 시작점이 이 구역 안이라 자리를 따로 갖는다(규칙 ⑪).
                //    무리가 시작점 북쪽 10.5m 에 뭉쳐 서쪽 마당을 가로막으므로, 성문을 지나
                //    북으로 가려면 상대해야 한다. 시작점이 문 축으로 올라온 뒤로는 전용
                //    패턴을 쓴다 — <see cref="Stage2GateYardSquad"/> 참조.
                new Zone("Zone1_GateYard", new Vector2(-23f, -19f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter },
                    pattern: Stage2GateYardSquad),

                // ② 우물 광장 — 서쪽 마당이 가운데 띠로 꺾이는 자리. 여기서 진행 방향이
                //    북에서 동으로 바뀌므로 무리도 동진용 배치다.
                new Zone("Zone2_WellCourt", new Vector2(-8f, 0f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter },
                    pattern: Stage2EastboundSquad),

                // ③ 마구간 앞 — 띠를 건너 동쪽 마당으로 드는 목. <b>여기만 사격형이 둘이다.</b>
                //    띠(폭 8.8m · 길이 37m)는 이 맵에서 가장 <b>긴</b> 자리라, 건너는 동안 계속
                //    맞게 두면 "먼저 붙어 정리할 것인가, 물량부터 칠 것인가"가 생긴다(§7-3).
                //    다리가 10m 로 죄면서 중심을 <b>새 복도 축</b>(x 19~29 의 한가운데)으로
                //    옮겼다 — 옛 자리(17.5)는 마구간 담 속이 된다.
                new Zone("Zone3_StableGate", new Vector2(23f, 1f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter, Shooter },
                    pattern: Stage2EastboundSquad),

                // ④ 본성 앞 — 내성 문(포탈) 앞 마지막 무리. 포탈이 전멸 전까지 잠기므로
                //    (§4-3) 여기가 이 스테이지의 마지막 관문이다.
                //    ③ 이 북동으로 옮겨 오면서 이격이 24.02m 로 아슬해져 1m 북으로 뺐다.
                //    지금 25.02m 다.
                new Zone("Zone4_KeepYard", new Vector2(24f, 26f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter },
                    pattern: Stage2NorthboundSquad),
            },

            Platforms = System.Array.Empty<Platform>(),

            // <b>이 맵의 지형은 사실상 이 담들이다.</b> 마당 둘을 낮은 담(1.2m)으로 둘러
            // 진입을 막고, 남은 ㄹ자 틈이 동선이 된다. 담의 <b>바깥</b>이 곧 갈 수 있는 곳이다.
            //
            // <b>왜 경계벽(5.85m)이 아니라 담인가.</b> 성벽으로 막으면 시야가 끊겨 안뜰이
            // 세 개의 복도가 되고, 그건 스테이지 3 의 어휘다(요약 참조). 1.2m 는
            // <c>1.28 × 거리</c> 규칙에서 남동 0.9m 밖이면 절대 못 가리므로, 담 너머 마당도
            // 내성 문(출구)도 <b>시작부터 보인다</b> — 못 갈 뿐 어디로 가야 하는지는 안다.
            Covers = new[]
            {
                // ---- 창고 마당(남동) — 남·동은 성벽이 막으므로 담은 두 장이면 된다 ----
                new Cover("Cover_StoreYardNorth",
                    new Vector2((storeYardWestX + 32f - inner) * 0.5f, storeYardNorthZ - half),
                    new Vector2(32f - inner - storeYardWestX, yardWallThickness)),
                new Cover("Cover_StoreYardWest",
                    new Vector2(storeYardWestX + half,
                        (-38f + inner + storeYardNorthZ - yardWallThickness) * 0.5f),
                    new Vector2(yardWallThickness,
                        storeYardNorthZ - yardWallThickness + 38f - inner)),

                // ---- 마구간 마당(북서) — 북·서는 성벽이 막는다 ----
                new Cover("Cover_StableYardSouth",
                    new Vector2((-32f + inner + stableYardEastX) * 0.5f, stableYardSouthZ + half),
                    new Vector2(stableYardEastX + 32f - inner, yardWallThickness)),
                new Cover("Cover_StableYardEast",
                    new Vector2(stableYardEastX - half,
                        (stableYardSouthZ + yardWallThickness + 36f - inner) * 0.5f),
                    new Vector2(yardWallThickness,
                        36f - inner - stableYardSouthZ - yardWallThickness)),

                // ---- 마당 안의 칸막이 ----
                // <b>갈 수 없는 자리에 세우는 담이다</b> — 막는 일은 하지 않고, 46×29m 짜리
                // 마당이 빈 땅으로 보이지 않게 칸을 나눈다(마구간 칸 · 창고 구획).
                // <c>AddInteriorLowWalls</c> 가 길쭉한 것을 석벽으로 덮으므로 데이터 한 줄이
                // 곧 담 한 장이다.
                new Cover("Cover_StorePenA", new Vector2(0f, -22f), new Vector2(2.5f, 20f)),
                new Cover("Cover_StorePenB", new Vector2(16f, -22f), new Vector2(2.5f, 20f)),
                new Cover("Cover_StablePenA", new Vector2(-2f, 22f), new Vector2(2.5f, 20f)),
                new Cover("Cover_StablePenB", new Vector2(-18f, 22f), new Vector2(2.5f, 20f)),

                // ---- 동선 위의 덩어리 — <b>걷어냈다</b> ----
                //
                // <c>Cover_WestYardBlock</c>(−23,−8)·<c>Cover_EastYardBlock</c>(23,12) 은 다리를
                // 두 갈래로 갈라 <b>몰렸을 때 돌아 나갈 고리</b>를 만들던 4×4 덩어리였고,
                // 그 근거는 "양쪽 모두 6.5m 이상"이었다. 다리가 10m 가 된 지금 같은 덩어리를
                // 두면 <b>양쪽이 3m</b> 라 그 근거가 사라진다 — 지나갈 수는 있지만 화면에서는
                // <b>막힌 것으로 보인다</b>. 고리를 포기하는 대신 다리가 꺾이는 두 모서리
                // (각각 10×15m)가 회피 공간을 맡는다.
                //
                // 우물만 남긴다 — 이 맵의 이름값(우물 광장)이라 없앨 수 없다. 대신 띠
                // 한복판(4,0)에서 <b>북쪽 가장자리</b>로 붙이고 크기를 줄여, 지나갈 폭이
                // z −4.0~3.0 의 7m 로 남는다(띠 자체는 8.8m).
                new Cover("Cover_WellTrough", new Vector2(4f, 4f), new Vector2(3f, 2f)),

                // 성문 안쪽 짐 — 시작 지점이 비면 "아직 아무 일도 없는 곳"으로 읽힌다.
                // 옛 자리(−17,−33)는 창고 담이 서쪽으로 오면서 <b>담 속</b>이 됐다.
                new Cover("Cover_GateBarrels", new Vector2(-26.2f, -35.5f), new Vector2(2f, 2f)),

                // ---- 성벽 안쪽 잔해 띠 — <b>다리가 너무 넓다</b> ----
                //
                // 서·동 다리가 18m 라, 마당 둘을 아무리 채워도 <b>걷는 자리 자체가 빈 광장</b>
                // 이었다(렌더 확인). 그렇다고 프롭만 흩으면 반대 사고가 난다 — 드레싱에는
                // 콜라이더가 없으므로(<c>BattleStageDressing.EnsureProp</c>) <b>막힌 것처럼
                // 보이는데 걸어서 통과</b>한다. 그래서 <c>Cover</c> 로 넣는다: 막는 일은 박스가
                // 하고, 잔해가 그 이유를 눈에 보이게 한다.
                //
                // <b>남·동 성벽 아래는 이미 <c>AddRampartApron</c> 이 채운다</b>(그 변들만
                // 이격이 있다). 여기 두 띠는 이격이 0 이라 띠가 안 생기는 <b>서쪽 성벽</b>과,
                // 아래쪽 띠가 경계 <b>바깥</b>이라 안쪽이 비는 <b>동쪽 성벽</b>을 맡는다.
                //
                // <b>규칙 ③ 은 손으로 검산했다</b>(가장 가까운 배치 지점까지의 여유):
                //   서쪽 띠 x −32~−28 ↔ Zone1 최서단 (−25, −20.5) = 3.0m > 1.2m
                //   동쪽 띠 x 29~32   ↔ Zone4 최동단 (26, 23.5)   = 3.0m > 1.2m
                // <b>지금은 이 띠가 폭을 정하지 않는다</b> — 담이 정한다. 서쪽 다리는 이 띠
                // (x −32~−28)와 창고 담(x −18) 사이의 10m, 동쪽은 마구간 담(x 19)과 동쪽 띠
                // (x 29~32) 사이의 10m 다. 구역 상자가 16×16m 이라 상자는 담·띠를 넘지만,
                // 배치 지점은 규칙 ③ 이 걸러 낸다(Validate Layout Data 통과 확인).
                // <b>남쪽 끝까지 내린다</b>(z −29 → −37.5). 예전에는 성문 앞이 이 띠 밖이라
                // 거기만 13m 로 벌어져 있었는데, 담을 −18 로 편 뒤에는 <b>그 구간만 넓은</b>
                // 것이 더 눈에 띈다. 남서 모서리가 대각으로 잘려 들어오므로 z −33 아래에서는
                // 이 띠가 폴리곤 밖이 되지만, 막는 일은 경계벽이 이미 하므로 해가 없다.
                new Cover("Cover_WestWallDebris", new Vector2(-30f, -15.75f), new Vector2(4f, 43.5f),
                    0f, CoverKind.Debris),
                // 동쪽 띠는 z 30 까지 간다 — 내성 문 앞(z 30~36)만 비운다. 거기가 마지막
                // 무리와 포탈이 서는 자리다.
                new Cover("Cover_EastWallDebris", new Vector2(30.5f, 12.5f), new Vector2(3f, 35f),
                    0f, CoverKind.Debris),

                // 남서 모서리 — <b>시작 화면의 왼쪽</b>이다. 서쪽 띠는 남서 모서리 벽이
                // 대각으로 잘려 들어와 z −29 아래로 못 내려가므로, 그 삼각형 안에 들어가는
                // 가장 큰 사각형을 따로 놓는다(네 꼭짓점이 전부 <c>x + z &gt; −62</c> 안이다).
                // <c>Cover_GateCornerDebris</c>(−26.5,−31)는 <b>걷어냈다</b> — 서쪽 띠가
                // 남쪽 끝까지 내려오면서 그 삼각형을 이미 덮는다. 남겨 두면 폭 10m 복도
                // 한복판에 3m 덩어리가 서서 지나갈 자리를 7m 로 깎는다.

                // <c>Cover_KeepGateDebris</c>(16.5, 32.5)는 <b>걷어냈다</b> — 마구간 담이
                // x 19 로 오면서 그 자리가 통째로 <b>담 안 마당</b>이 됐다. "포탈로 좁아지는
                // 목"이라는 그 띠의 일은 이제 담이 직접 한다.

                // 가운데 띠도 좁힌다 — 폭 14m 에 우물 하나뿐이라 <b>이 맵에서 가장 넓은
                // 빈 바닥</b>이었다(렌더 확인). 담 두 장 사이로 잔해가 흘러내린 꼴이 되므로
                // 마당이 넘쳐 나온 것으로 읽힌다. <b>폭 14 → 8.8m</b>(z −4.0~4.8).
                //
                // <b>두 줄의 두께가 다른 것은 규칙 ③ 때문이다</b> — 북 2.2m · 남 3.0m 다.
                // 통로를 남북 어느 쪽으로 넓히느냐가 아니라, 각 줄이 <b>가장 가까운 배치
                // 지점에 1.2m 를 남기고 어디까지 뻗을 수 있는가</b>가 두께를 정한다(아래).
                //
                // <b>양 끝을 어디서 끊느냐가 이 두 줄의 전부다.</b> 처음에 남쪽 띠를 x −27
                // 까지 늘였다가 <b>서쪽 다리에서 띠로 나가는 목을 통째로 막았다</b> — 창고
                // 담(z −9.5~−7)에 이 띠(z −7~−4.5)가 이어 붙어 z −9.5~−4.5 가 한 장이 되고,
                // 남은 틈이 x −28~−27 의 1m 뿐이라 NavMesh 가 끊겼다(play mode 검증 V5-b
                // 에서 스테이지 2 의 배치 지점 13개가 통째로 닿지 않았다 — 정확히 Zone2·3·4
                // 전부다).
                //
                // 그래서 남쪽 띠는 <b>창고 담이 있는 데까지만</b> 간다 — 담이 없는 구간에
                // 띠를 두면 그 띠가 곧 <b>새 벽</b>이 되기 때문이다. 북쪽 띠도 같은 이유로
                // 마구간 담이 끝나는 데서 멈춰 동쪽 다리로 도는 목을 비운다.
                //
                // <b>끝점을 숫자로 적지 않고 담에서 읽는다.</b> 예전에는 −14 · 14 를 손으로
                // 적어 두었는데, 그 값은 곧 <c>storeYardWestX</c>·<c>stableYardEastX</c> 였다 —
                // 담을 밀 때 같이 안 고치면 그 순간 목이 막히거나 새 벽이 생긴다.
                //
                // <b>10 → 8.8m 로 한 번 더 죈다.</b> 다리 둘이 10m 가 된 뒤에도 띠가 유독
                // 넓어 보였다(씬 확인) — 띠는 <b>가로로 37m</b> 라 같은 폭이어도 훨씬 넓게
                // 읽힌다. 더 못 죄는 것은 규칙 ③ 때문이다: Zone3 의 배치가 <c>z 3.5</c> 까지
                // 올라오므로 북쪽 띠는 <c>z 4.8</c> 아래로 못 내려오고(여유 1.3m > 1.2m),
                // 남쪽은 Zone2 의 <c>z −2</c> 가 <c>z −4.0</c> 을 막는다(여유 2.0m).
                new Cover("Cover_BandSouthDebris",
                    new Vector2((storeYardWestX + 32f - inner) * 0.5f, -5.5f),
                    new Vector2(32f - inner - storeYardWestX, 3f),
                    0f, CoverKind.Debris),
                new Cover("Cover_BandNorthDebris",
                    new Vector2((-28f + stableYardEastX) * 0.5f, 5.9f),
                    new Vector2(stableYardEastX + 28f, 2.2f),
                    0f, CoverKind.Debris),
            },

            Ramps = System.Array.Empty<Ramp>(),

            // <b>사슬이다</b> — 갈래가 없다. 예전에는 (0,1)(0,2)(1,3)(2,3) 의 고리였고,
            // 그 고리가 곧 "동선 밖 구역을 찾아다니는" 원인이었다.
            Paths = new[] { (0, 1), (1, 2), (2, 3) },

            // 성문(남벽 x=−20) <b>축 위로 10m</b> 지점. 문을 등지고 북을 보는 자리다.
            //
            // <b>이 자리는 렌더로 정했다.</b> 카메라가 플레이어 남동 9m 라, 성문루처럼 큰
            // 것이 곁에 있으면 화면에서 차지하는 넓이가 한두 걸음에 크게 변한다. 후보를
            // 게임 카메라로 실제로 찍어 비교했고(2026-08-03):
            //   · (−23,−31) — 남서 모서리에서 5.7m 뿐이라 <b>서쪽 성벽과 모서리가 화면의
            //     절반</b>을 먹었다. 문제는 남벽이 아니라 <b>모서리에 붙은 것</b>이었다.
            //   · (−20,−31) — 성문루가 왼쪽 45%. 안뜰은 보이지만 아직 답답하다.
            //   · (−18,−31) — 성문루가 왼쪽 30%. 안뜰 · 앞 무리 · 등불이 다 들어온다. 채택.
            // <b>모서리에서 8m 이상</b>을 지킨다.
            //
            // <b>담이 −18 로 오면서 옛 자리(−18,−31)는 담 면 위가 됐다.</b> 새 복도
            // (x −28~−18)의 한가운데인 (−22,−31) 로 한 번 옮겼다가 물렀다 — 그 자리가
            // 모서리에서 7.3m 라 위에서 <b>기각한 (−23,−31) 의 증상이 그대로 재현</b>됐다
            // (렌더 확인, 2026-08-06). 폭을 좁히면 복도 한가운데가 모서리로 끌려온다.
            //
            // <b>그래서 기준을 "성문에서 막 나온 것으로 보이는가"로 바꿔 다시 찍었다.</b>
            // 거기서 나온 것이 직관과 반대다 — <b>문에 가까이 갈수록 문이 안 보인다.</b>
            // 카메라가 남동에서 북서를 보므로 남쪽의 성문은 화면 <b>왼쪽 가장자리</b>에만
            // 걸리는데, 문에 붙으면 하필 그 자리를 <b>성벽 상판</b>이 차지해 화면 절반이
            // 돌바닥이 된다((−21,−33) · (−22,−32) 에서 확인). 문을 담고 싶으면 문에서
            // 멀어져야 한다.
            //
            // 그래서 <b>문 축(x −20) 위로 북진</b>한다. (−21,−28) 이면 성문 배너가 화면
            // 왼쪽에 걸려 <b>문에서 이어진 길</b>이 읽히고, 성벽 모서리는 왼쪽 아래로
            // 비키며, 오른쪽 창고 담이 사선으로 복도를 그린다. 모서리에서 10.4m 이고
            // 좌우가 서쪽 띠 7m · 담 3m 라 복도 안에 선다.
            PlayerStart = new Vector3(-21f, 0f, -28f),
            PlayerStartYaw = 0f,   // 북(+Z)을 본다 = 스테이지 1 에서 성문을 나선 방향 그대로
            // 내성 문 앞. 문 프리팹이 <b>포탈 북쪽</b>에 서고, 북쪽은 카메라 반대편이므로
            // 아무리 높아도 플레이어를 가리지 않는다 — 스테이지 2 의 출구가 크게 서 있을
            // 수 있는 이유다.
            //
            // 씬에서 눈으로 잡은 자리를 그대로 받아쓴 값이다(백포트, 2026-08-03).
            // yaw 가 <see cref="CameraFacingYaw"/>(315°)가 아니라 정북(0°)인 것은 실수가
            // 아니다 — 스테이지 1 포탈과 같은 이유로, 이 포탈은 <b>내성 문 아치 안</b>에
            // 서므로 아치와 나란한 각이 따로 있다. 카메라 정면보다 좁게 보이는 대신
            // 문틀 안에 반듯하게 담긴다. 되돌리지 말 것.
            Portal = new Vector3(22f, 0f, 34.61f),
            PortalYaw = 0f,
            LootDropCount = 3,
            // 동쪽 다리의 마지막 구간에 하나를 보이고, Zone2 첫 적(평탄 순번 4)이
            // 나머지 하나를 확정 드롭한다. 두 회복 지점이 한곳에 몰리지 않는다.
            HealthPotionPickups = new[] { new Vector3(24f, 0f, 13f) },
            PotionCarrierIndex = 4,
        };
    }

    // ---- 스테이지 3 — 본성 내부 ---------------------------------------------

    /// <summary>
    /// <b>방 여섯을 폭 6m 통로로 잇는 성 내부.</b> 남벽 성문으로 들어와 문지기 홀 → 대회랑 →
    /// 모서리 방 → 석관실 → 예배당을 지나 <b>보스 홀</b>에서 끝난다. 다른 두 맵과 달리
    /// <b>한 공간이 아니다</b> — 들어서기 전에는 다음 방이 보이지 않고, 방마다 벽이 닫힌다.
    ///
    /// <para><b>방을 <c>Cover</c> 로 나누지 않고 경계 폴리곤 자체를 방 모양으로 그렸다.</b>
    /// 44 변짜리 오목 폴리곤이 방 여섯과 통로 다섯을 한 링에 담는다. 칸막이로 나누면 벽이
    /// 두 종류(경계벽 + 칸막이)가 되고 콜라이더·NavMesh·드레싱이 각각 다른 경로를 타는데,
    /// 폴리곤으로 그리면 <b>방 벽이 곧 경계벽</b>이라 이미 검증을 통과한 한 경로만 남는다.</para>
    ///
    /// <para><b>둘레 44 변이 전부 같은 키의 벽이다</b>(<see cref="WallKind.KeepWall"/> ·
    /// 4.07m). 한때 카메라 쪽(남·동) 22 변만 1.2m 로 낮춰 두었다 — 카메라가 남동 고정이라
    /// 그 벽이 앞 4.3m 의 플레이어를 덮기 때문인데, 그 대가로 한 맵 안에서 벽이 두 키로
    /// 갈렸고 둘레 높이가 한 값인 스테이지 1·2 와도 어긋났다. 가림은 높이를 쪼개는 대신
    /// 따로 다룬다.</para>
    ///
    /// <para><b>동선이 끝에서 꺾이는 것은 보스 홀 때문이다.</b> ⑥ 을 ⑤ 북쪽에 일렬로
    /// 붙이면 구역 이격 24m(규칙 ①) 때문에 맵이 북으로 24m 더 길어지는데, 옆으로
    /// 꺾으면 맵 높이를 그대로 두고 방 하나가 더 들어간다. 꺾는 방향이 <b>서쪽</b>인
    /// 이유는 성문·포탈이다(<see cref="BossHallCenter"/> — 동쪽 배치는 성문이 카메라
    /// 쪽 벽이라 실패했다). ⑥ 이 <b>지름 30m 로 혼자 크고</b> 나머지가 18×18m 인 것은
    /// 돌진·광역을 피할 자리가 필요해서이고, 마지막 방이 다른 방과 같은 크기면
    /// "여기가 끝"이 읽히지 않기 때문이다.</para>
    ///
    /// <para><b>⑥ 만 원이다.</b> 나머지 다섯은 사각형인데 마지막 방만 둥근 것이 —
    /// 크기보다 먼저 — "여기는 다른 곳"을 말한다. 원이 되는 근거와 변 수는
    /// <see cref="BossHallRadius"/> · <see cref="BossHallSegments"/> 에 적었다.</para>
    ///
    /// <para>포탈은 ⑥ <b>서벽의 성문 바로 앞</b>이다(<see cref="BossHallGateAngle"/>) —
    /// 불기둥 고리의 틈 한가운데라 막히지 않고, 좌우 불기둥이 길을 지키는 구도가 된다.
    /// 서벽은 카메라 반대편이라 9.2m <c>SM_Gate</c> 를 세워도 아무것도 가리지 않는다
    /// (스테이지 2 가 출구를 북벽에 둔 이유와 같다).</para>
    /// </summary>
    // ---- ⑥ 보스 홀의 원형 ----------------------------------------------------

    /// <summary>
    /// 보스 홀의 중심. <b>보스가 서는 자리이고 불기둥 고리의 중심</b>이다 —
    /// 방이 원이므로 이 한 점에서 나머지가 다 유도된다.
    ///
    /// <para><b>⑤ 예배당의 서쪽이다</b>(2026-08-07 — 예전엔 동쪽 (10, 31)). 동쪽 배치는
    /// 성문이 카메라(남동) 쪽 벽에 서서 제 앞 몇 m 를 통째로 가렸고, 포탈을 문에서
    /// 7m 나 떼어야 겨우 보였다(실측 렌더). 서쪽이면 성문이 카메라 <b>반대편</b> 벽이라
    /// 포탈을 문 바로 앞에 붙여도 아무것도 가리지 않는다 — 스테이지 1·2 가 출구를
    /// 북벽에 둔 것과 같은 원리다.</para>
    /// </summary>
    public static readonly Vector2 BossHallCenter = new(-46f, 31f);

    /// <summary>
    /// 보스 홀 반지름. <b>15 는 문이 정한 상한이다</b> — 반지름이 크면 문이 예배당
    /// 반대쪽으로 밀려(문은 원 위의 점이다, <see cref="BossHallDoorCenter"/>) 예배당↔보스 홀
    /// 통로의 남·북 벽면이 짧아지는데, 4m 미만이면 성벽 패널이 찌그러진다
    /// (<see cref="MinKeepWallRun"/>). 15 에서 그 벽면이 4.30m 로 통과하고 16 이면
    /// 3.28m 로 위반이다.
    ///
    /// <para>원이 x −61~−31 · z 16~46 으로 나와도 부딪힐 이웃이 없다 — 서·북쪽은 맵
    /// 끝이고(<c>TerrainMin.x</c> −68 안), 남동쪽은 지면 없는 어둠이다
    /// (<see cref="Layout.Indoor"/>).</para>
    /// </summary>
    public const float BossHallRadius = 15f;

    /// <summary>
    /// 원을 몇 변으로 끊는가. <b>16 은 규칙이 정한 값이다</b> — <see cref="KeepWallHeight"/>
    /// 성벽은 패널 크기 때문에 변이 4m 미만이면 무늬가 찌그러지고(<c>ValidatePerimeter</c>),
    /// 24 변으로 끊으면 변이 3.14m 라 <b>전 구간이 위반</b>이 된다(실측 — 위반 24건).
    ///
    /// <para>16 이면 변이 4.70m 로 통과하고, 진짜 원에서 벗어나는 최대치가 <b>0.21m</b> 다.
    /// 쿼터뷰 25m 거리에서 21cm 는 보이지 않으므로 <b>원으로 읽힌다.</b></para>
    /// </summary>
    const int BossHallSegments = 16;

    /// <summary>동쪽(예배당 쪽) 통로가 붙는 문의 반폭. 통로 폭 6m(z 28~34)과 같아야 한다.</summary>
    const float BossHallDoorHalfWidth = 3f;

    /// <summary>문 폭. 차단벽이 이만큼을 한 장으로 덮어야 한다.</summary>
    public const float BossHallDoorWidth = BossHallDoorHalfWidth * 2f;

    /// <summary>
    /// 동쪽 문의 한가운데. <b>차단벽이 서는 자리</b>이고, 원과 통로가 만나는 목이다 —
    /// 원 위의 점이므로 반지름·문 폭에서 유도된다(따로 적으면 어긋난다).
    /// </summary>
    public static Vector2 BossHallDoorCenter => new(
        BossHallCenter.x + Mathf.Sqrt(
            BossHallRadius * BossHallRadius - BossHallDoorHalfWidth * BossHallDoorHalfWidth),
        BossHallCenter.y);

    /// <summary>
    /// 보스 홀 둘레의 꼭짓점. <b>동쪽 문의 북 모서리에서 시작해 시계 반대 방향(북 → 서
    /// → 남)으로 한 바퀴 돌아 문의 남 모서리에서 끝난다</b> — 링 전체가 시계 반대
    /// 방향이라는 전제(<see cref="Wall.Outward"/>)를 그대로 따른다.
    ///
    /// <para>첫 점과 끝 점이 <b>문의 두 모서리</b>이고, 그 사이가 통로로 열려 있다.</para>
    /// </summary>
    static Vector2[] BossHallArc()
    {
        float inset = Mathf.Sqrt(
            BossHallRadius * BossHallRadius
            - BossHallDoorHalfWidth * BossHallDoorHalfWidth);

        float start = Mathf.Atan2(BossHallDoorHalfWidth, inset) * Mathf.Rad2Deg;
        float end = Mathf.Atan2(-BossHallDoorHalfWidth, inset) * Mathf.Rad2Deg;
        if (end < start)
            end += 360f;

        Vector2[] points = new Vector2[BossHallSegments + 1];
        for (int i = 0; i <= BossHallSegments; i++)
        {
            float angle = Mathf.Lerp(start, end, i / (float)BossHallSegments) * Mathf.Deg2Rad;
            points[i] = BossHallCenter
                + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * BossHallRadius;
        }

        return points;
    }

    /// <summary>
    /// 불기둥 고리의 반지름. 아레나 가운데 <b>21m 를 비워 둔다</b> — 방 반지름 13→15
    /// 확장에 비례해 9 에서 함께 키운 값이다. 고리를 그대로 두면 바깥 차단 띠와의 틈만
    /// 넓어지고 정작 싸우는 아레나는 안 커진다.
    /// </summary>
    public const float BossHallPedestalRadius = 10.5f;

    /// <summary>불기둥 고리에 서는 자리의 수.</summary>
    public const int BossHallPedestalCount = 6;

    /// <summary>
    /// 불기둥 <paramref name="index"/> 번째 자리. <b>막는 <see cref="Cover"/> 와 그 위에
    /// 올라가는 받침·화로가 같은 이 함수를 본다</b> — 두 곳에 좌표를 적으면 한쪽만 고쳤을 때
    /// 불이 허공에 뜬다.
    /// </summary>
    public static Vector2 BossHallPedestal(int index)
    {
        float radians = Mathf.PI * 2f * index / BossHallPedestalCount + Mathf.PI / BossHallPedestalCount;
        return BossHallCenter
            + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * BossHallPedestalRadius;
    }

    /// <summary>
    /// 벽 앞 차단 띠의 <b>최소</b> 두께. 북서쪽 절반은 벽이 플레이어를 못 가리므로
    /// (<see cref="SightSlopeTowardFace"/> 가 0 을 돌려준다) 가림 때문에 필요한 두께가 0 인데,
    /// 그래도 이만큼은 둔다 — <b>고리가 끊기면 방이 원으로 안 읽힌다.</b>
    /// </summary>
    const float BossHallBandMinThickness = 1.2f;

    /// <summary>
    /// 가려지는 거리 위에 더 두는 여유.
    ///
    /// <para><b>0.3 으로는 모자란다 — 상자가 떨어지는 자리 때문이다.</b> 띠는 정사각형을
    /// 일정 간격으로 늘어놓은 것이라 <b>이웃 둘 사이에서 안쪽 경계가 살짝 뒤로 물러난다.</b>
    /// 여유 0.3 으로 깔면 남동 317° 부근에서 그 물러난 자리가 가림 구간으로 <b>0.23m
    /// 삐져나왔다</b>(전 방향 1° 간격 계산). 0.7 이면 <b>전 방향에서 0.12m 여유로</b> 들어온다.</para>
    ///
    /// <para>여기를 다시 만질 일이 생기면 <b>한 각도만 재지 말 것</b> — 315° 한 점만 보면
    /// 통과처럼 보이는 값이 옆 각도에서 실패한다(실제로 그렇게 한 번 틀렸다).</para>
    /// </summary>
    const float BossHallBandMargin = 0.7f;

    /// <summary>
    /// 이웃한 띠 상자의 간격 = 그 자리 두께의 이 배율. <b>1.0 이상이면 틈이 생긴다</b>
    /// (실측 — 1.0 배에서 이웃 AABB 가 서로 떨어졌다). 0.8 이면 전 구간이 겹쳐
    /// 통과할 구멍이 없다.
    /// </summary>
    const float BossHallBandStep = 0.8f;

    /// <summary>
    /// 마지막 성문·포탈이 서는 방향 — <b>정서. 불기둥 150°·210° 의 정확히 한가운데다</b>
    /// (<see cref="BossHallPedestal"/> 이 30° 부터 60° 간격). 예전 정북(90°)은 불기둥
    /// 하나가 그 방향 위에 있어 포탈 정면 3m 를 막고 섰다. 정서에서는 좌우 불기둥
    /// 두 개가 포탈로 가는 길을 막아서는 구도가 되어 "봉쇄된 출구"가 배치에서 읽히고,
    /// 서벽은 카메라 반대편이라 성문을 포탈에 붙여도 가리지 않는다
    /// (<see cref="BossHallCenter"/> 의 배치 근거 참조).
    /// </summary>
    public const float BossHallGateAngle = 180f;

    /// <summary>
    /// 마지막 성문·포탈 앞을 비우는 각도(<see cref="BossHallGateAngle"/> ±). 띠가
    /// 여기까지 오면 포탈을 밟을 수 없다. <b>서벽은 어차피 플레이어를 못 가리므로</b>
    /// 비워도 잃는 것이 없다. 드레싱의 원형 벽 횃불도 이 값으로 성문 자리를 피한다.
    /// </summary>
    public const float BossHallGateHalfAngle = 20f;

    /// <summary>
    /// 손으로 적은 엄폐물에 <b>보스 홀의 원형 고리 둘</b>을 이어 붙인다 —
    /// 차단 띠와 불기둥 받침이다. 둘 다 방향마다 수가 달라 손으로 적을 수 없다.
    /// </summary>
    static Cover[] WithBossHallRing(Cover[] rest)
    {
        List<Cover> covers = new(rest);
        AddBossHallBand(covers);
        AddBossHallPedestals(covers);
        return covers.ToArray();
    }

    /// <summary>
    /// 원형 벽 앞의 <b>차단 띠</b> — 바닥에 까는 석재(<see cref="CoverKind.Debris"/>)다.
    ///
    /// <para><b>왜 필요한가.</b> <see cref="KeepWallHeight"/> 벽에 붙어 서면 플레이어가
    /// <b>화면에서 통째로 사라진다</b>(실측 — 지금 씬의 보스 홀 남벽 1m 앞에서 대역이 완전히
    /// 가려졌다). 벽을 낮추는 대신 <b>가릴 만큼 가까이 갈 수 없게</b> 막는다 — 둘레 벽은 한 키로
    /// 통일한다는 이 프로젝트의 판정을 지키면서 가림만 없애는 방법이다.</para>
    ///
    /// <para><b>두께는 눈이 아니라 방향이 정한다.</b> 카메라가 남동에 있으므로 벽이 가리는
    /// 거리가 변마다 다르다 — 남동 3.18m · 동·남 2.25m · 북서 절반 0m
    /// (<see cref="SightSlopeTowardFace"/>). 그 값에 <see cref="BossHallBandMargin"/> 만
    /// 더해 그 자리의 두께로 쓴다. 그래서 <b>띠가 남동에서 두껍고 북서에서 얇다.</b></para>
    ///
    /// <para><b>정사각형을 겹쳐 까는 이유는 <see cref="Cover"/> 가 회전 없는 AABB 이기 때문</b>이다.
    /// 비스듬한 변에 긴 상자를 얹으면 그 AABB 가 아레나 안쪽으로 최대 2.4m 튀어나와
    /// 싸울 자리를 먹는다(계산). 두께만 한 변인 정사각형을 <see cref="BossHallBandStep"/> 간격으로
    /// 겹쳐 깔면 튀어나오는 몫이 두께의 0.7배로 묶이고, 결과가 <b>어느 방향으로 재도
    /// 지름 19.2m 이상</b>이다 — 돌진형의 직선 9m 가 남으므로 이 방의 설계는 유지된다.</para>
    ///
    /// <para><b>45장이 드는 것은 회전이 없기 때문이다.</b> 회전을 쓸 수 있으면 16장이면 되지만
    /// <see cref="Cover"/> 에 회전을 들이는 것은 greybox·드레싱·diff 를 함께 고쳐야 하는 일이고,
    /// 지금 얻는 것(상자 29장과 아레나 0.8m)이 그 값을 못 한다.</para>
    /// </summary>
    static void AddBossHallBand(List<Cover> covers)
    {
        float inset = Mathf.Sqrt(
            BossHallRadius * BossHallRadius
            - BossHallDoorHalfWidth * BossHallDoorHalfWidth);

        // 동쪽 문의 두 모서리 사이만 열어 둔다 — <see cref="BossHallArc"/> 와 같은 각.
        float start = Mathf.Atan2(BossHallDoorHalfWidth, inset) * Mathf.Rad2Deg;
        float end = Mathf.Atan2(-BossHallDoorHalfWidth, inset) * Mathf.Rad2Deg;
        if (end < start)
            end += 360f;

        int index = 0;
        for (float degrees = start; degrees < end; )
        {
            float radians = degrees * Mathf.Deg2Rad;
            Vector2 outward = new(Mathf.Cos(radians), Mathf.Sin(radians));

            float slope = SightSlopeTowardFace(-outward);
            float hidden = slope > 0.0001f ? KeepWallHeight / slope : 0f;
            float thickness = Mathf.Max(
                BossHallBandMinThickness, hidden + BossHallBandMargin);

            float centerRadius =
                BossHallRadius - WallThickness * 0.5f - thickness * 0.5f;

            // 성문·포탈 앞은 비운다 — 밟아야 하는 자리다.
            bool atGate =
                Mathf.Abs(Mathf.DeltaAngle(degrees, BossHallGateAngle))
                <= BossHallGateHalfAngle;

            // 예배당 문 <b>안쪽</b>도 비운다. 이 루프는 문 호(<see cref="BossHallArc"/>)와
            // <b>정확히 같은 각</b>에서 시작하는데, 상자가 회전 없는 정사각형이라 첫 장·끝 장의
            // 모서리가 통로 폭 안으로 파고든다 — 실측으로 6m 문이 북 1.57m · 남 0.44m 를
            // 먹혀 <b>들어오자마자 걸리는 3.99m</b> 가 됐다(그나마 문 중앙에서 남쪽으로 치우친다).
            // 상자의 z 폭이 통로(<see cref="BossHallDoorHalfWidth"/> ±)와 겹치면 만들지 않는다.
            //
            // <para><b>각도 상수를 새로 두지 않은 이유</b>는 이 침범이 각이 아니라 상자
            // 크기에서 나오기 때문이다 — 반지름·문 폭·두께를 고치면 걸리는 장 수가 달라지므로
            // 기하로 물어야 따라온다. <c>outward.x &gt; 0</c> 로 <b>문 쪽 반원만</b> 보는 것은
            // 성문 쪽(180°)도 z 가 0 근처라 이 조건에 걸리기 때문이다.</para>
            bool inDoorway =
                outward.x > 0f
                && Mathf.Abs(outward.y * centerRadius) - thickness * 0.5f
                    < BossHallDoorHalfWidth;

            // 건너뛰어도 <c>index</c> 는 올린다 — 남는 장들의 이름이 밀리지 않게 한다.
            if (!atGate && !inDoorway)
            {
                covers.Add(new Cover(
                    $"Cover_BossBand{index:00}",
                    BossHallCenter + outward * centerRadius,
                    new Vector2(thickness, thickness),
                    kind: CoverKind.Debris));
            }

            index++;
            degrees += thickness * BossHallBandStep / (centerRadius * Mathf.Deg2Rad);
        }
    }

    /// <summary>
    /// 불기둥 여섯의 <b>받침</b>. 위에 올라가는 화로는 드레싱이 놓는다
    /// (<c>BattleStageDressingLayouts</c>).
    ///
    /// <para><b>엄폐물로 두는 이유가 있다.</b> 드레싱 프롭은 콜라이더가 꺼져 있어
    /// (<c>BattleStageDressing.StripColliders</c>) 세워 두면 <b>뚫고 지나간다.</b>
    /// 이 씬은 그동안 높은 프롭을 전부 <see cref="Cover"/> 위에 얹어 그 문제를 피해 왔고
    /// (예배당 동상 · 기존 기둥 둘 다 그렇다), 여기서도 같은 방법을 쓴다.</para>
    ///
    /// <para>1.5×1.5m 는 받침(<c>SM_BridgeCol</c> 1.12×1.09m)보다 조금 크다 —
    /// 발이 프롭 안으로 파고드는 것보다 <b>조금 일찍 막히는</b> 편이 낫다.</para>
    /// </summary>
    static void AddBossHallPedestals(List<Cover> covers)
    {
        for (int i = 0; i < BossHallPedestalCount; i++)
        {
            // <see cref="CoverKind.Bare"/> — 겉모습은 이 자리에 이미 서 있다(받침 ·
            // 화로, <c>AddBossHallFires</c>). 예전 <c>Tomb</c> 은 그 위에 돌기둥 저벽을
            // 한 겹 더 둘러 받침을 돌 테두리로 감쌌다(2026-08-07 손편집으로 제거).
            covers.Add(new Cover(
                $"Cover_BossPedestal{i}",
                BossHallPedestal(i),
                new Vector2(1.5f, 1.5f),
                kind: CoverKind.Bare));
        }
    }

    static Layout BuildStage3()
    {
        // 경계 폴리곤 — <b>방 여섯과 통로 다섯이 이 한 링에 다 들어 있다.</b> 시계 반대
        // 방향이고(Wall.Outward 의 전제), 남서쪽 모서리 방에서 시작해 남쪽 팔을 동진한 뒤
        // 문지기 홀을 돌아 되짚어 온다.
        //
        // <b>이빨처럼 파고든 자리가 방 사이의 벽</b>이다 — 남쪽에서 올라온 이빨과 북쪽에서
        // 내려온 이빨이 만나 폭 6m 통로만 남긴다. 방을 잇는 것이 문이 아니라 폴리곤의
        // 잘록한 목이므로, 통로 폭을 고치려면 이빨 두 짝을 함께 옮긴다.
        //
        // <b>⑥ 만 예외다 — 거기는 원이라 꼭짓점을 계산으로 낳는다</b>(<see cref="BossHallArc"/>).
        List<Vector2> ring = new()
        {
            // ---- ③ 모서리 방 남벽 → ② 대회랑 (통로 x −9~−3) ----
            new(-27f, -26f), new(-9f, -26f), new(-9f, -20f), new(-3f, -20f), new(-3f, -26f),

            // ---- ② 대회랑 남벽 → ① 문지기 홀 (통로 x 15~22) ----
            // 문지기 홀만 남으로 6m 더 나온다 — 성문과 시작점 사이의 7m 가 거기 든다.
            new(15f, -26f), new(15f, -20f), new(22f, -20f), new(22f, -32f),

            // ---- ① 문지기 홀 — 남벽에 성문이 선다(x 22~42, z −32) ----
            new(42f, -32f), new(42f, -8f), new(22f, -8f),

            // ---- 되짚어 서진: ① ↔ ② 통로 북쪽 이빨 ----
            new(22f, -14f), new(15f, -14f), new(15f, -8f),

            // ---- ② 북벽 → ② ↔ ③ 통로 북쪽 이빨 ----
            new(-3f, -8f), new(-3f, -14f), new(-9f, -14f), new(-9f, -8f),

            // ---- ③ 북벽 → ④ 석관실 (통로 x −21~−15, z −8~−2) ----
            new(-15f, -8f), new(-15f, -2f), new(-9f, -2f),

            // ---- ④ 동벽 → ⑤ 예배당 (통로 z 16~22) ----
            new(-9f, 16f), new(-15f, 16f), new(-15f, 22f), new(-9f, 22f),

            // ---- ⑤ 동벽은 통짜다 — ⑥ 이 서쪽으로 옮겨 갔다(2026-08-07) ----
            new(-9f, 40f), new(-27f, 40f),

            // ---- ⑤ 서벽 위 구간 → ⑤ ↔ ⑥ 통로 북쪽 면 (z 34) — 여기서 서로 꺾인다 ----
            new(-27f, 34f),
        };

        // ---- ⑥ 보스 홀 — 원(중심 −46,31 · 반지름 15m)을 16 변으로 끊는다 ----
        //      호의 첫 점·끝 점이 통로가 붙는 동쪽 문의 두 모서리다.
        ring.AddRange(BossHallArc());

        ring.AddRange(new Vector2[]
        {
            // ---- 통로 남쪽 면을 되짚어 ⑤ 서벽 아래 구간으로 ----
            new(-27f, 28f), new(-27f, 22f),

            // ---- ⑤ 서벽 → ④ 서벽 → ③ 서벽 (통로 서쪽 면 둘) ----
            new(-21f, 22f), new(-21f, 16f), new(-27f, 16f),
            new(-27f, -2f), new(-21f, -2f), new(-21f, -8f), new(-27f, -8f),
        });

        Wall[] walls = new Wall[ring.Count];
        for (int i = 0; i < ring.Count; i++)
            walls[i] = Keep(ring[i], ring[(i + 1) % ring.Count]);

        return new Layout
        {
            Index = 3,
            Title = "본성 내부",

            // 경계 폴리곤 bbox x[−61, 42] · z[−32, 46] 에 카메라 도달 범위
            // (당시 서·북 38.20 / 동·남 14.05, <see cref="CameraGroundReach"/>)와
            // <see cref="TerrainReachSlack"/> 을 더한 뒤 정수로 맞췄다. 규칙 ⑩ 이 지킨다.
            // 카메라를 세운 뒤 도달 범위가 서·북 16.5 / 동·남 12.2m 로 줄어 크게 남는다.
            //
            // <b>이 사각 범위는 더 이상 지면이 아니다.</b> <see cref="Layout.Indoor"/> 가 켜진
            // 뒤로 지면은 경계 폴리곤 모양으로만 깔린다 — ㄷ자 안쪽(x −9~23, z −8~18)에도
            // 바닥이 없고, 그래서 벽 너머가 어둠이 된다. 값이 남아 있는 이유는 <b>다른 검사가
            // 아직 이 범위를 쓰기 때문</b>이다(규칙 ⑥ 포탈·시작점, ⑨-b 프롭 밑동). 규칙 ⑩ 만
            // 실내에서 빠진다.
            TerrainMin = new Vector2(-68f, -49f),
            TerrainMax = new Vector2(58f, 85f),

            // <b>실내 판석.</b> 스테이지 2 와 이름을 나눈 이유가 여기서 실현된다 — 2 는
            // 하늘 아래 안뜰이라 자갈이 맞지만, 여기는 지붕 아래라 <b>깔아 만든 바닥</b>이어야
            // 한다(<c>BattleStageGreyboxSetup.GroundSurfaceFor</c>).
            BaseLayer = "KeepFloor",

            // <b>지붕 아래다.</b> 지면을 이 폴리곤 모양으로만 깔고 벽 바깥에 껍질을 씌워
            // <b>벽 밖을 완전한 어둠으로</b> 만든다. 자세한 사정은 <see cref="Layout.Indoor"/>.
            Indoor = true,

            Walls = walls,

            // <b>돌진형이 등장하고, 보스 홀이 물량 최대다</b>(§7-1). 돌진형은 좁은 문 쪽
            // 구역에 둔다(§7-3 — "좁은 문의 돌진형") — 방 구조에서는 <b>모든 구역이</b>
            // 좁은 문 뒤이므로, 편성의 <b>맨 뒷자리</b>를 준다. 무리가 출구 앞에 서면서
            // 그 자리가 곧 <b>문 바로 앞</b>이 됐다(<see cref="Stage3EntrySpawns"/>) —
            // 좁은 문을 등지고 직선 9m 를 방 안으로 달리는 그림이라 §7-3 과 맞는다.
            //
            // <b>⑥ 은 보스가 설 자리다.</b> <c>EnemyDefinition.Archetype</c> 에 아직 보스가
            // 없어서(Chaser·Shooter·Charger 셋뿐) 지금은 가장 무거운 조합으로 채워 둔다.
            // 보스가 생기면 <b>이 편성 한 줄만</b> 갈아 끼우면 된다 — 방 크기(지름 30m)와
            // 포탈 자리가 이미 보스전 기준으로 잡혀 있고, 보스가 서는 점은
            // <see cref="BossHallCenter"/> 다. 편성을 비우지 않는 이유는 규칙
            // ⓪ 이 빈 구역을 막기 때문이고, 그 규칙이 옳다 — 적 없는 구역은 클리어 판정에
            // 아무 기여도 하지 않는다.
            //
            // <b>여섯 구역이 전부 자기 자리를 갖는다</b> — 공유 <see cref="SpawnPattern"/> 은
            // 구역 크기의 비율이라 무리를 방 <b>한가운데</b> 흩어 놓는데, 그러면 지나가면서
            // 인식하지 못하는 적이 생긴다. 근거와 측정은 <see cref="Stage3EntrySpawns"/> 에
            // 한 번만 적었다. <b>구역 중심은 옮길 수 없다</b> — 인접 중심 이격이 24.0m 로
            // 규칙 ① 의 최소값에 딱 붙어 있어 1m 만 움직여도 걸린다. 그래서 자리만 옮긴다.
            Zones = new[]
            {
                // ① 진입 구역 — 시작점이 이 구역 안이라 규칙 ⑪ 이 함께 걸린다.
                new Zone("Zone1_GatehouseHall", new Vector2(32f, -16f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Charger },
                    pattern: Stage3EntrySpawns),
                new Zone("Zone2_GreatCloister", new Vector2(6f, -17f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter },
                    pattern: Stage3CloisterSpawns),
                new Zone("Zone3_CornerChamber", new Vector2(-18f, -17f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Charger },
                    pattern: Stage3CornerSpawns),
                new Zone("Zone4_TombChamber", new Vector2(-18f, 7f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter, Charger },
                    pattern: Stage3TombSpawns),
                new Zone("Zone5_Chapel", new Vector2(-18f, 31f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Shooter, Charger },
                    pattern: Stage3ChapelSpawns),
                new Zone("Zone6_BossHall", new Vector2(-46f, 31f), new Vector2(16f, 16f),
                    squad: new[] { Chaser, Chaser, Chaser, Charger, Charger, Shooter },
                    pattern: Stage3BossHallSpawns),
            },

            Platforms = System.Array.Empty<Platform>(),

            // <b>실내의 바닥을 채우는 것은 석관과 잔해다.</b> 관(<see cref="CoverKind.Tomb"/>)이
            // <b>방</b>의 어휘라면 잔해(<see cref="CoverKind.Debris"/>)는 <b>동선</b>의 어휘다 —
            // 아래 "잔해 띠" 절이 그것이고, 이 맵의 길 찾기가 거기 걸려 있다. 스테이지 1·2 의
            // 엄폐물이 짐·수레·담이었던 자리를 여기서는 이 둘이 대신한다 — 성 안 무덤방에
            // 나무 궤짝이 굴러다니면 실외 야적장으로 되돌아간다.
            //
            // <b>전부 방 가장자리에 붙어 있다.</b> 방이 18×18m 뿐이라 가운데에 두면 배치
            // 지점(규칙 ③ — 여유 1.2m)이나 통로 입구를 막는다. 가장자리에 붙이면 벽을
            // 따라 걷는 길이 생겨 <b>몰렸을 때 돌아 나갈 고리</b>도 함께 만들어진다(§7-3).
            Covers = WithBossHallRing(new[]
            {
                // ① 문지기 홀 — 관이 아니라 짐이다. 성문 안쪽은 아직 무덤방이 아니고,
                //    "여기까지는 사람이 드나든다"가 읽혀야 다음 방의 관이 무겁게 온다.
                //
                //    <b>짐더미가 성문 옆으로 물러났다</b>(예전 (25, −18)). 거기가 하필
                //    <b>서쪽 문으로 가는 접근선 한가운데</b>였다 — 문이 x 22 · z −20~−14 이고
                //    시작점이 (31, −25) 이라, 둘을 잇는 선이 옛 자리의 3×3 상자를 정면으로
                //    통과했다. 이 맵에서 유일하게 "여기로 나간다"를 말해야 하는 자리 앞에
                //    장애물이 서 있으면 아래 잔해 띠가 하는 일이 통째로 무의미해진다.
                new Cover("Cover_GateCrates", new Vector2(27f, -27f), new Vector2(3f, 3f)),
                new Cover("Cover_GateArms", new Vector2(39f, -18f), new Vector2(3f, 3f)),

                // ② 대회랑 — 벽을 따라 관 둘. 회랑의 긴 축(동서)과 나란히 눕힌다.
                //    <b>셋째(0, −24)는 남쪽 잔해 띠가 대신한다</b> — 띠가 남벽 18m 를 통짜로
                //    지나가는데 그 자리에 관이 서 있으면 박스가 이중으로 겹친다. 관이 사라진
                //    것이 아니라 <b>부서진 것</b>이고, 띠의 어휘에 석재가 이미 들어 있다.
                new Cover("Cover_CloisterTomb1", new Vector2(0f, -13f), new Vector2(2.4f, 1.2f),
                    kind: CoverKind.Tomb),
                new Cover("Cover_CloisterTomb2", new Vector2(13f, -13f), new Vector2(2.4f, 1.2f),
                    kind: CoverKind.Tomb),

                // ③ 모서리 방 — 동선이 꺾이는 자리라 관을 남북으로 세워 <b>도는 축</b>을 만든다.
                new Cover("Cover_CornerTomb1", new Vector2(-24f, -12f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),
                new Cover("Cover_CornerTomb2", new Vector2(-11f, -24f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),

                // ④ 석관실 — <b>이름값을 하는 방</b>이라 넷을 벽 양쪽에 두 줄로 세운다.
                new Cover("Cover_TombA", new Vector2(-25f, 13f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),
                new Cover("Cover_TombB", new Vector2(-25f, 8f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),
                new Cover("Cover_TombC", new Vector2(-11f, 13f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),
                new Cover("Cover_TombD", new Vector2(-11f, 1f), new Vector2(1.2f, 2.4f),
                    kind: CoverKind.Tomb),

                // ⑤ 예배당 — 북벽 앞의 제단 하나. 제단도 <b>같은 돌</b>이다
                //    (4×2m 라 관보다 넓을 뿐) — 그 위에 동상이 선다.
                //
                //    <b>관 둘(−25, 24)·(−11, 24)은 남쪽 잔해 띠가 대신한다.</b> 둘 다 남벽에서
                //    방 안으로 z 25.2 까지 뻗어 있어 어떤 두께의 남벽 띠와도 겹쳤다. 이 방은
                //    제단·동상이 이미 실루엣을 갖고 있어 관이 빠져도 <b>어느 방인지</b>는 남는다.
                new Cover("Cover_ChapelAltar", new Vector2(-18f, 38f), new Vector2(4f, 2f),
                    kind: CoverKind.Tomb),

                // ⑥ 보스 홀의 엄폐물은 여기 없다 — 방이 원이라 <b>둘레를 따라 계산으로 낳는다</b>
                //    (<see cref="AddBossHallBand"/> · <see cref="AddBossHallPedestals"/>).
                //    손으로 적을 수 있는 모양이 아니고, 두께가 <b>방향마다 다른 수</b>여서다.

                // ---- 잔해 띠 — <b>벽 밑동을 두르다가 문 앞에서만 끊긴다</b> --------------
                //
                // <b>이것이 이 맵의 길 찾기 장치다.</b> 방이 벽으로 닫혀 있어 다음 방이 보이지
                // 않는데, 실내는 태양광 밖이라(<c>BattleStageDressing</c> 의 rendering layer)
                // 화면에 남는 것이 불빛 웅덩이 두셋뿐이다 — <b>벽도 문도 어둠에 있다.</b>
                // 게임 카메라로 찍어 보면 그중 가장 밝은 것이 하필 <b>방금 나온 통로</b>라
                // 시선이 뒤로 끌리고, 18×18m 짜리 ③④⑤ 는 서로 <b>같은 그림</b>이 된다
                // (실측 2026-08-06 — 화로 하나 + 벽 횃불 둘 + 통로 등불 짝이 방 어휘의 전부였다).
                //
                // 그래서 <b>바닥의 밀도로 길을 말한다.</b> 벽을 따라 두께 1.5~3m 로 잔해를 두르고
                // <b>문 앞에서만 끊으면</b>, 플레이어의 hero light 웅덩이(반경 약 8m)가 걷는 동안
                // "치워진 바닥 ↔ 잔해 밭" 경계선을 계속 비춘다 — <b>그 선이 끊기는 자리가 문이다.</b>
                // 스테이지 1 의 깔때기와 2 의 폭 대비가 쓴 것과 <b>같은 기계</b>이고(밀도 대비),
                // 벽으로 닫힌 실내에서 쓸 수 있는 형태로 옮긴 것뿐이다.
                //
                // <b>가운데는 비운다.</b> 띠를 두르고 남는 것이 방마다 약 14×14m 이고 그것이
                // 전투 공간이다. 두께를 여기서 더 키우지 말 것 — 규칙 ③(배치 지점 여유 1.2m)에
                // 걸리기 전에 <b>돌진형의 직선 9m</b> 가 먼저 사라진다.
                //
                // <b>어휘는 스테이지 2 의 안뜰 것을 그대로 쓴다</b>(<see cref="CoverKind.Debris"/> —
                // 넘어진 성벽 조각·버팀기둥·석주·석책, 잡초 없음). 성 <b>안</b>에서 무너진 것이라
                // 부재가 돌이고, 그래서 실내에 그대로 맞는다 — <b>새 프리팹도 새 코드 경로도
                // 들이지 않는다.</b> 막는 일은 <c>Cover</c> 박스가 하므로(드레싱에는 콜라이더가
                // 없다) "막힌 것처럼 보이는데 지나간다"가 생기지 않는다.
                //
                // <b>방향은 이 띠가 말하지 않는다</b> — 띠는 문이 <b>어디</b> 있는지만 말하고,
                // 둘 중 어느 쪽이 앞인지는 불이 말한다(<c>BattleStageDressingLayouts</c> 의
                // <c>AddGateLanterns</c> — 등불 짝을 나갈 문 입구로 당겨 앞뒤를 비대칭으로 만든다).

                // ① 문지기 홀 — 출구가 서벽이라 <b>남·동을 닫는다.</b> 북벽은 무리가 서문 앞
                //    (x 23.5~28 · z −18~−12)에 붙어 서 있어(규칙 ③) 동쪽 끝만 놓을 수 있고,
                //    서벽도 문 <b>남쪽</b>만 닫힌다. 비대칭이지만 시작 화면에서 보이는 것은
                //    남·동이라 그쪽이 값을 낸다.
                new Cover("Cover_GateRuinSW", new Vector2(23.5f, -30f), new Vector2(3f, 4f),
                    kind: CoverKind.Debris),
                new Cover("Cover_GateRuinSE", new Vector2(38f, -30f), new Vector2(8f, 4f),
                    kind: CoverKind.Debris),
                new Cover("Cover_GateRuinE", new Vector2(40.5f, -22.75f), new Vector2(3f, 5.5f),
                    kind: CoverKind.Debris),
                new Cover("Cover_GateRuinNE", new Vector2(40.25f, -9.5f), new Vector2(3.5f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_GateRuinW", new Vector2(23.5f, -23.25f), new Vector2(3f, 5.5f),
                    kind: CoverKind.Debris),

                // ② 대회랑 — 동에서 서로 지나가는 방이라 <b>북·남을 18m 통짜로</b> 닫는다.
                //    남는 것이 z −20~−14 의 6m 띠, 곧 <b>통로 폭 그대로</b>다 — 방이 복도로
                //    이어지는 것이 바닥에서 읽힌다(스테이지 2 가 폭으로 한 것과 같은 판단).
                new Cover("Cover_CloisterRuinN", new Vector2(6f, -9.5f), new Vector2(18f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CloisterRuinS", new Vector2(6f, -24.5f), new Vector2(18f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CloisterRuinSW", new Vector2(-1.5f, -21.5f), new Vector2(3f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CloisterRuinSE", new Vector2(13.5f, -21.5f), new Vector2(3f, 3f),
                    kind: CoverKind.Debris),

                // ③ 모서리 방 — <b>꺾이는 방이고, 북벽의 서쪽 절반만 뚫려 있다.</b> 동쪽에서
                //    들어와 벽을 따라가면 막히므로, 북벽의 <b>막힌 두 구간</b>(x −27~−21 ·
                //    −15~−9)을 닫아 가운데 6m 만 남긴다 — 이 방에서 가장 중요한 두 장이다.
                new Cover("Cover_CornerRuinNW", new Vector2(-24f, -9.25f), new Vector2(6f, 2.5f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CornerRuinNE", new Vector2(-12f, -9.5f), new Vector2(6f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CornerRuinE", new Vector2(-11f, -12.5f), new Vector2(4f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CornerRuinSE", new Vector2(-11f, -21.5f), new Vector2(4f, 2f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CornerRuinS", new Vector2(-16.5f, -24.5f), new Vector2(7f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_CornerRuinSW", new Vector2(-25f, -24.25f), new Vector2(4f, 3.5f),
                    kind: CoverKind.Debris),

                // ④ 석관실 — 남에서 북으로 곧게 지나간다. 좌우 띠가 기존 관 넷을 <b>이어</b>
                //    한 줄이 되고, 북·남 벽은 문 좌우 밑동만 닫아 x −21~−15 를 남긴다.
                //    띠의 어휘에 넘어진 석주가 들어 있어 <b>관 복도</b>의 그림이 여기서 나온다.
                new Cover("Cover_TombRuinSW", new Vector2(-24f, -1f), new Vector2(6f, 2f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinSE", new Vector2(-12f, -1.2f), new Vector2(6f, 1.6f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinW", new Vector2(-25.5f, 3f), new Vector2(3f, 6f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinW2", new Vector2(-25.5f, 10.5f), new Vector2(3f, 2f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinE", new Vector2(-10.5f, 7f), new Vector2(3f, 8f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinNW", new Vector2(-24f, 15.2f), new Vector2(6f, 1.6f),
                    kind: CoverKind.Debris),
                new Cover("Cover_TombRuinNE", new Vector2(-12f, 15.2f), new Vector2(6f, 1.6f),
                    kind: CoverKind.Debris),

                // ⑤ 예배당 — <b>출구가 서벽인데 유일한 큰 물건(동상·제단)이 북벽에 있다.</b>
                //    잘못된 방향을 가리키던 것을 띠로 뒤집는다: 북벽 띠를 제단 <b>양옆</b>에만
                //    두어 제단이 액자에 들어가 "막힌 끝"으로 읽히게 하고, 서벽은 문(z 28~34)
                //    <b>위·아래만</b> 닫아 거기만 뚫려 있게 한다. 동벽은 통짜로 닫는다 —
                //    보스 홀이 서쪽으로 옮겨 가며(2026-08-07) 동·서 띠의 역할이 뒤집혔다.
                new Cover("Cover_ChapelRuinSW", new Vector2(-24f, 23f), new Vector2(6f, 2f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinSE", new Vector2(-12f, 23f), new Vector2(6f, 2f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinE", new Vector2(-10.5f, 31f), new Vector2(3f, 10f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinNW", new Vector2(-24f, 38.5f), new Vector2(6f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinNE", new Vector2(-12f, 38.5f), new Vector2(6f, 3f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinWS", new Vector2(-25.5f, 26f), new Vector2(3f, 4f),
                    kind: CoverKind.Debris),
                new Cover("Cover_ChapelRuinWN", new Vector2(-25.5f, 35.5f), new Vector2(3f, 3f),
                    kind: CoverKind.Debris),
            }),

            Ramps = System.Array.Empty<Ramp>(),

            Paths = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5) },

            // <b>성문 안쪽 7m.</b> 스테이지 2 가 렌더 비교로 찾아 둔 자리를 그대로 옮겼다 —
            // 문이 시작점에서 4.5m 보다 가까우면 카메라→플레이어 선분이 아치를 관통하고,
            // 9m 보다 멀면 화면 아래로 잘려 나간다. 정남을 피해 <b>남 7m · 동 3m</b> 인 것도
            // 같은 이유다(높은 점일수록 화면에서 왼쪽 위로 밀린다).
            //
            // yaw 가 북인 것이 <b>스테이지 1·2 와 이어지는 지점</b>이다 — 세 맵 모두 문을
            // 등지고 북을 보며 시작한다.
            PlayerStart = new Vector3(31f, 0f, -25f),
            PlayerStartYaw = 0f,   // 북(+Z)을 본다 = 성문을 등진 방향

            // 보스 홀 서벽의 성문(<c>Gate_Keep</c>, x −61) 바로 앞 1.55m — 북벽 시절
            // 손으로 잡아 되먹인 규약(2026-08-06) 그대로다: 성문 코앞, yaw 는 문과
            // 같은 축(동서 = 90°). 포탈 면이 카메라를 정면으로 보지 않는 대신
            // "이 문으로 나간다"가 문과 한 덩어리로 읽힌다.
            //
            // <b>이만큼 붙일 수 있는 것은 서벽이 카메라 반대편이기 때문이다.</b> 동벽
            // 배치(2026-08-07 오전)에서는 성문이 제 앞 몇 m 를 가려, 포탈을 문에서 7m
            // 떼어야(x 24 → 20 → 18) 겨우 안 가려졌다(실측 렌더). 그 실패가 방을
            // 서쪽으로 옮긴 이유다 — <see cref="BossHallCenter"/> 참조. 정서는 불기둥
            // 150°·210° 의 정확히 한가운데라(<see cref="BossHallGateAngle"/>) 불기둥이
            // 포탈을 막지 않고, 좌우에서 길을 지키는 구도가 된다.
            Portal = new Vector3(-59.45f, 0f, 31f),
            PortalYaw = 90f,
            LootDropCount = 4,
            // 예배당에서 보스 홀로 들어가는 좁은 목. 마지막 큰 전투 직전 확정 보급이다.
            HealthPotionPickups = new[] { new Vector3(-30f, 0f, 31f) },
        };
    }

    // ---- 접근자 ------------------------------------------------------------

    static Layout[] cached;

    public static Layout[] All
    {
        get
        {
            cached ??= new[] { BuildStage1(), BuildStage2(), BuildStage3() };
            return cached;
        }
    }

    public static Layout Get(int stage) => All[Mathf.Clamp(stage, 1, All.Length) - 1];

    public static int StageCount => All.Length;

    // ---- 자기 검증 ---------------------------------------------------------

    /// <summary>
    /// 설계가 스스로 정한 규칙을 지키는지 검사한다. <b>눈으로 재지 않고 기계가 확인한다</b> —
    /// 좌표를 손으로 옮길 때마다 24m 이격과 오클루전을 다시 계산하는 것은 사람이 못 한다.
    /// </summary>
    /// <returns>위반 목록. 비어 있으면 통과.</returns>
    public static List<string> Validate(Layout layout)
    {
        List<string> problems = new();

        // ⓪ 편성이 자리 수 안에 들어오는가. <b>다른 규칙보다 먼저 본다</b> — 아래 ③ 이
        //    Squad 길이만큼 SpawnPattern 을 인덱싱하므로, 넘치면 검증이 예외로 죽어
        //    "규칙 위반 3건" 대신 스택 트레이스가 나온다.
        foreach (Zone zone in layout.Zones)
        {
            if (zone.Squad.Length == 0)
            {
                problems.Add(
                    $"{zone.Name}: 편성이 비었다. 적 없는 구역은 클리어 판정에 아무 " +
                    "기여도 하지 않으므로 구역일 이유가 없다.");
            }
            else if (zone.Squad.Length > zone.Pattern.Length)
            {
                problems.Add(
                    $"{zone.Name}: 편성 {zone.Squad.Length}기가 배치 자리 " +
                    $"{zone.Pattern.Length}개를 넘는다. 자리를 먼저 추가하고" +
                    "(공유 자리라면 열두 구역 전부에 대해 ③ 을 통과해야 한다) 늘려라.");
            }
        }

        if (problems.Count > 0)
            return problems;

        // ① 모든 구역 쌍이 24m 이상 떨어져 있는가.
        //    인접 쌍만이 아니라 모든 쌍이다 — 어그로는 연결 관계를 모르고 거리만 본다.
        for (int i = 0; i < layout.Zones.Length; i++)
        {
            for (int j = i + 1; j < layout.Zones.Length; j++)
            {
                float distance = Vector2.Distance(
                    layout.Zones[i].Center, layout.Zones[j].Center);
                if (distance < MinZoneSeparation)
                {
                    problems.Add(
                        $"구역 이격 미달: {layout.Zones[i].Name} ↔ {layout.Zones[j].Name} " +
                        $"= {distance:0.0}m (최소 {MinZoneSeparation}m). " +
                        "어그로가 연쇄로 터져 각개격파 판단이 사라진다.");
                }
            }
        }

        // ② 구역 중심에서 남동쪽으로 볼 때, 시선을 덮는 구조물이 있는가.
        //    검사 대상은 사람이 올라가는 단(Platform)과 경계벽이다.
        foreach (Zone zone in layout.Zones)
        {
            Vector3 eye = new(zone.Center.x, zone.Height, zone.Center.y);

            foreach (Platform platform in layout.Platforms)
            {
                // 구역 자신을 떠받치는 단은 건너뛴다.
                if (Mathf.Approximately(platform.Height, zone.Height) &&
                    Contains(platform, zone.Center))
                {
                    continue;
                }

                float clearance = OcclusionClearance(
                    eye, platform.Center, platform.Size, platform.Height);
                if (clearance < 0f)
                {
                    problems.Add(
                        $"오클루전: {zone.Name} 에서 {platform.Name} 이(가) 카메라 시선을 " +
                        $"{-clearance:0.0}m 만큼 덮는다.");
                }
            }
        }

        // ③ 엄폐물이 적 배치 지점을 덮지 않는가.
        //    덮으면 그 적은 블록 안에서 시작해 NavMesh 에 올라가지 못하고, 그 사실은
        //    베이크한 뒤 경로를 계산해 봐야만 드러난다. 여기서 미리 막는다.
        if (layout.Covers != null)
        {
            const float clearance = 1.2f;   // 에이전트 반지름(0.5) + 여유

            foreach (Zone zone in layout.Zones)
            {
                // 그 구역이 <b>실제로 쓰는</b> 자리만 본다. 안 쓰는 자리가 엄폐물에 걸리는
                // 것은 문제가 아니고, 전부 검사하면 편성을 늘릴 수 없는 구역이 생긴다.
                for (int i = 0; i < zone.Squad.Length; i++)
                {
                    Vector3 spawn = SpawnPosition(zone, i);
                    Vector2 flat = new(spawn.x, spawn.z);

                    foreach (Cover cover in layout.Covers)
                    {
                        // 다른 층에 있으면 겹칠 수 없다.
                        if (!Mathf.Approximately(cover.Ground, zone.Height))
                            continue;

                        Vector2 delta = flat - cover.Center;
                        float overlapX = cover.Size.x * 0.5f + clearance - Mathf.Abs(delta.x);
                        float overlapZ = cover.Size.y * 0.5f + clearance - Mathf.Abs(delta.y);
                        if (overlapX > 0f && overlapZ > 0f)
                        {
                            problems.Add(
                                $"배치 지점 막힘: {cover.Name} 이(가) {zone.Name}/Spawn_{i + 1:00} " +
                                $"({flat.x:0.0}, {flat.y:0.0}) 을 덮는다. " +
                                "그 적은 NavMesh 에 올라가지 못한다.");
                        }
                    }
                }
            }
        }

        // ④ 엄폐물이 경사로를 막지 않는가. 경사로가 막히면 고지대가 통째로 닫혀
        //    "진입로 2개 이상"(§7-3)이 무너지는데, 이것도 베이크 뒤에야 드러난다.
        if (layout.Covers != null)
        {
            foreach (Ramp ramp in layout.Ramps)
            {
                Vector2 low = new(ramp.Low.x, ramp.Low.z);
                Vector2 high = new(ramp.High.x, ramp.High.z);

                foreach (Cover cover in layout.Covers)
                {
                    // 경사로를 따라 조밀하게 짚어 가며 엄폐물 사각형과 겹치는지 본다.
                    const int steps = 24;
                    bool blocked = false;
                    for (int s = 0; s <= steps && !blocked; s++)
                    {
                        Vector2 point = Vector2.Lerp(low, high, s / (float)steps);
                        Vector2 delta = point - cover.Center;
                        blocked =
                            Mathf.Abs(delta.x) < cover.Size.x * 0.5f + ramp.Width * 0.5f &&
                            Mathf.Abs(delta.y) < cover.Size.y * 0.5f + ramp.Width * 0.5f;
                    }

                    if (blocked)
                    {
                        problems.Add(
                            $"경사로 막힘: {cover.Name} 이(가) {ramp.Name} 위에 걸친다. " +
                            "고지대 진입로가 닫힌다.");
                    }
                }
            }
        }

        // ⑤ 전리품 수가 배치 수를 넘지 않는가. 넘으면 그 스테이지에서 §7-1 이 정한
        //    개수를 못 채우고, 증강 획득 횟수(§5-3 의 한 판 12회)가 조용히 줄어든다.
        if (layout.LootDropCount > layout.EnemyCount)
        {
            problems.Add(
                $"전리품 수({layout.LootDropCount})가 배치 수({layout.EnemyCount})보다 " +
                "많다. 그만큼 획득 기회가 사라진다.");
        }
        if (layout.PotionCarrierIndex < -1 ||
            layout.PotionCarrierIndex >= layout.EnemyCount)
        {
            problems.Add(
                $"물약 운반자 순번({layout.PotionCarrierIndex})이 적 배치 범위 " +
                $"0~{layout.EnemyCount - 1} 밖이다.");
        }

        // ⑥ 포탈·시작점이 경계 안에 있는가 (대충이라도 벗어나면 즉시 안다).
        Bounds bounds = new(
            new Vector3(
                (layout.TerrainMin.x + layout.TerrainMax.x) * 0.5f, 0f,
                (layout.TerrainMin.y + layout.TerrainMax.y) * 0.5f),
            new Vector3(layout.TerrainSize.x, 100f, layout.TerrainSize.y));

        if (!bounds.Contains(new Vector3(layout.PlayerStart.x, 0f, layout.PlayerStart.z)))
            problems.Add("PlayerStart 가 Terrain 범위 밖이다.");
        if (!bounds.Contains(new Vector3(layout.Portal.x, 0f, layout.Portal.z)))
            problems.Add("Portal 이 Terrain 범위 밖이다.");
        if (layout.Hazard.HasValue &&
            !bounds.Contains(new Vector3(layout.Hazard.Value.x, 0f, layout.Hazard.Value.z)))
        {
            problems.Add("Hazard 가 Terrain 범위 밖이다.");
        }
        foreach (Vector3 potion in layout.HealthPotionPickups)
        {
            if (!bounds.Contains(new Vector3(potion.x, 0f, potion.z)))
            {
                problems.Add(
                    $"체력 물약 ({potion.x:0.0}, {potion.z:0.0})이 Terrain 범위 밖이다.");
            }
        }

        // ⑩ 지면이 <b>카메라가 보는 범위</b>를 덮는가. ⑨-b 가 "드레싱 밑동이 지면 안인가"를
        //    보는 것과 다른 요건이다 — 그쪽은 5~15m 면 통과하는데, 카메라는 플레이어보다
        //    서·북으로 38m 앞의 지면까지 프레임에 담는다. 이 규칙이 없던 동안 세 맵 모두
        //    <b>가장자리로 가면 지면이 화면 안에서 끊겨</b> 맵이 덜 만들어진 것으로 보였다
        //    (실측 2026-08-02 — 스테이지 1 경계선 79곳 중 62곳, 최악은 화면의 23.65%).
        //
        //    기준점은 <b>플레이어가 갈 수 있는 자리</b>, 즉 경계 폴리곤이다. 경계를 옮기면
        //    필요한 지면도 따라 움직이므로 여기서 매번 다시 계산한다.
        //
        //    <b>실내는 빠진다.</b> 이 규칙은 "화면 가장자리가 비면 맵이 덜 만들어진 것으로
        //    보인다"는 <b>실외</b>의 사실에서 나왔다. 실내는 정반대로 <b>벽 밖이 비어 있어야</b>
        //    실내로 읽히고(<see cref="Layout.Indoor"/>), 지면 자체를 경계 폴리곤 모양으로만
        //    깔기 때문에 여기서 요구하는 사각 범위를 애초에 만족할 수가 없다.
        Rect reach = CameraGroundReach();
        Vector2 reachMin = new(float.MaxValue, float.MaxValue);
        Vector2 reachMax = new(float.MinValue, float.MinValue);
        foreach (Wall wall in layout.Walls)
        {
            foreach (Vector2 end in new[] { wall.A, wall.B })
            {
                reachMin = Vector2.Min(reachMin, end + reach.min);
                reachMax = Vector2.Max(reachMax, end + reach.max);
            }
        }

        if (!layout.Indoor &&
            (reachMin.x < layout.TerrainMin.x || reachMin.y < layout.TerrainMin.y ||
             reachMax.x > layout.TerrainMax.x || reachMax.y > layout.TerrainMax.y))
        {
            problems.Add(
                $"지면이 카메라 시야를 덮지 못한다: 경계까지 간 플레이어의 화면에는 " +
                $"({reachMin.x:0.0}~{reachMax.x:0.0}, {reachMin.y:0.0}~{reachMax.y:0.0}) 이 " +
                $"들어오는데 Terrain 은 " +
                $"({layout.TerrainMin.x:0.0}~{layout.TerrainMax.x:0.0}, " +
                $"{layout.TerrainMin.y:0.0}~{layout.TerrainMax.y:0.0}) 뿐이다. " +
                "가장자리가 화면 안에서 끊겨 맵이 잘려 보인다 — TerrainMin/Max 를 넓혀라.");
        }

        // ⑦ 경사로 각도가 CharacterController·NavMesh 양쪽 아래인가.
        foreach (Ramp ramp in layout.Ramps)
        {
            Vector3 delta = ramp.High - ramp.Low;
            float horizontal = new Vector2(delta.x, delta.z).magnitude;
            if (horizontal <= 0.01f)
            {
                problems.Add($"{ramp.Name}: 수평 이동이 없어 경사로가 아니라 벽이다.");
                continue;
            }

            float angle = Mathf.Atan2(delta.y, horizontal) * Mathf.Rad2Deg;
            if (angle > 44f)
            {
                problems.Add(
                    $"{ramp.Name}: 경사 {angle:0.0}° — NavMesh maxSlope(45°)를 넘어 " +
                    "적이 오르지 못한다.");
            }
        }

        // ⑪ 배치 지점이 시작점에서 어그로 반경 밖인가. <b>깨지면 화면에 아무것도 하기 전에
        //    맞는다</b> — 구역을 옮기거나 켜는 순간 적이 초기화되고, 그때 8m 안에 있으면
        //    그대로 달려온다. 스테이지 2·3 은 <b>포탈로 도착하는 순간</b>이 그 순간이라
        //    회피할 입력조차 못 넣는다. 눈으로는 "적이 좀 가깝네"로만 보여서, 실제로
        //    플레이해 보고서야 드러났다(2026-07-30).
        Vector2 start = new(layout.PlayerStart.x, layout.PlayerStart.z);
        foreach (Zone zone in layout.Zones)
        {
            for (int i = 0; i < zone.Squad.Length; i++)
            {
                Vector3 spawn = SpawnPosition(zone, i);
                float distance = Vector2.Distance(new Vector2(spawn.x, spawn.z), start);
                if (distance >= PlayerStartClearance)
                    continue;

                problems.Add(
                    $"시작점에 너무 가까운 배치: {zone.Name}/Spawn_{i + 1:00} 이 " +
                    $"PlayerStart 에서 {distance:0.0}m (최소 {PlayerStartClearance}m). " +
                    "어그로 반경 8m 안이면 도착하는 순간 공격받는다 — 그 구역 전용 " +
                    "Pattern 을 줘서 자리를 반대쪽으로 옮겨라.");
            }
        }

        // ⑧ 지형이 평면인가. <b>이것이 지금 세 맵의 전제</b>이고, 깨지면 조용히 깨진다 —
        //    단 하나를 되살려도 눈에는 그럴듯해 보이지만 그 순간 카메라 오클루전 · 경사로
        //    진입로 2개 · 검증기의 지형 검사가 <b>전부 평면을 전제한 채로</b> 돌게 된다.
        //    되돌리려면 이 규칙부터 지우고, 위 ②·④·⑦ 이 다시 일하게 두면 된다.
        problems.AddRange(ValidatePlanar(layout));

        // ⑨ 둘레가 성벽 한 종류로 끊김 없이 이어질 수 있는가.
        problems.AddRange(ValidatePerimeter(layout));

        return problems;
    }

    /// <summary>
    /// 둘레를 검사한다. <b>이 규칙이 있기 전에는 "성벽을 못 세우는 변"이 조용히 민짜
    /// greybox 로 남았다</b> — 스테이지 1 의 3m 꺾임 두 곳이 그렇게 노출돼 있었고, 그것을
    /// 눈으로 찾기까지 오래 걸렸다. 이제 레이아웃이 그런 변을 만들면 생성이 실패한다.
    ///
    /// <para><b>종류마다 치수가 다르므로 검사도 종류를 따른다.</b> 성벽 한 장은 14.23m 이고
    /// 바위 한 덩이는 4.99m 라, 성벽 기준(8m)을 능선에 그대로 대면 <b>세울 수 있는 변까지
    /// 막는다.</b> 이격과 바깥 면은 <see cref="PerimeterOffset"/> ·
    /// <see cref="PerimeterReach"/> 에서 가져오므로 드레싱이 실제로 세우는 자리와 같은 수다.</para>
    ///
    /// <para><b>카메라 쪽 변에 목책을 놓았는지도 여기서 잡는다</b>(⑨-c) — 4.75m 라 밀지 않으면
    /// 반드시 플레이어를 덮는데, 밀면 야영지에서 떨어져 서서 뜻을 잃는다. 그러니 애초에
    /// 그런 변에는 다른 종류를 쓰라고 여기서 말해 주는 편이 낫다.</para>
    /// </summary>
    static List<string> ValidatePerimeter(Layout layout)
    {
        List<string> problems = new();

        for (int i = 0; i < layout.Walls.Length; i++)
        {
            Wall wall = layout.Walls[i];
            if (wall.Kind == WallKind.Railing)
                continue;

            // ⑨-a 그 종류의 한 장/한 덩이가 들어갈 만큼 긴가.
            float minRun = MinPerimeterRun(wall.Kind);
            if (wall.Length < minRun)
            {
                problems.Add(
                    $"{wall.Kind} 변이 너무 짧다: Wall_{i:00} = {wall.Length:0.0}m " +
                    $"(최소 {minRun}m). 한 장을 밀어 넣으면 무늬가 찌그러지고, " +
                    "안 세우면 민짜 greybox 가 그대로 보인다.");
            }

            // ⑨-b 밀어낸 드레싱의 바깥 면이 Terrain 안에 들어오는가. 넘치면 밑동이
            //     지면 밖으로 나가 <b>허공에 뜬 것으로 보인다</b>(스테이지 1 감시탑에서
            //     한 번 겪었다). 이격이 0 인 변도 두께는 나가므로 같이 본다.
            float offset = PerimeterOffset(wall);
            float needed = PerimeterReach(wall);
            Vector2 outward = wall.Outward;
            Vector2[] ends = { wall.A, wall.B };

            foreach (Vector2 end in ends)
            {
                Vector2 far = end + outward * needed;
                if (far.x < layout.TerrainMin.x || far.x > layout.TerrainMax.x ||
                    far.y < layout.TerrainMin.y || far.y > layout.TerrainMax.y)
                {
                    problems.Add(
                        $"Terrain 여유 부족: Wall_{i:00}({wall.Kind}) 을 {offset:0.00}m 밀면 " +
                        $"바깥면이 ({far.x:0.0}, {far.y:0.0}) 까지 가는데 Terrain 이 " +
                        $"({layout.TerrainMin.x:0.0}~{layout.TerrainMax.x:0.0}, " +
                        $"{layout.TerrainMin.y:0.0}~{layout.TerrainMax.y:0.0}) 뿐이다. " +
                        "TerrainMin/Max 를 넓혀라.");
                    break;
                }
            }

            // ⑨-c 목책을 카메라 쪽 변에 놓지 않았는가.
            if (wall.Kind == WallKind.Palisade &&
                SightSlopeTowardFace(-wall.Outward) > 0.0001f)
            {
                problems.Add(
                    $"목책이 카메라 쪽 변에 있다: Wall_{i:00}. " +
                    $"{PalisadeHeight}m 라 밀지 않으면 플레이어를 덮고, 밀면 진영에서 " +
                    "떨어져 서서 \"우리가 세운 것\"으로 안 읽힌다 — " +
                    $"{WallKind.Crag} 를 쓰거나 변의 방향을 바꿔라.");
            }

            // ⑨-d 능선 배율이 이 변의 시선을 넘지 않는가. <b>배율은 둘레 전체가 한 값</b>이므로
            //     (<see cref="CragScale"/>) 변마다 낮춰 피할 수가 없다 — 넘는 변이 하나라도
            //     있으면 그 값 자체가 틀린 것이고, 여기서 그걸 말해 준다.
            if (wall.Kind == WallKind.Crag)
            {
                float slope = SightSlopeTowardFace(-wall.Outward);
                if (slope > 0.0001f)
                {
                    float crestDistance =
                        PlayerMinCenterDistance + CragOffset(wall) + CragPush(wall);
                    float allowed = slope * crestDistance;

                    if (CragHeight > allowed)
                    {
                        problems.Add(
                            $"능선이 너무 크다: Wall_{i:00} 에서 높이 {CragHeight:0.00}m 는 " +
                            $"이 변의 시선 한계 {allowed:0.00}m 를 넘는다 " +
                            $"(이격 {CragOffset(wall):0.00} + 밀어냄 {CragPush(wall):0.00}). " +
                            $"CragScale({CragScale}) 을 " +
                            $"{allowed / RockHeight:0.00} 아래로 내려라 — " +
                            "변마다 다른 배율을 쓰면 같은 능선의 크기가 흔들려 조잡해 보인다.");
                    }
                }
            }
        }

        return problems;
    }

    /// <summary>
    /// 평면 전제를 검사한다. 타입(<see cref="Platform"/> · <see cref="Ramp"/>)과 생성 코드는
    /// <b>일부러 남겨 두었으므로</b> — 되돌릴 여지를 없애지 않으려고 — 데이터가 비어 있는지는
    /// 이렇게 따로 확인해야 한다.
    /// </summary>
    static List<string> ValidatePlanar(Layout layout)
    {
        List<string> problems = new();

        if (layout.Platforms.Length > 0)
        {
            problems.Add(
                $"평면 전제 위반: 단(Platform)이 {layout.Platforms.Length}개 있다 " +
                $"({string.Join(", ", System.Array.ConvertAll(layout.Platforms, p => p.Name))}).");
        }

        if (layout.Ramps.Length > 0)
        {
            problems.Add(
                $"평면 전제 위반: 경사로(Ramp)가 {layout.Ramps.Length}개 있다 " +
                $"({string.Join(", ", System.Array.ConvertAll(layout.Ramps, r => r.Name))}).");
        }

        foreach (Zone zone in layout.Zones)
        {
            if (!Mathf.Approximately(zone.Height, 0f))
                problems.Add($"평면 전제 위반: {zone.Name}.Height = {zone.Height:0.##}m.");
        }

        if (layout.Covers != null)
        {
            foreach (Cover cover in layout.Covers)
            {
                if (!Mathf.Approximately(cover.Ground, 0f))
                    problems.Add($"평면 전제 위반: {cover.Name}.Ground = {cover.Ground:0.##}m.");
            }
        }

        if (!Mathf.Approximately(layout.PlayerStart.y, 0f))
            problems.Add($"평면 전제 위반: PlayerStart.y = {layout.PlayerStart.y:0.##}m.");

        if (!Mathf.Approximately(layout.Portal.y, 0f))
            problems.Add($"평면 전제 위반: Portal.y = {layout.Portal.y:0.##}m.");

        if (layout.Hazard.HasValue && !Mathf.Approximately(layout.Hazard.Value.y, 0f))
            problems.Add($"평면 전제 위반: Hazard.y = {layout.Hazard.Value.y:0.##}m.");

        return problems;
    }

    static bool Contains(Platform platform, Vector2 point)
    {
        Vector2 delta = point - platform.Center;
        return Mathf.Abs(delta.x) <= platform.Size.x * 0.5f &&
               Mathf.Abs(delta.y) <= platform.Size.y * 0.5f;
    }

    /// <summary>
    /// 구조물이 시선 아래로 얼마나 여유를 두는지. 음수면 그만큼 덮는다.
    ///
    /// <para>구조물의 <b>가장 카메라 쪽 모서리</b>를 기준으로 본다 — 그 지점이 시선에 가장
    /// 가깝기 때문이다. 눈보다 남동쪽에 있지 않으면(= 카메라 반대편이면) 애초에 가릴 수 없다.</para>
    /// </summary>
    static float OcclusionClearance(Vector3 eye, Vector2 center, Vector2 size, float height)
    {
        // 구조물의 네 모서리 중 카메라 방향으로 가장 먼(= 시선에 가장 가까운) 것을 찾는다.
        float best = float.NegativeInfinity;
        Vector2 half = size * 0.5f;

        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector2 corner = center + new Vector2(half.x * sx, half.y * sz);
                Vector2 toCorner = corner - new Vector2(eye.x, eye.z);
                float along = Vector2.Dot(toCorner, CameraDirection);
                if (along > best)
                    best = along;
            }
        }

        // 카메라 반대편이면 시선 밖이라 가릴 수 없다.
        if (best <= 0.01f)
            return float.PositiveInfinity;

        float sightHeight = eye.y + OcclusionSlope * best;
        return sightHeight - height;
    }
}
