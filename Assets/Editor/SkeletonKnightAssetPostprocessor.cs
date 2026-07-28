using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>Assets/Characters/SkeletonKnight/</c> 아래 에셋의 import 설정을 강제한다.
/// ASSET_PIPELINE.md 규칙 2-2 — <i>"수작업 import 설정은 3인이 동시에 에셋을 넣는
/// 일정에서 반드시 어긋난다. 폴더 규칙에 따라 코드가 강제해야 한다."</i>
///
/// <para><b><see cref="MannyAssetPostprocessor"/> 를 일반화하지 않은 이유</b>(규칙 4가
/// 요구하는 것과 다름) — 그 파일은 §7 #12 에서 <i>"원작자 판단"</i> 으로 열려 있는 공유
/// 파일이라 지금 건드리면 규칙 5(1인 1파일 소유)와 18②(자기 소유 폴더 밖을 자동 실행이
/// 쓰지 않는다)에 걸린다. 경로를 좁힌 새 파일이 훨씬 싸고, 규칙 4의 일반화는 트랙 C
/// 후속 과제로 남는다.</para>
///
/// <para><b>⚠ <c>animationType</c> 을 건드리지 않는다.</b> 기사 모델과 클립 7개는
/// 이미 <c>Humanoid</c> + <c>avatarSetup: 2</c>(다른 아바타에서 복사)로 들어와 있고,
/// 여기서 덮어쓰면 리타겟이 통째로 죽는다. <see cref="MannyAssetPostprocessor"/> 가
/// <c>Assets/Animations/</c> 의 모든 FBX 를 <c>Generic</c> 으로 강제하는 것과 정반대의
/// 요구라, <b>이 캐릭터의 파일을 그 폴더에 두면 안 된다.</b></para>
/// </summary>
public sealed class SkeletonKnightAssetPostprocessor : AssetPostprocessor
{
    const string Root = "Assets/Characters/SkeletonKnight/";
    const string AnimationRoot = Root + "Animations/";
    const string ImportMarker = "NAN2026_SKELETONKNIGHT_IMPORT_V1";

    /// <summary>
    /// 팩 폴더도 크기 상한의 대상이다. 적이 팩의 원본 머티리얼(Shader Graph)을 쓰기로
    /// 했고, 그 그래프가 참조하는 텍스처 24장이 전부 이쪽에 있다.
    ///
    /// <para><b>소스 파일은 건드리지 않는다.</b> 여기서 하는 것은 <b>빌드에 들어가는
    /// 크기</b>를 정하는 import 설정뿐이고, 4096 원본은 디스크에 그대로 남는다. 나중에
    /// 해상도를 올리고 싶으면 상수 하나만 바꾸면 된다 — 소스를 줄여 저장하는 방식은
    /// 노멀 맵을 망가뜨린 전례가 있어 쓰지 않는다.</para>
    /// </summary>
    const string PackRoot = "Assets/Skeleton_Knight_Modular/";

    /// <summary>
    /// 캐릭터 텍스처 상한. <b>규칙 10 의 512 에서 올린 값이며 개별 승인 대상이다</b>
    /// (규칙 11 이 normal map 을 다루는 방식과 같다).
    ///
    /// <para><b>올린 이유</b> — 이 팩의 갑옷 텍스처는 긁힘·리벳 같은 미세 디테일이
    /// 4096 기준으로 그려져 있다. 512 로 내리면 그 디테일이 픽셀보다 작아져
    /// <b>노이즈가 되고 화면에서 지글거린다.</b> 밉맵·삼선형·이방성은 멀어질 때를
    /// 도울 뿐 기본 레벨이 이미 뭉개진 것은 못 고친다.</para>
    ///
    /// <para><b>예산</b> — 이 캐릭터의 텍스처 6장이 512 에서 약 1.1MB, 1024 에서 약
    /// 4.5MB 다. §9 의 다운로드 목표선 55MB 에 3.4MB 를 더하는 것이고, 이 적은 화면에
    /// 40마리가 동시에 나오는 주력 에셋이라 예산을 쓸 값어치가 가장 높은 곳이다.</para>
    ///
    /// <para>원본 PNG 자체를 1024 로 줄여 커밋했으므로 <b>1024 가 우리가 가진
    /// 최대치</b>다. 더 올리려면 Asset Store 에서 재임포트해야 한다.</para>
    /// </summary>
    const int MaxTextureSize = 1024;

    void OnPreprocessModel()
    {
        if (!IsOurs())
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.userData = ImportMarker;

        bool isAnimation = assetPath.StartsWith(
            AnimationRoot, StringComparison.Ordinal);

        importer.importAnimation = isAnimation;

        if (isAnimation)
        {
            importer.animationCompression =
                ModelImporterAnimationCompression.Optimal;
            importer.resampleCurves = true;
            return;
        }

        // 메시 전용(기사 본체·무기). 스킨드 메시라 optimizeMeshPolygons 는 켜도
        // 안전하지만, isReadable 은 반드시 꺼야 메모리에 사본이 안 남는다.
        importer.importBlendShapes = false;
        importer.isReadable = false;
        importer.optimizeMeshPolygons = true;
        importer.optimizeMeshVertices = true;
    }

    void OnPreprocessTexture()
    {
        if (!IsOurs() && !IsPack())
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.maxTextureSize = MaxTextureSize;
        importer.mipmapEnabled = true;
        importer.userData = ImportMarker;

        // 지글거림 대책 둘. 기본값(Bilinear · aniso 1)은 쿼터뷰에 맞지 않는다.
        //  · Trilinear — 밉 단계 사이를 섞어 전환 지점의 끊김을 없앤다.
        //  · aniso 4  — 이 카메라는 대상을 항상 비스듬히 본다(§4-3 의 고정 쿼터뷰).
        //    비스듬한 면은 밉 선택이 과하게 흐려지거나 반짝이는데 이게 그 보정이다.
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 4;

        // 접미사가 곧 설정이다(§2-1). 여기서 갈리므로 파일명을 바꾸면 설정이 틀어진다.
        if (HasSuffix("_BN"))
        {
            importer.textureType = TextureImporterType.NormalMap;
            EnableNormalMapFadeout(importer);
        }
        else if (HasSuffix("_MS"))
        {
            // Metallic=R / Smoothness=A 로 패킹된 데이터 맵이다. 색이 아니므로
            // sRGB 로 읽으면 값이 틀어진다.
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
        }
        else
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
        }

        // 기본 설정만으로는 플랫폼별로 안 걸린다. WebGL 이 우리 유일한 빌드 대상이므로
        // 명시적으로 덮어써야 §9 의 예산이 실제로 지켜진다.
        importer.SetPlatformTextureSettings(
            new TextureImporterPlatformSettings
            {
                name = "WebGL",
                overridden = true,
                maxTextureSize = MaxTextureSize,
                format = TextureImporterFormat.Automatic,
                textureCompression = TextureImporterCompression.Compressed,
            });
    }

    /// <summary>
    /// <b>Fadeout Mip Maps</b> — 노멀 맵 지글거림 전용 도구다. 밉 단계가 내려갈수록
    /// 노멀을 평평한 <c>(0,0,1)</c> 쪽으로 섞어, 먼 거리에서 픽셀마다 법선이 튀며
    /// 반짝이는 것을 없앤다.
    ///
    /// <para><b>노멀 맵을 빼는 것과 다르다</b> — 가까이서는 요철이 그대로 살아 있고
    /// 멀어질 때만 죽는다. 조명이 있는 씬에서 노멀을 포기하지 않고 지글거림만 잡는
    /// 방법이라 §14-1 의 아트 방향이 정해지기 전에도 안전하다.</para>
    ///
    /// <para>시작·끝은 <b>밉 레벨</b> 번호다. 1에서 시작해 4에서 완전히 평평해진다 —
    /// 적이 화면에서 작아지는 구간과 대략 맞는다(추정 — 눈으로 보고 조정할 값).</para>
    /// </summary>
    static void EnableNormalMapFadeout(TextureImporter importer)
    {
        TextureImporterSettings settings = new();
        importer.ReadTextureSettings(settings);

        settings.fadeOut = true;
        settings.mipmapFadeDistanceStart = 1;
        settings.mipmapFadeDistanceEnd = 4;

        importer.SetTextureSettings(settings);
    }

    bool IsOurs() =>
        assetPath.StartsWith(Root, StringComparison.Ordinal);

    bool IsPack() =>
        assetPath.StartsWith(PackRoot, StringComparison.Ordinal);

    /// <summary>
    /// 우리 폴더는 <c>_D</c>/<c>_BN</c>/<c>_MS</c> 접미사 규약(§2-1)을 쓰지만, 팩은
    /// 자기 이름 규칙(<c>*_Normal</c>, <c>*_MetallicSmoothness</c>)을 쓴다. 둘 다
    /// 인식해야 노멀 맵이 색 텍스처로 들어가는 사고를 막는다.
    /// </summary>
    bool HasSuffix(string suffix)
    {
        if (assetPath.EndsWith(
                $"{suffix}.png", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return suffix switch
        {
            "_BN" => assetPath.EndsWith(
                "_Normal.png", StringComparison.OrdinalIgnoreCase),
            "_MS" => assetPath.EndsWith(
                "_MetallicSmoothness.png", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }
}
