using System;
using System.Collections.Generic;
using System.Linq;
using Content.Shared._NF.Autodoc;
using Content.Shared.Buckle.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.Client._NF.Autodoc;

/// <summary>
/// Client-side capsule visuals for the autodoc: toggles the cover sprite layer from the
/// replicated <see cref="AutodocVisuals.LidClosed"/> appearance data and hides the buckled
/// patient's sprite while the lid is closed, so the patient reads as being inside the capsule
/// instead of lying on top of the machine. The patient is tracked per machine so it is reliably
/// unhidden again when the lid opens (even if the strap state updates first).
/// </summary>
public sealed partial class AutodocAppearanceSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _hiddenPatients = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AutodocComponent, AppearanceChangeEvent>(OnAppearanceChange);
        SubscribeLocalEvent<AutodocComponent, ComponentRemove>(OnComponentRemove);

        // Hide/show the patient immediately on the buckle events themselves (client prediction),
        // so the capsule never shows a standing patient for a frame before LidClosed replicates.
        SubscribeLocalEvent<AutodocComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<AutodocComponent, UnstrappedEvent>(OnUnstrapped);
    }

    private void OnStrapped(Entity<AutodocComponent> ent, ref StrappedEvent args)
    {
        var patient = args.Buckle.Owner;
        HidePatient(ent.Owner, patient);
        SetCoverVisible(ent.Owner, true);
    }

    private void OnUnstrapped(Entity<AutodocComponent> ent, ref UnstrappedEvent args)
    {
        UnhidePatient(ent.Owner, args.Buckle.Owner);
        if (!TryComp<StrapComponent>(ent.Owner, out var strap) || strap.BuckledEntities.Count == 0)
            SetCoverVisible(ent.Owner, false);
    }

    private void SetCoverVisible(EntityUid machineUid, bool visible)
    {
        if (!TryComp<SpriteComponent>(machineUid, out var sprite))
            return;

        if (!_sprite.LayerMapTryGet((machineUid, sprite), AutodocVisualLayers.Cover, out _, false))
            return;

        _sprite.LayerSetVisible((machineUid, sprite), AutodocVisualLayers.Cover, visible);
    }

    private void OnAppearanceChange(Entity<AutodocComponent> ent, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        if (!_appearance.TryGetData<bool>(ent.Owner, AutodocVisuals.LidClosed, out var lidClosed, args.Component))
            return;

        var sprite = args.Sprite;
        _sprite.LayerSetVisible((ent.Owner, sprite), AutodocVisualLayers.Cover, lidClosed);

        if (lidClosed)
            HideBuckledPatients(ent.Owner);
        else
            UnhidePatients(ent.Owner);
    }

    private void OnComponentRemove(Entity<AutodocComponent> ent, ref ComponentRemove args)
    {
        UnhidePatients(ent.Owner);
    }

    private void HideBuckledPatients(EntityUid machineUid)
    {
        if (!TryComp<StrapComponent>(machineUid, out var strap))
            return;

        var hidden = _hiddenPatients.GetValueOrDefault(machineUid);
        if (hidden == null)
        {
            hidden = new HashSet<EntityUid>();
            _hiddenPatients[machineUid] = hidden;
        }

        foreach (var patient in strap.BuckledEntities.ToArray())
            HidePatient(machineUid, patient, hidden);
    }

    private void HidePatient(EntityUid machineUid, EntityUid patient, HashSet<EntityUid>? hidden = null)
    {
        if (!TryComp<SpriteComponent>(patient, out var sprite))
            return;

        if (hidden == null)
        {
            hidden = _hiddenPatients.GetValueOrDefault(machineUid);
            if (hidden == null)
            {
                hidden = new HashSet<EntityUid>();
                _hiddenPatients[machineUid] = hidden;
            }
        }

        _sprite.SetVisible((patient, sprite), false);
        hidden.Add(patient);
    }

    private void UnhidePatient(EntityUid machineUid, EntityUid patient)
    {
        if (!_hiddenPatients.TryGetValue(machineUid, out var hidden) || !hidden.Remove(patient))
            return;

        if (!TryComp<SpriteComponent>(patient, out var sprite))
            return;

        _sprite.SetVisible((patient, sprite), true);
    }

    private void UnhidePatients(EntityUid machineUid)
    {
        if (!_hiddenPatients.Remove(machineUid, out var hidden))
            return;

        foreach (var patient in hidden)
        {
            if (!TryComp<SpriteComponent>(patient, out var sprite))
                continue;

            _sprite.SetVisible((patient, sprite), true);
        }
    }
}

/// <summary>Sprite layers of the autodoc machine (see the prototype).</summary>
public enum AutodocVisualLayers : byte
{
    Base,
    Cover,
}
