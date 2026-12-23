using Robust.Shared.Maths;

namespace Content.Server._NF.Persistence.Components;

/// <summary>
/// Temporary marker embedded into a persisted shuttle's grid YAML for one save.
/// Stores where the shuttle was anchored (docked grid/dock or nearest grid and
/// relative transform) so restoration can put it back in the same place instead
/// of always docking it to the largest station grid.
/// Removed again from the live grid right after serialization and after restoring.
/// </summary>
[RegisterComponent]
public sealed partial class PersistedShuttleAnchorComponent : Component
{
    [DataField]
    public string? TargetGridName;

    [DataField]
    public string? DockName;

    [DataField]
    public string? DockEntityName;

    [DataField]
    public bool WasDocked;

    [DataField]
    public float OffsetX;

    [DataField]
    public float OffsetY;

    [DataField]
    public Angle RelativeRotation;
}
