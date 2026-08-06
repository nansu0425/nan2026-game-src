using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 씬에서 <b>손으로 옮긴 것</b>을 레이아웃 데이터와 대조해 차이를 리포트한다.
/// <see cref="BattleStageGreyboxSetup"/> 이 코드 → 씬 방향이라면 이것은 <b>씬 → 코드 방향</b>이다.
///
/// <para><b>왜 필요한가.</b> 배치를 조정하는 일은 <b>보면서 정하는 작업</b>이라 사람이 씬에서
/// 직접 옮기는 것이 압도적으로 빠르다. 그런데 <c>Generate Greybox</c> 와
/// <see cref="BattleStageDressing.Apply"/> 가 그 자리를 소유하므로, 손으로 옮긴 것은 다음 생성
/// 때 되돌아간다. 그래서 <b>손편집을 금지하는 대신 되먹이는 경로</b>를 둔다 — 여기서 나온 값을
/// 레이아웃 데이터에 옮겨 적으면 손편집이 정식 데이터가 되고 재현성도 그대로다.</para>
///
/// <para><b>리포트는 곧바로 코드에 넣을 수 있는 형태로 낸다.</b> 차이만 알려 주면 그 값을
/// 데이터 형식으로 되돌리는 계산(엄폐물의 <c>Center</c> 는 y 가 빠진 값이고, 벽의 <c>A</c>·<c>B</c>
/// 는 중심과 회전에서 유도된다)을 사람이 매번 다시 해야 한다. 그 역산을 여기서 해서
/// <c>new Cover(...)</c> 한 줄로 뱉는다.</para>
///
/// <para><b>씬을 다시 열지 않는다.</b> 저장하지 않은 손편집이 대조 대상이므로, 씬을 열면
/// 그것이 사라져 아무 의미가 없다. 이미 열려 있는 씬을 쓰고, 다른 씬이 열려 있을 때만 연다.</para>
///
/// <para><b>씬을 고치지 않는다.</b> 읽고 리포트만 쓴다 — 대조 결과를 보고 무엇을 데이터로
/// 승격할지는 사람이 정한다.</para>
/// </summary>
public static class BattleStageSceneDiff
{
    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string StageAreasName = "Stage Areas";
    const string DressingName = "Dressing";
    const string ReportPath = "Temp/battle-stage-diff.txt";

    /// <summary>
    /// 직전 생성이 만든 <b>씬 상태의 지문</b>. <c>UserSettings/</c> 는 <c>.gitignore</c> 대상이라
    /// 팀에 안 퍼지고(개인 상태다), Unity 재시작에도 남는다(<c>Temp/</c> 와 다르다).
    /// </summary>
    const string BaselinePath = "UserSettings/BattleStageBaseline.txt";

    const string InteractionsName = "Interactions";
    const string StagePortalName = "StagePortal";
    const string HazardPadName = "HazardPad";
    const string BossSealName = "BossSeal";

    /// <summary>가드가 손편집으로 볼 컨테이너. 사람이 배치를 조정하는 대상과 같다.</summary>
    static readonly string[] OwnedContainers =
        { "Covers", "Platforms", "Boundary", "Ramps", InteractionsName, DressingName };

    /// <summary>
    /// baseline 덤프의 형식·범위 판. <b>이 값이 다르면 baseline 이 없는 것으로 친다.</b>
    ///
    /// <para>없으면 이런 일이 난다 — <see cref="OwnedContainers"/> 에 컨테이너를 하나
    /// 더하는 순간 덤프에 없던 줄이 통째로 생겨, 손대지 않은 씬인데도 가드가
    /// <b>거짓 손편집</b>으로 막는다. 그것도 나만이 아니라 각자 <c>UserSettings/</c> 를
    /// 가진 팀원 모두에게. 판을 올리면 그 실행이 baseline 을 새로 잡고(fail-open) 다음부터
    /// 정상 작동한다.</para>
    /// </summary>
    const string BaselineSchema = "# schema=3 (Interactions 에 BossSeal 추가)";

    /// <summary>위치·크기 허용 오차(m). 직렬화 왕복에서 생기는 끝자리 흔들림을 걸러낸다.</summary>
    const float LengthTolerance = 0.001f;

    /// <summary>회전 허용 오차(도).</summary>
    const float AngleTolerance = 0.1f;

    // ---- 진입점 -------------------------------------------------------------

    [MenuItem("Tools/NAN2026/Battle Stage/Diff Scene vs Layout")]
    public static void DiffFromMenu()
    {
        string report = BuildReport(out int diffCount);
        WriteReport(report);

        if (diffCount == 0)
        {
            Debug.Log(
                "NAN2026_BATTLE_STAGE_DIFF: PASS - 씬이 레이아웃 데이터와 일치합니다 " +
                $"(리포트: {ReportPath}).");
        }
        else
        {
            Debug.Log(
                $"NAN2026_BATTLE_STAGE_DIFF: DIFF - 차이 {diffCount}건. " +
                $"{ReportPath} 를 열어 데이터에 옮겨 적으세요.");
        }
    }

    public static void DiffFromBatchMode()
    {
        string report = BuildReport(out int diffCount);
        WriteReport(report);
        Debug.Log($"NAN2026_BATTLE_STAGE_DIFF: {(diffCount == 0 ? "PASS" : "DIFF")} - {diffCount}건.");
    }

    // ---- 대조 ---------------------------------------------------------------

    static string BuildReport(out int diffCount)
    {
        Scene scene = GetSceneWithoutReopening();
        StringBuilder report = new();
        diffCount = 0;

        report.AppendLine("# BattleSceneNanSu — 씬 vs 레이아웃 데이터");
        report.AppendLine($"# 씬: {scene.path}{(scene.isDirty ? "  (저장되지 않은 편집 포함)" : "")}");
        report.AppendLine($"# 허용 오차: 길이 {LengthTolerance}m, 각도 {AngleTolerance}도");
        report.AppendLine();

        Transform stageAreas = FindStageAreas(scene);
        if (stageAreas == null)
        {
            report.AppendLine($"'{StageAreasName}' 루트가 없습니다. 먼저 Generate Greybox 를 실행하세요.");
            diffCount = 1;
            return report.ToString();
        }

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            Transform stageRoot = stageAreas.Find($"Stage_{layout.Index:00}");
            if (stageRoot == null)
            {
                report.AppendLine($"## Stage_{layout.Index:00} — 씬에 없습니다.");
                report.AppendLine();
                diffCount++;
                continue;
            }

            StringBuilder body = new();
            int stageDiff = 0;

            stageDiff += DiffCovers(stageRoot, layout, body);
            stageDiff += DiffPlatforms(stageRoot, layout, body);
            stageDiff += DiffWalls(stageRoot, layout, body);
            stageDiff += DiffRamps(stageRoot, layout, body);
            stageDiff += DiffInteractions(stageRoot, layout, body);
            stageDiff += DiffProps(stageRoot, layout, body);

            if (stageDiff > 0)
            {
                report.AppendLine($"## Stage_{layout.Index:00} — {layout.Title}  ({stageDiff}건)");
                report.AppendLine();
                report.Append(body);
            }

            diffCount += stageDiff;
        }

        if (diffCount == 0)
            report.AppendLine("차이 없음 — 씬이 레이아웃 데이터 그대로입니다.");

        return report.ToString();
    }

    /// <summary>
    /// 엄폐물. <c>BattleStageGreyboxSetup.BuildCovers</c> 의 계산을 뒤집는다 —
    /// 높이가 <see cref="BattleStageLayouts.CoverHeight"/> 로 고정이므로 y 는 바닥값만 남는다.
    /// </summary>
    static int DiffCovers(Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find("Covers");
        if (layout.Covers == null)
            return ReportStrays(container, new HashSet<string>(), "Covers", r);

        const float height = BattleStageLayouts.CoverHeight;
        HashSet<string> known = new();
        int count = 0;

        foreach (BattleStageLayouts.Cover cover in layout.Covers)
        {
            known.Add(cover.Name);
            Transform actual = container == null ? null : container.Find(cover.Name);
            if (actual == null)
            {
                r.AppendLine($"[Covers] {cover.Name} — 데이터에는 있으나 씬에 없습니다.");
                r.AppendLine();
                count++;
                continue;
            }

            Vector3 expectedPos = new(cover.Center.x, cover.Ground + height * 0.5f, cover.Center.y);
            Vector3 expectedScale = new(cover.Size.x, height, cover.Size.y);
            if (Same(actual.localPosition, expectedPos)
                && Same(actual.localScale, expectedScale)
                && SameRotation(actual.localRotation, Quaternion.identity))
                continue;

            r.AppendLine($"[Covers] {cover.Name}");
            AppendTransformDelta(r, actual, expectedPos, Quaternion.identity, expectedScale);

            Vector2 center = new(actual.localPosition.x, actual.localPosition.z);
            Vector2 size = new(actual.localScale.x, actual.localScale.z);
            float ground = actual.localPosition.y - height * 0.5f;
            string groundArg = Mathf.Abs(ground) < LengthTolerance ? "" : $", {F(ground)}";
            r.AppendLine("  ⇒ BattleStageLayouts.cs — new Cover("
                + $"\"{cover.Name}\", new Vector2({F(center.x)}, {F(center.y)}), "
                + $"new Vector2({F(size.x)}, {F(size.y)}){groundArg})");
            if (Mathf.Abs(actual.localScale.y - height) > LengthTolerance)
            {
                r.AppendLine($"  ! 높이가 {F(actual.localScale.y)} 로 바뀌었지만 엄폐물 높이는 "
                    + $"CoverHeight({height}) 고정입니다 — 데이터로 옮길 수 없습니다.");
            }
            if (!SameRotation(actual.localRotation, Quaternion.identity))
            {
                r.AppendLine("  ! 회전이 붙었지만 Cover 데이터에는 회전 항목이 없습니다 "
                    + "— 축에 정렬된 상자만 표현할 수 있습니다.");
            }
            r.AppendLine();
            count++;
        }

        return count + ReportStrays(container, known, "Covers", r);
    }

    /// <summary>단. 지금은 평면 전제라 빈 배열이지만, 되살아날 때를 위해 대조는 유지한다.</summary>
    static int DiffPlatforms(Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find("Platforms");
        HashSet<string> known = new();
        int count = 0;

        foreach (BattleStageLayouts.Platform platform in layout.Platforms)
        {
            known.Add(platform.Name);
            Transform actual = container == null ? null : container.Find(platform.Name);
            if (actual == null)
            {
                r.AppendLine($"[Platforms] {platform.Name} — 데이터에는 있으나 씬에 없습니다.");
                r.AppendLine();
                count++;
                continue;
            }

            Vector3 expectedPos = new(platform.Center.x, platform.Height * 0.5f, platform.Center.y);
            Vector3 expectedScale = new(platform.Size.x, platform.Height, platform.Size.y);
            if (Same(actual.localPosition, expectedPos) && Same(actual.localScale, expectedScale))
                continue;

            r.AppendLine($"[Platforms] {platform.Name}");
            AppendTransformDelta(r, actual, expectedPos, Quaternion.identity, expectedScale);
            r.AppendLine("  ⇒ BattleStageLayouts.cs — new Platform("
                + $"\"{platform.Name}\", new Vector2({F(actual.localPosition.x)}, {F(actual.localPosition.z)}), "
                + $"new Vector2({F(actual.localScale.x)}, {F(actual.localScale.z)}), {F(actual.localScale.y)})");
            r.AppendLine();
            count++;
        }

        return count + ReportStrays(container, known, "Platforms", r);
    }

    /// <summary>
    /// 경계벽. <b>역산이 가장 손이 많이 가는 곳</b>이다 — 데이터는 두 끝점 <c>A</c>·<c>B</c> 인데
    /// 씬에는 중심과 회전으로 들어가 있어, 회전에서 방향을 꺼내 길이의 절반씩 되짚어야 한다.
    /// 이 계산을 사람이 매번 하지 않게 하려는 것이 이 도구의 핵심 목적이다.
    /// </summary>
    static int DiffWalls(Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find("Boundary");
        HashSet<string> known = new();
        int count = 0;

        for (int i = 0; i < layout.Walls.Length; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];
            Vector2 delta = wall.B - wall.A;
            float length = delta.magnitude;
            if (length < 0.01f)
                continue;   // 생성 쪽도 건너뛰므로 씬에 없는 것이 정상이다.

            string name = $"Wall_{i:00}";
            known.Add(name);
            Transform actual = container == null ? null : container.Find(name);
            if (actual == null)
            {
                r.AppendLine($"[Boundary] {name} — 데이터에는 있으나 씬에 없습니다.");
                r.AppendLine();
                count++;
                continue;
            }

            Vector2 direction = delta / length;
            Vector2 center = (wall.A + wall.B) * 0.5f;
            Vector3 expectedPos = new(center.x, wall.Height * 0.5f, center.y);
            Quaternion expectedRot = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y), Vector3.up);
            Vector3 expectedScale = new(
                BattleStageLayouts.WallThickness, wall.Height, length);

            if (Same(actual.localPosition, expectedPos)
                && Same(actual.localScale, expectedScale)
                && SameRotation(actual.localRotation, expectedRot))
                continue;

            r.AppendLine($"[Boundary] {name}  (Kind = {wall.Kind})");
            AppendTransformDelta(r, actual, expectedPos, expectedRot, expectedScale);

            Vector3 forward = actual.localRotation * Vector3.forward;
            Vector2 newDirection = new Vector2(forward.x, forward.z).normalized;
            float newLength = actual.localScale.z;
            Vector2 newCenter = new(actual.localPosition.x, actual.localPosition.z);
            Vector2 a = newCenter - newDirection * newLength * 0.5f;
            Vector2 b = newCenter + newDirection * newLength * 0.5f;
            float newHeight = actual.localScale.y;

            // 선택 인자는 앞을 건너뛸 수 없다 — kind 를 적으려면 height 도 함께 적어야 한다.
            bool defaultHeight =
                Mathf.Abs(newHeight - BattleStageLayouts.WallHeight) < LengthTolerance;
            bool defaultKind = wall.Kind == default;
            string tail;
            if (defaultKind && defaultHeight)
                tail = "";
            else if (defaultKind)
                tail = $", {F(newHeight)}";
            else
                tail = $", {F(newHeight)}, BattleStageLayouts.WallKind.{wall.Kind}";

            r.AppendLine($"  ⇒ BattleStageLayouts.cs — Walls[{i}] = new Wall("
                + $"new Vector2({F(a.x)}, {F(a.y)}), new Vector2({F(b.x)}, {F(b.y)}){tail})");
            r.AppendLine();
            count++;
        }

        return count + ReportStrays(container, known, "Boundary", r);
    }

    /// <summary>
    /// 경사로. <b>역산을 내지 않는다</b> — 지금 레이아웃이 전부 빈 배열이라(평면 전제,
    /// <c>Validate</c> 규칙 ⑧) 되돌릴 형식을 검증할 기회가 없었다. 차이가 보이면 그 사실만
    /// 알리고, 값은 <see cref="BattleStageGreyboxSetup"/> 의 <c>EnsureRamp</c> 를 보고 정한다.
    /// </summary>
    static int DiffRamps(Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find("Ramps");
        HashSet<string> known = new();
        int count = 0;

        foreach (BattleStageLayouts.Ramp ramp in layout.Ramps)
        {
            known.Add(ramp.Name);
            if (container == null || container.Find(ramp.Name) == null)
            {
                r.AppendLine($"[Ramps] {ramp.Name} — 데이터에는 있으나 씬에 없습니다.");
                r.AppendLine();
                count++;
            }
        }

        return count + ReportStrays(container, known, "Ramps", r);
    }

    /// <summary>
    /// 밟는 것들 — 스테이지 출구 포탈과 위험 지대, 그리고 체력 물약. <b>역산이 항등이다</b>:
    /// 데이터의 <c>Portal</c>·<c>Hazard</c>·<c>HealthPotionPickups</c> 가 <c>localPosition</c> 에
    /// 그대로 들어가고 <c>PortalYaw</c> 가 y 회전이 된다.
    ///
    /// <para><b>포탈 안의 <c>Visual</c> 은 보지 않는다.</b> 그건 VFX 프리팹 인스턴스로
    /// 겉모습을 통째로 갖는 것이고(<c>StagePortalVfxSetup</c> 이 소유), 배치는 루트
    /// transform 하나가 갖기 때문이다 — 그래서 이 컨테이너도 엄폐물·프롭과 같은
    /// "직계 자식 하나 = 데이터 한 줄" 규칙 위에 있다.</para>
    /// </summary>
    static int DiffInteractions(
        Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find(InteractionsName);
        HashSet<string> known = new();
        int count = 0;

        count += DiffTrigger(
            container, known, StagePortalName,
            layout.Portal, layout.PortalYaw, "Portal", "PortalYaw", r);

        // Hazard 가 null 이면 기대값이 없다 — 씬에 남아 있으면 ReportStrays 가 잡는다.
        if (layout.Hazard.HasValue)
        {
            count += DiffTrigger(
                container, known, HazardPadName,
                layout.Hazard.Value, 0f, "Hazard", null, r);
        }

        // 체력 물약은 <c>HealthPotionPickups</c> 가 자리를 정하고 <c>BuildInteractions</c> 가
        // 그 자리에 세운다 — 데이터에 줄이 있으니 <b>되먹일 수 있다.</b> 데이터에 방향·크기
        // 항목이 없으므로 위치만 대조한다(<paramref name="yawField"/> 없음).
        for (int index = 0; index < layout.HealthPotionPickups.Length; index++)
        {
            count += DiffTrigger(
                container, known, $"HealthPotion_{index + 1:00}",
                layout.HealthPotionPickups[index], 0f,
                $"HealthPotionPickups[{index}]", null, r);
        }

        // 보스 홀 봉쇄 장치는 <b>데이터에 좌표가 없다</b> — 자리가 원과 문 폭에서 유도되므로
        // (<c>BattleStageLayouts.BossHallDoorCenter</c>) 씬에서 옮겨도 되먹일 줄이 없다.
        // 그래서 대조하지 않고 <b>모르는 자식으로도 취급하지 않는다.</b> 옮기려면 반지름이나
        // 문 폭을 고친다 — 엄폐물의 <c>ZoneSpawns</c> 가 범위 밖인 것과 같은 사정이다.
        known.Add(BossSealName);

        return count + ReportStrays(container, known, InteractionsName, r);
    }

    /// <summary>
    /// 밟는 것 하나를 대조하고, 어긋나면 데이터에 그대로 옮겨 적을 줄을 뱉는다.
    /// <paramref name="yawField"/> 가 <c>null</c> 이면 그 오브젝트는 데이터에 방향이 없다.
    /// </summary>
    static int DiffTrigger(
        Transform container,
        HashSet<string> known,
        string name,
        Vector3 expectedPosition,
        float expectedYaw,
        string positionField,
        string yawField,
        StringBuilder r)
    {
        known.Add(name);
        Transform actual = container == null ? null : container.Find(name);
        if (actual == null)
        {
            r.AppendLine($"[{InteractionsName}] {name} — 데이터에는 있으나 씬에 없습니다.");
            r.AppendLine();
            return 1;
        }

        Quaternion expectedRot = Quaternion.Euler(0f, expectedYaw, 0f);
        if (Same(actual.localPosition, expectedPosition)
            && SameRotation(actual.localRotation, expectedRot)
            && Same(actual.localScale, Vector3.one))
            return 0;

        r.AppendLine($"[{InteractionsName}] {name}");
        AppendTransformDelta(r, actual, expectedPosition, expectedRot, Vector3.one);

        Vector3 p = actual.localPosition;
        Vector3 e = actual.localRotation.eulerAngles;
        string line = $"  ⇒ BattleStageLayouts.cs — {positionField} = "
            + $"new Vector3({F(p.x)}, {F(p.y)}, {F(p.z)})";
        if (yawField != null)
            line += $", {yawField} = {F(Mathf.Repeat(e.y, 360f))}";
        r.AppendLine(line);

        // 옮겨 적을 수 없는 편집은 그 자리에서 알린다 — 데이터에 자리가 없는 값이다.
        if (Mathf.Abs(p.y) >= LengthTolerance)
        {
            r.AppendLine($"  ! y 가 {F(p.y)} 입니다 — 평면 전제(Validate 규칙 ⑧)가 "
                + "0 만 허용하므로 그대로는 데이터로 옮길 수 없습니다.");
        }

        bool yawOnly = Mathf.Abs(Mathf.DeltaAngle(e.x, 0f)) < AngleTolerance
            && Mathf.Abs(Mathf.DeltaAngle(e.z, 0f)) < AngleTolerance;
        if (!yawOnly)
        {
            r.AppendLine("  ! yaw 가 아닌 축이 돌았습니다 — 데이터에는 y 회전만 "
                + "있습니다(눕히거나 기울일 수 없습니다).");
        }
        else if (yawField == null && !SameRotation(actual.localRotation, Quaternion.identity))
        {
            r.AppendLine($"  ! 회전이 붙었지만 {positionField} 에는 방향 항목이 없습니다.");
        }

        if (!Same(actual.localScale, Vector3.one))
        {
            r.AppendLine("  ! 크기가 바뀌었지만 데이터에는 크기 항목이 없습니다 "
                + "— 트리거 크기는 EnsurePortal·EnsureHazard 가 정합니다.");
        }

        r.AppendLine();
        return 1;
    }

    /// <summary>
    /// 드레싱 프롭. <b>역산이 항등이다</b> — <see cref="BattleStageDressing"/> 가
    /// <c>placement.Position</c> 을 <c>localPosition</c> 에 그대로 넣고 컨테이너가 원점에
    /// 정렬돼 있으므로, 씬에서 읽은 값이 곧 데이터 값이다.
    /// </summary>
    static int DiffProps(Transform stageRoot, BattleStageLayouts.Layout layout, StringBuilder r)
    {
        Transform container = stageRoot.Find(DressingName);
        DressingPlan plan = BattleStageDressingLayouts.Build(layout);
        HashSet<string> known = new();
        int count = 0;

        foreach (PropPlacement placement in plan.Props)
        {
            known.Add(placement.Name);
            Transform actual = container == null ? null : container.Find(placement.Name);
            if (actual == null)
            {
                r.AppendLine($"[{DressingName}] {placement.Name} — 데이터에는 있으나 씬에 없습니다.");
                r.AppendLine();
                count++;
                continue;
            }

            Quaternion expectedRot = Quaternion.Euler(placement.Euler);
            if (Same(actual.localPosition, placement.Position)
                && Same(actual.localScale, placement.Scale)
                && SameRotation(actual.localRotation, expectedRot))
                continue;

            r.AppendLine($"[{DressingName}] {placement.Name}  ({placement.Prefab})");
            AppendTransformDelta(r, actual, placement.Position, expectedRot, placement.Scale);

            Vector3 p = actual.localPosition;
            Vector3 e = actual.localRotation.eulerAngles;
            Vector3 s = actual.localScale;
            bool yawOnly = Mathf.Abs(Mathf.DeltaAngle(e.x, 0f)) < AngleTolerance
                && Mathf.Abs(Mathf.DeltaAngle(e.z, 0f)) < AngleTolerance;
            bool unitScale = Same(s, Vector3.one);

            string rotArg = yawOnly
                ? $"{F(Mathf.Repeat(e.y, 360f))}"
                : $"new Vector3({F(e.x)}, {F(e.y)}, {F(e.z)})";
            string scaleArg = unitScale && yawOnly
                ? ""
                : $", new Vector3({F(s.x)}, {F(s.y)}, {F(s.z)})";
            r.AppendLine("  ⇒ BattleStageDressingLayouts.cs — new PropPlacement("
                + $"\"{placement.Name}\", \"{placement.Prefab}\", "
                + $"new Vector3({F(p.x)}, {F(p.y)}, {F(p.z)}), {rotArg}{scaleArg})");
            r.AppendLine("  ! 이 프롭이 반복문에서 만들어진다면 위 한 줄로 바꿀 수 없습니다 "
                + "— 그 반복문의 입력(모서리·간격 등)을 고치세요.");
            r.AppendLine();
            count++;
        }

        return count + ReportStrays(container, known, DressingName, r);
    }

    /// <summary>
    /// 컨테이너 안에서 <b>데이터가 모르는 자식</b>을 알린다. 코드가 소유한 컨테이너이므로
    /// 다음 생성 때 <c>PruneChildren</c> 이 지운다 — 사람이 여기에 손으로 추가한 것이 있으면
    /// 조용히 사라지기 전에 알려야 한다.
    /// </summary>
    static int ReportStrays(Transform container, HashSet<string> known, string label, StringBuilder r)
    {
        if (container == null)
            return 0;

        int count = 0;
        for (int i = 0; i < container.childCount; i++)
        {
            Transform child = container.GetChild(i);
            if (known.Contains(child.name))
                continue;

            Vector3 p = child.localPosition;
            r.AppendLine($"[{label}] {child.name} — 씬에만 있습니다. "
                + "다음 생성 때 PruneChildren 이 지웁니다.");
            r.AppendLine($"  위치 ({F(p.x)}, {F(p.y)}, {F(p.z)})  "
                + "— 남기려면 레이아웃 데이터에 추가하세요.");
            r.AppendLine();
            count++;
        }

        return count;
    }

    // ---- 출력 보조 ----------------------------------------------------------

    static void AppendTransformDelta(
        StringBuilder r, Transform actual, Vector3 expPos, Quaternion expRot, Vector3 expScale)
    {
        Vector3 p = actual.localPosition;
        if (!Same(p, expPos))
        {
            Vector3 d = p - expPos;
            r.AppendLine($"  위치  ({F(expPos.x)}, {F(expPos.y)}, {F(expPos.z)})"
                + $" → ({F(p.x)}, {F(p.y)}, {F(p.z)})   Δ({F(d.x)}, {F(d.y)}, {F(d.z)})");
        }

        Quaternion q = actual.localRotation;
        if (!SameRotation(q, expRot))
        {
            Vector3 ee = expRot.eulerAngles;
            Vector3 ae = q.eulerAngles;
            r.AppendLine($"  회전  ({F(ee.x)}, {F(ee.y)}, {F(ee.z)})"
                + $" → ({F(ae.x)}, {F(ae.y)}, {F(ae.z)})   Δ{F(Quaternion.Angle(expRot, q))}도");
        }

        Vector3 s = actual.localScale;
        if (!Same(s, expScale))
        {
            Vector3 d = s - expScale;
            r.AppendLine($"  크기  ({F(expScale.x)}, {F(expScale.y)}, {F(expScale.z)})"
                + $" → ({F(s.x)}, {F(s.y)}, {F(s.z)})   Δ({F(d.x)}, {F(d.y)}, {F(d.z)})");
        }
    }

    /// <summary>C# 리터럴로 바로 붙여 넣을 수 있게 <c>f</c> 접미사까지 붙인다.</summary>
    static string F(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture) + "f";

    static bool Same(Vector3 a, Vector3 b) =>
        Mathf.Abs(a.x - b.x) < LengthTolerance
        && Mathf.Abs(a.y - b.y) < LengthTolerance
        && Mathf.Abs(a.z - b.z) < LengthTolerance;

    static bool SameRotation(Quaternion a, Quaternion b) =>
        Quaternion.Angle(a, b) < AngleTolerance;

    // ---- 덮어쓰기 가드 · baseline -------------------------------------------

    /// <summary>
    /// <see cref="BattleStageGreyboxSetup"/>·<see cref="BattleStageDressing"/> 이 씬을 덮어쓰기
    /// <b>직전에</b> 부른다. 마지막 생성 이후 사람이 손으로 고친 것이 있으면 <b>중단시킨다</b> —
    /// 그대로 두면 그 손편집이 소리 없이 사라지기 때문이다.
    ///
    /// <para><b>기준은 "씬 vs 데이터"가 아니라 "씬 vs 직전 생성 결과(baseline)"다.</b> 이 구분이
    /// 이 가드의 핵심이다. AI 가 데이터를 고치고 재생성하는 정상 경로에서는 씬이 아직 낡아
    /// 씬 ≠ 데이터지만 씬 == baseline 이므로 통과해야 한다. 손편집일 때만 씬 ≠ baseline 이 된다.</para>
    ///
    /// <para><b>저장했든 안 했든 잡는다.</b> 넘겨받은 <paramref name="scene"/> 는 편집 중인
    /// in-memory 씬이라(전투 씬이 활성이면 <c>EnsureBattleScene</c> 이 그대로 돌려준다),
    /// 저장 전 손편집도 여기서 걸린다. <c>EnsureBattleScene</c>·<c>OpenBattleScene</c> 의
    /// dirty 예외는 <b>다른</b> 씬이 활성이고 dirty 일 때 그 씬을 덮어쓰지 않으려는 별개 장치다.</para>
    /// </summary>
    public static void GuardBeforeOverwrite(Scene scene, string operation)
    {
        Transform stageAreas = FindStageAreas(scene);
        if (stageAreas == null)
            return;   // 아직 아무것도 없다 — Generate 가 처음부터 만든다.

        string current = BuildOwnedDump(stageAreas);
        string baseline = ReadBaseline();

        if (baseline == null)
        {
            Debug.LogWarning(
                $"NAN2026_BATTLE_STAGE_GUARD: baseline 이 없어 이번 '{operation}' 으로 새로 잡습니다. " +
                "손편집 보호는 다음 실행부터 작동합니다.");
            return;   // fail-open — 이번 실행이 baseline 을 무장한다.
        }

        if (!baseline.StartsWith(BaselineSchema, StringComparison.Ordinal))
        {
            Debug.LogWarning(
                $"NAN2026_BATTLE_STAGE_GUARD: baseline 이 옛 판이라 이번 '{operation}' 으로 " +
                "새로 잡습니다(감시 범위가 넓어졌습니다). 손편집 보호는 다음 실행부터 " +
                "작동합니다.");
            return;   // 판이 다른 덤프끼리 비교하면 전부 손편집으로 보인다.
        }

        if (baseline == current)
            return;   // 마지막 생성 이후 손댄 것이 없다.

        int handEdits = CountChangedKeys(baseline, current);

        // 무엇이 바뀌었는지 데이터 기준으로 뽑아 준다 — 그대로 데이터에 옮겨 적으면 백포트다.
        WriteReport(BuildReport(out _));

        throw new InvalidOperationException(
            $"'{operation}' 중단 — 씬에 마지막 생성 이후의 손편집이 {handEdits}건 있습니다.\n" +
            $"• 유지하려면: 'Diff Scene vs Layout' 로 확인 → 데이터에 옮겨 적기 → " +
            $"'{operation} (Force)' 로 재생성.\n" +
            $"• 버릴 생각이면: 바로 '{operation} (Force)'.\n" +
            $"차이 리포트: {ReportPath}");
    }

    /// <summary>
    /// 방금 생성이 만든 씬 상태를 baseline 으로 기록한다. 생성·드레싱이 <b>끝에서</b> 부른다 —
    /// 이 순간의 씬이 "손대지 않은 정상"의 기준점이 된다.
    /// </summary>
    public static void CaptureBaseline(Scene scene)
    {
        Transform stageAreas = FindStageAreas(scene);
        if (stageAreas == null)
            return;

        string full = Path.GetFullPath(BaselinePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllText(full, BuildOwnedDump(stageAreas), new UTF8Encoding(false));
    }

    /// <summary>
    /// 소유 컨테이너 안 모든 자식의 <c>이름 = 위치|회전|크기</c> 를 결정적 순서로 이어 붙인다.
    /// baseline 저장과 현재 상태 비교가 <b>같은 함수</b>를 쓰므로, 손대지 않은 재생성은 반드시
    /// 같은 문자열을 낸다(생성이 결정적이기 때문). 허용 오차만큼 반올림해 끝자리 흔들림을 지운다.
    /// </summary>
    static string BuildOwnedDump(Transform stageAreas)
    {
        List<string> lines = new();

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            Transform stageRoot = stageAreas.Find($"Stage_{layout.Index:00}");
            if (stageRoot == null)
                continue;

            foreach (string containerName in OwnedContainers)
            {
                Transform container = stageRoot.Find(containerName);
                if (container == null)
                    continue;

                for (int i = 0; i < container.childCount; i++)
                {
                    Transform child = container.GetChild(i);
                    Vector3 p = child.localPosition;
                    Vector3 e = child.localEulerAngles;
                    Vector3 s = child.localScale;
                    lines.Add(
                        $"Stage_{layout.Index:00}/{containerName}/{child.name} = " +
                        $"({R(p.x)},{R(p.y)},{R(p.z)})|({R(e.x)},{R(e.y)},{R(e.z)})|({R(s.x)},{R(s.y)},{R(s.z)})");
                }
            }
        }

        lines.Sort(System.StringComparer.Ordinal);
        // 판 표시가 첫 줄이다. ParseDump 는 " = " 가 없는 줄을 무시하므로 비교에 끼지 않는다.
        return BaselineSchema + "\n" + string.Join("\n", lines);
    }

    static string ReadBaseline()
    {
        string full = Path.GetFullPath(BaselinePath);
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }

    /// <summary>두 덤프에서 <c>이름</c>별 값이 다르거나 한쪽에만 있는 항목 수.</summary>
    static int CountChangedKeys(string baseline, string current)
    {
        Dictionary<string, string> a = ParseDump(baseline);
        Dictionary<string, string> b = ParseDump(current);
        int changed = 0;

        foreach (KeyValuePair<string, string> kv in b)
        {
            if (!a.TryGetValue(kv.Key, out string prev) || prev != kv.Value)
                changed++;
        }

        foreach (string key in a.Keys)
        {
            if (!b.ContainsKey(key))
                changed++;   // 씬에서 지워진 것.
        }

        return changed;
    }

    static Dictionary<string, string> ParseDump(string dump)
    {
        Dictionary<string, string> map = new();
        if (string.IsNullOrEmpty(dump))
            return map;

        foreach (string line in dump.Split('\n'))
        {
            int eq = line.IndexOf(" = ", System.StringComparison.Ordinal);
            if (eq > 0)
                map[line.Substring(0, eq)] = line.Substring(eq + 3);
        }

        return map;
    }

    /// <summary>덤프용 반올림 — 허용 오차 자리까지만 남겨 비교가 흔들리지 않게 한다.</summary>
    static string R(float value)
    {
        float snapped = Mathf.Round(value / LengthTolerance) * LengthTolerance;
        if (Mathf.Abs(snapped) < LengthTolerance * 0.5f)
            snapped = 0f;   // -0 을 0 으로.
        return snapped.ToString("0.###", CultureInfo.InvariantCulture);
    }

    // ---- 씬 · 파일 ----------------------------------------------------------

    /// <summary>
    /// <b>열려 있으면 그대로 쓴다.</b> 저장하지 않은 손편집이 대조 대상이므로 다시 열면 안 된다.
    /// </summary>
    static Scene GetSceneWithoutReopening()
    {
        Scene active = EditorSceneManager.GetActiveScene();
        if (active.IsValid() && active.path == ScenePath)
            return active;

        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
        {
            Scene open = EditorSceneManager.GetSceneAt(i);
            if (open.IsValid() && open.path == ScenePath)
                return open;
        }

        return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    }

    static Transform FindStageAreas(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == StageAreasName)
                return root.transform;
        }

        return null;
    }

    static void WriteReport(string report)
    {
        string full = Path.GetFullPath(ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllText(full, report, new UTF8Encoding(false));
    }
}
