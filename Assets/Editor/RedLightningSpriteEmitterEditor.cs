using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RedLightningSpriteEmitter))]
public sealed class RedLightningSpriteEmitterEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        RedLightningSpriteEmitter emitter =
            (RedLightningSpriteEmitter)target;

        EditorGUILayout.Space();
        if (GUILayout.Button("Reapply Particle Settings"))
        {
            emitter.ApplySettings();
            EditorUtility.SetDirty(emitter);
        }

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Play"))
                emitter.Play();
            if (GUILayout.Button("Burst"))
                emitter.EmitBurst();
            if (GUILayout.Button("Stop"))
                emitter.Stop();
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.HelpBox(
            "Purely visual sprite lightning. It performs no raycasts, " +
            "collision checks, or damage logic.",
            MessageType.Info);
    }

    [MenuItem(
        "GameObject/Effects/NAN2026/Red Lightning Sprite Emitter",
        false,
        10)]
    static void CreateEmitter(MenuCommand menuCommand)
    {
        GameObject emitterObject =
            new("VFX_RedLightningSpriteEmitter");
        GameObjectUtility.SetParentAndAlign(
            emitterObject,
            menuCommand.context as GameObject);
        Undo.RegisterCreatedObjectUndo(
            emitterObject,
            "Create Red Lightning Sprite Emitter");

        RedLightningSpriteEmitter emitter =
            Undo.AddComponent<RedLightningSpriteEmitter>(
                emitterObject);
        emitter.ApplySettings();

        Selection.activeGameObject = emitterObject;
    }
}
