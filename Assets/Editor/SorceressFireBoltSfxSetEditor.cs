using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(SorceressFireBoltSfxSet))]
public sealed class SorceressFireBoltSfxSetEditor : Editor
{
    const string PreviewObjectName = "~SorceressFireBoltSfxPreview";

    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        var set = (SorceressFireBoltSfxSet)target;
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
            SorceressFireBoltSfxSet.Entry entry =
                FindEntry(set, property.name);
            if (entry != null)
                DrawPreview(entry);
        }

        serializedObject.ApplyModifiedProperties();
    }

    static SorceressFireBoltSfxSet.Entry FindEntry(
        SorceressFireBoltSfxSet set,
        string fieldName)
    {
        var field = typeof(SorceressFireBoltSfxSet).GetField(fieldName);
        return field?.GetValue(set) as SorceressFireBoltSfxSet.Entry;
    }

    static void DrawPreview(SorceressFireBoltSfxSet.Entry entry)
    {
        int clipCount = entry.clips != null ? entry.clips.Length : 0;
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);
            using (new EditorGUI.DisabledScope(clipCount == 0))
            {
                if (GUILayout.Button("미리듣기", GUILayout.Width(90f)))
                    Play(entry);
            }

            if (GUILayout.Button("정지", GUILayout.Width(42f)))
                Stop();

            GUILayout.Label($"클립 {clipCount}개", EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(6f);
    }

    static void Play(SorceressFireBoltSfxSet.Entry entry)
    {
        AudioClip clip = entry.PickExcluding(null);
        if (clip == null)
            return;

        EnsureSource();
        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(entry.volume);
        previewSource.pitch = Mathf.Max(
            0.01f,
            entry.pitch +
            Random.Range(-entry.pitchJitter, entry.pitchJitter));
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
