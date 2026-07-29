using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 적 셋업이 공유하는 에셋 조작 헬퍼. 스켈레톤 계열에서 출발했지만 돌진형
/// (BookHeadMonster)도 같은 것을 쓴다.
///
/// <para><b>왜 모았는가</b> — <see cref="SkeletonKnightEnemySetup"/> 과
/// <see cref="SkeletonCrossbowEnemySetup"/> 은 파츠 레시피·무기·공격 클립만 다르고
/// 나머지가 같은데, 처음에는 파일 두 개에 통째로 복제돼 있었다. 그 상태에서
/// 컨트롤러 구조가 바뀌는 변경(피격 스테이트 추가 — 2026-07-29)을 넣으면 같은 코드를
/// 두 번 써야 하고, <b>한쪽만 고치는 사고가 남는다.</b> 실제로 클립 검색 루트는 이미
/// 갈라져 있었다 — 석궁만 <c>Assets/Kevin Iglesias</c> 를 봤고 기사는 못 봐서, 기사
/// 컨트롤러에 Human 팩 클립을 넣으려는 순간 예외로 죽었다.</para>
/// </summary>
public static class EnemySetupShared
{
    /// <summary>
    /// 이름이 정확히 일치하는 클립을 찾고, <b>없으면 던진다.</b> 조용히 null 을
    /// 돌려주면 블렌드트리 슬롯이 빈 채로 저장되고, 증상("걷기만 안 나온다")에서
    /// 원인(클립 이름 오타)까지 거리가 멀어진다. 못 찾을 때는 실제 존재하는 이름
    /// 목록을 함께 보여줘 오타를 바로 잡을 수 있게 한다.
    /// </summary>
    public static AnimationClip FindRequiredClip(
        string clipName, string[] searchRoots)
    {
        List<string> available = new();

        foreach (string guid in
                 AssetDatabase.FindAssets("t:AnimationClip", searchRoots))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (UnityEngine.Object asset in
                     AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is not AnimationClip clip ||
                    clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(clip.name, clipName, StringComparison.Ordinal))
                    return clip;

                available.Add(clip.name);
            }
        }

        throw new InvalidOperationException(
            $"클립 '{clipName}' 을 찾지 못했습니다. 검색 루트: " +
            $"{string.Join(", ", searchRoots)} · 존재하는 클립: " +
            string.Join(", ", available.Distinct().OrderBy(n => n)));
    }

    /// <summary>
    /// 프리뷰 씬에서 프리팹을 저장할 때 스킨드 메시의 bounds 가 NaN 이 되는 사례가
    /// 이 저장소에 기록돼 있다(<see cref="DarkKnightPlayerSetup"/>). 저장 직전에
    /// 막는다 — NaN bounds 는 컬링을 망가뜨려 적이 통째로 안 보인다.
    /// </summary>
    public static void ValidateFiniteSkinnedMeshBounds(GameObject visual)
    {
        foreach (SkinnedMeshRenderer renderer in
                 visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Bounds bounds = renderer.localBounds;
            if (IsFinite(bounds.center) && IsFinite(bounds.extents))
                continue;

            throw new InvalidOperationException(
                $"{renderer.gameObject.name} 의 bounds 가 유한하지 않습니다.");
        }
    }

    static bool IsFinite(Vector3 value) =>
        !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
        !float.IsNaN(value.z) && !float.IsInfinity(value.z);

    public static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int index = 1; index < parts.Length; index++)
        {
            string next = $"{current}/{parts[index]}";
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }

    /// <summary>경로에서 마지막 <c>/</c> 앞까지 — 그 에셋이 들어갈 폴더.</summary>
    public static void EnsureParentFolder(string assetPath) =>
        EnsureFolder(assetPath[..assetPath.LastIndexOf('/')]);
}
