// Compact Kerenzikov implementation adapted for Frontier - see KerenzikovComponent.cs.
using Content.Shared.Movement.Systems;

namespace Content.Shared._LuaM.Cyberware;

/// <summary>
/// Movement speed boost of an active Kerenzikov. Shared so the client predicts the movement.
/// </summary>
public sealed partial class KerenzikovSpeedSystem : EntitySystem
{
    [Dependency] private MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KerenzikovComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
        SubscribeLocalEvent<KerenzikovComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnRefresh(Entity<KerenzikovComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Active && ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ModifySpeed(ent.Comp.MovementSpeedModifier, ent.Comp.MovementSpeedModifier);
    }

    private void OnState(Entity<KerenzikovComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _movement.RefreshMovementSpeedModifiers(ent);
    }
}
