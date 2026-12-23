using Content.Shared._Mono.CorticalBorer;
using Content.Shared.Body.Part;
using Content.Shared.Examine;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Polymorph;
using Robust.Server.Containers;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Mono.CorticalBorer;

/// <summary>
///     OBSCUR adaptation of the Monolith-DS infested-host system.
///     Dropped: radio-message forwarding to the borer (Monolith <c>RadioMessageHeardEvent</c>/<c>RadioNoiseEvent</c>
///     are absent in this fork); the head-removal handler uses upstream <c>BodyPartRemovedEvent</c> instead of Shitmed's.
/// </summary>
public sealed partial class CorticalBorerInfestedSystem : EntitySystem
{
    [Dependency] private ContainerSystem _container = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private CorticalBorerSystem _borer = default!;

    /// <inheritdoc/>
    public override void Initialize()
    {
        SubscribeLocalEvent<CorticalBorerInfestedComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<CorticalBorerInfestedComponent, ExaminedEvent>(OnExaminedInfested);

        SubscribeLocalEvent<CorticalBorerInfestedComponent, BodyPartRemovedEvent>(OnBodyPartRemoved);
        SubscribeLocalEvent<CorticalBorerInfestedComponent, MobStateChangedEvent>(OnStateChange);
        SubscribeLocalEvent<CorticalBorerInfestedComponent, MindRemovedMessage>(OnMindRemoved);
        SubscribeLocalEvent<CorticalBorerInfestedComponent, PolymorphedEvent>(OnPolymorph);
    }

    private void OnInit(Entity<CorticalBorerInfestedComponent> infested, ref MapInitEvent args)
    {
        infested.Comp.ControlContainer = _container.EnsureContainer<Container>(infested, "ControlContainer");
        infested.Comp.InfestationContainer = _container.EnsureContainer<Container>(infested, "InfestationContainer");
    }

    private void OnExaminedInfested(Entity<CorticalBorerInfestedComponent> infected, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange
            || args.Examined != args.Examiner)
            return;

        if (!infected.Comp.Borer.Comp.ControlingHost)
            return;

        if (infected.Comp.ControlTimeEnd is { } cte)
        {
            var timeRemaining = Math.Floor((cte - _timing.CurTime).TotalSeconds);
            args.PushMarkup(Loc.GetString("infested-control-examined", ("timeremaining", timeRemaining)));
        }

        args.PushMarkup(Loc.GetString("cortical-borer-self-examine", ("chempoints", infected.Comp.Borer.Comp.ChemicalPoints)));
    }

    private void OnStateChange(Entity<CorticalBorerInfestedComponent> infected, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        if (infected.Comp.Borer.Comp.ControlingHost)
            _borer.EndControl(infected.Comp.Borer);
    }

    private void OnBodyPartRemoved(Entity<CorticalBorerInfestedComponent> infected, ref BodyPartRemovedEvent args)
    {
        if (TryComp<BodyPartComponent>(args.Part, out var part) &&
            part.PartType == BodyPartType.Head)
        {
            _borer.EndControl(infected.Comp.Borer);
            _borer.TryEjectBorer(infected.Comp.Borer);
        }
    }

    private void OnMindRemoved(Entity<CorticalBorerInfestedComponent> infected, ref MindRemovedMessage args)
    {
        if (infected.Comp.Borer.Comp.ControlingHost)
        {
            _borer.EndControl(infected.Comp.Borer);
            _borer.TryEjectBorer(infected.Comp.Borer);
        }
    }

    private void OnPolymorph(Entity<CorticalBorerInfestedComponent> infected, ref PolymorphedEvent args)
    {
        var borer = infected.Comp.Borer;
        _borer.EndControl(borer);
        _borer.TryEjectBorer(borer);
        _borer.InfestTarget(borer, args.NewEntity);
    }
}
