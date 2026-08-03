using System;
using UnityEngine;

[CreateAssetMenu(
    menuName = "NAN2026/Augments/Augment Catalog",
    fileName = "AugmentCatalog_")]
public sealed class AugmentCatalog : ScriptableObject
{
    [SerializeField] AugmentDefinition[] definitions =
        Array.Empty<AugmentDefinition>();

    public AugmentDefinition[] Definitions => definitions;
    public int Count => definitions?.Length ?? 0;
}
