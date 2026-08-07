using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>Assets/Characters/Sevarog/</c> 아래 에셋의 import 설정을 강제한다.
/// ASSET_PIPELINE.md 규칙 2-2 — <i>"수작업 import 설정은 3인이 동시에 에셋을 넣는
/// 일정에서 반드시 어긋난다. 폴더 규칙에 따라 코드가 강제해야 한다."</i>
///
/// <para><b>이 캐릭터는 표준 skeleton 을 쓰지 않는다.</b> 규칙 9 가 열어 둔
/// <i>"비인간형(4족·비정형 보스·기계)도 <c>Generic</c> 이며 표준 skeleton 을 따르지
/// 않는다"</i> 경로다 — Paragon 원본의 155본 skeleton 과 그 자체 클립을 그대로 쓰고,
/// Manny 로의 리타게팅을 하지 않는다. 그래서 다른 캐릭터와 클립을 공유하지 않으며
/// 공유할 필요도 없다(사용자 결정, 2026-08-05).</para>
///
/// <para><b><see cref="SkeletonKnightAssetPostprocessor"/> 와 정반대로
/// <c>animationType</c> 을 여기서 강제한다.</b> 그쪽은 팩이 <c>Humanoid</c> +
/// <c>avatarSetup: 2</c> 로 들어와 있어 덮어쓰면 리타겟이 죽지만, 이쪽은 UE 에서 갓
/// 나온 파일이라 Unity 가 고를 기본값에 맡길 이유가 없다.</para>
/// </summary>
public sealed class SevarogAssetPostprocessor : AssetPostprocessor
{
    const string Root = "Assets/Characters/Sevarog/";
    const string AnimationRoot = Root + "Animations/";
    const string ImportMarker = "NAN2026_SEVAROG_IMPORT_V1";
    const string UltimateAnimationPath =
        AnimationRoot + "Default/Sevarog@Ultimate_Swing_120fps.fbx";
    const string SubjugationAnimationPath =
        AnimationRoot + "Default/Sevarog@Subjugation.fbx";
    const string TravelModeStartAnimationPath =
        AnimationRoot + "Default/Sevarog@Travel_Mode_Start.fbx";
    const string LevelStartAnimationPath =
        AnimationRoot + "Default/Sevarog@LevelStart.fbx";

    /// <summary>
    /// 인트로에서 보스가 바닥에 꽂힌 망치를 <b>쥐는</b> 프레임(150프레임 클립 기준).
    /// 포즈를 프레임 단위로 확인해 확정했다 — f44 는 아직 손을 뻗는 중, f47 은 이미
    /// 자루를 쥔 채 일어서는 중, f50 이면 망치가 뽑혀 있다.
    ///
    /// <para>클립 후반(f118 근처)에도 손이 자루에 가까워지는 구간이 있지만 그쪽은
    /// 이미 무기를 들고 자세를 잡는 동작이라 <b>등장 발성이 늦게 터진다</b>.</para>
    /// </summary>
    const float LevelStartWeaponGrabFrame = 46f;
    const float LevelStartFrameCount = 150f;

    /// <summary>
    /// 텍스처 상한. <b>규칙 10 의 512 를 그대로 쓴다</b> — 캐릭터가 3.24m 로 크지만
    /// 이 값을 올릴 이유가 없다.
    ///
    /// <para><b>이유는 맵이 전신 한 장이 아니라는 것이다.</b> 기본 스킨은 UE 의
    /// material layer 스택이라 텍스처를 베이크해서 만들어야 하고, 6개 슬롯의 UV 가
    /// 전부 0–1 전체를 쓰며 겹치므로(실측) <b>슬롯마다 따로</b> 굽는다. 즉 몸 하나에
    /// 512 짜리 세트가 5벌 붙으므로, 전신 한 장으로 환산하면 이미 1024를 넘는 밀도다.
    /// 여기서 1024 로 올리면 그 5배가 곱으로 붙는다.</para>
    ///
    /// <para><b>소스는 1024 로 굽는다</b>(<c>paragon_bake.py</c> 의
    /// <c>BAKE_RES</c>) — 규칙 10-1 대로 소스와 <c>maxTextureSize</c> 를 따로 두는
    /// 것이고, 올리고 싶으면 <b>재베이크 없이</b> 이 상수만 바꾸면 된다.</para>
    /// </summary>
    const int MaxTextureSize = 512;

    void OnPreprocessModel()
    {
        if (!IsOurs())
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;

        // 원본 머티리얼은 UE 의 material layer 스택이라 FBX 로 넘어오지 않는다.
        // Unity 쪽 머티리얼은 베이크한 텍스처로 직접 만들므로, 임포터가 빈 머티리얼을
        // 만들어 두면 슬롯이 조용히 그쪽을 가리킨다.
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.userData = ImportMarker;

        // 규칙 9 의 비정형 보스 경로. Root node 를 비워 두면 Unity 가 RootT/RootQ
        // 커브를 만들지 않고, 이동은 원본대로 `root` 본에 남는다 — 그 상태가
        // in-place 가 필요할 때 커브를 걷어낼 수 있는 유일한 형태다
        // (Pipeline/Scripts/stage5_export.py 의 ROOT_MOTION_NOTE 와 같은 이유).
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.motionNodeName = string.Empty;

        bool isAnimation = assetPath.StartsWith(
            AnimationRoot, StringComparison.Ordinal);

        importer.importAnimation = isAnimation;

        if (isAnimation)
        {
            // 클립 FBX 는 메시가 없고 본 계층만 들어 있다. 계층이 모델 FBX 와 같은
            // UE skeleton 이라 transform path 가 일치하므로 avatar 를 이 파일에서
            // 만들어도 모델에 그대로 붙는다.
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.animationCompression =
                ModelImporterAnimationCompression.Optimal;
            importer.resampleCurves = true;
            ConfigureBossClipSplits(importer);
            return;
        }

        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importBlendShapes = false;
        importer.isReadable = false;
        importer.optimizeMeshPolygons = true;
        importer.optimizeMeshVertices = true;
    }

    /// <summary>
    /// The counter patterns need controllable hold phases. Keep their boundaries in
    /// the importer so the Animator uses real clips instead of pausing a whole take.
    /// Frames were chosen from Unity pose captures and per-frame motion deltas.
    /// </summary>
    void ConfigureBossClipSplits(ModelImporter importer)
    {
        if (assetPath == TravelModeStartAnimationPath)
        {
            importer.clipAnimations = new[]
            {
                // F8 preparation stays in place; gameplay movement begins only
                // after the warning finishes and the charge state starts.
                CreateClip("Travel_Mode_Start", 0f, 36f, false),
            };
            return;
        }

        if (assetPath == LevelStartAnimationPath)
        {
            // 범위는 기본값과 같다. 이 분할이 존재하는 이유는 오직 등장 발성
            // 이벤트를 망치 잡는 프레임에 박기 위해서다.
            ModelImporterClipAnimation intro = CreateClip(
                "LevelStart", 0f, LevelStartFrameCount, false);
            intro.events = new[]
            {
                new AnimationEvent
                {
                    functionName = "SpawnVocal",
                    time = LevelStartWeaponGrabFrame / LevelStartFrameCount,
                },
            };
            importer.clipAnimations = new[] { intro };
            return;
        }

        if (assetPath == UltimateAnimationPath)
        {
            importer.clipAnimations = new[]
            {
                CreateClip("Ultimate_Windup_Raise", 0f, 18f, false),
                // Hold the exact highest frame. The previous 16-18 loop visibly
                // dipped the arm before returning to the charged pose.
                CreateClip("Ultimate_Windup_Loop", 18f, 19f, false),
                CreateClip(
                    "Ultimate_Release", 18f, 79f, false,
                    9f / 61f, 1f / 61f, 14f / 61f),
            };
            return;
        }

        if (assetPath == SubjugationAnimationPath)
        {
            importer.clipAnimations = new[]
            {
                // The open casting hand reaches the intended high, forward pose
                // around frames 18-21. Keep only that stable apex in the hold;
                // frames 22+ already begin the downward strike.
                CreateClip("Cast_Raise", 0f, 18f, false),
                CreateClip("Cast_Hold_Loop", 18f, 21f, true),
                // Restart from the hold's first frame so leaving the loop blends
                // into the original follow-through without a pose discontinuity.
                // The hammer reaches the floor at source frame 30.
                CreateClip("Cast_Slam", 18f, 86f, false, 12f / 68f),
            };
            return;
        }

    }

    static ModelImporterClipAnimation CreateClip(
        string name,
        float firstFrame,
        float lastFrame,
        bool loop,
        float impactEventNormalizedTime = -1f,
        float trailStartNormalizedTime = -1f,
        float trailEndNormalizedTime = -1f)
    {
        ModelImporterClipAnimation clip = new ModelImporterClipAnimation
        {
            name = name,
            takeName = "Unreal Take",
            firstFrame = firstFrame,
            lastFrame = lastFrame,
            loopTime = loop,
            loopPose = loop,
            keepOriginalOrientation = true,
            keepOriginalPositionY = true,
            keepOriginalPositionXZ = true,
            lockRootRotation = true,
            lockRootHeightY = true,
            lockRootPositionXZ = true,
        };
        if (impactEventNormalizedTime >= 0f ||
            trailStartNormalizedTime >= 0f)
        {
            var events = new System.Collections.Generic.List<AnimationEvent>();
            if (impactEventNormalizedTime >= 0f)
            {
                events.Add(new AnimationEvent
                {
                    functionName = "PatternImpact",
                    time = impactEventNormalizedTime,
                });
            }
            if (trailStartNormalizedTime >= 0f &&
                trailEndNormalizedTime > trailStartNormalizedTime)
            {
                events.Add(new AnimationEvent
                {
                    functionName = "WeaponTrailOn",
                    time = trailStartNormalizedTime,
                    floatParameter = 0.22f,
                });
                events.Add(new AnimationEvent
                {
                    functionName = "WeaponTrailOff",
                    time = trailEndNormalizedTime,
                });
            }
            clip.events = events.ToArray();
        }
        return clip;
    }

    void OnPreprocessTexture()
    {
        if (!IsOurs())
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.maxTextureSize = MaxTextureSize;
        importer.mipmapEnabled = true;
        importer.userData = ImportMarker;

        // 기본값(Bilinear · aniso 1)은 쿼터뷰에 맞지 않는다 —
        // SkeletonKnightAssetPostprocessor 와 같은 판단이다.
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 4;

        // 접미사가 곧 설정이다(§2-1). 베이크 산출물 이름을 이 규약에 맞춰 낸다.
        if (assetPath.EndsWith("_BN.png", StringComparison.OrdinalIgnoreCase))
        {
            importer.textureType = TextureImporterType.NormalMap;
            EnableNormalMapFadeout(importer);
        }
        else if (assetPath.EndsWith("_MS.png", StringComparison.OrdinalIgnoreCase))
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
    /// <b>Fadeout Mip Maps</b> — 먼 거리에서 노멀이 픽셀마다 튀며 반짝이는 것을
    /// 없앤다. 가까이서는 요철이 그대로 살아 있다.
    /// <see cref="SkeletonKnightAssetPostprocessor"/> 와 같은 값을 쓴다.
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
}
