// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation of the Goobstation component used by Monolith's Enhanced Motorics trait:
// the Shitmed body-part relay / cybernetics parts are dropped (no Shitmed in target).
using Robust.Shared.GameStates;

namespace Content.Shared._LuaM.DoAfter;

[RegisterComponent, NetworkedComponent]
public sealed partial class DoAfterDelayMultiplierComponent : Component
{
    [DataField]
    public float Multiplier = 1f;
}
