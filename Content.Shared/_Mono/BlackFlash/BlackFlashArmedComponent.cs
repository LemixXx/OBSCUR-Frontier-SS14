// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Mono).
using Robust.Shared.GameStates;

namespace Content.Shared._Mono.BlackFlash;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BlackFlashArmedComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid User;
}
