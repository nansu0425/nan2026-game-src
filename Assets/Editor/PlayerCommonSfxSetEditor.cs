using UnityEditor;
using UnityEngine;

/// <summary>공용 플레이어 효과음을 플레이 모드 없이 미리 듣게 한다.</summary>
[CustomEditor(typeof(PlayerCommonSfxSet))]
public sealed class PlayerCommonSfxSetEditor : Editor
{
    const string PreviewObjectName = "~PlayerCommonSfxPreview";

    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script");
        serializedObject.ApplyModifiedProperties();

        PlayerCommonSfxSet set = (PlayerCommonSfxSet)target;
        PlayerSfxSet.Entry entry = set.potionUse;
        int clipCount = entry?.clips != null ? entry.clips.Length : 0;

        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(clipCount == 0))
            {
                if (GUILayout.Button("▶ 미리듣기", GUILayout.Width(100f)))
                    Play(entry);
            }

            if (GUILayout.Button("■", GUILayout.Width(28f)))
                Stop();

            GUILayout.Label(
                clipCount == 0 ? "클립 없음" : $"클립 {clipCount}개",
                EditorStyles.miniLabel);
        }

        EditorGUILayout.HelpBox(
            "미리듣기에도 인게임과 같은 음량·피치·피치 흔들림을 적용합니다.",
            MessageType.Info);
    }

    static void Play(PlayerSfxSet.Entry entry)
    {
        AudioClip clip = entry?.Pick();
        if (clip == null)
            return;

        EnsureSource();
        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(entry.volume);
        previewSource.pitch = Mathf.Max(
            0.01f,
            entry.pitch + Random.Range(-entry.pitchJitter, entry.pitchJitter));
        previewSource.Play();
    }

    static void Stop()
    {
        if (previewSource != null)
            previewSource.Stop();
    }

    static void EnsureSource()
    {
        if (previewSource != null)
            return;

        foreach (AudioSource existing in Resources.FindObjectsOfTypeAll<AudioSource>())
        {
            if (existing.gameObject.name != PreviewObjectName)
                continue;

            previewSource = existing;
            return;
        }

        GameObject previewObject = new(PreviewObjectName)
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        previewSource = previewObject.AddComponent<AudioSource>();
        previewSource.playOnAwake = false;
        previewSource.spatialBlend = 0f;
    }
}
