using System;
using UnityEngine;

/// <summary>
/// Maps a character id to the visual prefab the battle scene instantiates.
///
/// <para><b>This exists to keep prefab references out of
/// <see cref="CharacterDefinition"/>.</b> The character selection UI lives in
/// the title scene, and a serialized prefab reference is a scene dependency:
/// whatever the selection screen can reach through
/// <see cref="CharacterRoster"/> is deserialized and uploaded while the first
/// scene loads. Measured with <c>AssetDatabase.GetDependencies</c>, the roster
/// used to drag 338 assets / 690 MB of meshes, clips and textures behind it —
/// the entire cost the title scene was split out to avoid.</para>
///
/// <para>So the definition keeps what the <b>selection screen</b> needs (name,
/// description, ratings, theme colour) and this asset keeps what the
/// <b>battle scene</b> needs. Only <see cref="PlayerCharacterHost"/> references
/// it, and that component exists only in scenes that actually spawn a
/// character.</para>
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Characters/Character Visual Library",
    fileName = "CharacterVisualLibrary")]
public sealed class CharacterVisualLibrary : ScriptableObject
{
    /// <summary>
    /// One character's spawn recipe. The transform values used to live on
    /// <see cref="CharacterDefinition"/>; they moved together with the prefab
    /// because they only mean anything next to it.
    /// </summary>
    [Serializable]
    public struct Entry
    {
        [SerializeField] PlayerCharacterId id;
        [SerializeField] GameObject visualPrefab;
        [SerializeField] Vector3 localPosition;
        [SerializeField] Vector3 localEulerAngles;
        [SerializeField] Vector3 localScale;

        public PlayerCharacterId Id => id;
        public GameObject VisualPrefab => visualPrefab;
        public Vector3 LocalPosition => localPosition;
        public Quaternion LocalRotation => Quaternion.Euler(localEulerAngles);
        public Vector3 LocalScale =>
            localScale.sqrMagnitude > 0.0001f ? localScale : Vector3.one;
    }

    [SerializeField] Entry[] entries = Array.Empty<Entry>();

    public int Count => entries?.Length ?? 0;

    public Entry GetAt(int index)
    {
        return entries != null && index >= 0 && index < entries.Length
            ? entries[index]
            : default;
    }

    /// <summary>
    /// Finds the entry for <paramref name="id"/>. Entries without a prefab do
    /// not count as found — a half-filled row must not read as "spawnable".
    /// </summary>
    public bool TryGet(PlayerCharacterId id, out Entry entry)
    {
        if (entries != null)
        {
            for (int index = 0; index < entries.Length; index++)
            {
                if (entries[index].Id == id &&
                    entries[index].VisualPrefab != null)
                {
                    entry = entries[index];
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    public bool Has(PlayerCharacterId id) => TryGet(id, out _);
}
