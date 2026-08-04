using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// UE 에서 구워 온 Sevarog 텍스처를 반입하고 URP 머티리얼·비주얼 프리팹을 조립한다.
///
/// <para><b>왜 도구가 필요한가</b> — 기본 스킨은 UE 의 material layer 스택이라 텍스처가
/// FBX 로 넘어오지 않는다. <c>Tools/UnrealTools/Pipeline/paragon.ps1 -Stage bake</c> 가
/// 슬롯별로 구운 맵을 <c>Pipeline/Output/Sevarog/Bake/</c>(gitignore)에 남기고, 이 도구가
/// 그것을 저장소 안으로 옮기며 Unity 가 쓰는 형태로 바꾼다. 5슬롯 × 맵 3장이라 손으로
/// 하면 반드시 어긋난다(ASSET_PIPELINE 규칙 2-2 와 같은 취지).</para>
///
/// <para><b>입력이 왜 <c>.hdr</c> 인가</b> — 베이크 결과는 float 텍스처다. UE 의
/// <c>TextureExporterPNG</c> 로 내보내면 변환 없이 8비트로 써서 <b>스캔라인마다 무지개
/// 노이즈</b>가 된 파일이 나오고(실측), emissive 맵은 같은 exporter 에서 assert 로 에디터를
/// 죽인다. 그래서 UE 쪽은 무손실 HDR 로만 내보내고, <b>8비트 변환을 여기서</b> 한다 —
/// 맵마다 색공간이 다르다는 것을 아는 쪽이 여기이기 때문이다.</para>
///
/// <para><b>슬롯이 5개인 이유</b>는 <c>paragon_bake.py</c> 주석에 있다 — 6개 슬롯의 UV 가
/// 전부 0–1 전체를 쓰며 겹쳐서 한 번에 구울 수 없다. 규칙 12(캐릭터당 머티리얼 1~2)를
/// 넘는 것은 그 측정 결과이며, 보스 1마리에 드로우콜 5개는 비싼 쪽이 아니다.</para>
/// </summary>
public static class SevarogMaterialBuilder
{
    const string Root = "Assets/Characters/Sevarog/";
    const string TextureDir = Root + "Textures/Default/";
    const string MaterialDir = Root + "Materials/Default/";
    const string PrefabDir = Root + "Prefabs/Default/";
    const string ModelPath = Root + "Models/Default/SKM_Sevarog.fbx";

    const string BakeDir = "Tools/UnrealTools/Pipeline/Output/Sevarog/Bake";

    /// <summary>
    /// 베이크가 내는 슬롯 이름. <c>paragon_bake.py</c> 의 <c>SLOTS</c> 와 순서가 같아야
    /// 하며, 그 순서가 곧 <c>SkinnedMeshRenderer</c> 의 슬롯 순서다. M06_Black
    /// (<c>M_invis</c>)은 의도적으로 보이지 않는 슬롯이라 굽지 않는다.
    /// </summary>
    static readonly string[] Slots = { "Torso", "Shoulders", "Arms", "Dress", "Hammer" };

    [MenuItem("Tools/NAN2026/Sevarog/Build Materials From Bake")]
    public static void Build()
    {
        string bakeDir = Path.Combine(
            Path.GetDirectoryName(Application.dataPath) ?? ".", BakeDir);

        if (!Directory.Exists(bakeDir))
        {
            Debug.LogError($"[Sevarog] 베이크 폴더가 없다: {bakeDir}\n" +
                           "먼저 Tools/UnrealTools 에서 .\\Pipeline\\paragon.ps1 -Stage bake 를 돌린다.");
            return;
        }

        Directory.CreateDirectory(TextureDir);
        Directory.CreateDirectory(MaterialDir);
        Directory.CreateDirectory(PrefabDir);

        var report = new StringBuilder();
        var produced = new Dictionary<string, Dictionary<string, string>>();

        foreach (string slot in Slots)
        {
            var maps = new Dictionary<string, string>();

            // Base color: 베이크는 linear 로 굽고 Unity albedo 는 sRGB 로 읽으므로
            // 여기서 인코딩한다. 접미사가 곧 import 설정이다(SevarogAssetPostprocessor).
            if (Convert(bakeDir, slot, "D", ChannelMode.BaseColorSrgb, out string d))
                maps["D"] = d;

            // Normal: 이미 [0,1] 로 인코딩된 tangent normal 이라 sRGB 를 씌우면 틀어진다.
            if (Convert(bakeDir, slot, "BN", ChannelMode.RawLinear, out string bn))
                maps["BN"] = bn;

            // UE 의 packed MRS 는 R=Metallic · G=Roughness · B=Specular 다. URP 의
            // _MetallicGlossMap 은 R=Metallic · A=Smoothness 를 읽으므로 채널을 옮긴다.
            if (Convert(bakeDir, slot, "MRS", ChannelMode.MetallicSmoothness, out string ms,
                        "MS"))
                maps["MS"] = ms;

            // Emissive: Sevarog's green rune glow. Values above 1 are clamped, so the
            // map carries the colour and `_EmissionColor` carries the intensity.
            if (Convert(bakeDir, slot, "E", ChannelMode.BaseColorSrgb, out string e))
                maps["E"] = e;

            produced[slot] = maps;
            report.AppendLine($"  {slot}: {(maps.Count == 0 ? "없음" : string.Join(", ", maps.Keys))}");
        }

        AssetDatabase.Refresh();

        int built = 0;
        foreach (string slot in Slots)
        {
            if (produced.TryGetValue(slot, out var maps) && maps.Count > 0 &&
                BuildMaterial(slot, maps) != null)
            {
                built++;
            }
        }

        AssetDatabase.SaveAssets();
        BuildVisualPrefab();

        Debug.Log($"[Sevarog] 텍스처 변환·머티리얼 {built}개 조립 완료\n{report}");
    }

    enum ChannelMode
    {
        /// <summary>linear → sRGB 인코딩, 알파 불투명.</summary>
        BaseColorSrgb,

        /// <summary>값을 그대로 8비트로. 노멀·데이터 맵용.</summary>
        RawLinear,

        /// <summary>R←Metallic, A←(1−Roughness). 나머지 채널은 0.</summary>
        MetallicSmoothness,
    }

    static bool Convert(string bakeDir, string slot, string srcSuffix, ChannelMode mode,
                        out string assetPath, string dstSuffix = null)
    {
        assetPath = null;
        string src = Path.Combine(bakeDir, $"T_Sevarog_{slot}_{srcSuffix}.hdr");
        if (!File.Exists(src))
            return false;

        if (!TryDecodeRadiance(src, out int w, out int h, out float[] rgb))
            return false;

        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            // Radiance 는 위에서 아래로 쓰고 Unity 는 아래에서 위로 읽는다.
            int srcRow = y * w;
            int dstRow = (h - 1 - y) * w;
            for (int x = 0; x < w; x++)
            {
                int s = (srcRow + x) * 3;
                float r = rgb[s], g = rgb[s + 1], b = rgb[s + 2];
                px[dstRow + x] = mode switch
                {
                    ChannelMode.BaseColorSrgb => new Color32(
                        Encode(LinearToSrgb(r)), Encode(LinearToSrgb(g)),
                        Encode(LinearToSrgb(b)), 255),
                    ChannelMode.MetallicSmoothness => new Color32(
                        Encode(r), 0, 0, Encode(1f - Mathf.Clamp01(g))),
                    _ => new Color32(Encode(r), Encode(g), Encode(b), 255),
                };
            }
        }

        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        tex.SetPixels32(px);
        tex.Apply(false, false);

        string dst = $"{TextureDir}T_Sevarog_{slot}_{dstSuffix ?? srcSuffix}.png";
        try
        {
            File.WriteAllBytes(Path.GetFullPath(dst), tex.EncodeToPNG());
            assetPath = dst;
            return true;
        }
        catch (IOException e)
        {
            Debug.LogError($"[Sevarog] PNG 쓰기 실패 {dst}: {e.Message}");
            return false;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    static byte Encode(float v) => (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);

    static float LinearToSrgb(float c)
    {
        c = Mathf.Clamp01(c);
        return c <= 0.0031308f ? c * 12.92f
                               : 1.055f * Mathf.Pow(c, 1f / 2.4f) - 0.055f;
    }

    /// <summary>
    /// Radiance(<c>#?RADIANCE</c>) RGBE 디코더.
    ///
    /// <para>UE 의 <c>export_texture2d</c> 는 <b>RLE 없는 flat RGBE</b> 를 쓴다 —
    /// 1024² 파일이 헤더 51바이트 + <c>1024*1024*4</c> 바이트로 정확히 맞는다(실측).
    /// 그래서 여기서는 flat 만 받고, 크기가 안 맞으면 RLE 로 추정해 <b>조용히 잘못
    /// 읽지 않고 실패</b>한다.</para>
    /// </summary>
    static bool TryDecodeRadiance(string path, out int width, out int height,
                                  out float[] rgb)
    {
        width = height = 0;
        rgb = null;

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (IOException e)
        {
            Debug.LogError($"[Sevarog] HDR 읽기 실패 {path}: {e.Message}");
            return false;
        }

        if (bytes.Length < 16 || bytes[0] != (byte)'#' || bytes[1] != (byte)'?')
        {
            Debug.LogError($"[Sevarog] Radiance 파일이 아니다: {path}");
            return false;
        }

        // 헤더는 빈 줄로 끝나고, 그 다음 줄이 해상도다: "-Y <h> +X <w>".
        int i = 0;
        string resolution = null;
        bool headerDone = false;
        var line = new StringBuilder();
        for (; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'\n')
            {
                line.Append((char)bytes[i]);
                continue;
            }
            string text = line.ToString();
            line.Length = 0;
            if (headerDone)
            {
                resolution = text;
                i++;
                break;
            }
            if (text.Length == 0)
                headerDone = true;
        }

        if (resolution == null)
        {
            Debug.LogError($"[Sevarog] HDR 해상도 줄을 찾지 못했다: {path}");
            return false;
        }

        string[] parts = resolution.Split(new[] { ' ' },
                                          StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture,
                          out int h) ||
            !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture,
                          out int w))
        {
            Debug.LogError($"[Sevarog] HDR 해상도 파싱 실패 '{resolution}': {path}");
            return false;
        }

        long expected = (long)w * h * 4;
        if (bytes.Length - i != expected)
        {
            Debug.LogError(
                $"[Sevarog] HDR 픽셀 바이트가 flat RGBE 와 맞지 않는다 " +
                $"({bytes.Length - i} != {expected}) — RLE 압축본일 수 있다: {path}");
            return false;
        }

        width = w;
        height = h;
        rgb = new float[(long)w * h * 3];
        for (int p = 0; p < w * h; p++)
        {
            int o = i + p * 4;
            int e = bytes[o + 3];
            float scale = e == 0 ? 0f : Mathf.Pow(2f, e - (128 + 8));
            int d = p * 3;
            rgb[d] = bytes[o] * scale;
            rgb[d + 1] = bytes[o + 1] * scale;
            rgb[d + 2] = bytes[o + 2] * scale;
        }
        return true;
    }

    static Material BuildMaterial(string slot, Dictionary<string, string> maps)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Debug.LogError("[Sevarog] URP Lit 셰이더를 찾지 못했다.");
            return null;
        }

        string path = $"{MaterialDir}M_Sevarog_{slot}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }

        Assign(mat, "_BaseMap", maps, "D");
        if (Assign(mat, "_BumpMap", maps, "BN"))
            mat.EnableKeyword("_NORMALMAP");

        if (Assign(mat, "_MetallicGlossMap", maps, "MS"))
        {
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            // 맵이 값을 주므로 스칼라는 중립으로 둔다. 남겨 두면 맵과 곱해져 구운
            // 값이 그대로 나오지 않는다.
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
        }

        if (Assign(mat, "_EmissionMap", maps, "E"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mat.SetColor("_EmissionColor", Color.white);
        }
        else
        {
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }

    static bool Assign(Material mat, string property, Dictionary<string, string> maps,
                       string suffix)
    {
        if (!maps.TryGetValue(suffix, out string assetPath))
            return false;
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (tex == null)
            return false;
        mat.SetTexture(property, tex);
        return true;
    }

    /// <summary>
    /// 모델 + 슬롯 순서대로 머티리얼을 물린 비주얼 프리팹.
    ///
    /// <para>프로젝트의 <c>*EnemyVisual</c> 프리팹 관행을 따른다 — 씬은 프리팹 GUID 만
    /// 참조하므로 겉모습을 갈아도 씬 파일에 diff 가 생기지 않는다(병렬 작업 경계).
    /// <b>Animator controller 는 붙이지 않는다</b> — 보스 상태기계는 이 반입의 범위가
    /// 아니고, 빈 controller 를 넣어 두면 있는 것처럼 보인다.</para>
    /// </summary>
    static void BuildVisualPrefab()
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            Debug.LogError($"[Sevarog] 모델이 없다: {ModelPath}");
            return;
        }

        var mats = new List<Material>();
        foreach (string slot in Slots)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(
                $"{MaterialDir}M_Sevarog_{slot}.mat");
            if (m != null)
                mats.Add(m);
        }
        if (mats.Count == 0)
        {
            Debug.LogWarning("[Sevarog] 머티리얼이 없어 프리팹 조립을 건너뛴다.");
            return;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        try
        {
            instance.name = "SevarogBossVisual";
            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null)
            {
                Debug.LogError("[Sevarog] SkinnedMeshRenderer 를 찾지 못했다.");
                return;
            }

            // 슬롯 6개 중 마지막(M_invis)은 굽지 않았으므로 기존 값을 그대로 둔다.
            Material[] assigned = smr.sharedMaterials;
            for (int i = 0; i < assigned.Length && i < mats.Count; i++)
                assigned[i] = mats[i];
            smr.sharedMaterials = assigned;

            if (instance.GetComponent<Animator>() == null)
                instance.AddComponent<Animator>();

            string path = $"{PrefabDir}SevarogBossVisual.prefab";
            PrefabUtility.SaveAsPrefabAsset(instance, path, out bool ok);
            Debug.Log(ok
                ? $"[Sevarog] 비주얼 프리팹 저장: {path} (머티리얼 {mats.Count}개)"
                : $"[Sevarog] 프리팹 저장 실패: {path}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }
}
