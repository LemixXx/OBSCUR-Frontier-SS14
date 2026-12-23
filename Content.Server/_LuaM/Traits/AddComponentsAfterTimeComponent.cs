// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Originally Content.Server/_Mono/PDV in Monolith-DS. Frontier adaptation: company exclusion was
// dropped because this fork has no CompanyComponent.
using Robust.Shared.Prototypes;

namespace Content.Server._LuaM.Traits;

/// <summary>
/// Adds the given components to the entity after a random delay, with a chance to remove itself immediately.
/// </summary>
[RegisterComponent]
public sealed partial class AddComponentsAfterTimeComponent : Component
{
    /// <summary>
    /// The probability that this component will remove itself immediately.
    /// </summary>
    [DataField]
    public float SelectionProbability = 0.5f;

    [DataField]
    public TimeSpan MinSelectionTime = TimeSpan.FromMinutes(30);

    [DataField]
    public TimeSpan MaxSelectionTime = TimeSpan.FromMinutes(270); // 4.5 hours

    [DataField]
    public TimeSpan SelectionTime;

    [DataField(required: true)]
    public ComponentRegistry AddComponentsOnSelection = default!;
}
