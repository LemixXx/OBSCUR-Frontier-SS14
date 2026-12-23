using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._Mono.PersonalShield;

namespace Content.Server._Mono.PersonalShield;

/// <summary>
/// Frontier adaptation: drains the suit battery for running personal shields.
/// The shared system cannot reach our server-only BatterySystem, so the shared
/// code raises <see cref="PersonalShieldPowerDrawEvent"/> and this system
/// answers it. Entities without a battery keep running, matching donor behaviour.
/// </summary>
public sealed partial class PersonalShieldServerSystem : EntitySystem
{
    [Dependency] private BatterySystem _battery = default!;

    private EntityQuery<BatteryComponent> _batteryQuery;

    public override void Initialize()
    {
        base.Initialize();
        _batteryQuery = GetEntityQuery<BatteryComponent>();
        SubscribeLocalEvent<PersonalShieldComponent, PersonalShieldPowerDrawEvent>(OnPowerDraw);
    }

    private void OnPowerDraw(Entity<PersonalShieldComponent> ent, ref PersonalShieldPowerDrawEvent args)
    {
        if (args.PowerDraw <= 0f || !_batteryQuery.HasComp(ent.Owner))
            return;

        args.Powered = _battery.TryUseCharge(ent.Owner, args.PowerDraw * args.FrameTime);
    }
}
