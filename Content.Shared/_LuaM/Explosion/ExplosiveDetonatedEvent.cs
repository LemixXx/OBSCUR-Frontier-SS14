// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
namespace Content.Shared._LuaM.Explosion;

/// <summary>
/// Raised on an explosive right after it detonated, while it still exists.
/// </summary>
[ByRefEvent]
public readonly record struct ExplosiveDetonatedEvent(float TotalIntensity, float Slope, float MaxIntensity);
