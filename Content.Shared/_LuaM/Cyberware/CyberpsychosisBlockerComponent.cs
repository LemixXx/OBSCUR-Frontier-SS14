// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
namespace Content.Shared._LuaM.Cyberware;

/// <summary>
/// Put on a station grid. Nobody standing on it can fall into cyberpsychosis.
/// </summary>
[RegisterComponent]
public sealed partial class CyberpsychosisBlockerComponent : Component;
