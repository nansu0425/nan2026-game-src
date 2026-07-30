using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="EnemySfxSet"/> 인스펙터에 <b>미리듣기 버튼</b>을 붙인다. 항목마다 ▶ 를
/// 누르면 그 항목의 <c>volume</c>·<c>pitch</c>·<c>pitchJitter</c> 를 그대로 먹인
/// 소리가 <b>플레이 모드에 들어가지 않고</b> 난다.
///
/// <para><b>왜 필요한가</b> — 톤 조절은 "슬라이더를 조금 움직이고 듣는다"를 수십 번
/// 반복하는 일이다. 그때마다 플레이 모드에 들어가 적에게 접근해서 때려야 한다면
/// 한 번 듣는 데 십수 초가 든다. Project 창의 기본 클립 프리뷰는 <b>원본만</b>
/// 재생하므로 피치를 바꿔 가며 고를 수가 없다.</para>
///
/// <para><b>에디트 모드에서 소리가 나는 원리</b> — <see cref="AudioSource.Play"/> 는
/// 플레이 모드 밖에서도 동작한다(2026-07-30 실측 확인). 씬에 쓰레기를 남기지 않도록
/// <see cref="HideFlags.HideAndDontSave"/> 로 숨긴 오브젝트 하나를 재사용한다.</para>
///
/// <para>⚠ <b>미리듣기는 2D 다</b>(<c>spatialBlend = 0</c>). 실제 게임에서는 3D 라
/// 거리에 따라 줄어들므로, <b>여기서 들리는 크기가 곧 인게임 크기가 아니다</b> —
/// 항목 사이의 <b>상대적인</b> 균형을 맞추는 용도로 쓸 것.</para>
/// </summary>
[CustomEditor(typeof(EnemySfxSet))]
public sealed class EnemySfxSetEditor : Editor
{
    /// <summary>
    /// 미리듣기 전용 소스. <b>하나를 돌려 쓴다</b> — 누를 때마다 새로 만들면 이전
    /// 소리가 안 끊겨서 겹쳐 들리고, 그러면 무엇을 듣고 있는지 알 수 없다.
    /// </summary>
    static AudioSource previewSource;

    public override void OnInspectorGUI()
    {
        var set = (EnemySfxSet)target;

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

            // 이 프로퍼티가 소리 항목이면 바로 아래에 미리듣기 줄을 붙인다.
            EnemySfxSet.Entry entry = FindEntry(set, property.name);
            if (entry != null)
                DrawPreviewRow(entry);
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "미리듣기는 2D 라 인게임(3D·거리 감쇠)보다 크게 들린다 — 항목 사이의 " +
            "상대적인 균형을 맞추는 데 쓸 것.\n\n" +
            "WebGL 은 AudioMixer 이펙트를 지원하지 않으므로 여기서 만질 수 있는 " +
            "톤은 volume·pitch 뿐이다. 그 이상은 클립 파일 자체를 구워야 한다.",
            MessageType.Info);
    }

    /// <summary>
    /// 필드 이름으로 실제 <see cref="EnemySfxSet.Entry"/> 인스턴스를 찾는다. 항목이
    /// 늘어도 이 에디터는 고칠 필요가 없다 — <b>타입으로 고르기 때문</b>이다.
    /// </summary>
    static EnemySfxSet.Entry FindEntry(EnemySfxSet set, string fieldName)
    {
        var field = typeof(EnemySfxSet).GetField(fieldName);
        if (field == null || field.FieldType != typeof(EnemySfxSet.Entry))
            return null;

        return field.GetValue(set) as EnemySfxSet.Entry;
    }

    static void DrawPreviewRow(EnemySfxSet.Entry entry)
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

            // 클립이 여러 개면 누를 때마다 다른 것이 나온다는 것을 알려 준다 —
            // 모르면 "버튼이 매번 다른 소리를 낸다"가 버그로 보인다.
            GUILayout.Label(
                clipCount == 0 ? "클립 없음"
                    : clipCount == 1 ? "클립 1개"
                    : $"클립 {clipCount}개 — 누를 때마다 무작위",
                EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(6f);
    }

    static void Play(EnemySfxSet.Entry entry)
    {
        AudioClip clip = entry.Pick();
        if (clip == null)
            return;

        EnsureSource();

        previewSource.clip = clip;
        previewSource.volume = Mathf.Clamp01(entry.volume);

        // 런타임(SfxPlayer)과 <b>같은 식</b>으로 계산한다 — 여기서 들은 것과 게임에서
        // 나는 것이 다르면 미리듣기가 거짓말이 된다.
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

        // 도메인 리로드 뒤에는 static 이 비어 있으므로, 남아 있던 오브젝트를 먼저
        // 찾는다. 안 하면 리컴파일할 때마다 숨은 오브젝트가 하나씩 쌓인다.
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

        // 2D — 미리듣기는 씬의 리스너 위치와 무관하게 들려야 한다. 3D 로 두면
        // 리스너가 어디 있느냐에 따라 안 들리는 일이 생긴다.
        previewSource.spatialBlend = 0f;
    }

    const string PreviewObjectName = "~EnemySfxPreview";
}
