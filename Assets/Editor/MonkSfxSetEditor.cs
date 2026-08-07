using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="MonkSfxSet"/> 항목마다 미리듣기 버튼을 붙인다. 다른 SFX 에셋
/// 에디터(<see cref="SevarogBossPatternSfxSetEditor"/> 등)와 같은 방식이다 —
/// 숨긴 <see cref="AudioSource"/> 하나를 재사용해 2D 로 재생한다.
/// </summary>
[CustomEditor(typeof(MonkSfxSet))]
public sealed class MonkSfxSetEditor : Editor
{
    const string PreviewObjectName = "~MonkSfxPreview";

    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        var set = (MonkSfxSet)target;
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

            object value = FindValue(set, property.name);
            if (value is MonkSfxSet.Entry entry)
            {
                DrawPreviewRow(entry.clip, entry.volume, null);
                continue;
            }
            if (value is MonkSfxSet.PairEntry pair)
            {
                DrawPreviewRow(pair.first, pair.volume, "A");
                DrawPreviewRow(pair.second, pair.volume, "B");
            }
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "미리듣기는 인게임과 같은 volume 을 적용합니다. 2D 재생이므로 실제 " +
            "3D 거리 감쇠보다 크게 들릴 수 있습니다.\n" +
            "이 값들은 몽크 프리팹의 네 컴포넌트(스태프·범종·돌진·원소)에 " +
            "재생 시점이 아니라 Awake 에서 주입되므로, 플레이 모드를 다시 " +
            "시작해야 반영됩니다.",
            MessageType.Info);
    }

    static object FindValue(MonkSfxSet set, string fieldName)
    {
        FieldInfo field = typeof(MonkSfxSet).GetField(fieldName);
        return field?.GetValue(set);
    }

    static void DrawPreviewRow(AudioClip clip, float volume, string label)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);
            if (!string.IsNullOrEmpty(label))
                GUILayout.Label(label, GUILayout.Width(16f));

            using (new EditorGUI.DisabledScope(clip == null))
            {
                if (GUILayout.Button("▶ 미리듣기", GUILayout.Width(90f)))
                    Play(clip, volume);
            }

            if (GUILayout.Button("■", GUILayout.Width(26f)))
                Stop();

            GUILayout.Label(
                clip == null
                    ? "클립 없음 (컴포넌트 값 유지)"
                    : $"{clip.name} / {clip.length:0.00}초 / 음량 {volume:0.00}",
                EditorStyles.miniLabel);
        }
        EditorGUILayout.Space(4f);
    }

    static void Play(AudioClip clip, float volume)
    {
        if (clip == null)
            return;

        EnsureSource();
        previewSource.Stop();
        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(volume);
        previewSource.pitch = 1f;
        previewSource.time = 0f;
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
