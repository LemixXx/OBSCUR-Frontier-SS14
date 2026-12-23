// Frontier adaptation of Monolith-DS's OrganPDVAdvancedHeart Organ.onAdd effects
// (Stamina + SlowOnDamage) for our FunctionalOrgan-less body-wide components. AGPL-3.0 - see LEGAL.md (_Mono).
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared._Mono.Cybernetic;

/// <summary>
/// Heart organ effect: while installed in a body it lowers the stamina crit threshold and
/// slows the owner down more when badly hurt, restoring the old values when removed.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class AdvancedHeartComponent : Component
{
    /// <summary>Stamina damage needed to enter stamina crit while this heart is installed.</summary>
    [DataField]
    public float CritThreshold = 75f;

    /// <summary>Stamina decay per second while this heart is installed.</summary>
    [DataField]
    public float Decay = 2f;

    /// <summary>Damage -> movement speed thresholds while this heart is installed.</summary>
    [DataField]
    public Dictionary<FixedPoint2, float> SlowOnDamageThresholds = new()
    {
        { 70, 0.6f },
        { 90, 0.4f },
    };

    [ViewVariables]
    public EntityUid? Body;

    [ViewVariables]
    public bool Applied;

    [ViewVariables]
    public float? OldCritThreshold;

    [ViewVariables]
    public float? OldDecay;

    [ViewVariables]
    public Dictionary<FixedPoint2, float>? OldSlowThresholds;
}
