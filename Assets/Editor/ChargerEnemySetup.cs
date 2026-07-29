using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 돌진형(BookHeadMonster)의 <b>AnimatorController · Visual 프리팹</b>을 만든다.
/// <see cref="SkeletonCrossbowEnemySetup"/> 과 같은 멱등 생성 패턴(규칙 18)이지만
/// <b>훨씬 단순하다</b> — 이 모델은 파츠 조립식이 아니라 렌더러 3개(Body·Eye·Teeth)로
/// 완성돼 있고 무기도 없으므로, 파츠 스트립과 무기 소켓이 통째로 필요 없다.
///
/// <para><b>클립은 전부 다른 팩에서 온다</b>(Zombie · Giant · Human Soldier). 셋 다
/// Humanoid 라 리타게팅으로 그대로 얹힌다 — 모델 자체는 애니메이션을 하나도 갖고 있지
/// 않다.</para>
///
/// <para><b>양팔 미러 작업은 하지 않는다</b>(2026-07-29 실측). <c>Zombie@Attack01</c> 의
/// 좌우 팔 커브 변화량이 44.2 / 63.4 로 <b>이미 양팔 클립</b>이었다. 계획서가 대비해 둔
/// "미러 클립 + 좌우 팔 마스크 2레이어"는 그래서 필요가 없어졌고,
/// <c>Human Arms Mask</c> 한 장을 쓰는 레이어 하나로 끝난다.</para>
/// </summary>
public static class ChargerEnemySetup
{
    const string ModelPath =
        "Assets/BookHeadMonster/URP/Meshes/BookHeadMonster.fbx";

    const string Root = "Assets/Characters/BookHeadMonster/";
    const string ControllerPath = Root + "Controllers/Enemy_Charger.controller";
    const string VisualPrefabPath = Root + "Prefabs/ChargerEnemyVisual.prefab";

    const string VisualName = "ChargerEnemyVisual";

    const string MaskRoot =
        "Assets/Kevin Iglesias/Human Animations/Models/Avatar Masks/Arms/";
    const string RightArmMaskPath = MaskRoot + "Human Arm Right Mask.mask";
    const string LeftArmMaskPath = MaskRoot + "Human Arm Left Mask.mask";

    const string AttackClipPath =
        "Assets/Kevin Iglesias/Zombie Animations/Animations/Zombie@Attack01.fbx";
    const string AttackClipName = "Zombie@Attack01";

    /// <summary>
    /// 돌진 팔 전용 클립. <b>원본(<see cref="AttackClipName"/>)을 건드리지 않는다</b> —
    /// 그쪽은 Base Layer 의 근접 공격이 쓰는 <b>한 번 휘두르고 끝나는</b> 모션이라
    /// 루프를 켜면 안 된다. 돌진 팔은 반대로 계속 돌아야 한다.
    /// </summary>
    const string ChargeArmRightClipName = "Zombie@Attack01_ChargeR";
    const string ChargeArmLeftClipName = "Zombie@Attack01_ChargeL";

    /// <summary>
    /// 돌진 팔의 재생 배율. <b>1 로 두면 한 팔이 한 번 휘적이다가 돌진이 끝난다</b> —
    /// 클립이 1.33초인데 돌진은 <c>chargeDistance / chargeSpeed</c> = 0.75초라
    /// 클립의 절반밖에 재생되지 않기 때문이다.
    ///
    /// <para>3.5배면 한 번 오가는 데 0.38초라 <b>돌진 한 번에 팔이 두 번 오간다</b>.
    /// 위상을 반 바퀴 어긋낸 반대쪽과 합쳐 네 번 교차하는 그림이 된다.</para>
    /// </summary>
    const float ChargeArmPlaybackRate = 3.5f;

    /// <summary>
    /// 클립 검색 루트. 모델 폴더는 넣지 않는다 — 애니메이션이 하나도 없어서
    /// 검색만 느려진다.
    /// </summary>
    static readonly string[] ClipSearchRoots =
    {
        "Assets/Kevin Iglesias",
    };

    /// <summary>
    /// 피격은 좀비 팩의 1종뿐이다. 스켈레톤처럼 Human 팩을 섞지 않는 이유는
    /// <b>체형이 다르기 때문</b>이다 — 이 모델은 머리가 책이라 사람 반응 모션의
    /// 상체 각도가 어색하게 붙는다. 변형이 늘어나야 하면 좀비 팩 안에서 찾는다.
    /// </summary>
    static readonly string[] DamageClipNames = { "Zombie@Damage01" };

    /// <summary>
    /// 사망 2종. <b>파일은 하나(<c>Zombie@Death01_A.fbx</c>)인데 클립이 둘</b>이라
    /// 변형 하나를 공짜로 얻었다 — 파일명만 보면 놓친다.
    /// </summary>
    static readonly string[] DeathClipNames =
    {
        "Zombie@Death01_A",
        "Zombie@Death01_B",
    };

    [MenuItem("NAN2026/Enemy/5. 돌진형 컨트롤러 · Visual 프리팹 생성")]
    public static void Run()
    {
        try
        {
            EnsureChargeArmClips();

            EnemyControllerBuilder builder = new()
            {
                ControllerPath = ControllerPath,
                LogTag = "Charger",
                ClipSearchRoots = ClipSearchRoots,

                IdleClipName = "Zombie@Idle01",

                // ⚠ 제자리 걷기 클립(`Zombie@Walk01`)은 apparentSpeed 가 0 이라
                // 블렌드 임계값을 못 잡는다. [RM] 변형은 루트 커브가 있어 0.90 m/s
                // 로 읽히고, applyRootMotion 이 꺼져 있으므로 재생 결과는 같다.
                WalkClipName = "Zombie@Walk01 [RM]",

                // 돌진 속도(12)에서 완전히 달리기가 되게 한다.
                RunClipName = "HumanF@Run01_Forward",
                RunPlaybackRate = 1.6f,
                RunThresholdSpeed = 12f,

                // 돌진 쿨다운 중의 근접 공격. 돌진 상체 레이어와 같은 클립이지만
                // 이쪽은 Base Layer 전신이다.
                AttackClipName = AttackClipName,

                DamageClipNames = DamageClipNames,
                DeathClipNames = DeathClipNames,

                ChargeWindupClipName = "Giant@Idle01 - Action02_A",

                // 좌우를 나눠 <b>교차로</b> 휘젓게 한다. 클립 원본은 양팔이 다 움직이지만
                // 오른팔이 크고 왼팔이 작아(커브 변화량 63.4 : 44.2) 한 팔로만
                // 휘젓는 것처럼 보였다. 미러본은 그 큰 쪽이 왼팔이 되므로, 왼팔 레이어에
                // 미러본을 얹으면 <b>양쪽 다 크게</b> 움직이고 위상을 반 바퀴 어긋내면
                // 서로 엇갈린다.
                ChargeUpperLayers = new[]
                {
                    new EnemyControllerBuilder.ChargeUpperLayerSetting
                    {
                        Name = "Charge Upper R",
                        MaskPath = RightArmMaskPath,
                        ClipName = ChargeArmRightClipName,
                        CycleOffset = 0f,
                        PlaybackRate = ChargeArmPlaybackRate,
                    },
                    new EnemyControllerBuilder.ChargeUpperLayerSetting
                    {
                        Name = "Charge Upper L",
                        MaskPath = LeftArmMaskPath,
                        ClipName = ChargeArmLeftClipName,
                        CycleOffset = 0.5f,
                        PlaybackRate = ChargeArmPlaybackRate,
                    },
                },
            };
            builder.Build();

            // 프리팹 저장 전에 컨트롤러를 디스크로 확정한다 — 다른 셋업과 같은
            // Missing 참조 함정.
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameObject visual = CreateVisualPrefab(builder);

            AssetDatabase.SaveAssets();
            Selection.activeObject = visual;
            EditorGUIUtility.PingObject(visual);

            Debug.Log(
                "[Charger] 셋업 완료.\n" +
                $"  컨트롤러:   {ControllerPath}\n" +
                $"  Visual:     {VisualPrefabPath}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[Charger] 셋업 실패: {exception}");
            throw;
        }
    }

    /// <summary>
    /// 돌진 팔 클립 2개를 임포터에서 뽑는다 — 원본 그대로인 오른팔용과
    /// <b>좌우 반전</b>인 왼팔용. 신규 에셋이 아니라 같은 FBX 에서 클립을 더 뽑는
    /// 것이라 용량이 늘지 않는다(Humanoid 는 클립 단위 Mirror 를 지원한다).
    ///
    /// <para><b>왜 반전본이 필요한가</b> — 원본은 양팔이 다 움직이지만 오른팔이 크고
    /// 왼팔이 작다(커브 변화량 63.4 : 44.2). 그대로 양팔에 얹으면 "한쪽만 크게
    /// 휘젓는" 그림이 된다. 반전본에서는 그 큰 쪽이 왼팔이므로, 왼팔에 반전본을
    /// 얹으면 <b>양쪽 다 크게</b> 움직인다.</para>
    ///
    /// <para><b>둘 다 루프로 뽑는다.</b> 원본은 한 번 휘두르고 끝나는 모션이라
    /// 돌진이 클립보다 길면 팔이 중간에 <b>멈춘 채로</b> 간다.</para>
    ///
    /// <para><b>멱등하다</b> — 현재 목록에서 <b>우리가 만든 클립만</b> 걷어낸 것을
    /// 기준선으로 삼아 두 클립을 다시 얹는다. 목록이 이미 같으면 재임포트하지 않는다.</para>
    ///
    /// <para>⚠ <b>기준선으로 <see cref="ModelImporter.defaultClipAnimations"/> 를 쓰면
    /// 안 된다</b> — 그건 FBX 의 take 를 그대로 읽은 것이라 이름이 take 이름
    /// (<c>Zombie@Idle01</c>)이다. 팩이 <c>.meta</c> 에서 <c>Zombie@Attack01</c> 로
    /// 바꿔 둔 것이므로, 거기서 시작하면 <b>원본 클립 이름이 통째로 바뀌어</b>
    /// 컨트롤러가 참조를 잃는다.</para>
    /// </summary>
    static void EnsureChargeArmClips()
    {
        ModelImporter importer =
            AssetImporter.GetAtPath(AttackClipPath) as ModelImporter;
        if (importer == null)
        {
            throw new InvalidOperationException(
                $"{AttackClipPath} 의 임포터를 찾지 못했습니다.");
        }

        ModelImporterClipAnimation[] current = importer.clipAnimations.Length > 0
            ? importer.clipAnimations
            : importer.defaultClipAnimations;

        // 우리가 만든 것만 걷어낸 나머지가 기준선이다 — 이전 실행이 남긴 클립을
        // 물려받지도, 팩이 붙인 이름을 잃지도 않는다.
        List<ModelImporterClipAnimation> baseline = new();
        ModelImporterClipAnimation original = null;
        foreach (ModelImporterClipAnimation clip in current)
        {
            if (clip.name == ChargeArmRightClipName ||
                clip.name == ChargeArmLeftClipName ||
                clip.name == "Zombie@Attack01_Mirror")
            {
                continue;
            }

            baseline.Add(clip);
            if (clip.name == AttackClipName)
                original = clip;
        }

        ModelImporterClipAnimation[] source = baseline.ToArray();

        if (original == null)
        {
            throw new InvalidOperationException(
                $"{AttackClipPath} 에서 '{AttackClipName}' 을 찾지 못했습니다.");
        }

        ModelImporterClipAnimation[] desired =
            new ModelImporterClipAnimation[source.Length + 2];
        Array.Copy(source, desired, source.Length);
        desired[source.Length] =
            CloneClip(original, ChargeArmRightClipName, mirror: false);
        desired[source.Length + 1] =
            CloneClip(original, ChargeArmLeftClipName, mirror: true);

        if (MatchesByName(importer.clipAnimations, desired))
            return;

        importer.clipAnimations = desired;
        importer.SaveAndReimport();

        Debug.Log(
            $"[Charger] 돌진 팔 클립 2개(루프)를 {AttackClipPath} 에 추가했습니다 — " +
            $"{ChargeArmRightClipName} · {ChargeArmLeftClipName}(미러).");
    }

    static ModelImporterClipAnimation CloneClip(
        ModelImporterClipAnimation source, string name, bool mirror) =>
        new()
        {
            name = name,
            takeName = source.takeName,
            firstFrame = source.firstFrame,
            lastFrame = source.lastFrame,
            lockRootRotation = source.lockRootRotation,
            lockRootHeightY = source.lockRootHeightY,
            lockRootPositionXZ = source.lockRootPositionXZ,
            keepOriginalOrientation = source.keepOriginalOrientation,
            keepOriginalPositionY = source.keepOriginalPositionY,
            keepOriginalPositionXZ = source.keepOriginalPositionXZ,
            loopTime = true,
            mirror = mirror,
        };

    static bool MatchesByName(
        ModelImporterClipAnimation[] current,
        ModelImporterClipAnimation[] desired)
    {
        if (current.Length != desired.Length)
            return false;

        for (int index = 0; index < current.Length; index++)
        {
            if (current[index].name != desired[index].name ||
                current[index].mirror != desired[index].mirror ||
                current[index].loopTime != desired[index].loopTime)
            {
                return false;
            }
        }

        return true;
    }

    static GameObject CreateVisualPrefab(EnemyControllerBuilder builder)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
            throw new InvalidOperationException($"{ModelPath} 를 찾지 못했습니다.");

        Scene previewScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject instance =
                (GameObject)PrefabUtility.InstantiatePrefab(model, previewScene);
            instance.name = VisualName;
            instance.transform.SetPositionAndRotation(
                Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            PrefabUtility.UnpackPrefabInstance(
                instance,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);

            builder.ConfigureVisual(instance);
            EnemySetupShared.ValidateFiniteSkinnedMeshBounds(instance);

            EnemySetupShared.EnsureParentFolder(VisualPrefabPath);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
                instance, VisualPrefabPath, out bool success);
            if (!success || prefab == null)
            {
                throw new InvalidOperationException(
                    $"{VisualPrefabPath} 저장에 실패했습니다.");
            }

            return prefab;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(previewScene);
        }
    }
}
