using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>Assets/Characters/Sorceress/Animations/</c> 아래 FBX 의 import 설정을 강제한다.
/// ASSET_PIPELINE.md 규칙 2-2 — <i>"수작업 import 설정은 3인이 동시에 에셋을 넣는
/// 일정에서 반드시 어긋난다. 폴더 규칙에 따라 코드가 강제해야 한다."</i>
///
/// <para><b>범위를 <c>Animations/</c> 로 좁힌 이유</b> —
/// <see cref="SkeletonKnightAssetPostprocessor"/> 는 캐릭터 루트 전체를 덮지만 여기서는
/// 그럴 수 없다. <c>Models/Default/SKM_Sorceress.fbx</c> 는 <c>externalObjects</c> 로
/// 머티리얼 하나를 밖으로 빼서 물고 있고(<c>materialImportMode: 2</c>), 아래가 그것을
/// <c>None</c> 으로 덮으면 <b>메시가 머티리얼을 잃는다.</b> 모델의 설정을 코드로
/// 옮기는 것은 별개 작업이라 여기 섞지 않는다.</para>
///
/// <para><b>클립 이름을 여기서 정하는 이유</b> — Mixamo 가 내보내는 FBX 는 take 이름이
/// <b>예외 없이 <c>mixamo.com</c></b> 이다. 그대로 두면 이 폴더의 클립이 전부 같은
/// 이름으로 들어와 Animator 에서 구분되지 않는다. 파일명이 곧 클립 이름이 되게 한다
/// (저장소 선례: <c>Skeleton@Attack01.fbx</c> → 클립 <c>Skeleton@Attack01</c>).</para>
///
/// <para><b>⚠ <see cref="ModelImporter.animationType"/> 은 <c>Generic</c> 이어야 한다</b>
/// (규칙 9). 이 캐릭터의 클립과 모델은 Mixamo 리그 41본을 <b>이름까지 공유</b>하므로
/// 리타게팅 없이 transform 경로로 그대로 바인딩된다 — CHARACTER_PIPELINE §5-4 가 다룬
/// 마네킹→Mixamo 변환이 여기에는 필요 없다.</para>
/// </summary>
public sealed class SorceressAssetPostprocessor : AssetPostprocessor
{
    const string AnimationRoot = "Assets/Characters/Sorceress/Animations/";
    const string ImportMarker = "NAN2026_SORCERESS_IMPORT_V1";

    void OnPreprocessModel()
    {
        if (!IsOurs())
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = true;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.animationCompression =
            ModelImporterAnimationCompression.Optimal;
        importer.resampleCurves = true;

        // Mixamo 의 "with skin" 다운로드는 메시를 함께 담는다. 클립만 쓸 것이므로
        // 읽기 사본도 blend shape 도 남길 이유가 없다.
        importer.importBlendShapes = false;
        importer.isReadable = false;

        importer.userData = ImportMarker;
    }

    /// <summary>
    /// take 이름(<c>mixamo.com</c>)을 파일명으로 바꾼다.
    ///
    /// <para><b>이미 이름이 붙어 있으면 손대지 않는다</b> — 규칙 18① .
    /// <see cref="ModelImporter.clipAnimations"/> 를 다시 대입하면 클립의
    /// <c>internalID</c> 가 재발급될 수 있고, 그러면 이 클립을 참조하던 controller 와
    /// prefab 이 조용히 참조를 잃는다. 첫 import 에서 한 번만 정하고 그 뒤로는
    /// 사람이 에디터에서 바꾼 값을 그대로 둔다.</para>
    /// </summary>
    void OnPreprocessAnimation()
    {
        if (!IsOurs())
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        if (importer.clipAnimations.Length > 0)
            return;

        ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
        if (clips.Length == 0)
            return;

        // take 가 둘 이상이면 파일 하나에 이름 하나를 줄 수 없다. Mixamo 파일은
        // 항상 take 하나지만, 다른 출처가 이 폴더에 들어왔을 때 조용히 뭉개지는
        // 대신 소리가 나야 한다.
        if (clips.Length > 1)
        {
            Debug.LogWarning(
                $"[Sorceress] {assetPath} 에 take 가 {clips.Length} 개라 클립 이름을 " +
                "파일명으로 정하지 않았습니다 — 에디터에서 직접 나눠 주세요.");
            return;
        }

        clips[0].name = Path.GetFileNameWithoutExtension(assetPath);

        // 공격은 한 번 나가고 끝나는 모션이다. 루프로 들어오면 Animator 가
        // 상태를 빠져나가지 못한다.
        clips[0].loopTime = false;

        importer.clipAnimations = clips;
    }

    bool IsOurs() =>
        assetPath.StartsWith(AnimationRoot, StringComparison.Ordinal) &&
        assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
}
