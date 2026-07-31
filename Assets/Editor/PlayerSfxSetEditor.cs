using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="PlayerSfxSet"/>의 각 항목을 플레이 모드 없이 미리 듣게 한다.
/// 실제 게임과 동일하게 volume, pitch, pitchJitter를 적용한다.
/// </summary>
[CustomEditor(typeof(PlayerSfxSet))]
public sealed class PlayerSfxSetEditor : Editor
{
    const string PreviewObjectName = "~PlayerSfxPreview";

    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        var set = (PlayerSfxSet)target;

        serializedObject.Update();

        SerializedProperty property = serializedObject.GetIterator();
        bool enterChildren = true;
        while (property.NextVisible(enterChildren))
        {
            enterChildren = false;

            if (property.propertyPath == "m_Script")
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.PropertyField(property);
                continue;
            }

            EditorGUILayout.PropertyField(property, true);

            PlayerSfxSet.Entry entry = FindEntry(set, property.name);
            if (entry != null)
                DrawPreviewRow(entry);
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "미리듣기는 2D라 인게임의 3D 거리 감쇠보다 크게 들립니다. " +
            "약공격과 강공격 사이의 상대적인 균형을 맞추는 용도로 사용하세요.",
            MessageType.Info);
    }

    static PlayerSfxSet.Entry FindEntry(PlayerSfxSet set, string fieldName)
    {
        var field = typeof(PlayerSfxSet).GetField(fieldName);
        if (field == null || field.FieldType != typeof(PlayerSfxSet.Entry))
            return null;

        return field.GetValue(set) as PlayerSfxSet.Entry;
    }

    static void DrawPreviewRow(PlayerSfxSet.Entry entry)
    {
        int clipCount = entry.clips != null ? entry.clips.Length : 0;

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);

            using (new EditorGUI.DisabledScope(clipCount == 0))
            {
                if (GUILayout.Button("▶ 미리듣기", GUILayout.Width(90f)))
                    Play(entry);
            }

            if (GUILayout.Button("■", GUILayout.Width(26f)))
                Stop();

            GUILayout.Label(
                clipCount == 0 ? "클립 없음"
                    : clipCount == 1 ? "클립 1개"
                    : $"클립 {clipCount}개 — 누를 때마다 무작위",
                EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(6f);
    }

    static void Play(PlayerSfxSet.Entry entry)
    {
        AudioClip clip = entry.Pick();
        if (clip == null)
            return;

        EnsureSource();

        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(entry.volume);
        previewSource.pitch = Mathf.Max(
            0.01f, entry.pitch + Random.Range(-entry.pitchJitter, entry.pitchJitter));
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

        foreach (var existing in Resources.FindObjectsOfTypeAll<AudioSource>())
        {
            if (existing.gameObject.name != PreviewObjectName)
                continue;

            previewSource = existing;
            return;
        }

        var go = new GameObject(PreviewObjectName) { hideFlags = HideFlags.HideAndDontSave };
        previewSource = go.AddComponent<AudioSource>();
        previewSource.playOnAwake = false;
        previewSource.spatialBlend = 0f;
    }
}
