// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: donor keeps this in Content.Server; ours lives in Shared because
// target's bloodstream update runs in SharedBloodstreamSystem.
using Robust.Shared.GameStates;

namespace Content.Shared._LuaM.Traits;

/// <summary>
/// Changes how this body copes with bleeding and blood loss.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class BloodRecoveryModifierComponent : Component
{
    /// <summary>
    /// Multiplies how fast bleeding stops on its own.
    /// </summary>
    [DataField]
    public float BleedReductionMultiplier = 1f;

    /// <summary>
    /// Multiplies the damage taken from low blood level.
    /// </summary>
    [DataField]
    public float BloodlossDamageMultiplier = 1f;
}
