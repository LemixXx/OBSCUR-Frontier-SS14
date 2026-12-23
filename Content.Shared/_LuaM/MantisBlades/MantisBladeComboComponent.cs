// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// The donor's combo dash action is not ported (no DashActionEvent in Frontier);
// only the reflection bonus while both blades are extended remains.

namespace Content.Shared._LuaM.MantisBlades;

/// <summary>
/// Mantis blade that unlocks reflection while enough blades are extended at once.
/// </summary>
[RegisterComponent]
public sealed partial class MantisBladeComboComponent : Component
{
    /// <summary>
    /// How many blades have to be held for the combo to be active.
    /// </summary>
    [DataField]
    public int RequiredBlades = 2;

    /// <summary>
    /// Reflect chance of the blade while the combo is active. It is 0 otherwise.
    /// </summary>
    [DataField]
    public float ReflectProb = 0.35f;
}
