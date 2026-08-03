using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>Assets/Characters/Monk/Animations/</c> 아래 FBX 의 import 설정을 강제한다.
/// ASSET_PIPELINE.md 규칙 2-2 — <i>"수작업 import 설정은 3인이 동시에 에셋을 넣는
/// 일정에서 반드시 어긋난다. 폴더 규칙에 따라 코드가 강제해야 한다."</i>
///
/// <para><b>범위를 <c>Animations/</c> 로 좁힌 이유</b> —
/// <see cref="SorceressAssetPostprocessor"/> 와 같다.
/// <c>Models/Default/SKM_Monk.fbx</c> 는 <c>externalObjects</c> 로 머티리얼
/// 하나를 밖으로 빼서 물고 있고(<c>materialImportMode: 2</c>), 아래가 그것을
/// <c>None</c> 으로 덮으면 <b>메시가 머티리얼을 잃는다.</b></para>
///
/// <para><b>클립 이름을 여기서 정하는 이유</b> — Mixamo 가 내보내는 FBX 는 take 이름이
/// <b>예외 없이 <c>mixamo.com</c></b> 이다. 그대로 두면 이 폴더의 클립이 전부 같은
/// 이름으로 들어와 Animator 에서 구분되지 않는다. 파일명이 곧 클립 이름이 되게 한다.</para>
///
/// <para><b>⚠ <see cref="ModelImporter.animationType"/> 은 <c>Generic</c> 이어야 한다</b>
/// (규칙 9). 클립과 모델이 Mixamo 리그 65본을 <b>이름까지 공유</b>하므로 리타게팅 없이
/// transform 경로로 그대로 바인딩된다.</para>
///
/// <para><b>⚠ 클립은 반드시 몽크 rig 을 선택한 상태로 내려받아야 한다 (실측, 2026-08-02).</b>
/// Mixamo 재고 캐릭터 위에서 구운 클립은 본 <i>이름</i>이 전부 같아 조용히 붙지만 본
/// <i>길이</i>가 다르다 — 실제로 한 번 그렇게 받았고, 정강이 +24.5% · 아래팔 +32.6% ·
/// 손 +24.7% · 검지 −38.0% · Hips +10.4 cm 였다(전체 키는 +0.6% 로 거의 같아 키만 봐서는
/// 못 잡는다). Generic 클립은 본마다 <c>m_LocalPosition</c> 커브를 들고 있어(§2-2) 재생 중
/// 그 비율이 몽크를 덮어쓴다. 몽크 rig 으로 다시 받은 현재 파일은 세그먼트 길이 최대
/// 차이가 <b>0.005 mm 미만</b>이다. <b>클립을 추가할 때는 이 대조를 다시 하라</b> —
/// import 는 어느 쪽이든 성공하므로 콘솔로는 구분되지 않는다.</para>
/// </summary>
public sealed class MonkAssetPostprocessor : AssetPostprocessor
{
    const string AnimationRoot = "Assets/Characters/Monk/Animations/";
    const string ImportMarker = "NAN2026_MONK_IMPORT_V1";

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
                $"[Monk] {assetPath} 에 take 가 {clips.Length} 개라 클립 이름을 " +
                "파일명으로 정하지 않았습니다 — 에디터에서 직접 나눠 주세요.");
            return;
        }

        string name = Path.GetFileNameWithoutExtension(assetPath);
        clips[0].name = name;

        // 공격은 한 번 나가고 끝나는 모션이라 루프로 들어오면 Animator 가 상태를
        // 빠져나가지 못한다. 반대로 idle 은 루프가 아니면 한 바퀴 돌고 굳는다.
        // Mixamo 는 어느 쪽이든 loopTime 을 꺼서 내보내므로 여기서 정한다.
        clips[0].loopTime = IsLooping(name);

        importer.clipAnimations = clips;
    }

    /// <summary>
    /// 클립 이름으로 루프 여부를 정한다. <c>Monk@Idle</c> 처럼 대기·이동 모션은
    /// 루프고, 나머지(공격)는 아니다.
    ///
    /// <para><b>이름으로 정하는 이유</b> — FBX 안에는 이 구분이 없다. Mixamo 는
    /// 루프용으로 만든 idle 도 <c>loopTime</c> 을 끈 채 내보내므로 파일만 봐서는
    /// 알 수 없고, 사람이 에디터에서 체크하는 방식은 규칙 2-2 가 금지한다.</para>
    /// </summary>
    static bool IsLooping(string clipName) =>
        clipName.EndsWith("Idle", StringComparison.Ordinal) ||
        clipName.EndsWith("Walk", StringComparison.Ordinal) ||
        clipName.EndsWith("Run", StringComparison.Ordinal);

    bool IsOurs() =>
        assetPath.StartsWith(AnimationRoot, StringComparison.Ordinal) &&
        assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
}
