using Robust.Shared.GameStates;

namespace Content.Shared._NF.Surgery;

/// <summary>
/// Marker component for an operating table that can be used to perform surgery on a buckled patient.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SurgeryTableComponent : Component
{
}
