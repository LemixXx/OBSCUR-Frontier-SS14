// Frontier adaptation: GetMeleeDamageEvent is raised on the weapon entity (not the body),
// so both cyberware melee bonuses are handled by this single subscription on MeleeWeaponComponent.
// Two systems can not subscribe to the same component+event pair. AGPL-3.0 - see LEGAL.md (_LuaM).
using Content.Shared._LuaM.Cyberware;
using Content.Shared._LuaM.Weapons;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Server._LuaM.Cyberware;

/// <summary>
/// Applies the active melee damage bonuses of cyberware on the attacker: Berserk Heart and
/// the first hit of Optical Camo.
/// </summary>
public sealed partial class CyberwareMeleeDamageSystem : EntitySystem
{
    [Dependency] private MeleeDamageMultiplierSystem _multiplier = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MeleeWeaponComponent, GetMeleeDamageEvent>(OnGetMeleeDamage);
    }

    private void OnGetMeleeDamage(EntityUid uid, MeleeWeaponComponent component, ref GetMeleeDamageEvent args)
    {
        if (TryComp<BerserkHeartComponent>(args.User, out var heart) && heart.Active)
            _multiplier.Multiply(ref args, heart.MeleeDamageMultiplier);

        if (TryComp<OpticalCamoComponent>(args.User, out var camo) && camo.Active)
            _multiplier.Multiply(ref args, camo.FirstHitMultiplier);
    }
}
