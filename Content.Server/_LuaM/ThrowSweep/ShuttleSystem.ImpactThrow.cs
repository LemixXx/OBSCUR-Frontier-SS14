// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: CVars live in Content.Shared._LuaM.CCVar.LuaMCVars.
using System.Numerics;
using Content.Shared._LuaM.CCVar;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleSystem
{
    private Vector2 CapImpactThrow(Vector2 throwVector)
    {
        var max = _cfg.GetCVar(LuaMCVars.ImpactThrowMax);
        var length = throwVector.Length();
        if (max <= 0f || length <= max)
            return throwVector;

        return throwVector / length * max;
    }
}
