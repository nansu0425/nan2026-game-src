using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ⑥ 보스 홀의 <b>봉쇄</b> — 적이 전멸한 뒤 플레이어가 방에 들어서면 문이 막히고,
/// 불이 라임으로 넘어가며, 방 밖이 화면에서 사라진다.
///
/// <para><b>조건이 둘인 이유.</b> 전멸만으로 잠그면 플레이어가 아직 통로에 있을 때
/// 문이 닫혀 <b>들어갈 수 없게</b> 되고, 진입만으로 잠그면 아직 싸울 적이 남았는데
/// 갇힌다. 그래서 전멸이 <see cref="Arm"/> 로 <b>무장</b>만 하고, 실제 발동은
/// 플레이어가 방 안으로 들어온 순간이다. 원거리로 밖에서 정리했을 수 있으므로
/// 이 둘은 순서가 정해져 있지 않다.</para>
///
/// <para><b>바깥을 지우는 방법은 렌더러 끄기다 — 벽 높이를 건드리지 않는다.</b>
/// 실내는 이미 벽 바깥에 검은 껍질을 두르고 있어(<c>BattleStageGreyboxSetup</c> 의
/// <c>BuildWallShell</c>) 방 안에서 보면 벽 너머가 검다. 새는 곳은 <b>문 구멍 하나</b>뿐이라,
/// 거기에 검은 판(<see cref="shade"/>)을 세우고 원 밖 렌더러·광원을 끄면 바깥이
/// 통째로 사라진다. 껍질을 높이는 방법도 있었지만 그러면 플레이어가 방 가장자리에
/// 섰을 때 <b>카메라와 플레이어 사이</b>에 껍질이 들어와 플레이어를 가린다.</para>
///
/// <para><b>방 안의 불은 여섯만 남는다.</b> 이름이 <see cref="soulPrefix"/> 로 시작하는
/// 불은 광원도 불꽃도 라임으로 넘어가고, <b>나머지 주황 불은 꺼진다</b> — 벽 횃불 여섯과 문 안쪽
/// 등불 둘이다(<see cref="CacheDoused"/>). 둘 다 남겨 두면 라임과 주황이 같은 방에서
/// 섞여 "불이 바뀌었다"가 아니라 "초록 조명이 하나 더 켜졌다"로 읽힌다 — 봉쇄가
/// 방의 성격을 바꾸는 사건이 되려면 <b>먼저 있던 불이 죽어야</b> 한다.</para>
///
/// <para><b>방 밖은 이 목록에 없다.</b> 밖은 <see cref="CacheOutside"/> 가 통째로 끄므로
/// 문턱 등불도 함께 사라진다 — "문턱까지는 성"이라는 대비는 봉쇄 <b>전</b>에만 있고,
/// 봉쇄 뒤에는 방 하나만 남는다.</para>
///
/// <para><b>보스가 죽으면 불만 되감긴다</b>(<see cref="RestoreFires"/>). 라임이 빠지고
/// 주황 여덟이 도로 켜지며 바닥 문양도 식는다 — 방을 넘겨받았던 것이 물러나는 그림이다.
/// <b>문·검은 판·바닥 판·방 밖은 그대로 둔다</b>: 그것들은 "이 방에 갇혔다"를 만드는
/// 장치고, 출구는 어차피 방 <b>안</b>의 포탈이라(<see cref="BossHallEncounter"/>) 열
/// 이유가 없다. 판을 처음부터 다시 밟는 <see cref="ResetLockdown"/> 과 여기가 갈리는
/// 지점이 그것이다 — 저쪽은 봉쇄를 <b>없던 일로</b> 하고, 이쪽은 봉쇄된 방에서 불만
/// 되돌린다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class BossHallLockdown : MonoBehaviour
{
    [Header("문")]
    [Tooltip("올라오는 돌문. 시작 위치가 '내려간 상태'다")]
    [SerializeField] Transform slab;

    [Tooltip("돌문 뒤의 검은 판. 통로를 시야에서 지운다 — 잠길 때만 켠다")]
    [SerializeField] Renderer shade;

    [Tooltip("돌문이 올라오는 높이(m)")]
    [SerializeField] float slabRise = 4.4f;

    [Tooltip("돌문이 다 올라오는 데 걸리는 시간(초)")]
    [SerializeField] float riseSeconds = 0.8f;

    [Header("방")]
    [Tooltip("구역 로컬 기준 방 중심(x, z)")]
    [SerializeField] Vector2 roomCenter;

    [Tooltip("이 반지름 밖의 렌더러·광원을 잠길 때 끈다")]
    [SerializeField] float roomRadius = 13f;

    [Tooltip("구역 로컬 기준 돌문 바깥면의 x. 이보다 통로 쪽(x 가 큰 쪽)은 반지름과 무관하게 방 밖")]
    [SerializeField] float doorOuterX;

    [Tooltip("구역 전체를 덮는 바닥. 잠길 때 렌더러만 끈다(콜라이더는 그대로)")]
    [SerializeField] Renderer fullFloor;

    [Tooltip("보스 홀만 덮는 바닥. 잠길 때 켠다")]
    [SerializeField] Renderer bossFloor;

    [Header("바닥 문양")]
    [Tooltip("보스 홀 바닥의 원형 문양. 봉쇄 전에는 발광이 꺼져 있다")]
    [SerializeField] Renderer sigil;

    /// <remarks>
    /// 3 으로 시작했다가 0.6 으로 내렸다(2026-08-07, play mode 실측). 3 에서는 중앙 로제트가
    /// 하얗게 타서 <b>그 위에 선 플레이어가 묻혔고</b> 룬도 라임이 아니라 흰색으로 포화됐다 —
    /// 보스방 한가운데는 보스와 플레이어가 겹치는 자리라 여기가 타면 전투가 안 보인다.
    /// 정착값이 0.6 이어도 <see cref="sigilOvershoot"/> 가 차오르는 중에 1.5배까지 밀어
    /// 올리므로 등장 순간은 충분히 세다.
    /// </remarks>
    [Tooltip("발광 세기(HDR 배수). 0 이면 문양이 끝까지 죽어 있다")]
    [SerializeField] float sigilIntensity = 0.6f;

    [Tooltip("차오르는 중의 최대 초과분. 0 이면 오버슈트 없이 곧장 정착한다")]
    [SerializeField] float sigilOvershoot = 2f;

    [Header("불")]
    [Tooltip("이 접두사로 시작하는 프롭의 광원·불꽃만 색이 바뀐다")]
    [SerializeField] string soulPrefix = "Soul_";

    [Tooltip("봉쇄 뒤의 불 색 — Sevarog 룬 발광 실측값 계열")]
    [SerializeField] Color soulColor = new(0.80f, 1.00f, 0.15f, 1f);

    [Tooltip("색이 넘어가는 데 걸리는 시간(초)")]
    [SerializeField] float tintSeconds = 1.2f;

    /// <remarks>
    /// 방 안 광원 열넷 중 여덟이 빠지므로 그냥 두면 방이 <b>어두워지기만</b> 한다.
    /// 남는 여섯을 밀어 올려야 "불이 줄었다"가 아니라 "여섯 기둥이 방을 넘겨받았다"가 된다.
    /// </remarks>
    [Tooltip("봉쇄 뒤 불기둥 광원의 세기 배율. 1 이면 원래 세기 그대로다")]
    [SerializeField] float soulIntensityBoost = 1.6f;

    /// <remarks>
    /// <b>왜 파티클 색만으로는 안 되는가.</b> 불꽃 몸통 텍스처(<c>LargeFlame01</c>)의 밝은
    /// 부분이 <b>주황</b>이고(실측 — 색상 17.7° · 채도 0.98) 셰이더가 곱셈이라, <see
    /// cref="soulColor"/> 를 아무리 라임으로 줘도 곱한 결과에는 텍스처의 붉은 채널이 그대로
    /// 남는다. 그래서 광원만 라임이고 <b>불꽃은 주황</b>이었다. 곱셈으로는 텍스처에 없는
    /// 초록을 만들 수 없다.
    ///
    /// <para>그 붉은 채널을 <b>렌더러 쪽에서</b> 누른다 — 텍스처의 밝기 구조(밝은 심지 ·
    /// 옅은 가장자리)는 그대로 남으므로 색만 바뀌고 <b>여전히 불로 읽힌다.</b> 셰이더의
    /// ColorMode 를 Color 로 바꾸는 길도 있었지만, 그쪽은 명도만 텍스처에서 가져오고
    /// 채도를 균일하게 덮어써 <b>창백하게 씻긴 연기</b>가 됐다(실측 A/B).</para>
    /// </remarks>
    [Tooltip("봉쇄 뒤 불꽃 몸통에 곱하는 색 배율. 붉은 채널을 눌러 텍스처의 주황을 걷어낸다")]
    [SerializeField] Color soulFlameTintScale = new(0.25f, 2f, 2f, 1f);

    /// <remarks>
    /// 이 이름의 파티클에는 색 배율을 걸지 않는다 — 불씨 텍스처는 중립이라
    /// (<c>Default-Particle</c>) <see cref="soulColor"/> 를 곱하는 것만으로 이미 라임이 되고,
    /// 여기에 배율까지 곱하면 타 버린다. 생성기의 <c>BattleStageDressing.EmberSystemName</c>
    /// 과 같아야 한다.
    /// </remarks>
    [Tooltip("불씨 파티클의 이름. 이쪽은 색 배율에서 빠진다")]
    [SerializeField] string emberSystemName = "FireEmbers";

    /// <remarks>
    /// <see cref="tintSeconds"/> 보다 짧게 둔다 — 주황이 먼저 죽고 라임이 그 자리를
    /// 채우는 순서라야 <b>넘겨받는</b> 것으로 읽힌다. 같으면 그냥 색이 섞인다.
    /// </remarks>
    [Header("꺼지는 불")]
    [Tooltip("방 안의 주황 불이 꺼지는 데 걸리는 시간(초)")]
    [SerializeField] float douseSeconds = 0.8f;

    /// <summary>전멸이 있었는가. <see cref="Arm"/> 가 세운다.</summary>
    bool armed;

    /// <summary>
    /// 이미 잠겼는가. 한 번 잠기면 <see cref="ResetLockdown"/> 전까지 풀리지 않는다 —
    /// 보스 처치가 되감는 것은 불뿐이라(<see cref="RestoreFires"/>) 이 값은 그대로 선다.
    /// </summary>
    bool locked;

    float lockedAt;

    /// <summary>불을 봉쇄 전으로 되감는 중인가. <see cref="RestoreFires"/> 가 세운다.</summary>
    bool restoring;

    float restoreAt;

    Vector3 slabDown;
    Vector3 slabUp;

    readonly List<Light> soulLights = new();
    readonly List<Color> soulLightFrom = new();
    readonly List<float> soulLightIntensityFrom = new();
    readonly List<ParticleSystem> soulFlames = new();
    readonly List<Color> soulFlameFrom = new();

    /// <summary>불꽃 <b>몸통</b> 렌더러와 그 머티리얼의 원래 색. 불씨는 여기 없다.</summary>
    readonly List<ParticleSystemRenderer> soulFlameBodies = new();
    readonly List<Color> soulFlameBodyFrom = new();

    /// <summary>봉쇄와 함께 꺼질 방 안의 주황 광원과 그 원래 세기.</summary>
    readonly List<Light> dousedLights = new();
    readonly List<float> dousedLightFrom = new();
    readonly List<bool> dousedLightEnabledFrom = new();

    /// <summary>같은 프롭의 불꽃. 광원과 <b>같은 곡선</b>으로 사라진다.</summary>
    readonly List<ParticleSystem> dousedFlames = new();
    readonly List<ParticleSystemRenderer> dousedFlameRenderers = new();
    readonly List<Color> dousedFlameTintFrom = new();
    readonly List<bool> dousedFlameEnabledFrom = new();

    Renderer[] outsideRenderers;
    Light[] outsideLights;

    /// <summary>
    /// 방 밖 렌더러·광원이 <b>봉쇄 전에 켜져 있었는가</b>. 되감을 때 이 값으로 되돌린다.
    ///
    /// <para><b>일괄로 켜면 안 된다.</b> 여기 모인 것 중에는 <b>원래부터 꺼져 있어야 하는
    /// 것</b>이 있다 — MedCastle 프리팹이 덮은 자리의 greybox 상자를 <c>BattleStageDressing</c>
    /// 이 꺼 두기 때문이다(실측: 스테이지 3 에 158개). 잠글 때는 전부 끄면 그만이라 이 구분이
    /// 필요 없었지만, 되감을 때 <c>true</c> 를 일괄 대입하면 그 76개가 되살아나 성벽·엄폐물
    /// 프리팹 앞에 민짜 상자가 다시 그려진다.</para>
    /// </summary>
    bool[] outsideRendererEnabledFrom;
    bool[] outsideLightEnabledFrom;

    /// <summary>
    /// 불꽃 렌더러에 얹는 색. <b>인스턴스 머티리얼을 만들지 않으려고</b> 프로퍼티 블록을
    /// 쓴다 — 여기서 바꾸는 것은 키워드가 아니라 값 하나뿐이라 문양
    /// (<see cref="sigilMaterial"/>) 이 사본을 떠야 했던 이유가 여기에는 없다.
    /// </summary>
    MaterialPropertyBlock flameTint;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int LegacyColorId = Shader.PropertyToID("_Color");

    /// <summary>
    /// 문양 발광을 얹을 <b>런타임 사본</b>. <see cref="Renderer.material"/> 은 첫 접근에서
    /// 사본을 만들어 주므로 공유 에셋은 더러워지지 않는다 — 플레이 중에 바꾼 값이 씬을
    /// 나가도 남거나 git diff 로 새어 나가지 않는다.
    ///
    /// <para><b>프로퍼티 블록으로는 안 된다.</b> emission 은 <c>_EMISSION</c> 키워드가 꺼져
    /// 있으면 셰이더가 계산 자체를 건너뛰는데, 그 키워드는 <b>머티리얼에 달려 있어</b>
    /// 프로퍼티 블록으로 켤 수 없다. 게다가 URP 의 머티리얼 후처리가 에디터에서 이 키워드를
    /// 반복해서 도로 끄므로(2026-08-07 실측 — 켜서 저장해도 잠시 뒤 다시 꺼져 있었다)
    /// 에셋 쪽 상태를 믿을 수 없다. 사본에서 직접 켜면 <b>에디터의</b> 그 불안정성과
    /// 무관해진다.</para>
    ///
    /// <para><b>빌드는 별개다 — 여기서 켠다고 켜지지 않는다.</b> <c>_EMISSION</c> 은
    /// <c>shader_feature_local_fragment</c> 라, 빌드에는 머티리얼 에셋이 켜 놓은 조합만
    /// 들어간다. 런타임에만 켜는 이 방식은 그 수집을 빠져나가므로 variant 가 통째로
    /// stripping 되고, 그러면 아래 <see cref="EnableKeyword"/> 가 <b>켤 대상이 없어</b>
    /// 에디터에서만 빛나고 빌드에서는 문양이 검게 남는다(2026-08-07 WebGL 배포본에서 실제로
    /// 그랬다). 그 variant 는 <c>Assets/Settings/BattleShaderVariants.shadervariants</c> 가
    /// 붙잡아 둔다 — 이 연출은 그 등록에 의존하므로, 지우거나 조명 구성을 바꾸면 같이
    /// 다시 수집해야 한다.</para>
    /// </summary>
    Material sigilMaterial;

    public bool Locked => locked;

    /// <summary>
    /// 방이 <b>잠기는 순간</b> 1회 발행된다. 봉쇄는 이 방에서 일어나는 다른 일의 신호이기도
    /// 하다 — <see cref="BossHallEncounter"/> 가 이것을 보스 등장의 방아쇠로 쓴다.
    ///
    /// <para><see cref="Locked"/> 를 매 프레임 보는 것과 다르다. 이 컴포넌트는 재도전에
    /// 대비해 <see cref="ResetLockdown"/> 로 되감기므로, 상태를 폴링하면 "잠겨 있다"와
    /// "방금 잠겼다"를 구분하지 못한다. 방아쇠가 필요한 쪽은 <b>전이</b>를 봐야 한다.</para>
    /// </summary>
    public event Action LockedDown;

    /// <summary>
    /// 적이 전멸했다 — <b>잠글 준비만 한다.</b> 실제 봉쇄는 플레이어가 방에 들어올 때다.
    /// <see cref="PlacedEnemyManager"/> 가 부른다.
    /// </summary>
    public void Arm() => armed = true;

    /// <summary>
    /// <see cref="Awake"/> 의 수집이 끝났는가. <see cref="ResetLockdown"/> 이 <b>수집보다
    /// 먼저</b> 불릴 수 있어서 필요하다 — 구역 루트가 켜질 때 이 컴포넌트의 <c>Awake</c> 와
    /// 다른 컴포넌트의 <c>OnEnable</c> 사이 순서는 보장되지 않는다. 아직이면 되감을 것도
    /// 없다(<c>Awake</c> 가 곧 처음 상태를 만든다).
    /// </summary>
    bool cached;

    void Awake()
    {
        if (slab != null)
        {
            slabDown = slab.localPosition;
            slabUp = slabDown + Vector3.up * slabRise;
        }

        if (shade != null)
            shade.enabled = false;

        if (sigil != null)
        {
            sigilMaterial = sigil.material;
            sigilMaterial.EnableKeyword("_EMISSION");
            sigilMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        // 꺼진 채로 시작한다 — 문양은 새겨져 있을 뿐이고, 깨어나는 것은 봉쇄 때다.
        ApplySigilGlow(0f);

        // 불꽃 색을 얹는 통로. 라임으로 넘어가는 쪽과 꺼지는 쪽이 <b>같은 방식</b>을 쓴다 —
        // 둘 다 이미 떠 있는 불씨까지 바꿔야 하고, 그것은 렌더러 쪽에서만 된다.
        flameTint = new MaterialPropertyBlock();

        CacheSoulFires();
        CacheOutside();
        CacheDoused();
        cached = true;
    }

    /// <summary>
    /// 봉쇄를 <b>없던 일로 되감는다</b> — 스테이지 3 을 다시 밟을 때 부른다
    /// (<see cref="BossHallEncounter"/>).
    ///
    /// <para><b>왜 필요한가.</b> 이 컴포넌트가 바꾸는 것은 전부 <b>씬 오브젝트의 상태</b>지
    /// 자기 필드가 아니다 — 렌더러 on/off · 광원 세기 · 돌문 위치 · 머티리얼 색. 구역 루트를
    /// 껐다 켜는 것만으로는 그것들이 돌아오지 않아, 판을 다시 시작하면 <b>이미 잠긴 보스방</b>
    /// 에서 출발하게 된다. 게다가 그때는 <see cref="LockedDown"/> 이 다시 발행될 일이
    /// 없으므로 보스도 영영 나오지 않는다.</para>
    ///
    /// <para><see cref="Awake"/> 가 찍어 둔 원래 값으로 되돌린다 — 그 수집은 방이 아직
    /// 깨끗할 때 한 번만 돌기 때문에 여기서 다시 모으지 않는다.</para>
    /// </summary>
    public void ResetLockdown()
    {
        if (!cached)
            return;

        armed = false;
        locked = false;
        restoring = false;

        if (slab != null)
            slab.localPosition = slabDown;

        if (shade != null)
            shade.enabled = false;

        // <b>찍어 둔 값으로 돌린다 — true 를 일괄 대입하지 않는다.</b> 이유는
        // <see cref="outsideRendererEnabledFrom"/> 주석에 있다.
        for (int i = 0; i < outsideRenderers.Length; i++)
        {
            if (outsideRenderers[i] != null)
                outsideRenderers[i].enabled = outsideRendererEnabledFrom[i];
        }

        for (int i = 0; i < outsideLights.Length; i++)
        {
            if (outsideLights[i] != null)
                outsideLights[i].enabled = outsideLightEnabledFrom[i];
        }

        if (fullFloor != null)
            fullFloor.enabled = true;

        if (bossFloor != null)
            bossFloor.enabled = false;

        // 꺼졌던 불을 되살린다. 켜는 것도 세기·색도 아래 ApplyDouse(0) 이 함께 되돌리므로
        // 여기서는 <b>다시 뿜게 하는 것</b>만 한다.
        for (int i = 0; i < dousedFlames.Count; i++)
        {
            // 원래 안 그리던 불은 되살리지 않는다 — 렌더러와 같은 기준을 쓴다.
            if (dousedFlames[i] != null && dousedFlameEnabledFrom[i])
                dousedFlames[i].Play(true);
        }

        ApplyDouse(0f);
        ApplySoulFires(0f);
        ApplySigilGlow(0f);

        // 잠긴 뒤 연출이 끝나면 스스로 꺼졌다(Update 끝). 되감았으니 다시 돌아야 한다.
        enabled = true;
    }

    /// <summary>
    /// 보스가 죽었다 — <b>불만</b> 봉쇄 전으로 되감는다(<see cref="BossHallEncounter"/> 가
    /// 부른다). 무엇을 되돌리고 무엇을 두는지는 클래스 주석에 적었다.
    ///
    /// <para><b>잠금 곡선을 시간축만 뒤집어 다시 먹인다</b>(<see cref="UpdateRestore"/>) —
    /// 되돌림 전용 시간을 따로 두지 않는 이유는 그래야 두 방향이 어긋날 자리가 없기
    /// 때문이다. 라임이 빠지는 데 <see cref="tintSeconds"/>, 주황이 차오르는 데
    /// <see cref="douseSeconds"/> 가 그대로 쓰인다.</para>
    /// </summary>
    public void RestoreFires()
    {
        if (!cached || !locked || restoring)
            return;

        restoring = true;
        restoreAt = Time.time;

        // 잠글 때 방출을 끊어 뒀으므로(<see cref="TryLock"/>) 다시 뿜게 해야 새 불씨가
        // 난다. 색·세기는 아래 곡선이 올려 준다. 원래 그리지 않던 불은 되살리지 않는다 —
        // <see cref="ResetLockdown"/> 과 같은 기준이다.
        for (int i = 0; i < dousedFlames.Count; i++)
        {
            if (dousedFlames[i] != null && dousedFlameEnabledFrom[i])
                dousedFlames[i].Play(true);
        }

        // 봉쇄 연출이 끝나면 스스로 꺼졌다(Update 끝). 되감으려면 다시 돌아야 한다.
        enabled = true;
    }

    void OnDestroy()
    {
        if (sigilMaterial != null)
            Destroy(sigilMaterial);
    }

    /// <summary>
    /// 문양 발광을 <paramref name="glow"/> (0 = 꺼짐, 1 = 정착) 세기로 대입한다.
    /// 색은 <see cref="soulColor"/> 를 그대로 쓴다 — 불과 바닥이 같은 색으로 같은 순간에
    /// 넘어가야 문·불·바닥이 <b>세 가지 일이 아니라 하나의 사건</b>으로 읽힌다.
    /// </summary>
    void ApplySigilGlow(float glow)
    {
        if (sigilMaterial == null)
            return;

        sigilMaterial.SetColor(EmissionColorId, soulColor * (sigilIntensity * glow));
    }

    /// <summary>
    /// 색이 바뀔 광원과 불꽃을 미리 모은다. <b>이름으로 고른다</b> — 자리는 데이터가
    /// 정하고 이름은 그 데이터가 낳으므로(<c>BattleStageDressingLayouts</c>), 좌표를
    /// 여기에 또 적지 않아도 둘이 어긋나지 않는다.
    /// </summary>
    void CacheSoulFires()
    {
        Transform stageRoot = transform.root;
        Transform area = transform.parent != null ? transform.parent.parent : null;
        if (area != null)
            stageRoot = area;

        foreach (Transform child in stageRoot.GetComponentsInChildren<Transform>(true))
        {
            if (!child.name.StartsWith(soulPrefix))
                continue;

            foreach (Light light in child.GetComponentsInChildren<Light>(true))
            {
                soulLights.Add(light);
                soulLightFrom.Add(light.color);
                soulLightIntensityFrom.Add(light.intensity);
            }

            foreach (ParticleSystem flame in child.GetComponentsInChildren<ParticleSystem>(true))
            {
                soulFlames.Add(flame);
                soulFlameFrom.Add(flame.main.startColor.color);

                if (flame.gameObject.name == emberSystemName)
                    continue;

                ParticleSystemRenderer renderer = flame.GetComponent<ParticleSystemRenderer>();
                if (renderer == null)
                    continue;

                soulFlameBodies.Add(renderer);
                soulFlameBodyFrom.Add(FlameTint(renderer));
            }
        }
    }

    /// <summary>프롭 컨테이너 이름 — 생성기(<c>BattleStageDressing</c>)가 쓰는 것과 같아야 한다.</summary>
    const string DressingName = "Dressing";

    /// <summary>
    /// 봉쇄와 함께 <b>꺼질</b> 불을 미리 추린다 — 방 안(<see cref="Outside"/> 가 false)에
    /// 있으면서 <see cref="soulPrefix"/> 가 아닌 프롭의 광원·불꽃 전부다. 실측으로 원형
    /// 벽 횃불 여섯(<c>Torch_Boss*</c>)과 문 안쪽 등불 둘(<c>Lantern_BossInner*</c>) 이
    /// 걸린다. 방 <b>밖</b>은 여기 없다 — 그쪽은 <see cref="CacheOutside"/> 가 통째로 끈다.
    ///
    /// <para><b>프롭 컨테이너 안에서만 고른다.</b> 방 안에는 켜 둬야 하는 광원이 하나 더
    /// 있다 — 출구 포탈이다(<c>Interactions/StagePortal</c> 의 <c>PortalLight</c>, 보라).
    /// 그것까지 끄면 <b>봉쇄가 나갈 곳을 지운다.</b> 컨테이너로 자르면 "끄는 것은 프롭의
    /// 불뿐"이 규칙이 되어, 방 안에 장치가 하나 더 생겨도 말려들지 않는다.</para>
    ///
    /// <para>접두사는 <b>직계 자식</b>에서만 본다 — 이 층의 이름 하나가 데이터 한 줄이기
    /// 때문이다(<c>BattleStageDressingLayouts</c> 가 낳는다).</para>
    /// </summary>
    void CacheDoused()
    {
        Transform area = transform.parent != null ? transform.parent.parent : transform.root;
        Transform dressing = area != null ? area.Find(DressingName) : null;
        if (dressing == null)
            return;

        foreach (Transform prop in dressing)
        {
            if (prop.name.StartsWith(soulPrefix) || Outside(prop.position, area))
                continue;

            foreach (Light light in prop.GetComponentsInChildren<Light>(true))
            {
                dousedLights.Add(light);
                dousedLightFrom.Add(light.intensity);
                dousedLightEnabledFrom.Add(light.enabled);
            }

            foreach (ParticleSystem flame in prop.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystemRenderer renderer = flame.GetComponent<ParticleSystemRenderer>();
                if (renderer == null)
                    continue;

                dousedFlames.Add(flame);
                dousedFlameRenderers.Add(renderer);
                dousedFlameTintFrom.Add(FlameTint(renderer));
                dousedFlameEnabledFrom.Add(renderer.enabled);
            }
        }
    }

    /// <summary>
    /// 불꽃 머티리얼의 색. URP 파티클 셰이더는 <c>_BaseColor</c> 를 쓰지만 옛 이름
    /// <c>_Color</c> 만 가진 것도 있어 둘 다 본다.
    /// </summary>
    static Color FlameTint(ParticleSystemRenderer renderer)
    {
        Material material = renderer.sharedMaterial;
        if (material == null)
            return Color.white;

        if (material.HasProperty(BaseColorId))
            return material.GetColor(BaseColorId);

        if (material.HasProperty(LegacyColorId))
            return material.GetColor(LegacyColorId);

        return Color.white;
    }

    /// <summary>
    /// 꺼지는 불에 <paramref name="douse"/> (0 = 그대로, 1 = 완전히 꺼짐) 를 대입한다.
    ///
    /// <para><b>불꽃은 방출만 끊어서는 안 꺼진다.</b> 파티클 수명이 2~4초라
    /// (<c>LargeFlames</c> 실측) 광원이 죽은 뒤에도 주황 불씨가 몇 초 더 떠 있다 —
    /// 그러면 정작 "꺼졌다"가 보이지 않는다. <see cref="ParticleSystem.MainModule.startColor"/>
    /// 는 <b>태어날 때</b> 한 번 읽히므로 이미 뜬 불씨에는 닿지 않고, 그래서 렌더러
    /// 쪽 색을 낮춘다 — 살아 있는 불씨까지 한꺼번에 사라진다. 두 머티리얼 다
    /// <c>_ColorMode</c> 가 Multiply 이고 <c>_EMISSION</c> 키워드가 꺼져 있어(실측)
    /// 이 색 하나가 화면에 남는 전부다.</para>
    ///
    /// <para><b>켜고 끄는 것도 이 값 하나를 따른다 — 한쪽으로만 가지 않는다.</b> 끄기만
    /// 하면 되감을 때(<see cref="RestoreFires"/>) 세기와 색은 차오르는데 광원·렌더러는
    /// 꺼진 채 남아 <b>불이 영영 돌아오지 않는다.</b> 다시 켜는 값은 <c>true</c> 가 아니라
    /// 봉쇄 전에 찍어 둔 것이다 — 프롭에 가려 원래부터 꺼져 있던 불이 섞여 있어
    /// (<see cref="outsideRendererEnabledFrom"/> 와 같은 사정) 일괄로 켜면 없던 불이
    /// 생긴다.</para>
    /// </summary>
    void ApplyDouse(float douse)
    {
        float keep = 1f - douse;
        bool lit = douse < 1f;

        for (int i = 0; i < dousedLights.Count; i++)
        {
            if (dousedLights[i] == null)
                continue;

            dousedLights[i].intensity = dousedLightFrom[i] * keep;
            dousedLights[i].enabled = lit && dousedLightEnabledFrom[i];
        }

        for (int i = 0; i < dousedFlameRenderers.Count; i++)
        {
            ParticleSystemRenderer renderer = dousedFlameRenderers[i];
            if (renderer == null)
                continue;

            if (!lit)
            {
                renderer.enabled = false;
                continue;
            }

            renderer.enabled = dousedFlameEnabledFrom[i];

            // 알파도 같은 배율로 함께 내려간다 — 두 머티리얼 다 SrcAlpha 로 섞으므로
            // 알파 하나만으로도 사라지지만, rgb 까지 내려야 블렌드 모드에 기대지 않는다.
            Color tint = dousedFlameTintFrom[i] * keep;
            renderer.GetPropertyBlock(flameTint);
            flameTint.SetColor(BaseColorId, tint);
            flameTint.SetColor(LegacyColorId, tint);
            renderer.SetPropertyBlock(flameTint);
        }
    }

    /// <summary>
    /// 불기둥 <b>불꽃 몸통</b>의 색을 <paramref name="tint"/> 만큼 라임 쪽으로 민다.
    /// 0 = 원래 주황, 1 = 정착.
    ///
    /// <para>파티클 색(<see cref="ParticleSystem.MainModule.startColor"/>)과 <b>같은 시계로
    /// 함께</b> 움직인다 — 그쪽은 태어나는 불씨의 색이고 이쪽은 텍스처에서 붉은 채널을 걷어내는
    /// 배율이라, 둘이 곱해져야 라임이 된다. 이미 떠 있는 불씨는 파티클 색이 닿지 않으므로
    /// (태어날 때 한 번 읽힌다) 사실상 <b>이 배율이 그것들을 바꾼다.</b></para>
    ///
    /// <para>배율의 근거는 <see cref="soulFlameTintScale"/> 주석에 있다.</para>
    /// </summary>
    void ApplySoulFlameTint(float tint)
    {
        for (int i = 0; i < soulFlameBodies.Count; i++)
        {
            ParticleSystemRenderer renderer = soulFlameBodies[i];
            if (renderer == null)
                continue;

            Color from = soulFlameBodyFrom[i];
            Color to = new(
                from.r * soulFlameTintScale.r,
                from.g * soulFlameTintScale.g,
                from.b * soulFlameTintScale.b,
                from.a);

            Color now = Color.Lerp(from, to, tint);
            renderer.GetPropertyBlock(flameTint);
            flameTint.SetColor(BaseColorId, now);
            flameTint.SetColor(LegacyColorId, now);
            renderer.SetPropertyBlock(flameTint);
        }
    }

    /// <summary>
    /// 방 밖에 있는 렌더러·광원을 미리 추린다. <b>봉쇄 순간에 뒤지지 않는 이유</b>는
    /// 이 구역의 렌더러가 4천 개에 가까워(실측) 그때 훑으면 화면이 한 번 튀기 때문이다.
    ///
    /// <para>지면(<c>Ground</c>)은 스테이지 하나에 메시가 하나라 부분만 끌 수 없어 남긴다 —
    /// 문 뒤 검은 판이 통로 바닥을 가리므로 화면에는 나오지 않는다.</para>
    /// </summary>
    void CacheOutside()
    {
        Transform area = transform.parent != null ? transform.parent.parent : transform.root;

        List<Renderer> renderers = new();
        foreach (Renderer renderer in area.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == shade)
                continue;
            if (renderer.transform.parent == area && renderer.gameObject.name == "Ground")
                continue;
            if (Outside(renderer.bounds.center, area))
                renderers.Add(renderer);
        }

        // 광원도 같은 기준으로 끈다. 문턱 등불이 비추던 것은 돌문의 통로 쪽 면인데, 그 면은
        // 검은 껍질(<c>EnsureSlabShell</c>)이라 빛을 받지 않는다 — 켜 둘 이유가 없다.
        List<Light> lights = new();
        foreach (Light light in area.GetComponentsInChildren<Light>(true))
        {
            if (Outside(light.transform.position, area))
                lights.Add(light);
        }

        outsideRenderers = renderers.ToArray();
        outsideLights = lights.ToArray();

        // 봉쇄 전의 켜짐 여부를 함께 찍어 둔다 — 되감을 때 이 값으로 돌린다
        // (<see cref="outsideRendererEnabledFrom"/> 에 왜 일괄로 켜면 안 되는지 적었다).
        outsideRendererEnabledFrom = new bool[outsideRenderers.Length];
        for (int i = 0; i < outsideRenderers.Length; i++)
            outsideRendererEnabledFrom[i] = outsideRenderers[i].enabled;

        outsideLightEnabledFrom = new bool[outsideLights.Length];
        for (int i = 0; i < outsideLights.Length; i++)
            outsideLightEnabledFrom[i] = outsideLights[i].enabled;
    }

    /// <summary>
    /// 여유 <c>1.5m</c> 를 두는 것은 벽·껍질이 원 바로 밖에 서기 때문이다.
    ///
    /// <para><b>문턱 쪽은 원만으로 가릴 수 없다.</b> 통로가 원에 붙어 있어 문 바로 밖의
    /// 물건이 그 여유 안에 든다 — 실측으로 회복 물약이 16.00m, 문턱 등불 둘이 16.18m 인데
    /// 기준은 16.5m 였다. 그래서 봉쇄된 뒤에도 돌문 너머로 그것들이 남아 보였다.
    /// 반지름을 줄이는 것으로는 못 고친다: 방 <b>안쪽</b> 벽 dressing 이 15.9m 까지 나가 있어
    /// 같이 꺼지면 벽이 사라진다.</para>
    ///
    /// <para>그래서 <b>돌문 바깥면으로 한 번 더 자른다</b>. 그 면보다 통로 쪽은 반지름과
    /// 무관하게 방 밖이다 — 문 평면은 원과 문 폭에서 유도되므로(<c>BossHallDoorCenter</c>)
    /// 여기에 좌표를 또 적지 않고 생성기가 넣어 준다(<see cref="EditorAssign"/>).</para>
    /// </summary>
    bool Outside(Vector3 worldPosition, Transform area)
    {
        Vector3 local = area.InverseTransformPoint(worldPosition);
        if (local.x > doorOuterX)
            return true;

        return new Vector2(local.x - roomCenter.x, local.z - roomCenter.y).magnitude
            > roomRadius + 1.5f;
    }

    void OnTriggerEnter(Collider other) => TryLock(other);

    // 무장이 늦게 올 수 있다 — 플레이어가 이미 방 안에 서 있을 때 마지막 적이 죽는 경우다.
    void OnTriggerStay(Collider other) => TryLock(other);

    void TryLock(Collider other)
    {
        if (locked || !armed)
            return;

        if (other.GetComponentInParent<WebGLTestPlayerController>() == null)
            return;

        locked = true;
        lockedAt = Time.time;

        if (shade != null)
            shade.enabled = true;

        foreach (Renderer renderer in outsideRenderers)
            renderer.enabled = false;

        foreach (Light light in outsideLights)
            light.enabled = false;

        // 방 안에서 꺼질 불은 여기서 <b>방출만</b> 먼저 끊는다. 사라지는 동안에도 새
        // 불씨가 태어나면 색을 아무리 낮춰도 불이 계속 살아 있는 것으로 보인다.
        foreach (ParticleSystem flame in dousedFlames)
        {
            if (flame != null)
                flame.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        // 지면은 구역에 메시가 하나뿐이라 부분만 끌 수 없다 — 통째로 끄고 보스 홀만
        // 덮는 판으로 갈아 끼운다. 콜라이더는 원본에 그대로 있으므로 발밑 판정은 그대로다.
        if (fullFloor != null)
            fullFloor.enabled = false;

        if (bossFloor != null)
            bossFloor.enabled = true;

        // 봉쇄는 이 방의 <b>다른 일</b>을 여는 신호이기도 하다 — 지금은 보스 등장이다.
        // 연출 상태를 전부 대입한 뒤에 알린다: 듣는 쪽이 이미 잠긴 방을 보게 된다.
        LockedDown?.Invoke();
    }

    void Update()
    {
        if (restoring)
        {
            UpdateRestore();
            return;
        }

        if (!locked)
            return;

        float elapsed = Time.time - lockedAt;

        if (slab != null)
        {
            float t = riseSeconds > 0f ? Mathf.Clamp01(elapsed / riseSeconds) : 1f;
            // 끝에서 부드럽게 멈춘다 — 돌문이 쿵 하고 서는 느낌.
            slab.localPosition = Vector3.Lerp(slabDown, slabUp, 1f - (1f - t) * (1f - t));
        }

        float tint = tintSeconds > 0f ? Mathf.Clamp01(elapsed / tintSeconds) : 1f;

        // 문양은 불과 <b>같은 시계</b>를 쓰되 한 번 넘쳤다 정착한다. 곧장 목표값으로 가면
        // 조명이 밝아진 것처럼만 보이는데, 넘쳤다 내려오면 <b>깨어났다</b>로 읽힌다.
        // sin 은 양 끝에서 0 이므로 시작(0)과 정착(1)은 그대로다.
        ApplySigilGlow(tint * (1f + sigilOvershoot * Mathf.Sin(tint * Mathf.PI)));

        // 주황 불은 라임보다 먼저 죽는다 — 넘겨받는 순서다(douseSeconds 주석).
        ApplyDouse(douseSeconds > 0f ? Mathf.Clamp01(elapsed / douseSeconds) : 1f);

        ApplySoulFires(tint);

        if (tint >= 1f && elapsed >= douseSeconds
            && (slab == null || Mathf.Approximately(slab.localPosition.y, slabUp.y)))
            enabled = false;
    }

    /// <summary>
    /// 보스 처치 뒤의 되감기 한 프레임. <b>잠금과 같은 곡선을 시간축만 뒤집어</b> 먹인다 —
    /// τ 가 <see cref="tintSeconds"/> 에서 0 으로 줄어들므로 라임이 먼저 빠지고 주황은
    /// <b>마지막 <see cref="douseSeconds"/> 동안</b> 차오른다. 잠길 때 "주황이 먼저 죽고
    /// 라임이 넘겨받은" 순서의 정확한 역이라, 두 방향이 같은 두 숫자만 쓴다.
    /// </summary>
    void UpdateRestore()
    {
        float elapsed = Time.time - restoreAt;
        float back = tintSeconds - elapsed;
        float tint = tintSeconds > 0f ? Mathf.Clamp01(back / tintSeconds) : 0f;

        // <b>문양만 오버슈트 없이</b> 곧장 식는다. 곡선까지 그대로 뒤집으면 꺼지기 직전에
        // 한 번 밝아지는데(sin 은 중간에서 최대), 보스가 쓰러진 뒤 바닥이 다시 타오르는
        // 것은 사건의 방향과 어긋난다 — 깨어나는 연출이지 물러나는 연출이 아니다.
        ApplySigilGlow(tint);
        ApplySoulFires(tint);
        ApplyDouse(douseSeconds > 0f ? Mathf.Clamp01(back / douseSeconds) : 0f);

        if (elapsed < tintSeconds)
            return;

        restoring = false;
        enabled = false;
    }

    /// <summary>
    /// 불기둥 여섯을 <paramref name="tint"/> (0 = 원래 주황, 1 = 라임 정착) 만큼 넘긴다.
    /// 잠금·되감기·되돌리기가 <b>같은 식</b>을 쓰게 하려고 뽑아 두었다 — 세 곳이 각자
    /// 색과 세기를 대입하면 한쪽만 고쳐져 갈라진다.
    /// </summary>
    void ApplySoulFires(float tint)
    {
        for (int i = 0; i < soulLights.Count; i++)
        {
            if (soulLights[i] == null)
                continue;

            soulLights[i].color = Color.Lerp(soulLightFrom[i], soulColor, tint);
            // 남는 여섯이 나간 여덟의 몫을 떠맡는다 — 안 올리면 방이 어두워지기만 한다.
            soulLights[i].intensity = Mathf.Lerp(
                soulLightIntensityFrom[i],
                soulLightIntensityFrom[i] * soulIntensityBoost,
                tint);
        }

        for (int i = 0; i < soulFlames.Count; i++)
        {
            if (soulFlames[i] == null)
                continue;

            ParticleSystem.MainModule main = soulFlames[i].main;
            main.startColor = Color.Lerp(soulFlameFrom[i], soulColor, tint);
        }

        ApplySoulFlameTint(tint);
    }

#if UNITY_EDITOR
    /// <summary>생성기가 값을 넣는다. 이 컴포넌트는 손으로 배선하지 않는다.</summary>
    public void EditorAssign(
        Transform sealSlab,
        Renderer sealShade,
        Vector2 center,
        float radius,
        float doorOuterLocalX,
        float rise,
        Renderer stageFloor,
        Renderer roomFloor,
        Renderer roomSigil)
    {
        slab = sealSlab;
        shade = sealShade;
        roomCenter = center;
        roomRadius = radius;
        doorOuterX = doorOuterLocalX;
        slabRise = rise;
        fullFloor = stageFloor;
        bossFloor = roomFloor;
        sigil = roomSigil;
    }
#endif
}
