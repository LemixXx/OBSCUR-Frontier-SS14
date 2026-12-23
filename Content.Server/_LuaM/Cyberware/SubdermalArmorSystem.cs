// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
using Content.Shared._LuaM.Cyberware;
using Content.Shared.Body.Events;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._LuaM.Cyberware;

/// <summary>
/// Gives the body the protection of its subdermal armor organ and takes it away when the armor is removed.
/// </summary>
public sealed partial class SubdermalArmorSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototype = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SubdermalArmorComponent, OrganAddedToBodyEvent>(OnAddedToBody);
        SubscribeLocalEvent<SubdermalArmorComponent, OrganRemovedFromBodyEvent>(OnRemovedFromBody);
    }

    private void OnAddedToBody(Entity<SubdermalArmorComponent> ent, ref OrganAddedToBodyEvent args)
    {
        // Armor that only gives other effects, like reflection, leaves damage protection alone.
        if (ent.Comp.Modifiers.Count == 0)
            return;

        ent.Comp.AddedProtection = !EnsureComp<DamageProtectionBuffComponent>(args.Body, out var protection);
        ent.Comp.Replaced.Clear();

        foreach (var (key, modifierId) in ent.Comp.Modifiers)
        {
            if (!_prototype.TryIndex(modifierId, out DamageModifierSetPrototype? modifier))
                continue;

            if (protection.Modifiers.TryGetValue(key, out var old))
                ent.Comp.Replaced[key] = old;

            protection.Modifiers[key] = modifier;
        }

        Dirty(args.Body, protection);
    }

    private void OnRemovedFromBody(Entity<SubdermalArmorComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        if (ent.Comp.Modifiers.Count == 0)
            return;

        if (TerminatingOrDeleted(args.OldBody)
            || !TryComp<DamageProtectionBuffComponent>(args.OldBody, out var protection))
        {
            ent.Comp.Replaced.Clear();
            return;
        }

        foreach (var (key, modifierId) in ent.Comp.Modifiers)
        {
            // Something else took the key over since, leave it be.
            if (!protection.Modifiers.TryGetValue(key, out var current) || current.ID != modifierId.Id)
                continue;

            if (ent.Comp.Replaced.TryGetValue(key, out var old))
                protection.Modifiers[key] = old;
            else
                protection.Modifiers.Remove(key);
        }

        ent.Comp.Replaced.Clear();

        if (ent.Comp.AddedProtection && protection.Modifiers.Count == 0)
            RemComp<DamageProtectionBuffComponent>(args.OldBody);
        else
            Dirty(args.OldBody, protection);
    }
}
