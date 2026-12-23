using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Surgery;

/// <summary>
/// Marks an item as a surgical tool usable in surgery operations.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SurgeryToolComponent : Component
{
    [DataField]
    public SurgeryToolKind Kind;

    /// <summary>
    /// Multiplier applied to surgery step delays when this tool is used (higher = faster).
    /// </summary>
    [DataField]
    public float Speed = 1f;
}

[Serializable, NetSerializable]
public enum SurgeryToolKind : byte
{
    Scalpel,
    Retractor,
    Hemostat,
    Cautery,
    Saw,
    Drill
}
