using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._NF.Surgery;

/// <summary>
/// Marks an organ as "functional": when the organ is inside a body, the listed components
/// are copied onto the body entity; when the organ is removed, exactly the components this
/// organ instance installed are removed again. Inspired by Starlight's FunctionalOrgan
/// (MIT Modified, see LEGAL.md), implemented compactly on our organ events.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class FunctionalOrganComponent : Component
{
    /// <summary>
    /// Components to copy onto the body while this organ is installed.
    /// Source bookkeeping (which organs provide which component on which body) is kept
    /// server-side by OrganEffectsSystem, not on the component itself.
    /// </summary>
    [DataField("comps")]
    public ComponentRegistry? Components;
}
