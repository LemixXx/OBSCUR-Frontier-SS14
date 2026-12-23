// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Mono).
using Robust.Shared.GameStates;

namespace Content.Shared._Mono.BlackFlash;

[RegisterComponent, NetworkedComponent]
public sealed partial class BlackFlashLastHitComponent : Component
{
    [DataField]
    public float CurrentDamageMultiplier = 2.5f;
}
