using System.Numerics;
using Content.Server._Mono.FireControl;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Construction.Components;
using Content.Shared._LuaM.Turrets;
using Content.Server.Shuttles.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server._LuaM.Turrets;

/// <summary>
///     OBSCUR adaptation (Wave 10): engages hostile grids with the turret's own gun.
///     Reuses the existing FireControl gate (<see cref="FireControlSystem.CanFireWeapons"/>)
///     instead of a console, so no new HTN tasks are involved.
/// </summary>
public sealed partial class GridTurretSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private GunSystem _gun = default!;
    [Dependency] private FireControlSystem _fireControl = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GridTurretComponent, UserAnchoredEvent>(OnAnchored);
        SubscribeLocalEvent<GridTurretComponent, SpawnedAfterInteractEvent>(OnSpawned);
    }

    private void OnAnchored(Entity<GridTurretComponent> ent, ref UserAnchoredEvent args)
    {
        ent.Comp.Ship = Transform(ent).GridUid;
    }

    private void OnSpawned(Entity<GridTurretComponent> ent, ref SpawnedAfterInteractEvent args)
    {
        ent.Comp.Ship = Transform(ent).GridUid;
        ent.Comp.CurrentTarget = null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<GridTurretComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextScan)
                continue;

            comp.NextScan = now + TimeSpan.FromSeconds(comp.ScanInterval);
            UpdateTurret((uid, comp), now);
        }
    }

    private void UpdateTurret(Entity<GridTurretComponent> ent, TimeSpan now)
    {
        var xform = Transform(ent);
        if (!xform.Anchored || xform.GridUid is not { } ownGrid)
            return;

        compShip(ent, ownGrid);

        if (!_fireControl.CanFireWeapons(ownGrid))
            return;

        if (!_gun.TryGetGun(ent, out var gunUid, out var gun))
            return;

        var target = AcquireTarget(ent, ownGrid);
        ent.Comp.CurrentTarget = target;
        if (target == null)
            return;

        var turretPos = _transform.GetWorldPosition(ent);
        var targetPos = _transform.GetWorldPosition(target.Value);
        var toTarget = targetPos - turretPos;
        var distance = toTarget.Length();
        if (distance <= 0.01f || distance > ent.Comp.Range)
            return;

        var lead = Vector2.Zero;
        if (TryComp<PhysicsComponent>(target.Value, out var targetBody)
            && gun.ProjectileSpeed > 0f)
        {
            lead = targetBody.LinearVelocity * (distance / gun.ProjectileSpeed) * ent.Comp.LeadingAccuracy;
        }

        var aimPos = targetPos + lead;

        // Ship guns fire along the entity forward; see SpaceArtillerySystem aim math.
        var desiredAngle = new Angle(MathF.Atan2(aimPos.Y - turretPos.Y, aimPos.X - turretPos.X));
        _transform.SetWorldRotation(ent, desiredAngle + new Angle(MathF.PI / 2f));

        if (now < ent.Comp.NextShot)
            return;

        ent.Comp.NextShot = now + TimeSpan.FromSeconds(ent.Comp.ShotInterval);

        var targetMapId = _transform.GetMapCoordinates(target.Value).MapId;
        var targetCoords = _transform.ToCoordinates(target.Value, new MapCoordinates(aimPos, targetMapId));
        _gun.AttemptShoot(ent, gunUid, gun, targetCoords);
    }

    private void compShip(Entity<GridTurretComponent> ent, EntityUid ownGrid)
    {
        // Keep the owning ship in sync when the turret is moved to another grid.
        ent.Comp.Ship = ownGrid;
    }

    private EntityUid? AcquireTarget(Entity<GridTurretComponent> ent, EntityUid ownGrid)
    {
        var ownMapPos = _transform.GetMapCoordinates(ent);
        EntityUid? best = null;
        var bestDistance = ent.Comp.Range;

        var query = EntityQueryEnumerator<MapGridComponent>();
        while (query.MoveNext(out var gridUid, out _))
        {
            if (gridUid == ownGrid || gridUid == ent.Comp.Ship)
                continue;

            if (!Exists(gridUid))
                continue;

            // Spare our own ship and anything docked to it (either direction).
            if (IsDockedTo(gridUid, ownGrid) || IsDockedTo(ownGrid, gridUid))
                continue;

            if (ent.Comp.Ship is { } ship && IsDockedTo(gridUid, ship))
                continue;

            var gridPos = _transform.GetMapCoordinates(gridUid);
            if (gridPos.MapId != ownMapPos.MapId)
                continue;

            var distance = (gridPos.Position - ownMapPos.Position).Length();
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = gridUid;
            }
        }

        return best;
    }

    private bool IsDockedTo(EntityUid grid, EntityUid other)
    {
        return TryComp<DockingComponent>(grid, out var dock) && dock.DockedWith == other;
    }
}
