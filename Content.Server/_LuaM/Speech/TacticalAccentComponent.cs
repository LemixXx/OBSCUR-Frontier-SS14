// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
namespace Content.Server._LuaM.Speech;

[RegisterComponent, Access(typeof(TacticalAccentSystem))]
public sealed partial class TacticalAccentComponent : Component
{
    [DataField]
    public float SuffixChance = 0.15f;
}
