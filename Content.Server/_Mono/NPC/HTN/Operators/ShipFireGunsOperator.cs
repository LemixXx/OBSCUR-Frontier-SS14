using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Construction.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._Mono.NPC.HTN.Operators;

/// <summary>
///     OBSCUR adaptation (Wave 10) of the Monolith-DS operator: aims and fires every
///     gun anchored on the owner's grid at the target key. The donor hands targeting
///     off to a ShipTargetingSystem that this fork does not have; aiming here rotates
///     each gun entity to the lead-predicted point and shoots through GunSystem
///     (fire rate, ammo and power are enforced by the gun itself).
/// </summary>
public sealed partial class ShipFireGunsOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private PowerReceiverSystem _power = default!;
    private GunSystem _gun = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _power = sysManager.GetEntitySystem<PowerReceiverSystem>();
        _gun = sysManager.GetEntitySystem<GunSystem>();
    }

    [DataField]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.TaskFinished;

    [DataField]
    public bool RemoveKeyOnFinish = true;

    [DataField]
    public string TargetKey = "ShipTargetCoordinates";

    [DataField]
    public float LeadingAccuracy = 1f;

    [DataField]
    public bool RequireAnchored = true;

    [DataField]
    public bool RequirePowered = true;

    private EntityCoordinates? _wasTarget;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var targetCoordinates, _entManager))
        {
            return (false, null);
        }

        return (true, new Dictionary<string, object>()
        {
            {NPCBlackboard.OwnerCoordinates, targetCoordinates}
        });
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        // Need to remove the planning value for execution.
        blackboard.Remove<EntityCoordinates>(NPCBlackboard.OwnerCoordinates);
        _wasTarget = null;
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        // OBSCUR: GetValue throws when the owner key is missing; fail the task instead.
        if (!blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var owner, _entManager))
            return HTNOperatorStatus.Failed;

        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, _entManager)
            || !_entManager.TryGetComponent<TransformComponent>(owner, out var xform)
            || RequireAnchored
                && _entManager.TryGetComponent<AnchorableComponent>(owner, out var anchorable) && !xform.Anchored
            || RequirePowered
                && _entManager.TryGetComponent<ApcPowerReceiverComponent>(owner, out var receiver) && !_power.IsPowered(owner, receiver))
            return HTNOperatorStatus.Failed;

        // Hack to re-aim when the target swaps (mirrors the donor operator).
        if (_wasTarget != null && _wasTarget != target)
        {
            _wasTarget = null;
            return HTNOperatorStatus.Finished;
        }

        _wasTarget = target;

        if (!target.IsValid(_entManager))
            return HTNOperatorStatus.Finished;

        var gridUid = xform.GridUid ?? owner;
        var transform = _entManager.System<SharedTransformSystem>();

        var gunQuery = _entManager.EntityQueryEnumerator<GunComponent, TransformComponent>();
        while (gunQuery.MoveNext(out var gunUid, out var gun, out var gunXform))
        {
            if (gunXform.GridUid != gridUid || !_gun.TryGetGun(gunUid, out var actualGunUid, out var actualGun))
                continue;

            var gunPos = transform.GetWorldPosition(gunUid);
            // OBSCUR drones fix: aim at the clicked point (target.Position),
            // not at GetWorldPosition(target.EntityId) which discards it.
            var targetPos = transform.ToMapCoordinates(target).Position;

            var lead = System.Numerics.Vector2.Zero;
            if (actualGun.ProjectileSpeed > 0f
                && _entManager.TryGetComponent<PhysicsComponent>(target.EntityId, out var targetBody))
            {
                var distance = (targetPos - gunPos).Length();
                lead = targetBody.LinearVelocity * (distance / actualGun.ProjectileSpeed) * LeadingAccuracy;
            }

            var aimPos = targetPos + lead;
            var desired = new Angle(MathF.Atan2(aimPos.Y - gunPos.Y, aimPos.X - gunPos.X));
            transform.SetWorldRotation(gunUid, desired + new Angle(MathF.PI / 2f));

            var targetCoords = target.EntityId != EntityUid.Invalid && _entManager.EntityExists(target.EntityId)
                ? transform.ToCoordinates(target.EntityId, new MapCoordinates(aimPos, transform.GetMapCoordinates(target.EntityId).MapId))
                : target;

            _gun.AttemptShoot(gunUid, actualGunUid, actualGun, targetCoords);
        }

        if (ShutdownState == HTNPlanState.PlanFinished)
            return HTNOperatorStatus.Finished;

        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        Cleanup(blackboard);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        Cleanup(blackboard);
    }

    private void Cleanup(NPCBlackboard blackboard)
    {
        if (RemoveKeyOnFinish)
            blackboard.Remove<EntityCoordinates>(TargetKey);
    }
}
