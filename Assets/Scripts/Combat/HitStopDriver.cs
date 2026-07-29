using UnityEngine;

/// <summary>
/// 타격이 닿는 순간 게임 시간을 아주 짧게 늦춘다(히트스톱). 모션·수치가 같아도
/// 이 정지 하나로 "닿았다"가 손에 잡힌다 — §6-4 가 기본 공격만으로는 부족하다고
/// 본 지점의 가장 싼 보강이다.
///
/// <para><b><see cref="Time.timeScale"/> 의 주인이 따로 있다.</b>
/// <see cref="FlowTimeScaleDriver"/> 가 증강 선택 동안 0 으로 세워 둔다(§4-4). 그래서
/// 이 클래스는 <b>끝나면 1 로 되돌리는</b> 방식을 쓰지 않는다 — 히트스톱이 도는 도중에
/// 증강 화면이 열리면 그 복원이 <b>멈춰 있어야 할 화면을 다시 굴려 버린다.</b>
/// 대신 둘을 지킨다:</para>
/// <list type="number">
/// <item>시작할 때 <b>그때의 값을 기억</b>했다가 그 값으로 되돌린다(1 로 고정하지 않는다).</item>
/// <item>복원 직전에 <c>timeScale</c> 이 <b>내가 넣은 값 그대로인지</b> 확인한다.
/// 다르면 그 사이에 누군가 주인 노릇을 한 것이므로 <b>손대지 않고 물러난다.</b></item>
/// </list>
///
/// <para>여러 적이 한 번에 맞아도 정지가 쌓이지 않는다 — 요청은 <b>겹치는 것이 아니라
/// 갱신</b>이다(더 센 정지와 더 늦은 종료 시각을 취한다). 광역기 한 방에 8마리가
/// 맞으면 8배로 멎는 것이 아니라 한 번 멎는다.</para>
/// </summary>
public sealed class HitStopDriver : MonoBehaviour
{
    static HitStopDriver instance;

    /// <summary>내가 마지막으로 써넣은 값. 복원 전에 이 값과 대조한다.</summary>
    float appliedScale;

    /// <summary>히트스톱을 걸기 <b>직전</b>의 값. 여기로 되돌린다.</summary>
    float restoreScale = 1f;

    float endsAtUnscaled;
    bool active;

    /// <summary>
    /// 히트스톱을 건다(이미 걸려 있으면 갱신). <paramref name="scale"/> 은
    /// <see cref="Time.timeScale"/> 배율, <paramref name="seconds"/> 는 실제 시간이다.
    ///
    /// <para>이미 멈춰 있는 동안(<c>timeScale</c> 0 — 증강 선택 등)에는 아무것도 하지
    /// 않는다. 걸어 봐야 보이지 않고, 복원이 화면을 푸는 사고만 만든다.</para>
    /// </summary>
    public static void Request(float scale, float seconds)
    {
        if (seconds <= 0f || Time.timeScale <= 0f)
            return;

        HitStopDriver driver = Ensure();
        if (driver == null)
            return;

        // 시작하는 경우에만 원래 값을 잡는다. 이미 걸려 있는 동안 다시 잡으면
        // 히트스톱 배율 자체를 "원래 값"으로 기억해 영영 느려진 채로 남는다.
        if (!driver.active)
            driver.restoreScale = Time.timeScale;

        driver.appliedScale = driver.active
            ? Mathf.Min(driver.appliedScale, scale)
            : scale;
        driver.endsAtUnscaled = driver.active
            ? Mathf.Max(driver.endsAtUnscaled, Time.unscaledTime + seconds)
            : Time.unscaledTime + seconds;
        driver.active = true;

        Time.timeScale = driver.appliedScale;
    }

    static HitStopDriver Ensure()
    {
        if (instance != null)
            return instance;

        // 플레이 중이 아닐 때는 만들지 않는다 — 에디터에서 유령 오브젝트가 남는다.
        if (!Application.isPlaying)
            return null;

        GameObject host = new(nameof(HitStopDriver))
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        DontDestroyOnLoad(host);
        instance = host.AddComponent<HitStopDriver>();
        return instance;
    }

    void LateUpdate()
    {
        if (!active)
            return;

        // 내가 넣은 값이 아니다 = 그 사이에 다른 주인이 timeScale 을 정했다.
        // 조용히 손을 뗀다.
        if (!Mathf.Approximately(Time.timeScale, appliedScale))
        {
            active = false;
            return;
        }

        // 정지 중에도 흐르는 시계로 잰다 — timeScale 로 재면 스스로를 늦춰
        // 정지가 의도보다 훨씬 길어진다.
        if (Time.unscaledTime < endsAtUnscaled)
            return;

        Time.timeScale = restoreScale;
        active = false;
    }

    void OnDisable()
    {
        if (!active)
            return;

        active = false;
        if (Mathf.Approximately(Time.timeScale, appliedScale))
            Time.timeScale = restoreScale;
    }
}
