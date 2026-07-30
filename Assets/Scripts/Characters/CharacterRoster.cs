using System;
using UnityEngine;

/// <summary>
/// Ordered list used by both character selection UI and the player host.
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Characters/Character Roster",
    fileName = "CharacterRoster")]
public sealed class CharacterRoster : ScriptableObject
{
    [SerializeField] CharacterDefinition[] characters =
        Array.Empty<CharacterDefinition>();

    public int Count => characters?.Length ?? 0;

    public CharacterDefinition GetAt(int index)
    {
        return
            characters != null &&
            index >= 0 &&
            index < characters.Length
                ? characters[index]
                : null;
    }

    public CharacterDefinition Find(PlayerCharacterId id)
    {
        if (characters == null)
            return null;

        for (int index = 0; index < characters.Length; index++)
        {
            CharacterDefinition definition = characters[index];
            if (definition != null && definition.Id == id)
                return definition;
        }

        return null;
    }
}
