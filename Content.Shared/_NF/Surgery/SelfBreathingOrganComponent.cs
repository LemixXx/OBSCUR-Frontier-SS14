using Robust.Shared.GameStates;

namespace Content.Shared._NF.Surgery;

/// <summary>
/// Marker for organs that let their host breathe without air (e.g. space shark lungs).
/// While such an organ is inside a body, the respirator system never drains saturation
/// and never applies suffocation damage. Barotrauma/temperature damage is unaffected.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SelfBreathingOrganComponent : Component
{
}
