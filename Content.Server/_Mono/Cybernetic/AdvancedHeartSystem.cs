// Frontier adaptation of Monolith-DS's OrganPDVAdvancedHeart Organ.onAdd effects
// (Stamina + SlowOnDamage). AGPL-3.0 - see LEGAL.md (_Mono).
using Content.Shared._Mono.Cybernetic;
using Content.Shared.Body.Events;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;

namespace Content.Server._Mono.Cybernetic;

/// <summary>
/// Applies <see cref="AdvancedHeartComponent"/> values to the body while the organ is installed
/// and puts the body's original stamina and slow-on-damage values back when it is removed.
/// </summary>
public sealed partial class AdvancedHeartSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AdvancedHeartComponent, OrganAddedToBodyEvent>(OnAddedToBody);
        SubscribeLocalEvent<AdvancedHeartComponent, OrganRemovedFromBodyEvent>(OnRemovedFromBody);
        SubscribeLocalEvent<AdvancedHeartComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnAddedToBody(Entity<AdvancedHeartComponent> ent, ref OrganAddedToBodyEvent args)
    {
        var comp = ent.Comp;

        // If the organ was somehow moved without a removal event, put the old body back first.
        if (comp.Applied)
            Restore(ent);

        comp.Body = args.Body;
        comp.Applied = true;

        if (TryComp<StaminaComponent>(args.Body, out var stamina))
        {
            comp.OldCritThreshold = stamina.CritThreshold;
            comp.OldDecay = stamina.Decay;
            stamina.CritThreshold = comp.CritThreshold;
            stamina.Decay = comp.Decay;
            Dirty(args.Body, stamina);
        }

        if (TryComp<SlowOnDamageComponent>(args.Body, out var slow))
        {
            comp.OldSlowThresholds = new Dictionary<FixedPoint2, float>(slow.SpeedModifierThresholds);
            slow.SpeedModifierThresholds = new Dictionary<FixedPoint2, float>(comp.SlowOnDamageThresholds);
            Dirty(args.Body, slow);
        }
    }

    private void OnRemovedFromBody(Entity<AdvancedHeartComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        if (ent.Comp.Body == args.OldBody)
            Restore(ent);
    }

    private void OnShutdown(Entity<AdvancedHeartComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Applied)
            Restore(ent);
    }

    private void Restore(Entity<AdvancedHeartComponent> ent)
    {
        var comp = ent.Comp;
        if (!comp.Applied)
            return;

        comp.Applied = false;
        var body = comp.Body;
        comp.Body = null;

        if (body is { } b && !TerminatingOrDeleted(b))
        {
            if (TryComp<StaminaComponent>(b, out var stamina))
            {
                if (comp.OldCritThreshold is { } crit && Math.Abs(stamina.CritThreshold - comp.CritThreshold) < 0.001f)
                    stamina.CritThreshold = crit;
                if (comp.OldDecay is { } decay && Math.Abs(stamina.Decay - comp.Decay) < 0.001f)
                    stamina.Decay = decay;
                Dirty(b, stamina);
            }

            if (comp.OldSlowThresholds is { } thresholds && TryComp<SlowOnDamageComponent>(b, out var slow))
            {
                slow.SpeedModifierThresholds = new Dictionary<FixedPoint2, float>(thresholds);
                Dirty(b, slow);
            }
        }

        comp.OldCritThreshold = null;
        comp.OldDecay = null;
        comp.OldSlowThresholds = null;
    }
}
