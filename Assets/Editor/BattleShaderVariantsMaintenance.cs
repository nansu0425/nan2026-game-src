using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>BattleShaderVariants</c> 유지보수 — 놓침과 낡음을 감이 아니라 검사로 잡는다.
///
/// <list type="bullet">
/// <item><b>stale 제거</b>: 직전 빌드 덤프(<see cref="ShaderVariantDump"/>)에 없는
/// variant 는 이제 빌드에 존재하지 않는 것(설정 드리프트 등)이라 데워도 no-op 이다 —
/// 자동으로 걷어낸다. 실측 근거: SVC 를 빌드에 실어도 키워드 축이 사라진 조합은
/// 되살아나지 않는다(2026-08-08 덤프의 _LIGHT_LAYERS 4건).</item>
/// <item><b>커버리지 검사</b>: 전투 씬 의존성 머티리얼인데 그 셰이더의 variant 가
/// SVC 에 하나도 없으면 경고 — 그 콘텐츠가 나오는 순간 런타임 컴파일이 확정이라는
/// 뜻이다(2026-08-08 측정에서 보스 Sevarog VFX 27종이 이 상태였다).</item>
/// </list>
///
/// <para>빌드 직후 자동으로 돌고(<see cref="ShaderVariantDump.OnPostprocessBuild"/>),
/// 메뉴로도 돌 수 있다. 메뉴 실행은 "마지막 빌드 덤프" 기준이라는 한계가 있다 —
/// 마지막 빌드 이후 플레이 병합으로 들어온 런타임 키워드 조합을 stale 로 오판해
/// 지울 수 있는데, 그 variant 는 다음 플레이에서 다시 병합되고 다음 빌드부터는
/// 덤프에 실리므로 자가 회복된다.</para>
/// </summary>
static class BattleShaderVariantsMaintenance
{
    /// <summary>전체 빌드 덤프는 ~5,500개다. 이보다 한참 작으면 부분/깨진 덤프로
    /// 보고 stale 제거를 건너뛴다 — 빈 덤프로 SVC 를 전멸시키는 사고 방지.</summary>
    const int MinimumCredibleDumpVariants = 1000;

    [MenuItem("Tools/NAN2026/Shaders/Prune And Check Battle Shader Variants")]
    static void RunFromMenu()
    {
        Debug.Log("[BattleShaderVariantsMaintenance]\n" + Run());
    }

    /// <summary>stale 제거 + 커버리지 검사. 반환값은 빌드 summary 에 덧붙는 텍스트.</summary>
    public static string Run()
    {
        var report = new System.Text.StringBuilder();
        PruneStaleVariants(report);
        CheckMaterialCoverage(report);
        return report.ToString();
    }

    static void PruneStaleVariants(System.Text.StringBuilder report)
    {
        report.AppendLine("[stale 제거]");

        HashSet<string> dumpKeys = BattleShaderVariantsScope.ReadDumpKeys();
        if (dumpKeys == null)
        {
            report.AppendLine(
                "빌드 덤프가 없어 건너뜀 — WebGL 빌드를 한 번 돌리면 생긴다 " +
                $"({BattleShaderVariantsScope.DumpKeysPath})");
            return;
        }
        if (dumpKeys.Count < MinimumCredibleDumpVariants)
        {
            report.AppendLine(
                $"덤프가 {dumpKeys.Count}개뿐이라 부분 덤프로 보고 건너뜀 " +
                $"(기준 {MinimumCredibleDumpVariants}개)");
            return;
        }

        var collection = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(
            BattleShaderVariantsScope.BattleCollectionPath);
        if (collection == null)
        {
            report.AppendLine(
                $"{BattleShaderVariantsScope.BattleCollectionPath} 를 찾지 못해 건너뜀");
            return;
        }

        var serialized = new SerializedObject(collection);
        SerializedProperty shaders = serialized.FindProperty("m_Shaders");
        var removed = new List<string>();

        for (int i = shaders.arraySize - 1; i >= 0; i--)
        {
            SerializedProperty entry = shaders.GetArrayElementAtIndex(i);
            var shader = entry.FindPropertyRelative("first").objectReferenceValue
                as Shader;

            if (shader == null)
            {
                // 셰이더 에셋이 사라진 항목 — 데울 수도 없다.
                removed.Add("(missing shader reference)");
                shaders.DeleteArrayElementAtIndex(i);
                continue;
            }

            SerializedProperty variants =
                entry.FindPropertyRelative("second.variants");
            for (int v = variants.arraySize - 1; v >= 0; v--)
            {
                SerializedProperty variant = variants.GetArrayElementAtIndex(v);
                string key = BattleShaderVariantsScope.MakeKey(
                    shader.name,
                    (UnityEngine.Rendering.PassType)
                        variant.FindPropertyRelative("passType").intValue,
                    BattleShaderVariantsScope.SortKeywords(
                        variant.FindPropertyRelative("keywords").stringValue));

                if (dumpKeys.Contains(key))
                    continue;

                removed.Add(BattleShaderVariantsScope.FormatKey(key));
                variants.DeleteArrayElementAtIndex(v);
            }

            if (variants.arraySize == 0)
                shaders.DeleteArrayElementAtIndex(i);
        }

        if (removed.Count == 0)
        {
            report.AppendLine("stale 없음");
            return;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(collection);
        AssetDatabase.SaveAssetIfDirty(collection);

        report.AppendLine($"제거 {removed.Count}건:");
        foreach (string entry in removed)
            report.AppendLine("  " + entry);
        Debug.Log(
            $"[BattleShaderVariantsMaintenance] stale variant {removed.Count}건을 " +
            $"{BattleShaderVariantsScope.BattleCollectionPath} 에서 제거했다. " +
            "git diff 로 확인하고 함께 커밋할 것.");
    }

    static void CheckMaterialCoverage(System.Text.StringBuilder report)
    {
        report.AppendLine("[커버리지]");

        var covered = new HashSet<string>();
        BattleShaderVariantsScope.CollectCollectionVariantKeys(
            BattleShaderVariantsScope.BattleCollectionPath, null, covered);
        BattleShaderVariantsScope.CollectCollectionVariantKeys(
            BattleShaderVariantsScope.TitleCollectionPath, null, covered);

        // 빌드 덤프에 variant 가 하나라도 있는 셰이더 — "데울 수 있는" 셰이더의
        // ground truth. 에디터 의존성 걷기는 FBX material remap 처럼 renderer 가
        // 실제로 안 쓰는 머티리얼도 물어 오는데(실증: SKNight_03/05/06), 그 셰이더는
        // 빌드에 variant 0개라 데울 수도, 런타임에 요청될 수도 없다.
        HashSet<string> dumpShaders = null;
        HashSet<string> dumpKeys = BattleShaderVariantsScope.ReadDumpKeys();
        if (dumpKeys != null)
        {
            dumpShaders = new HashSet<string>(
                dumpKeys.Select(BattleShaderVariantsScope.ShaderNameOfKey));
        }

        // 셰이더 → 그 셰이더를 쓰는 전투 머티리얼들. variant 단위가 아니라 셰이더
        // 단위인 이유: "하나도 안 데워진 셰이더"가 위험한 놓침(콘텐츠 통째 누락)이고,
        // 키워드 조합 차이는 플레이 병합이 채우는 몫이다.
        var actionable = new Dictionary<string, List<string>>();
        var deadSuspect = new Dictionary<string, List<string>>();
        foreach (Material material in
                 BattleShaderVariantsScope.CollectBattleMaterials())
        {
            string shaderName = material.shader.name;
            if (covered.Contains(shaderName))
                continue;

            Dictionary<string, List<string>> bucket =
                dumpShaders != null && !dumpShaders.Contains(shaderName)
                    ? deadSuspect
                    : actionable;
            List<string> users;
            if (!bucket.TryGetValue(shaderName, out users))
            {
                users = new List<string>();
                bucket[shaderName] = users;
            }
            users.Add(material.name);
        }

        if (actionable.Count == 0 && deadSuspect.Count == 0)
        {
            report.AppendLine("전투 머티리얼 전부가 SVC 에 항목이 있다");
            return;
        }

        if (actionable.Count > 0)
        {
            report.AppendLine(
                $"SVC 에 variant 가 하나도 없는 셰이더 {actionable.Count}개 — " +
                "이 콘텐츠가 나오는 순간 런타임 컴파일이 일어난다. " +
                "그 상황을 에디터에서 한 번 플레이하면 자동 병합이 채운다:");
            AppendBucket(report, actionable);
            Debug.LogWarning(
                "[BattleShaderVariantsMaintenance] warm-up 에서 통째로 빠진 셰이더 " +
                $"{actionable.Count}개 — 자세한 목록은 리포트 참조.");
        }

        if (deadSuspect.Count > 0)
        {
            report.AppendLine(
                $"빌드에 variant 가 0개인 셰이더 {deadSuspect.Count}개 — 에디터 " +
                "의존성에만 걸리는 죽은 참조(FBX remap 등) 의심. 데울 수 없고 " +
                "런타임 요청도 불가하니 경고 아님. 정리하면 의존성 걷기에서 사라진다:");
            AppendBucket(report, deadSuspect);
        }
    }

    static void AppendBucket(
        System.Text.StringBuilder report, Dictionary<string, List<string>> bucket)
    {
        foreach (KeyValuePair<string, List<string>> pair in
                 bucket.OrderBy(p => p.Key, System.StringComparer.Ordinal))
        {
            report.AppendLine(
                $"  {pair.Key}  (머티리얼: {string.Join(", ", pair.Value)})");
        }
    }
}
