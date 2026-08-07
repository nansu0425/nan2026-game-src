using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 에디터 <b>플레이 세션마다</b> Unity 가 추적한 셰이더 variant 를
/// <c>BattleShaderVariants</c> 에 자동 병합한다(추가만, 삭제 없음).
///
/// <para><b>왜.</b> 이 SVC 는 원래 1회성 추적 플레이(Graphics Settings 의
/// Save to asset)로 만들어졌는데, 그 이후 추가된 콘텐츠는 사람이 다시 추적해야만
/// 들어갔다 — 2026-08-08 측정에서 보스 Sevarog VFX 셰이더 전부가 빠져 있던 원인.
/// 병합을 플레이 종료마다 자동으로 돌리면 "개발하며 플레이하는 것 자체"가 수집이
/// 된다. variant 는 실제 GPU 요청에서 왔으므로 키워드가 런타임과 정확히 같다.</para>
///
/// <para><b>절단선.</b> 추적 버퍼는 씬 뷰 같은 에디터 렌더도 쌓으므로(안개 꺼진 씬 뷰
/// 조합 등 플레이어가 절대 안 쓰는 variant), 플레이 <b>진입 때 비우고</b> 종료 때
/// 병합한다 — 남는 것은 대략 그 플레이 세션의 요청뿐이다. 추가 방어로
/// 전투 범위(<see cref="BattleShaderVariantsScope"/>) 밖 셰이더와 타이틀 SVC 가
/// 이미 데우는 variant 는 거른다.</para>
///
/// <para>병합으로 SVC 가 자라면 git diff 로 보인다 — 씬 손편집을 데이터로 되먹이는
/// 프로젝트 규약과 같은 방향이다. 커밋에 함께 실을 것.</para>
/// </summary>
static class BattleShaderVariantsAutoTrack
{
    /// <summary>추적 버퍼를 에셋으로 내리는 임시 경로. 병합 직후 지운다.</summary>
    const string TempTrackedPath = "Assets/TrackedShaderVariantsTemp.shadervariants";

    // Graphics Settings 의 "Save to asset" 이 쓰는 추적 API — 6000.3 에서는 전부
    // internal 이라(2026-08-08 reflection 으로 확인) 이 경로로 부른다. Unity 판이
    // 바뀌어 사라지면 조용히 망가지는 대신 병합 시점에 경고를 낸다.
    static readonly MethodInfo TrackedVariantCount = FindShaderUtil(
        "GetCurrentShaderVariantCollectionVariantCount");
    static readonly MethodInfo SaveTracked = FindShaderUtil(
        "SaveCurrentShaderVariantCollection");
    static readonly MethodInfo ClearTracked = FindShaderUtil(
        "ClearCurrentShaderVariantCollection");

    static MethodInfo FindShaderUtil(string name)
    {
        return typeof(ShaderUtil).GetMethod(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
    }

    static bool TrackingApiAvailable
    {
        get
        {
            return TrackedVariantCount != null &&
                SaveTracked != null &&
                ClearTracked != null;
        }
    }

    [InitializeOnLoadMethod]
    static void Register()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            // 에디터 렌더가 쌓아 둔 추적을 버린다 — 이번 세션의 절단선.
            if (TrackingApiAvailable)
                ClearTracked.Invoke(null, null);
        }
        else if (change == PlayModeStateChange.EnteredEditMode)
        {
            try
            {
                MergeTrackedIntoBattleCollection();
            }
            catch (Exception e)
            {
                Debug.LogError(
                    "[BattleShaderVariantsAutoTrack] 병합 실패: " + e);
            }
        }
    }

    /// <summary>수동 실행 통로 — 의도적 추적 세션을 즉시 굳히고 싶을 때.</summary>
    [MenuItem("Tools/NAN2026/Shaders/Merge Tracked Shader Variants Now")]
    static void MergeFromMenu()
    {
        MergeTrackedIntoBattleCollection();
    }

    static void MergeTrackedIntoBattleCollection()
    {
        if (!TrackingApiAvailable)
        {
            Debug.LogWarning(
                "[BattleShaderVariantsAutoTrack] ShaderUtil 추적 API 를 찾지 못해 " +
                "자동 병합이 꺼졌다. Unity 업그레이드로 internal API 가 바뀐 것 — " +
                "BattleShaderVariantsAutoTrack.FindShaderUtil 을 손봐야 한다.");
            return;
        }

        int trackedCount = (int)TrackedVariantCount.Invoke(null, null);
        if (trackedCount <= 0)
            return;

        var battle = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(
            BattleShaderVariantsScope.BattleCollectionPath);
        if (battle == null)
        {
            Debug.LogWarning(
                "[BattleShaderVariantsAutoTrack] " +
                $"{BattleShaderVariantsScope.BattleCollectionPath} 가 없어 병합을 건너뛴다.");
            return;
        }

        AssetDatabase.DeleteAsset(TempTrackedPath);
        SaveTracked.Invoke(null, new object[] { TempTrackedPath });
        var tracked = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(
            TempTrackedPath);
        if (tracked == null)
        {
            Debug.LogWarning(
                "[BattleShaderVariantsAutoTrack] 추적 버퍼 저장에 실패해 병합을 건너뛴다.");
            return;
        }

        HashSet<string> scope = BattleShaderVariantsScope.CollectSceneShaderNames();
        scope.UnionWith(BattleShaderVariantsScope.CollectPipelineShaderNames());
        var titleKeys = new HashSet<string>();
        BattleShaderVariantsScope.CollectCollectionVariantKeys(
            BattleShaderVariantsScope.TitleCollectionPath, titleKeys, null);

        var addedByShader = new Dictionary<string, int>();
        int added = 0;
        int invalid = 0;

        var serialized = new SerializedObject(tracked);
        SerializedProperty shaders = serialized.FindProperty("m_Shaders");
        for (int i = 0; i < shaders.arraySize; i++)
        {
            SerializedProperty entry = shaders.GetArrayElementAtIndex(i);
            var shader = entry.FindPropertyRelative("first").objectReferenceValue
                as Shader;
            if (shader == null || !scope.Contains(shader.name))
                continue;

            SerializedProperty variants =
                entry.FindPropertyRelative("second.variants");
            for (int v = 0; v < variants.arraySize; v++)
            {
                SerializedProperty variant = variants.GetArrayElementAtIndex(v);
                var passType = (PassType)
                    variant.FindPropertyRelative("passType").intValue;
                string[] keywords = BattleShaderVariantsScope.SortKeywords(
                    variant.FindPropertyRelative("keywords").stringValue);

                if (titleKeys.Contains(BattleShaderVariantsScope.MakeKey(
                        shader.name, passType, keywords)))
                    continue;

                try
                {
                    // Add 는 이미 있으면 false — 병합이 자연히 멱등이다.
                    if (battle.Add(new ShaderVariantCollection.ShaderVariant(
                            shader, passType, keywords)))
                    {
                        added++;
                        int count;
                        addedByShader.TryGetValue(shader.name, out count);
                        addedByShader[shader.name] = count + 1;
                    }
                }
                catch (ArgumentException)
                {
                    // 셰이더가 선언하지 않는 조합(추적과 에셋 상태가 어긋난 경우).
                    invalid++;
                }
            }
        }

        if (added > 0)
        {
            EditorUtility.SetDirty(battle);
            AssetDatabase.SaveAssetIfDirty(battle);

            string detail = string.Join(
                ", ",
                addedByShader
                    .OrderByDescending(p => p.Value)
                    .Select(p => p.Key + " +" + p.Value));
            Debug.Log(
                $"[BattleShaderVariantsAutoTrack] 이번 세션에서 variant {added}개를 " +
                $"BattleShaderVariants 에 병합 (계 {battle.variantCount}개). " +
                $"git diff 확인 후 함께 커밋할 것. 추가분: {detail}" +
                (invalid > 0 ? $" / 무효 조합 {invalid}건 건너뜀" : ""));
        }

        ClearTracked.Invoke(null, null);
        AssetDatabase.DeleteAsset(TempTrackedPath);
    }
}
