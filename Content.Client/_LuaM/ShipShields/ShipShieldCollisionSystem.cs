using Content.Shared._Crescent.ShipShields;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Events;

namespace Content.Client._LuaM.ShipShields;

/// <summary>
/// Mirrors the server rule that a ship shield only collides with projectiles.
/// </summary>
public sealed partial class ShipShieldCollisionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ShipShieldComponent, PreventCollideEvent>(OnPreventCollide);
    }

    // The server cancels shield collisions with everything except ship weapon projectiles; without this
    // the client stops predicted thrown items at the shield and they snap back to where they landed on the server.
    private void OnPreventCollide(Entity<ShipShieldComponent> ent, ref PreventCollideEvent args)
    {
        if (!HasComp<ProjectileComponent>(args.OtherEntity))
            args.Cancelled = true;
    }
}
