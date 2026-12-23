// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: moved to Content.Shared because this fork's ReagentPrototype does not mark Metabolisms as
// serverOnly, so the client would fail to resolve a server-only entity effect type while loading reagent prototypes.
// The effect raises a shared event that ChemicalDependencySystem handles on the server.
using Content.Shared.EntityEffects;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.Shared._LuaM.EntityEffects;

/// <summary>
/// Raised on a body when a treatment reagent is metabolized in it.
/// </summary>
[ByRefEvent]
public readonly record struct TreatChemicalDependencyEvent(FixedPoint2 Amount, TimeSpan Relief);

/// <summary>
/// Holds chemical withdrawal off and cures chemical dependencies. Every metabolized unit brings each dependency closer
/// to a cure by its share of the dependency's treatment amount; the one from the trait takes far more.
/// </summary>
public sealed partial class TreatChemicalDependency : EntityEffect
{
    /// <summary>
    /// How long withdrawal stays off after the reagent was last metabolized.
    /// </summary>
    [DataField]
    public TimeSpan Relief = TimeSpan.FromSeconds(30);

    protected override string? ReagentEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("reagent-effect-guidebook-treat-chemical-dependency", ("chance", Probability));

    public override void Effect(EntityEffectBaseArgs args)
    {
        if (args is not EntityEffectReagentArgs reagentArgs)
            return;

        var ev = new TreatChemicalDependencyEvent(reagentArgs.Quantity, Relief);
        args.EntityManager.EventBus.RaiseLocalEvent(args.TargetEntity, ref ev);
    }
}
