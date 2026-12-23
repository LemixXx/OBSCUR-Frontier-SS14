// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Adaptations for Frontier: no PairedExtendableSystem (blades are spawned directly into the
// matching hand), no Cyberpsychosis handler, no EMP handling.
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._LuaM.Cyberware;
using Content.Shared._LuaM.MantisBlades;
using Content.Shared.Actions;
using Content.Shared.Body.Events;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server._LuaM.MantisBlades;

/// <summary>
/// Handles mantis blade arm implants: one action extends or retracts the blades of every arm at once.
/// </summary>
public sealed partial class MantisBladeImplantSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MantisBladeImplantComponent, OrganAddedToBodyEvent>(OnAddedToBody);
        SubscribeLocalEvent<MantisBladeImplantComponent, OrganRemovedFromBodyEvent>(OnRemovedFromBody);
        SubscribeLocalEvent<MantisBladeImplantComponent, ComponentShutdown>(OnImplantShutdown);
        SubscribeLocalEvent<MantisBladeImplantUserComponent, ToggleMantisBladesEvent>(OnToggle);
        SubscribeLocalEvent<MantisBladeImplantUserComponent, ComponentShutdown>(OnUserShutdown);
        SubscribeLocalEvent<MantisBladeImplantUserComponent, CyberpsychosisUseImplantsEvent>(OnPsychosisUse);
    }

    // The psycho pulls the blades out, but never puts them away.
    private void OnPsychosisUse(Entity<MantisBladeImplantUserComponent> ent, ref CyberpsychosisUseImplantsEvent args)
    {
        foreach (var implant in _body.GetBodyOrganEntityComps<MantisBladeImplantComponent>(ent.Owner))
        {
            if (implant.Comp1.BladeUid is { } blade && !TerminatingOrDeleted(blade))
                return;
        }

        var toggle = new ToggleMantisBladesEvent();
        OnToggle(ent, ref toggle);
    }

    private void OnAddedToBody(Entity<MantisBladeImplantComponent> ent, ref OrganAddedToBodyEvent args)
    {
        var user = EnsureComp<MantisBladeImplantUserComponent>(args.Body);
        if (user.ActionUid == null || TerminatingOrDeleted(user.ActionUid.Value))
            user.ActionUid = _actions.AddAction(args.Body, ent.Comp.ActionProto);
    }

    private void OnRemovedFromBody(Entity<MantisBladeImplantComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        RetractBlade(ent);

        if (TerminatingOrDeleted(args.OldBody))
            return;

        RemoveActionIfUnused(args.OldBody, ent.Owner);
    }

    private void OnImplantShutdown(Entity<MantisBladeImplantComponent> ent, ref ComponentShutdown args)
    {
        RetractBlade(ent);

        // Component removed directly (not via organ removal) must not leave a dangling action.
        if (!_container.TryGetContainingContainer((ent.Owner, null, null), out var container)
            || !TryComp<BodyPartComponent>(container.Owner, out var part)
            || part.Body is not { Valid: true } body)
            return;

        RemoveActionIfUnused(body, ent.Owner);
    }

    private void RemoveActionIfUnused(EntityUid body, EntityUid removedImplant)
    {
        if (TerminatingOrDeleted(body))
            return;

        // Keep the action while another arm still has a blade.
        foreach (var other in _body.GetBodyOrganEntityComps<MantisBladeImplantComponent>(body))
        {
            if (other.Owner != removedImplant && other.Comp2.Body == body)
                return;
        }

        RemComp<MantisBladeImplantUserComponent>(body);
    }

    private void OnUserShutdown(Entity<MantisBladeImplantUserComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionUid);
    }

    private void OnToggle(Entity<MantisBladeImplantUserComponent> ent, ref ToggleMantisBladesEvent args)
    {
        var implants = _body.GetBodyOrganEntityComps<MantisBladeImplantComponent>(ent.Owner);
        if (implants.Count == 0)
            return;

        // If any blade is out, retract them all.
        var anyExtended = false;
        foreach (var implant in implants)
        {
            if (implant.Comp1.BladeUid is { } blade && !TerminatingOrDeleted(blade))
                anyExtended = true;
            else
                implant.Comp1.BladeUid = null;
        }

        if (anyExtended)
        {
            foreach (var implant in implants)
            {
                RetractBlade((implant.Owner, implant.Comp1));
            }

            _audio.PlayPvs(implants[0].Comp1.RetractSound, ent);
            args.Handled = true;
            return;
        }

        var extended = false;
        foreach (var implant in implants)
        {
            if (TryExtendBlade(ent.Owner, (implant.Owner, implant.Comp1)))
                extended = true;
        }

        if (extended)
        {
            _audio.PlayPvs(implants[0].Comp1.ExtendSound, ent);
            args.Handled = true;
        }
    }

    /// <summary>
    /// Spawns the blade and puts it into the hand on the same side as the arm the implant sits in.
    /// Whatever that hand was holding is dropped first.
    /// </summary>
    private bool TryExtendBlade(EntityUid user, Entity<MantisBladeImplantComponent> implant)
    {
        if (!TryGetHand(implant.Owner, out var location))
            return false;

        string? handId = null;
        EntityUid? held = null;

        if (!TryComp<HandsComponent>(user, out var handsComp))
            return false;

        foreach (var candidateHandId in _hands.EnumerateHands((user, handsComp)).ToArray())
        {
            if (!_hands.TryGetHand((user, handsComp), candidateHandId, out var hand) || hand == null)
                continue;

            if (hand.Value.Location != location.Value)
                continue;

            handId = candidateHandId;
            if (_hands.TryGetHeldItem((user, handsComp), candidateHandId, out var heldItem))
                held = heldItem;
            break;
        }

        if (handId == null)
            return false;

        if (held is { } heldUid && !_hands.TryDrop(user, heldUid, checkActionBlocker: false))
            return false;

        var blade = Spawn(implant.Comp.BladeProto, Transform(user).Coordinates);
        if (!_hands.TryPickup(user, blade, handId, checkActionBlocker: false))
        {
            QueueDel(blade);
            return false;
        }

        implant.Comp.BladeUid = blade;
        implant.Comp.LastUser = user;
        return true;
    }

    private void RetractBlade(Entity<MantisBladeImplantComponent> ent)
    {
        if (ent.Comp.BladeUid is { } blade && !TerminatingOrDeleted(blade))
        {
            // Only swallow the blade if the user is still holding it; a dropped or handed over blade stays.
            if (ent.Comp.LastUser is { } user
                && !TerminatingOrDeleted(user)
                && _hands.IsHolding(user, blade, out _))
            {
                Del(blade);
            }
        }

        ent.Comp.BladeUid = null;
    }

    /// <summary>
    /// Picks the hand on the same side as the arm the implant sits in.
    /// </summary>
    private bool TryGetHand(EntityUid implant, [NotNullWhen(true)] out HandLocation? hand)
    {
        hand = null;
        if (!_container.TryGetContainingContainer((implant, null, null), out var container)
            || !TryComp<BodyPartComponent>(container.Owner, out var part))
            return false;

        hand = part.Symmetry switch
        {
            BodyPartSymmetry.Left => HandLocation.Left,
            BodyPartSymmetry.Right => HandLocation.Right,
            _ => HandLocation.Middle,
        };
        return true;
    }
}
