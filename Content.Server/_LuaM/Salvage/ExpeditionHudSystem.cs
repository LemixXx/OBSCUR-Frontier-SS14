// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: target tracks destruction objectives in
// SalvageDestructionExpeditionComponent (_NF) instead of Monolith's structure component,
// and mission rewards are not exposed on the expedition component, so Reward stays 0.
using System.Numerics;
using Content.Server._NF.Salvage.Expeditions;
using Content.Server._NF.Salvage.Expeditions.Structure;
using Content.Server.Salvage.Expeditions;
using Content.Shared._LuaM.Salvage;

namespace Content.Server._LuaM.Salvage;

/// <summary>
/// Keeps <see cref="ExpeditionHudComponent"/> of expedition maps up to date. Called by the salvage system when the
/// expedition is generated, when its objectives change and when it is finished early.
/// </summary>
public sealed partial class ExpeditionHudSystem : EntitySystem
{
    /// <summary>
    /// Fills the HUD info once the expedition map and its objectives are spawned.
    /// </summary>
    public void Setup(EntityUid mapUid)
    {
        if (!TryComp<SalvageExpeditionComponent>(mapUid, out var expedition))
            return;

        var hud = EnsureComp<ExpeditionHudComponent>(mapUid);
        var objectives = GetObjectives(mapUid);

        hud.EndTime = expedition.EndTime;
        hud.MissionType = expedition.MissionParams.MissionType;
        hud.ObjectiveTotal = objectives?.Count ?? 0;
        hud.ObjectiveRemaining = hud.ObjectiveTotal;
        // All objectives of a mission are the same structure or a single megafauna.
        hud.ObjectiveName = objectives is { Count: > 0 } ? Name(objectives[0]) : null;
        hud.Completed = expedition.Completed;
        hud.DungeonDirection = expedition.DungeonLocation != Vector2.Zero ? expedition.DungeonLocation.GetDir() : null;
        hud.Reward = 0; // Frontier: rewards are not tracked on the expedition component here.
        Dirty(mapUid, hud);
    }

    public void SetObjectives(EntityUid mapUid, int remaining, bool completed)
    {
        if (!TryComp<ExpeditionHudComponent>(mapUid, out var hud))
            return;

        hud.ObjectiveRemaining = remaining;
        hud.Completed = completed;
        Dirty(mapUid, hud);
    }

    public void SetEndTime(EntityUid mapUid, TimeSpan endTime)
    {
        if (!TryComp<ExpeditionHudComponent>(mapUid, out var hud))
            return;

        hud.EndTime = endTime;
        Dirty(mapUid, hud);
    }

    private List<EntityUid>? GetObjectives(EntityUid mapUid)
    {
        if (TryComp<SalvageDestructionExpeditionComponent>(mapUid, out var structure))
            return structure.Structures;

        if (TryComp<SalvageEliminationExpeditionComponent>(mapUid, out var elimination))
            return elimination.Megafauna;

        return null;
    }
}
