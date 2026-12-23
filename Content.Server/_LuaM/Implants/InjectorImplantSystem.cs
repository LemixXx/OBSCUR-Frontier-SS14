// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: action charges are the vanilla LimitedCharges + AutoRecharge
// components on the action entity instead of the donor's _actions.GetCharges helpers.
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared._LuaM.Implants;
using Content.Shared.Actions;
using Content.Shared.Charges.Components;
using Content.Shared.Charges.Systems;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._LuaM.Implants;

public sealed partial class InjectorImplantSystem : EntitySystem
{
    [Dependency] private SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private StomachSystem _stomach = default!;
    [Dependency] private SharedChargesSystem _charges = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<InjectorImplantComponent, UseInjectorImplantEvent>(OnUse);
        SubscribeLocalEvent<InjectorImplantComponent, ImplantRelayEvent<MobStateChangedEvent>>(OnMobStateChanged);
    }

    private void OnUse(EntityUid uid, InjectorImplantComponent component, UseInjectorImplantEvent args)
    {
        if (args.Handled || !TryComp<SubdermalImplantComponent>(uid, out var implant) || implant.ImplantedEntity is not { } user)
            return;

        // The action system takes the charge itself.
        args.Handled = Inject((uid, component), user);
    }

    private void OnMobStateChanged(EntityUid uid, InjectorImplantComponent component, ImplantRelayEvent<MobStateChangedEvent> args)
    {
        if (!component.InjectOnCritical || args.Event.NewMobState != MobState.Critical)
            return;

        if (_timing.CurTime < component.NextAutoInject)
            return;

        if (!TryComp<SubdermalImplantComponent>(uid, out var implant) || implant.Action is not { } action)
            return;

        if (!TryComp<LimitedChargesComponent>(action, out var limited))
            return;

        var chargeEnt = new Entity<LimitedChargesComponent?, AutoRechargeComponent?>(action, limited, null);
        if (!_charges.HasCharges(chargeEnt, 1))
            return;

        if (!Inject((uid, component), args.Event.Target))
            return;

        component.NextAutoInject = _timing.CurTime + component.AutoInjectCooldown;
        _charges.AddCharges(chargeEnt, -1);
    }

    private bool Inject(Entity<InjectorImplantComponent> ent, EntityUid user)
    {
        if (ent.Comp.IntoStomach)
        {
            if (!TryFeed(ent, user))
                return false;
        }
        else if (!_bloodstream.TryAddToChemicals(new Entity<BloodstreamComponent?>(user, null), ent.Comp.Solution.Clone()))
        {
            return false;
        }

        _audio.PlayPvs(ent.Comp.InjectSound, user);
        _popup.PopupEntity(Loc.GetString(ent.Comp.UsedPopup), user, user);
        return true;
    }

    // Food and drinks only work from the stomach.
    private bool TryFeed(Entity<InjectorImplantComponent> ent, EntityUid user)
    {
        var dose = ent.Comp.Solution.Clone();
        foreach (var stomach in _body.GetBodyOrganEntityComps<StomachComponent>(new Entity<BodyComponent?>(user, null)))
        {
            if (_stomach.TryTransferSolution(stomach.Owner, dose, stomach.Comp1))
                return true;
        }

        _popup.PopupEntity(Loc.GetString("injector-implant-stomach-full"), user, user);
        return false;
    }
}
