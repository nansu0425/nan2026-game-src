using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// "전투 씬 warm-up 범위" 판정을 한 곳에 모은 헬퍼.
///
/// <para>범위 = 전투 씬 의존성 셰이더 ∪ 렌더 파이프라인 의존성 셰이더(post FX 의
/// Hidden/ 셰이더는 씬이 아니라 URP 에셋·GlobalSettings 가 참조한다), 빼기
/// 타이틀 SVC 가 이미 데우는 variant. 빌드 덤프(<see cref="ShaderVariantDump"/>)·
/// 자동 병합(<see cref="BattleShaderVariantsAutoTrack"/>)·유지보수
/// (<see cref="BattleShaderVariantsMaintenance"/>)가 같은 판정을 쓰도록 공유한다.</para>
/// </summary>
static class BattleShaderVariantsScope
{
    public const string BattleScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    public const string TitleCollectionPath =
        "Assets/Settings/TitleShaderVariants.shadervariants";
    public const string BattleCollectionPath =
        "Assets/Settings/BattleShaderVariants.shadervariants";

    /// <summary><c>Temp/</c> 가 아니라 <c>Library/</c> 인 이유: 에디터를 껐다 켜도
    /// 직전 빌드의 덤프로 유지보수를 돌릴 수 있어야 한다.</summary>
    public const string DumpDirectory = "Library/ShaderVariantBuildDump";

    /// <summary>기계용 variant 키 파일. 한 줄 = <see cref="MakeKey"/> 형식.</summary>
    public const string DumpKeysPath = DumpDirectory + "/variant-keys.txt";

    /// <summary>SVC 단위 키. 탭 구분이라 셰이더 이름의 공백과 충돌하지 않는다.</summary>
    public static string MakeKey(
        string shaderName, PassType passType, IEnumerable<string> sortedKeywords)
    {
        return shaderName + "\t" + (int)passType + "\t" +
            string.Join(" ", sortedKeywords);
    }

    public static string ShaderNameOfKey(string key)
    {
        return key.Substring(0, key.IndexOf('\t'));
    }

    /// <summary>사람이 읽는 형태로 되돌린다.</summary>
    public static string FormatKey(string key)
    {
        string[] parts = key.Split('\t');
        return parts[0] + " | passType=" + (PassType)int.Parse(parts[1]) +
            " | " + parts[2];
    }

    public static HashSet<string> CollectSceneShaderNames()
    {
        var names = new HashSet<string>();
        CollectShaderNames(new[] { BattleScenePath }, names);
        return names;
    }

    public static HashSet<string> CollectPipelineShaderNames()
    {
        var names = new HashSet<string>();
        CollectShaderNames(CollectRenderPipelineAssetPaths(), names);
        return names;
    }

    /// <summary>전투 씬 의존성에 들어 있는 머티리얼 전부(셰이더 null 제외).</summary>
    public static List<Material> CollectBattleMaterials()
    {
        var materials = new List<Material>();
        foreach (string dep in AssetDatabase.GetDependencies(BattleScenePath, true))
        {
            if (!dep.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                continue;
            var material = AssetDatabase.LoadAssetAtPath<Material>(dep);
            if (material != null && material.shader != null)
                materials.Add(material);
        }
        return materials;
    }

    /// <summary>직전 빌드 덤프의 variant 키 집합. 덤프가 없으면 null.</summary>
    public static HashSet<string> ReadDumpKeys()
    {
        if (!File.Exists(DumpKeysPath))
            return null;

        var keys = new HashSet<string>();
        foreach (string line in File.ReadLines(DumpKeysPath))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;
            keys.Add(line);
        }
        return keys;
    }

    /// <summary>
    /// SVC 에셋을 variant 키 집합으로 읽는다. 열거용 공개 API 가 없어
    /// SerializedObject 로 내부 구조(m_Shaders[].first / second.variants[])를 읽는다.
    /// </summary>
    public static void CollectCollectionVariantKeys(
        string assetPath,
        HashSet<string> keys,
        HashSet<string> shaderNames)
    {
        var collection =
            AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(assetPath);
        if (collection == null)
            return;

        var serialized = new SerializedObject(collection);
        SerializedProperty shaders = serialized.FindProperty("m_Shaders");
        if (shaders == null)
            return;

        for (int i = 0; i < shaders.arraySize; i++)
        {
            SerializedProperty entry = shaders.GetArrayElementAtIndex(i);
            var shader = entry.FindPropertyRelative("first").objectReferenceValue
                as Shader;
            if (shader == null)
                continue;

            if (shaderNames != null)
                shaderNames.Add(shader.name);
            if (keys == null)
                continue;

            SerializedProperty variants =
                entry.FindPropertyRelative("second.variants");
            for (int v = 0; v < variants.arraySize; v++)
            {
                SerializedProperty variant = variants.GetArrayElementAtIndex(v);
                keys.Add(MakeKey(
                    shader.name,
                    (PassType)variant.FindPropertyRelative("passType").intValue,
                    SortKeywords(
                        variant.FindPropertyRelative("keywords").stringValue)));
            }
        }
    }

    public static string[] SortKeywords(string spaceSeparated)
    {
        return spaceSeparated
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
    }

    static void CollectShaderNames(
        IEnumerable<string> rootPaths, HashSet<string> into)
    {
        foreach (string root in rootPaths)
        {
            foreach (string dep in AssetDatabase.GetDependencies(root, true))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(dep);
                if (shader != null)
                    into.Add(shader.name);
            }
        }
    }

    /// <summary>
    /// 렌더 파이프라인이 끌고 들어가는 에셋 루트: Graphics/Quality 의 URP 에셋과
    /// URP GlobalSettings(Unity 6 는 Blit·post FX 등 Hidden/ 셰이더 참조가 여기 산다).
    /// </summary>
    static IEnumerable<string> CollectRenderPipelineAssetPaths()
    {
        var paths = new HashSet<string>();

        AddAssetPath(paths, GraphicsSettings.defaultRenderPipeline);
        for (int i = 0; i < QualitySettings.names.Length; i++)
            AddAssetPath(paths, QualitySettings.GetRenderPipelineAssetAt(i));

        foreach (string guid in AssetDatabase.FindAssets(
                     "t:RenderPipelineGlobalSettings"))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        return paths;
    }

    static void AddAssetPath(HashSet<string> paths, UnityEngine.Object asset)
    {
        if (asset == null)
            return;
        string path = AssetDatabase.GetAssetPath(asset);
        if (!string.IsNullOrEmpty(path))
            paths.Add(path);
    }
}
