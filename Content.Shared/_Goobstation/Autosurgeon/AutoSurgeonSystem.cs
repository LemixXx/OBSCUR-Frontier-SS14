// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Goobstation/_LuaM).
// Frontier adaptation: no Shitmed body effects/upgrade mode, organ slots are resolved from the
// autosurgeon's TargetOrgan name or from the organ's marker component (the same markers the
// surgery system uses); old organs are removed from their slot container before inserting.
using System.Linq;
using Content.Shared._Goobstation.Sandevistan;
using Content.Shared._LuaM.Cyberware;
using Content.Shared._LuaM.MantisBlades;
using Content.Shared._Mono.BlackFlash;
using Content.Shared.Ninja.Components;
using Content.Shared._NF.Surgery;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Forensics;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Tools.Systems;
using Content.Shared.Whitelist;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._Goobstation.Autosurgeon;

public sealed partial class AutoSurgeonSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedStackSystem _stack = default!;
    [Dependency] private SharedToolSystem _tool = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AutoSurgeonComponent, ItemToggleActivateAttemptEvent>(OnActivated);
        SubscribeLocalEvent<AutoSurgeonComponent, AutoSurgeonDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<AutoSurgeonComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<AutoSurgeonComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<AutoSurgeonComponent, AutoSurgeonDisassembleDoAfterEvent>(OnDisassembleDoAfter);
    }

    private void OnInteractUsing(Entity<AutoSurgeonComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !ent.Comp.Used)
            return;

        args.Handled = _tool.UseTool(args.Used,
            args.User,
            ent,
            ent.Comp.DisassembleTime,
            ent.Comp.DisassembleQuality.Id,
            new AutoSurgeonDisassembleDoAfterEvent());
    }

    private void OnDisassembleDoAfter(Entity<AutoSurgeonComponent> ent, ref AutoSurgeonDisassembleDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.Used)
            return;

        args.Handled = true;

        if (_netManager.IsClient)
            return;

        foreach (var (material, amount) in ent.Comp.DisassembleMaterials)
        {
            var stack = SpawnNextToOrDrop(material, ent);
            _stack.SetCount(stack, amount);
        }

        QueueDel(ent);
    }

    private void OnActivated(Entity<AutoSurgeonComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        _audio.Stop(ent.Comp.ActiveSound);
        args.Cancelled = true;

        if (ent.Comp.Used || args.User == null)
            return;

        // Whoever is buckled to the autosurgeon gets the surgery, otherwise the one who turned it on.
        var target = args.User.Value;
        if (TryComp<StrapComponent>(ent, out var strap)
            && strap.BuckledEntities.FirstOrDefault() is { Valid: true } buckled)
            target = buckled;

        if (!_doAfter.TryStartDoAfter(new DoAfterArgs(
                EntityManager,
                ent.Owner,
                ent.Comp.DoAfterTime,
                new AutoSurgeonDoAfterEvent(),
                ent.Owner,
                target,
                ent.Owner)
            {
                BreakOnMove = true,
                DistanceThreshold = 0.1f,
                MovementThreshold = 0.1f,
            }))
            return;

        var ev = new TransferDnaEvent { Donor = args.User.Value, Recipient = ent };
        RaiseLocalEvent(target, ref ev);

        if (_netManager.IsClient)
            return;

        var sound = _audio.PlayPvs(ent.Comp.Sound, ent);
        if (sound.HasValue)
            ent.Comp.ActiveSound = sound.Value.Entity;
    }

    private void OnDoAfter(Entity<AutoSurgeonComponent> ent, ref AutoSurgeonDoAfterEvent args)
    {
        if (args.Cancelled || ent.Comp.Used || args.Target == null)
        {
            _audio.Stop(ent.Comp.ActiveSound);
            return;
        }

        var target = args.Target.Value;

        // Autosurgeons that install a subdermal implant.
        if (ent.Comp.Implant is { } implantProto)
        {
            _audio.Stop(ent.Comp.ActiveSound);

            if (_netManager.IsClient)
                return;

            if (TryComp<ImplantedComponent>(target, out var implanted)
                && implanted.ImplantContainer.ContainedEntities.Any(implant => Prototype(implant)?.ID == implantProto.Id))
            {
                _popup.PopupEntity(Loc.GetString("autosurgeon-implant-already"), target, target);
                return;
            }

            var newImplant = Spawn(implantProto, Transform(target).Coordinates);
            if (!TryComp<SubdermalImplantComponent>(newImplant, out var implantComp))
            {
                Del(newImplant);
                return;
            }

            // Same checks as an implanter: the implant's whitelist and anything that forbids it, like a mindshield on a rev head.
            var attempt = new AddImplantAttemptEvent(target, target, newImplant, ent.Owner);
            if (_whitelist.IsWhitelistPassOrNull(implantComp.Whitelist, target)
                && _whitelist.IsBlacklistFailOrNull(implantComp.Blacklist, target))
                RaiseLocalEvent(target, attempt);
            else
                attempt.Cancel();

            if (attempt.Cancelled)
            {
                Del(newImplant);
                _popup.PopupEntity(Loc.GetString("autosurgeon-implant-failed"), target, target);
                return;
            }

            var implantedComp = EnsureComp<ImplantedComponent>(target);
            implantComp.ImplantedEntity = target;
            _container.Insert(newImplant, implantedComp.ImplantContainer);

            Finish(ent, target);
            return;
        }

        // Autosurgeons that put the same organ into several parts, like a mantis blade into each arm.
        if (ent.Comp.OrganForEachPart is { } organProto)
        {
            _audio.Stop(ent.Comp.ActiveSound);

            if (_netManager.IsClient)
                return;

            var installed = false;
            foreach (var (partId, partComp) in _body.GetBodyChildrenOfType(target, ent.Comp.TargetBodyPart).ToList())
            {
                var organ = Spawn(organProto, Transform(target).Coordinates);
                if (!TryComp<OrganComponent>(organ, out var organComp)
                    || ResolveSlot(partId, partComp, ent.Comp, organ) is not { } slotId
                    || SlotOccupied(partId, slotId)
                    || !_body.InsertOrgan(partId, organ, slotId, partComp, organComp))
                {
                    Del(organ);
                    continue;
                }

                installed = true;
            }

            if (!installed)
            {
                _popup.PopupEntity(Loc.GetString("autosurgeon-implant-already"), target, target);
                return;
            }

            Finish(ent, target);
            return;
        }

        // Replacing an organ with a new prototype.
        if (ent.Comp.NewPartProto is { } partProto)
        {
            if (ent.Comp.TargetOrgan == null)
            {
                // Body part replacement is not ported: none of the Frontier autosurgeons use it.
                _audio.Stop(ent.Comp.ActiveSound);
                return;
            }

            var parent = default(EntityUid);
            BodyPartComponent? parentComp = null;
            foreach (var (partId, partComp) in _body.GetBodyChildrenOfType(target, ent.Comp.TargetBodyPart))
            {
                if (ent.Comp.TargetBodyPartSymmetry != BodyPartSymmetry.None
                    && partComp.Symmetry != ent.Comp.TargetBodyPartSymmetry)
                    continue;

                parent = partId;
                parentComp = partComp;
                break;
            }

            if (parent == default || parentComp == null)
            {
                _audio.Stop(ent.Comp.ActiveSound);
                return;
            }

            var newOrgan = Spawn(partProto, Transform(target).Coordinates);
            if (!TryComp<OrganComponent>(newOrgan, out var newOrganComp))
            {
                Del(newOrgan);
                _audio.Stop(ent.Comp.ActiveSound);
                return;
            }

            var slotId = ResolveSlot(parent, parentComp, ent.Comp, newOrgan);
            if (slotId == null)
            {
                Del(newOrgan);
                _audio.Stop(ent.Comp.ActiveSound);
                return;
            }

            // The organ goes into its own slot: remove whatever organ is already installed there.
            var containerId = SharedBodySystem.GetOrganContainerId(slotId);
            if (_container.TryGetContainer(parent, containerId, out var slotContainer)
                && slotContainer.ContainedEntities.FirstOrDefault(x => HasComp<OrganComponent>(x)) is { Valid: true } oldOrgan)
            {
                _body.RemoveOrgan(oldOrgan);
            }

            if (!_body.InsertOrgan(parent, newOrgan, slotId, parentComp, newOrganComp))
            {
                Del(newOrgan);
                _audio.Stop(ent.Comp.ActiveSound);
                return;
            }

            Finish(ent, target);
            return;
        }

        // Upgrade mode (ComponentsToUser/ComponentsToPart) is not ported.
        _audio.Stop(ent.Comp.ActiveSound);
    }

    private void Finish(Entity<AutoSurgeonComponent> ent, EntityUid target)
    {
        _audio.Stop(ent.Comp.ActiveSound);

        if (ent.Comp.OneTimeUse)
            ent.Comp.Used = true;
        Dirty(ent);

        RaiseInstalled(target);
    }

    private void RaiseInstalled(EntityUid target)
    {
        if (_netManager.IsClient)
            return;

        var ev = new CyberwareInstalledEvent();
        RaiseLocalEvent(target, ref ev);
    }

    private bool SlotOccupied(EntityUid partUid, string slotId)
    {
        var containerId = SharedBodySystem.GetOrganContainerId(slotId);
        return _container.TryGetContainer(partUid, containerId, out var container)
               && container.ContainedEntities.Any(x => HasComp<OrganComponent>(x));
    }

    /// <summary>
    /// Picks the organ slot on the part: by TargetOrgan name if set, otherwise by the organ's
    /// marker component (the same markers the surgery system uses for compatibility).
    /// </summary>
    private string? ResolveSlot(EntityUid partUid, BodyPartComponent part, AutoSurgeonComponent comp, EntityUid organ)
    {
        if (!string.IsNullOrEmpty(comp.TargetOrgan))
        {
            var slot = comp.TargetOrgan.ToLowerInvariant();
            if (!_body.CanInsertOrgan(partUid, slot, part)
                && !_body.TryCreateOrganSlot(partUid, slot, out _, part))
                return null;

            return slot;
        }

        string? found = null;
        if (HasComp<MantisBladeImplantComponent>(organ))
            found = "armimplant";
        else if (HasComp<SubdermalArmorComponent>(organ)
                 || FunctionalOrganGrantsType<SubdermalArmorComponent>(organ)
                 || FunctionalOrganGrantsType<OpticalCamoComponent>(organ))
            found = "subdermal";
        else if (HasComp<KerenzikovComponent>(organ) || FunctionalOrganGrantsType<KerenzikovComponent>(organ)
                 || HasComp<SandevistanUserComponent>(organ) || FunctionalOrganGrantsType<SandevistanUserComponent>(organ)
                 || HasComp<DashAbilityComponent>(organ) || FunctionalOrganGrantsType<DashAbilityComponent>(organ)
                 || HasComp<BlackFlashComponent>(organ) || FunctionalOrganGrantsType<BlackFlashComponent>(organ))
            found = "cns";
        else if (HasComp<HumanityChipComponent>(organ))
            found = "chip";
        else if (HasComp<BerserkHeartComponent>(organ) || FunctionalOrganGrantsType<BerserkHeartComponent>(organ))
            found = "heart";

        if (found == null)
            return null;

        if (!_body.CanInsertOrgan(partUid, found, part)
            && !_body.TryCreateOrganSlot(partUid, found, out _, part))
            return null;

        return found;
    }

    private bool FunctionalOrganGrantsType<T>(EntityUid organUid) where T : IComponent
    {
        if (!TryComp<FunctionalOrganComponent>(organUid, out var functional) || functional.Components == null)
            return false;

        foreach (var entry in functional.Components.Values)
        {
            if (entry.Component.GetType() == typeof(T))
                return true;
        }

        return false;
    }

    private void OnExamined(Entity<AutoSurgeonComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(ent.Comp.Used ? Loc.GetString("gun-cartridge-spent") : Loc.GetString("gun-cartridge-unspent"));

        if (ent.Comp.Used)
            args.PushMarkup(Loc.GetString("autosurgeon-disassemble-examine"));
    }
}
