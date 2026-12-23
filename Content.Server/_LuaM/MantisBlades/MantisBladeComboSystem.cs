// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Adaptation for Frontier: the combo dash action is dropped (no DashActionEvent here);
// only the reflection bonus while enough blades are held remains.
using Content.Shared._LuaM.MantisBlades;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Reflect;

namespace Content.Server._LuaM.MantisBlades;

/// <summary>
/// Enables reflection while the user holds enough mantis blades at once.
/// </summary>
public sealed partial class MantisBladeComboSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MantisBladeComboComponent, GotEquippedHandEvent>(OnEquipped);
        SubscribeLocalEvent<MantisBladeComboComponent, GotUnequippedHandEvent>(OnUnequipped);
    }

    private void OnEquipped(Entity<MantisBladeComboComponent> ent, ref GotEquippedHandEvent args)
    {
        Refresh(args.User);
    }

    private void OnUnequipped(Entity<MantisBladeComboComponent> ent, ref GotUnequippedHandEvent args)
    {
        SetReflect(ent, false);
        Refresh(args.User, args.Unequipped);
    }

    private void Refresh(EntityUid user, EntityUid? removed = null)
    {
        if (TerminatingOrDeleted(user))
            return;

        var blades = new List<Entity<MantisBladeComboComponent>>();
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (held != removed && TryComp<MantisBladeComboComponent>(held, out var combo))
                blades.Add((held, combo));
        }

        var active = blades.Count > 0 && blades.Count >= blades[0].Comp.RequiredBlades;
        foreach (var blade in blades)
        {
            SetReflect(blade, active);
        }
    }

    private void SetReflect(Entity<MantisBladeComboComponent> blade, bool active)
    {
        if (!TryComp<ReflectComponent>(blade, out var reflect))
            return;

        var prob = active ? blade.Comp.ReflectProb : 0f;
        if (reflect.ReflectProb.Equals(prob))
            return;

        reflect.ReflectProb = prob;
        Dirty(blade, reflect);
    }
}
