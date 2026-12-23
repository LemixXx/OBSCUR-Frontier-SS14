using System.Numerics;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Construction.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components; // OBSCUR drones: MapGridComponent check for the target grid
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Content.Server.Shuttles.Components; // OBSCUR autopilot
using Content.Server.Shuttles.Systems; // OBSCUR autopilot
using Robust.Shared.Maths; // OBSCUR autopilot: Angle
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._Mono.NPC.HTN.Operators;

/// <summary>
///     OBSCUR adaptation (Wave 10) of the Monolith-DS operator: steers the owner's
///     grid toward the target key by directly driving its physics body.
///     The donor hands steering off to a ShipSteeringSystem that this fork does not
///     have; movement here is intentionally minimal (approach, face, brake in range).
/// </summary>
public sealed partial class ShipMoveToOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private PowerReceiverSystem _power = default!;
    private SharedPhysicsSystem _physics = default!;
    private AutopilotSystem _autopilot = default!; // OBSCUR autopilot

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _power = sysManager.GetEntitySystem<PowerReceiverSystem>();
        _physics = sysManager.GetEntitySystem<SharedPhysicsSystem>();
        _autopilot = sysManager.GetEntitySystem<AutopilotSystem>(); // OBSCUR autopilot
    }

    [DataField]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.TaskFinished;

    [DataField]
    public bool RemoveKeyOnFinish = true;

    [DataField]
    public string TargetKey = "ShipTargetCoordinates";

    [DataField]
    public string AngleKey = "ShipTargetAngle";

    [DataField]
    public bool AlwaysFaceTarget = false;

    [DataField]
    public float BrakeThreshold = 0.3f;

    [DataField]
    public bool AvoidCollisions = true;

    [DataField]
    public bool AvoidProjectiles = false;

    [DataField]
    public int EvasionSectorCount = 24;

    [DataField]
    public int EvasionSectorDepth = 2;

    [DataField]
    public bool FinishOnCollide = true;

    [DataField]
    public float? InRangeMaxSpeed = 0.1f;

    [DataField]
    public bool LeadingEnabled = true;

    [DataField]
    public float? MaxRotateRate = null;

    [DataField]
    public float OrbitOffset = 30f;

    [DataField]
    public float Range = 5f;

    [DataField]
    public float? RangeTolerance = null;

    [DataField]
    public bool RequireAnchored = true;

    [DataField]
    public bool AnchorInRange;

    [DataField]
    public float? RotationTolerance;

    [DataField]
    public bool AvoidNebulae = true;

    [DataField]
    public bool StopAtNebulae;

    [DataField]
    public bool RequirePowered = true;

    [DataField]
    public bool RequireSolo = false;

    [DataField]
    public float TargetRotation = 0f;

    /// <summary>
    ///     OBSCUR adaptation: cruise speed of the autopilot steering, m/s.
    ///     Prototype values for drones set this to ~25.
    /// </summary>
    [DataField]
    public float MaxSpeed = 8f;

    /// <summary>OBSCUR autopilot: obstacle scan range, m.</summary>
    [DataField]
    public float SensorRange = 40f;

    /// <summary>OBSCUR autopilot: clearance kept around obstacle grids, m.</summary>
    [DataField]
    public float AvoidMargin = 5f;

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
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        // OBSCUR: GetValue throws when the owner key is missing; fail the task instead.
        if (!blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var owner, _entManager))
            return HTNOperatorStatus.Failed;

        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, _entManager)
            || !_entManager.TryGetComponent<TransformComponent>(owner, out var xform))
            return HTNOperatorStatus.Failed;

        if (RequireAnchored
            && _entManager.HasComponent<AnchorableComponent>(owner)
            && !xform.Anchored)
            return HTNOperatorStatus.Failed;

        if (RequirePowered
            && _entManager.TryGetComponent<ApcPowerReceiverComponent>(owner, out var receiver)
            && !_power.IsPowered(owner, receiver))
            return HTNOperatorStatus.Failed;

        var gridUid = xform.GridUid ?? owner;
        if (!_entManager.TryGetComponent<PhysicsComponent>(gridUid, out var body)
            || !_entManager.TryGetComponent<TransformComponent>(gridUid, out var gridXform))
            return HTNOperatorStatus.Failed;

        var transform = _entManager.System<SharedTransformSystem>();
        var ownPos = transform.GetWorldPosition(gridUid);
        // OBSCUR drones fix: always use the clicked point in map space.
        // The previous code overwrote this with GetWorldPosition(target.EntityId),
        // which discards target.Position — for move orders (coords on the map
        // entity) that sent drones to the map origin (0,0), and for attack
        // orders it targeted the grid origin instead of the clicked point.
        var targetPos = transform.ToMapCoordinates(target).Position;

        var delta = targetPos - ownPos;
        var distance = delta.Length();
        var speed = body.LinearVelocity.Length();
        var maxInRangeSpeed = InRangeMaxSpeed ?? 0.1f;
        var finishRadius = RangeTolerance is { } tol ? MathF.Max(0f, Range - tol) : Range;

        if (distance <= finishRadius && (speed <= maxInRangeSpeed || distance <= Range * 0.5f))
        {
            StopGrid(gridUid, body);
            Cleanup(blackboard);
            return HTNOperatorStatus.Finished;
        }

        if (ShutdownState == HTNPlanState.PlanFinished && distance > Range)
        {
            // Donor semantics: with PlanFinished the move task hands off to a steering
            // component; here the task itself keeps steering until in range.
        }

        // OBSCUR autopilot: hand steering (braking profile + obstacle
        // avoidance) to AutopilotSystem instead of setting velocity directly.
        // Finish semantics above (Range/RangeTolerance/InRangeMaxSpeed) are
        // unchanged; the autopilot brakes toward the finish ring.
        var comp = _entManager.EnsureComponent<AutopilotComponent>(gridUid);
        EntityUid? targetGrid = null;
        // Only a real grid counts as a target grid for the autopilot; move
        // orders carry coords on the map entity, whose GridUid is null and
        // which must not be passed as the target grid.
        if (target.EntityId != EntityUid.Invalid && _entManager.EntityExists(target.EntityId)
            && _entManager.HasComponent<MapGridComponent>(target.EntityId)
            && _entManager.TryGetComponent<TransformComponent>(target.EntityId, out var targetXform))
        {
            targetGrid = targetXform.GridUid ?? target.EntityId;
            if (targetGrid == gridUid)
                targetGrid = null; // never target own grid (would count as arrived)
        }

        Angle? desiredHeading = AlwaysFaceTarget && distance > 0.01f
            ? new Angle(MathF.Atan2(delta.Y, delta.X))
            : null;

        _autopilot.SetFlightPlan(
            gridUid, comp,
            targetPos, targetGrid,
            maxSpeed: MaxSpeed,
            arriveMargin: finishRadius,
            sensorRange: SensorRange,
            avoidMargin: AvoidMargin,
            brakeAccel: 6f,
            directAccel: 14f,
            desiredHeading: desiredHeading,
            maxAngularSpeed: MaxRotateRate ?? 1.5f);

        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        StopOwner(blackboard);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        StopOwner(blackboard);
    }

    private void StopOwner(NPCBlackboard blackboard)
    {
        if (blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var owner, _entManager)
            && _entManager.TryGetComponent<TransformComponent>(owner, out var xform))
        {
            var gridUid = xform.GridUid ?? owner;
            // OBSCUR autopilot: stop steering before zeroing velocity so the
            // autopilot does not immediately re-accelerate the drone.
            if (_entManager.TryGetComponent<AutopilotComponent>(gridUid, out var comp))
                _autopilot.Disengage(gridUid, comp, Content.Shared.Shuttles.BUIStates.AutopilotStatus.Idle);
            if (_entManager.TryGetComponent<PhysicsComponent>(gridUid, out var body))
                StopGrid(gridUid, body);
        }

        Cleanup(blackboard);
    }

    private void Cleanup(NPCBlackboard blackboard)
    {
        if (RemoveKeyOnFinish)
        {
            blackboard.Remove<EntityCoordinates>(TargetKey);
            blackboard.Remove<Angle>(AngleKey);
        }
    }

    private void StopGrid(EntityUid gridUid, PhysicsComponent body)
    {
        _physics.SetLinearVelocity(gridUid, Vector2.Zero, body: body);
        _physics.SetAngularVelocity(gridUid, 0f, body: body);
    }
}
