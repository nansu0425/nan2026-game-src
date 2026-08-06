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
/// <para><b>불은 여섯만 바뀐다.</b> 이름이 <see cref="soulPrefix"/> 로 시작하는 광원만
/// 라임으로 보간하므로 문턱 등불·벽 횃불은 주황으로 남고, 그 대비가 "문턱까지는 성,
/// 그 안은 다른 것"을 만든다.</para>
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

    [Header("불")]
    [Tooltip("이 접두사로 시작하는 프롭의 광원·불꽃만 색이 바뀐다")]
    [SerializeField] string soulPrefix = "Soul_";

    [Tooltip("봉쇄 뒤의 불 색 — Sevarog 룬 발광 실측값 계열")]
    [SerializeField] Color soulColor = new(0.80f, 1.00f, 0.15f, 1f);

    [Tooltip("색이 넘어가는 데 걸리는 시간(초)")]
    [SerializeField] float tintSeconds = 1.2f;

    /// <summary>전멸이 있었는가. <see cref="Arm"/> 가 세운다.</summary>
    bool armed;

    /// <summary>이미 잠겼는가. 한 번 잠기면 되돌리지 않는다.</summary>
    bool locked;

    float lockedAt;

    Vector3 slabDown;
    Vector3 slabUp;

    readonly List<Light> soulLights = new();
    readonly List<Color> soulLightFrom = new();
    readonly List<ParticleSystem> soulFlames = new();
    readonly List<Color> soulFlameFrom = new();

    Renderer[] outsideRenderers;
    Light[] outsideLights;

    public bool Locked => locked;

    /// <summary>
    /// 적이 전멸했다 — <b>잠글 준비만 한다.</b> 실제 봉쇄는 플레이어가 방에 들어올 때다.
    /// <see cref="PlacedEnemyManager"/> 가 부른다.
    /// </summary>
    public void Arm() => armed = true;

    void Awake()
    {
        if (slab != null)
        {
            slabDown = slab.localPosition;
            slabUp = slabDown + Vector3.up * slabRise;
        }

        if (shade != null)
            shade.enabled = false;

        CacheSoulFires();
        CacheOutside();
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
            }

            foreach (ParticleSystem flame in child.GetComponentsInChildren<ParticleSystem>(true))
            {
                soulFlames.Add(flame);
                soulFlameFrom.Add(flame.main.startColor.color);
            }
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

        // 지면은 구역에 메시가 하나뿐이라 부분만 끌 수 없다 — 통째로 끄고 보스 홀만
        // 덮는 판으로 갈아 끼운다. 콜라이더는 원본에 그대로 있으므로 발밑 판정은 그대로다.
        if (fullFloor != null)
            fullFloor.enabled = false;

        if (bossFloor != null)
            bossFloor.enabled = true;
    }

    void Update()
    {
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

        for (int i = 0; i < soulLights.Count; i++)
        {
            if (soulLights[i] != null)
                soulLights[i].color = Color.Lerp(soulLightFrom[i], soulColor, tint);
        }

        for (int i = 0; i < soulFlames.Count; i++)
        {
            if (soulFlames[i] == null)
                continue;

            ParticleSystem.MainModule main = soulFlames[i].main;
            main.startColor = Color.Lerp(soulFlameFrom[i], soulColor, tint);
        }

        if (tint >= 1f && (slab == null || Mathf.Approximately(slab.localPosition.y, slabUp.y)))
            enabled = false;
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
        Renderer roomFloor)
    {
        slab = sealSlab;
        shade = sealShade;
        roomCenter = center;
        roomRadius = radius;
        doorOuterX = doorOuterLocalX;
        slabRise = rise;
        fullFloor = stageFloor;
        bossFloor = roomFloor;
    }
#endif
}
