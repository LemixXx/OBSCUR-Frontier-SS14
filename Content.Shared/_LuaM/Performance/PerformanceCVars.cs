using Robust.Shared.Configuration;

namespace Content.Shared._LuaM.Performance;

/// <summary>
/// OBSCUR adaptation of the Monolith-DS <c>_LuaM.Performance</c> CVars: only the
/// BattleLoad (micro-explosion / merge) subset is ported here.
/// </summary>
[CVarDefs]
public sealed class PerformanceCVars
{
    public static readonly CVarDef<bool> MicroExplosions =
        CVarDef.Create("luam.battle_load.micro_explosions", true, CVar.SERVERONLY);

    public static readonly CVarDef<float> MicroExplosionMaxTotal =
        CVarDef.Create("luam.battle_load.micro_max_total", 10f, CVar.SERVERONLY);

    public static readonly CVarDef<float> MicroExplosionMaxTile =
        CVarDef.Create("luam.battle_load.micro_max_tile", 2f, CVar.SERVERONLY);

    public static readonly CVarDef<float> ExplosionMergeDistance =
        CVarDef.Create("luam.battle_load.merge_distance", 3f, CVar.SERVERONLY);

    public static readonly CVarDef<float> ExplosionMergeMaxTotal =
        CVarDef.Create("luam.battle_load.merge_max_total", 150f, CVar.SERVERONLY);
}
