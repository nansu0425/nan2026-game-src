using System.Reflection;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(SevarogBossPatternSfxSet))]
public sealed class SevarogBossPatternSfxSetEditor : Editor
{
    const string PreviewObjectName = "~BossPatternSfxPreview";

    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        var set = (SevarogBossPatternSfxSet)target;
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

            if (property.name == nameof(set.summonGroundEmerges))
            {
                DrawEmergencePreviews(set.summonGroundEmerges);
                continue;
            }

            EnemySfxSet.Entry entry = FindEntry(set, property.name);
            if (entry != null)
            {
                DrawPreviewRow(
                    entry,
                    GetStartSeconds(set, property.name),
                    null);
            }
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "미리듣기는 인게임과 같은 volume, pitch, pitchJitter와 " +
            "재생 시작 오프셋을 적용합니다. 2D 재생이므로 실제 3D 거리 " +
            "감쇠보다 크게 들릴 수 있습니다.",
            MessageType.Info);
    }

    static EnemySfxSet.Entry FindEntry(
        SevarogBossPatternSfxSet set,
        string fieldName)
    {
        FieldInfo field = typeof(SevarogBossPatternSfxSet).GetField(fieldName);
        if (field == null || field.FieldType != typeof(EnemySfxSet.Entry))
            return null;
        return field.GetValue(set) as EnemySfxSet.Entry;
    }

    static float GetStartSeconds(
        SevarogBossPatternSfxSet set,
        string fieldName) => fieldName switch
        {
            nameof(set.meleeSwing1) => set.meleeSwing1StartSeconds,
            nameof(set.meleeSwing2) => set.meleeSwing2StartSeconds,
            nameof(set.meleeSwing3) => set.meleeSwing3StartSeconds,
            nameof(set.counterSwing) => set.counterSwingStartSeconds,
            nameof(set.hammerGrowCharge) =>
                set.hammerGrowChargeStartSeconds,
            _ => 0f,
        };

    static void DrawEmergencePreviews(EnemySfxSet.Entry[] entries)
    {
        if (entries == null)
            return;
        for (int i = 0; i < entries.Length; i++)
            DrawPreviewRow(entries[i], 0f, $"소환 등장 {i + 1}");
    }

    static void DrawPreviewRow(
        EnemySfxSet.Entry entry,
        float startSeconds,
        string label)
    {
        int clipCount = entry?.clips != null ? entry.clips.Length : 0;
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);
            if (!string.IsNullOrEmpty(label))
                GUILayout.Label(label, GUILayout.Width(78f));

            using (new EditorGUI.DisabledScope(clipCount == 0))
            {
                if (GUILayout.Button("▶ 미리듣기", GUILayout.Width(90f)))
                    Play(entry, startSeconds);
            }

            if (GUILayout.Button("■", GUILayout.Width(26f)))
                Stop();

            string offset = startSeconds > 0f
                ? $" / {startSeconds:0.00}초부터"
                : string.Empty;
            GUILayout.Label(
                clipCount == 0
                    ? "클립 없음"
                    : $"클립 {clipCount}개{offset}",
                EditorStyles.miniLabel);
        }
        EditorGUILayout.Space(4f);
    }

    static void Play(EnemySfxSet.Entry entry, float startSeconds)
    {
        AudioClip clip = entry?.Pick();
        if (clip == null)
            return;

        EnsureSource();
        previewSource.Stop();
        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(entry.volume);
        previewSource.pitch = Mathf.Max(
            0.01f,
            entry.pitch + Random.Range(-entry.pitchJitter, entry.pitchJitter));
        previewSource.time = Mathf.Clamp(
            startSeconds,
            0f,
            Mathf.Max(0f, clip.length - 0.01f));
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

        foreach (AudioSource existing in
                 Resources.FindObjectsOfTypeAll<AudioSource>())
        {
            if (existing.gameObject.name != PreviewObjectName)
                continue;
            previewSource = existing;
            return;
        }

        var previewObject = new GameObject(PreviewObjectName)
        {
            hideFlags = HideFlags.HideAndDontSave,
        };
        previewSource = previewObject.AddComponent<AudioSource>();
        previewSource.playOnAwake = false;
        previewSource.spatialBlend = 0f;
    }
}
