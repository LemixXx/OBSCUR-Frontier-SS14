using System.Numerics;
using Content.Server._Crescent.ShipShields.Components;
using Content.Shared._Crescent.ShipShields;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Robust.Shared.Map;

namespace Content.Server._Crescent.ShipShields;

// LuaM: ship shields block ship lasers, so the lasers have to wear the shield down like projectiles do.
public partial class ShipShieldsSystem
{
    [Dependency] private DamageableSystem _damageable = default!;

    private void InitializeHitscan()
    {
        // OBSCUR port: ship lasers use the legacy HitscanPrototype flow in GunSystem.
        // GunSystem calls TryAbsorbHitscan when a hitscan ray hits a shield entity.
    }

    /// <summary>
    /// A shield has no damageable, so the normal hitscan damage does nothing to it.
    /// The damage goes to the emitter instead, the same way a deflected projectile does.
    /// </summary>
    public bool TryAbsorbHitscan(EntityUid hit, EntityCoordinates from, Vector2 direction, DamageSpecifier? damage, out float absorbed)
    {
        absorbed = 0f;

        if (!TryComp<ShipShieldComponent>(hit, out var shield))
            return false;

        var total = damage != null
            ? (float) (damage * _damageable.UniversalHitscanDamageModifier).GetTotal()
            : 0f;
        absorbed = total;

        if (shield.Source is { } source && TryComp<ShipShieldEmitterComponent>(source, out var emitter))
            emitter.Damage += total;

        RaiseHitscanImpact(hit, from, direction, total);
        return true;
    }
}
