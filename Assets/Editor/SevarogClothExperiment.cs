using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// <see cref="ClothDiagnostics"/> 실험을 한 번에 돌린다.
/// 메뉴 <c>Tools/NAN2026/Sevarog/Run Cloth Experiment</c>.
///
/// <para>프리뷰 씬을 열고, 러너를 붙이고, play mode 에 들어간다. 러너가 조건들을
/// 순서대로 돌린 뒤 <c>Temp/sevarog-cloth-experiment.txt</c> · <c>.csv</c> 를 쓰고
/// 스스로 play mode 를 나온다. 씬은 저장하지 않는다 — 러너는 실험 도구지 씬의
/// 일부가 아니다.</para>
/// </summary>
public static class SevarogClothExperiment
{
    const string ScenePath = "Assets/Scenes/SevarogClothPreview.unity";

    [MenuItem("Tools/NAN2026/Sevarog/Run Cloth Experiment")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[SevarogClothExperiment] 이미 play mode 다.");
            return;
        }

        if (EditorSceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        ClothDiagnostics runner = Object.FindFirstObjectByType<ClothDiagnostics>();
        if (runner == null)
        {
            GameObject go = new GameObject("__ClothExperiment");
            runner = go.AddComponent<ClothDiagnostics>();
        }

        Cloth cloth = Object.FindFirstObjectByType<Cloth>();
        if (cloth == null)
        {
            Debug.LogError("[SevarogClothExperiment] 씬에서 Cloth 를 찾지 못했다.");
            return;
        }

        runner.cloth = cloth;
        Debug.Log("[SevarogClothExperiment] 실험 시작 — 끝나면 자동으로 play mode 를 나온다.");
        EditorApplication.isPlaying = true;
    }
}
