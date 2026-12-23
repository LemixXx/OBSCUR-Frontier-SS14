using System.Numerics;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Movement.Systems; // ShuttleButtons
using Content.Shared.Shuttles.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// Server autopilot for piloted shuttles and pilot-less drone grids.
/// Piloted grids get virtual pilot input for MoverController (thruster
/// visuals and velocity caps stay in one place); pilot-less grids are
/// driven directly with an acceleration limit. Obstacle avoidance is a
/// throttled local scan, never replicated to clients.
/// </summary>
public sealed partial class AutopilotSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ShuttleConsoleSystem _shuttleConsole = default!;

    private const float ScanInterval = 0.2f; // 5 Hz obstacle scan per grid
    private const float DebrisScanInterval = 0.5f; // free-flying debris spawns/moves along the path: rescan ~0.5 s
    private const float UiRefreshInterval = 0.25f;
    // Wave K: generous no-progress window. Detours around stations/debris,
    // long turns and slow spins legitimately fail to close distance for well
    // over 10 s; the timer is additionally reset by travelled path, turns
    // and active avoidance manoeuvres (see Process).
    private const float NoProgressTimeout = 20f;
    private const int MaxObstacles = 16;
    private const float HeadingDeadband = 0.3f; // rad: auto-heading ignores smaller desired-direction changes
    private const float MaxSensorRange = 150f; // hard cap for the velocity-based lookahead
    private const float HardImpactSpeed = 6f;
    private const float DirectAngularAccel = 4f; // rad/s^2 rate limit for pilot-less anti-spin/steering
    // Wave K watchdogs:
    private const float ManualInputGrace = 0.75f; // s after engage: residual held buttons are ignored
    private const float ManualInputSustain = 0.35f; // s of continuous input required to hand over
    private const float ThrustLossTimeout = 2.5f; // s of wanting thrust with no enabled thrusters
    private const float ImpactSlowdownSeconds = 1f; // post-impact brake + forced rescan window
    private const float ImpactApproachSpeed = 1.5f; // m/s along the contact normal counts as an impact
    private const int MaxImpactsInWindow = 3; // clustered impacts within the window => fail "impact"
    private const float ImpactWindowSeconds = 10f;

    private List<Entity<MapGridComponent>> _scanResults = new();
    private readonly HashSet<Entity<DockingComponent>> _dockChildren = new();
    private readonly HashSet<EntityUid> _ignoreGrids = new();
    private readonly HashSet<EntityUid> _debris = new();
    private readonly List<(float Dist, AutopilotObstacle Obs)> _nearby = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DockEvent>(OnDockChanged);
        SubscribeLocalEvent<UndockEvent>(OnDockChanged);
        // Wave K: impacts must stop the autopilot from accelerating/thrusting
        // through whatever it just hit (it then rescans and brakes).
        SubscribeLocalEvent<AutopilotComponent, StartCollideEvent>(OnAutopilotCollide);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<AutopilotComponent>();
        while (query.MoveNext(out var gridUid, out var comp))
        {
            Process(gridUid, comp, frameTime);
        }
    }

    // --- public API (console partial + drone HTN operator) ---

    /// <summary>
    /// Sets/refreshes the flight plan. Resets progress tracking only when
    /// the target actually changed, so per-tick callers (drones) are cheap.
    /// </summary>
    public void SetFlightPlan(
        EntityUid gridUid,
        AutopilotComponent comp,
        Vector2 targetPosition,
        EntityUid? targetGrid,
        float maxSpeed,
        float arriveMargin,
        float sensorRange,
        float avoidMargin,
        float brakeAccel,
        float directAccel,
        Angle? desiredHeading,
        float maxAngularSpeed,
        EntityUid? targetEntity = null)
    {
        var targetChanged = !comp.HasTarget
            || comp.TargetGrid != targetGrid
            || comp.TargetEntity != targetEntity
            || (targetGrid == null && targetEntity == null && (comp.TargetPosition - targetPosition).LengthSquared() > 1f);

        comp.HasTarget = true;
        comp.TargetPosition = targetPosition;
        comp.TargetGrid = targetGrid;
        comp.TargetEntity = targetEntity;
        comp.MaxSpeed = maxSpeed;
        comp.ArriveMargin = arriveMargin;
        comp.SensorRange = sensorRange;
        comp.AvoidMargin = avoidMargin;
        comp.BrakeAccel = brakeAccel;
        comp.DirectAccel = directAccel;
        comp.DesiredHeading = desiredHeading;
        comp.MaxAngularSpeed = maxAngularSpeed;

        if (targetChanged || comp.Status != AutopilotStatus.Active)
        {
            comp.Status = AutopilotStatus.Active;
            comp.StopComplete = false;
            comp.BestDistance = float.MaxValue;
            comp.LastProgressTime = _timing.CurTime;
            comp.EngageTime = _timing.CurTime;
            comp.ScanTimer = 0f;
            comp.DebrisTimer = 0f;
            comp.AvoidSide = 0;
            comp.AvoidSideTimer = 0f;
            comp.AutoHeading = null;
            comp.ThreatLevel = 0f;
            comp.DesiredAngularVelocity = 0f;
            comp.LastVirtualRotation = 0f;
            // Wave K bookkeeping resets: fresh engage must not inherit stale
            // manual-input/thrust-loss/impact/progress state from a previous run.
            comp.ManualInputSince = null;
            comp.ThrustLossTime = 0f;
            comp.PathAccumulator = 0f;
            comp.TurnAccumulator = 0f;
            comp.HasLastPosition = false;
            comp.LastWorldRotation = null;
            comp.LastSpeed = 0f;
            comp.MinClearance = float.MaxValue;
            comp.ImpactCount = 0;
            comp.ImpactWindowCount = 0;
            comp.ImpactWindowStart = TimeSpan.Zero;
            comp.ImpactSlowdownUntil = TimeSpan.Zero;
            comp.LastLoggedAvoidSide = 0;
            Log.Info($"Autopilot engage grid={ToPrettyString(gridUid)} targetPos={targetPosition} targetGrid={targetGrid} targetEntity={targetEntity} maxSpeed={maxSpeed} sensor={sensorRange} margin={avoidMargin}");
        }

        comp.Active = true;
        comp.FailReason = null;
    }

    public void Disengage(EntityUid gridUid, AutopilotComponent comp, AutopilotStatus status)
    {
        comp.Active = false;
        comp.Status = status;
        comp.StopAfterFail = false;
        comp.VirtualActive = false;
        comp.VirtualStrafe = Vector2.Zero;
        comp.VirtualRotation = 0f;
        comp.VirtualBrake = 0f;
        comp.AutoHeading = null;
        comp.AvoidSideTimer = 0f;
        comp.ThreatLevel = 0f;
        comp.DesiredAngularVelocity = 0f;
        comp.LastVirtualRotation = 0f;
        comp.ManualInputSince = null;
        comp.ThrustLossTime = 0f;
        // Wave K: an explicit Stop (Idle) must not leave a stale target behind
        // for the next Engage to silently reuse. Failed/Arrived keep the
        // target until the stop-out phase completes (Process clears it then),
        // because braking-to-stop still reads HasTarget/TargetPosition.
        if (status == AutopilotStatus.Idle)
            ClearTarget(comp);
        RefreshConsoles(gridUid);
    }

    /// <summary>Drops the stored flight-plan target (has-target flag + grid/entity).</summary>
    public static void ClearTarget(AutopilotComponent comp)
    {
        comp.HasTarget = false;
        comp.TargetGrid = null;
        comp.TargetEntity = null;
        comp.DistanceToTarget = 0f;
    }

    /// <summary>Validation shared by the pilot console engagement path.</summary>
    public bool CanEngage(EntityUid gridUid)
    {
        return CanEngage(gridUid, out _);
    }

    /// <summary>
    /// Validation shared by the pilot console engagement path. On failure
    /// <paramref name="reason"/> is a stable machine-readable suffix
    /// ("no-shuttle", "shuttle-disabled", "ftl-or-prevented", "docked",
    /// "thrust-loss") usable for localized denial popups
    /// (`shuttle-hud-autopilot-denied-{reason}`); callers must not fail
    /// silently. Wave K adds the enabled-thruster check: a ship whose
    /// thrusters are all disabled (unpowered/deconstructed) cannot move on
    /// virtual pilot input, so engaging would look like "enabled but does
    /// not fly" — deny up front with the thrust-loss reason instead.
    /// </summary>
    public bool CanEngage(EntityUid gridUid, out string reason)
    {
        reason = string.Empty;
        if (!TryComp<ShuttleComponent>(gridUid, out var shuttle))
        {
            reason = "no-shuttle";
            return false;
        }

        if (!shuttle.Enabled)
        {
            reason = "shuttle-disabled";
            return false;
        }

        if (HasComp<FTLComponent>(gridUid) || HasComp<PreventPilotComponent>(gridUid))
        {
            reason = "ftl-or-prevented";
            return false;
        }

        if (IsGridDocked(gridUid))
        {
            reason = "docked";
            return false;
        }

        if (!HasEnabledThrust(shuttle))
        {
            reason = "thrust-loss";
            return false;
        }

        return true;
    }

    private static bool HasEnabledThrust(ShuttleComponent shuttle)
    {
        for (var i = 0; i < shuttle.LinearThrust.Length; i++)
        {
            if (shuttle.LinearThrust[i] > 0f)
                return true;
        }

        return false;
    }

    public bool IsGridDocked(EntityUid gridUid)
    {
        _dockChildren.Clear();
        _lookup.GetChildEntities(gridUid, _dockChildren);
        foreach (var dock in _dockChildren)
        {
            if (dock.Comp.DockedWith != null)
                return true;
        }
        return false;
    }

    // --- per-grid processing ---

    private void Process(EntityUid gridUid, AutopilotComponent comp, float frameTime)
    {
        // Idle components cost nothing. A failed autopilot first runs a
        // short stop-out phase (brake + anti-spin to a standstill, see
        // Fail) instead of instantly dropping virtual input mid-spin.
        if (comp.Status == AutopilotStatus.Idle)
        {
            comp.VirtualActive = false;
            return;
        }

        var stoppingAfterFail = comp.Status == AutopilotStatus.Failed && comp.StopAfterFail;
        if (comp.Status == AutopilotStatus.Failed && !stoppingAfterFail)
        {
            comp.VirtualActive = false;
            // Non-stoppable failures (manual takeover etc.) drop the target so
            // the next engage cannot resurrect it.
            ClearTarget(comp);
            return;
        }

        var brakingToStop = comp.Status == AutopilotStatus.Arrived || stoppingAfterFail;
        if (!comp.Active && !brakingToStop)
        {
            comp.VirtualActive = false;
            return;
        }

        if (brakingToStop && comp.StopComplete)
        {
            comp.VirtualActive = false;
            return;
        }

        if (!comp.HasTarget || !TryComp<PhysicsComponent>(gridUid, out var body)
            || !TryComp<TransformComponent>(gridUid, out var xform)
            || !TryComp<MapGridComponent>(gridUid, out var gridComp))
        {
            Fail(gridUid, comp, "lost-body");
            return;
        }

        if (HasComp<FTLComponent>(gridUid) || HasComp<PreventPilotComponent>(gridUid))
        {
            if (stoppingAfterFail)
            {
                // Cannot act while in FTL/prevented: end the stop-out quietly.
                comp.StopAfterFail = false;
                comp.VirtualActive = false;
                return;
            }

            Fail(gridUid, comp, "ftl-or-prevented");
            return;
        }

        if (TryComp<ShuttleComponent>(gridUid, out var shuttle) && !shuttle.Enabled)
        {
            if (stoppingAfterFail)
            {
                comp.StopAfterFail = false;
                comp.VirtualActive = false;
                return;
            }

            Fail(gridUid, comp, "shuttle-disabled");
            return;
        }

        // Manual pilot input hands over control — with a grace period right
        // after engage (residual held buttons from the moment of clicking
        // Engage must not instantly kill the autopilot) and a sustain filter
        // (a single stray tick / a second pilot tapping a button must not).
        comp.Piloted = HasPilotOnGrid(gridUid, out var manualInput);
        comp.HasThrust = TryComp<ShuttleComponent>(gridUid, out var thrustShuttle)
            && HasEnabledThrust(thrustShuttle);
        if (manualInput)
        {
            if (comp.ManualInputSince == null)
                comp.ManualInputSince = _timing.CurTime;

            var sinceEngage = (_timing.CurTime - comp.EngageTime).TotalSeconds;
            var sustained = (_timing.CurTime - comp.ManualInputSince.Value).TotalSeconds;
            if (!brakingToStop
                && sinceEngage > ManualInputGrace
                && sustained > ManualInputSustain)
            {
                Fail(gridUid, comp, "manual-input");
                return;
            }
        }
        else
        {
            comp.ManualInputSince = null;
        }

        // Resolve target (moving grid targets are tracked live). While
        // braking to a stop the target is irrelevant: never let a lost
        // target abort the stop-out phase.
        // Wave K geometry: every own-ship reference point below is the CENTER
        // of the own world AABB, not the grid origin. The origin can be far
        // from the AABB center (offset LocalCenter), which previously made
        // the covering circle miss nose/tail entirely.
        var ownAabbPre = _transform.GetWorldMatrix(gridUid).TransformBox(gridComp.LocalAABB);
        var ownPos = ownAabbPre.Center;
        Vector2 targetPos;
        Box2? targetAabb = null;
        Vector2 toTargetDirHint = Vector2.Zero;
        if (brakingToStop)
        {
            targetPos = comp.TargetPosition;
        }
        else if (comp.TargetEntity is { } targetEntity && Exists(targetEntity))
        {
            // Entity target (e.g. a beacon entity on a station grid): track
            // the ENTITY live and arrive at the entity box — not at the
            // expanded AABB of its whole parent grid, which used to stop the
            // ship at the station's edge, far from the actual target.
            var entityXform = Transform(targetEntity);
            if (entityXform.MapID != xform.MapID)
            {
                Fail(gridUid, comp, "target-wrong-map");
                return;
            }

            targetPos = _transform.GetWorldPosition(targetEntity);
            comp.TargetPosition = targetPos;
            if (comp.TargetGrid == null || comp.TargetGrid.Value != targetEntity)
            {
                targetAabb = GetDebrisAabb(targetEntity, targetPos);
            }
            else
            {
                // Entity IS the target grid itself: keep whole-grid arrival.
                if (TryComp<MapGridComponent>(targetEntity, out var entityGridComp))
                    targetAabb = _transform.GetWorldMatrix(targetEntity).TransformBox(entityGridComp.LocalAABB);
            }
        }
        else if (comp.TargetEntity is { } lostEntity && !Exists(lostEntity))
        {
            Fail(gridUid, comp, "target-lost");
            return;
        }
        else if (comp.TargetGrid is { } targetGrid)
        {
            if (!Exists(targetGrid))
            {
                Fail(gridUid, comp, "target-lost");
                return;
            }

            if (!TryComp<MapGridComponent>(targetGrid, out var targetGridComp))
            {
                Fail(gridUid, comp, "target-lost");
                return;
            }

            if (Transform(targetGrid).MapID != xform.MapID)
            {
                Fail(gridUid, comp, "target-wrong-map");
                return;
            }

            targetPos = _transform.GetWorldPosition(targetGrid);
            comp.TargetPosition = targetPos;
            targetAabb = _transform.GetWorldMatrix(targetGrid).TransformBox(targetGridComp.LocalAABB);
        }
        else
        {
            if (xform.MapID == MapId.Nullspace)
            {
                Fail(gridUid, comp, "no-map");
                return;
            }

            targetPos = comp.TargetPosition;
        }

        if (!float.IsFinite(targetPos.X) || !float.IsFinite(targetPos.Y))
        {
            Fail(gridUid, comp, "target-invalid");
            return;
        }

        var ownAabb = ownAabbPre;

        // Directional caps (Wave K): cruise cap along the direction actually
        // flown toward the target, and a braking estimate for the thrust
        // available AGAINST that travel direction (not an average over axes).
        var toTargetVec = targetPos - ownPos;
        if (toTargetVec.LengthSquared() > 0.01f)
            toTargetDirHint = toTargetVec.Normalized();
        var travelDirHint = body.LinearVelocity.LengthSquared() > 1f
            ? body.LinearVelocity.Normalized()
            : toTargetDirHint;

        var maxSpeed = comp.MaxSpeed > 0f
            ? comp.MaxSpeed
            : GetShuttleSpeedCap(gridUid, body, toTargetDirHint);
        var brakeAccel = comp.BrakeAccel > 0f
            ? comp.BrakeAccel
            : EstimateBrakeAccel(gridUid, body, travelDirHint);

        // Effective sensor range: at cruise speed the stopping distance can
        // exceed the configured sensor range, and obstacles scanned "in
        // time" must include everything we could still hit while braking.
        // Scans, steering and cutoffs all use this larger radius (capped).
        var ownRadius = ownAabb.Size.Length() * 0.5f;
        var stoppingDist = brakeAccel > 0.1f && maxSpeed > 0f
            ? maxSpeed * maxSpeed / (2f * brakeAccel)
            : 0f;
        var effectiveSensor = MathF.Min(
            MathF.Max(comp.SensorRange, stoppingDist + comp.AvoidMargin + ownRadius + 8f),
            MaxSensorRange);

        // Throttled obstacle scan (5 Hz); steering reuses the cached list.
        comp.ScanTimer -= frameTime;
        if (comp.ScanTimer <= 0f)
        {
            comp.ScanTimer = ScanInterval;
            ScanObstacles(gridUid, comp, ownPos, ownAabb, xform.MapID, effectiveSensor);
        }

        // Free-flying debris moves/spawns along the path: rescan on a ~0.5 s
        // cadence and merge into the same obstacle list as the grids.
        if (!brakingToStop)
        {
            comp.DebrisTimer -= frameTime;
            if (comp.DebrisTimer <= 0f)
            {
                comp.DebrisTimer = DebrisScanInterval;
                ScanDebris(gridUid, comp, ownPos, ownAabb, xform.MapID, effectiveSensor, body.LinearVelocity.Length());
                RebuildMergedObstacles(comp, ownAabb);
            }
        }

        // Wave K: extrapolate the cached obstacle snapshot to "now" before
        // steering. Scans run at 5 Hz / 0.5 Hz; at high closing speeds a
        // 0.2 s old snapshot is metres stale. The merged list itself stays
        // untouched (fresh snapshots replace it), this scratch list is rebuilt
        // every tick from the snapshot time.
        BuildExtrapolatedObstacles(comp);

        // Wave K: sudden speed collapse next to an obstacle (grinding into
        // debris that StartCollide may not surface for this grid) counts as
        // an impact: force rescan + slowdown below instead of re-accelerating.
        var speedNow = body.LinearVelocity.Length();
        if (!brakingToStop
            && comp.LastSpeed > 4f
            && speedNow < comp.LastSpeed * 0.35f
            && comp.MinClearance < 3f)
        {
            RegisterImpact(gridUid, comp, "speed-drop");
        }
        comp.LastSpeed = speedNow;

        // Signed clearance to the nearest non-target obstacle (margin-aware),
        // for diagnostics, impact handling and the Fail log line.
        comp.MinClearance = ComputeMinClearance(comp, ownAabb);

        Vector2 desiredVel;
        float effectiveDistance;
        if (brakingToStop)
        {
            desiredVel = Vector2.Zero;
            effectiveDistance = comp.DistanceToTarget;
            comp.ThreatLevel = 0f;
        }
        else
        {
            desiredVel = AutopilotSteering.ComputeDesiredVelocity(
                ownPos, body.LinearVelocity, ownAabb, targetPos, targetAabb,
                maxSpeed, brakeAccel, comp.ArriveMargin,
                effectiveSensor, comp.AvoidMargin,
                comp.ExtrapolatedObstacles, ref comp.AvoidSide, ref comp.AvoidSideTimer, frameTime,
                out effectiveDistance, out var threat);
            comp.ThreatLevel = threat;

            // Post-impact slowdown: brake and rescan instead of thrusting on
            // through the debris field the ship just struck.
            if (_timing.CurTime < comp.ImpactSlowdownUntil)
            {
                desiredVel = body.LinearVelocity.Length() > 2f
                    ? Vector2.Zero
                    : desiredVel * 0.15f;
                comp.ThreatLevel = MathF.Max(comp.ThreatLevel, 0.5f);
            }
        }

        if (comp.AvoidSide != comp.LastLoggedAvoidSide)
        {
            Log.Info($"Autopilot avoid side change grid={ToPrettyString(gridUid)} side={comp.AvoidSide} threat={comp.ThreatLevel:F2} clearance={comp.MinClearance:F1}");
            comp.LastLoggedAvoidSide = comp.AvoidSide;
        }

        comp.DesiredVelocity = desiredVel;
        comp.DistanceToTarget = effectiveDistance;

        // Arrival: at the margin and slow enough. Keep braking virtually
        // until nearly stopped, then go idle-arrived.
        if (!brakingToStop
            && effectiveDistance <= comp.ArriveMargin
            && body.LinearVelocity.Length() <= comp.ArriveSpeed)
        {
            comp.Status = AutopilotStatus.Arrived;
            comp.Active = false;
            RefreshConsoles(gridUid);
            brakingToStop = true;
            desiredVel = Vector2.Zero;
        }

        if (brakingToStop && body.LinearVelocity.Length() < 0.25f && MathF.Abs(body.AngularVelocity) < 0.05f)
        {
            comp.VirtualActive = false;
            comp.LastVirtualRotation = 0f;
            comp.StopComplete = true;
            comp.StopAfterFail = false;
            // Stop-out finished: drop the target so a later Engage starts
            // from a fresh selection instead of resurrecting this plan.
            ClearTarget(comp);
            return;
        }

        // Wave K watchdogs. No-progress (>20 s without closing) used to fire
        // during legitimate detours/turns/drift and made the autopilot feel
        // like it "switches itself off". The timer now resets on travelled
        // path, cumulative turns, and active avoidance manoeuvres (moving
        // under threat), and thrust loss gets its own distinct reason.
        if (!brakingToStop)
        {
            // Path/turn accumulators (own centre + world rotation).
            if (comp.HasLastPosition)
                comp.PathAccumulator += (ownPos - comp.LastPosition).Length();
            comp.LastPosition = ownPos;
            comp.HasLastPosition = true;

            var worldRotNow = _transform.GetWorldRotation(gridUid);
            if (comp.LastWorldRotation is { } lastRot)
                comp.TurnAccumulator += MathF.Abs(WrapAngle((float)(worldRotNow - lastRot).Theta));
            comp.LastWorldRotation = worldRotNow;

            if (effectiveDistance < comp.BestDistance - 0.25f)
            {
                comp.BestDistance = effectiveDistance;
                comp.LastProgressTime = _timing.CurTime;
                comp.PathAccumulator = 0f;
                comp.TurnAccumulator = 0f;
            }
            else if (comp.PathAccumulator > 15f || comp.TurnAccumulator > 1.2f)
            {
                // Making real way (detour) or turning the ship around: that is
                // progress even when the straight-line distance stalls.
                comp.LastProgressTime = _timing.CurTime;
                comp.PathAccumulator = 0f;
                comp.TurnAccumulator = 0f;
            }
            else if (comp.ThreatLevel > 0.3f && body.LinearVelocity.Length() > 0.5f)
            {
                // Actively manoeuvring around an obstacle.
                comp.LastProgressTime = _timing.CurTime;
            }

            // Sustained thrust loss on a piloted grid: we want to fly (desired
            // speed above walk pace, still far from the target) but no enabled
            // thruster exists, so virtual input can never move the ship.
            // Pilot-less grids drive the body directly and are exempt.
            var wantsThrust = desiredVel.Length() > 1f
                && effectiveDistance > comp.ArriveMargin + 1f;
            if (comp.Piloted && wantsThrust && !comp.HasThrust)
            {
                comp.ThrustLossTime += frameTime;
                if (comp.ThrustLossTime > ThrustLossTimeout)
                {
                    Fail(gridUid, comp, "thrust-loss");
                    return;
                }
            }
            else
            {
                comp.ThrustLossTime = 0f;
            }

            if ((_timing.CurTime - comp.LastProgressTime).TotalSeconds > NoProgressTimeout
                && effectiveDistance > comp.ArriveMargin + 1f)
            {
                Fail(gridUid, comp, "no-progress");
                return;
            }
        }

        // Heading target: explicit plan heading wins; otherwise the nose is
        // auto-aligned with the desired velocity (smoothed — see
        // ResolveHeadingTarget) so the ship flies nose-first instead of
        // sideways. While braking to a stop we hold heading and only damp
        // rotation; the desired velocity is zero there anyway.
        var headingTarget = ResolveHeadingTarget(
            gridUid, comp, desiredVel, maxSpeed, brakingToStop, frameTime);
        var desiredAngVel = GetDesiredAngularVelocity(gridUid, comp, headingTarget, body);
        comp.DesiredAngularVelocity = desiredAngVel;
        var maxAngSpeed = MathF.Max(comp.MaxAngularSpeed, 0.05f);
        var spinErr = body.AngularVelocity - desiredAngVel;
        var spinningOut = MathF.Abs(spinErr) > MathF.Max(maxAngSpeed * 1.1f, 1.1f)
            || MathF.Abs(body.AngularVelocity) > maxAngSpeed * 1.6f + 0.3f;

        if (comp.Piloted)
        {
            // Virtual pilot input for MoverController (grid-local axes).
            // NOTE on console LocalRotation: MoverController rotates a REAL
            // pilot's strafe by the console's LocalRotation, but the virtual
            // autopilot strafe is summed UNROTATED (grid-local) in its
            // autopilot block. Converting the world error by the GRID world
            // rotation is therefore the correct inverse for the virtual path;
            // additionally applying a console LocalRotation here would
            // double-rotate and steer the ship sideways off target.
            var velErr = desiredVel - body.LinearVelocity;
            var speedNow2 = body.LinearVelocity.Length();

            // Split the velocity error into a braking part (component that
            // reduces current speed along the velocity vector) and a driving
            // part. Wave K: nose-alignment and anti-spin scaling must never
            // cut the braking part — retro thrust is wanted at any heading.
            var brakePart = Vector2.Zero;
            var drivePart = velErr;
            if (speedNow2 > 0.1f)
            {
                var velDir = body.LinearVelocity / speedNow2;
                var along = Vector2.Dot(velErr, velDir);
                if (along < 0f)
                {
                    brakePart = velDir * along;
                    drivePart = velErr - brakePart;
                }
            }

            // Do not fly sideways while the nose is still swinging around:
            // scale the DRIVING thrust by nose alignment with the desired
            // velocity (full thrust nose-first, a trickle at 90+ degrees
            // off). Not applied while braking to a stop, and never applied
            // to the braking part above.
            var desiredSpeedNow = desiredVel.Length();
            var alignThresh = MathF.Max(1.2f, maxSpeed * 0.15f);
            if (!brakingToStop && headingTarget != null && desiredSpeedNow > alignThresh)
            {
                var worldRot = _transform.GetWorldRotation(gridUid);
                var noseAngle = (float) worldRot.Theta + MathF.PI / 2f;
                var noseDir = new Vector2(MathF.Cos(noseAngle), MathF.Sin(noseAngle));
                var dot = Vector2.Dot(noseDir, desiredVel / desiredSpeedNow);
                var alignScale = Math.Clamp(0.15f + 0.85f * MathF.Max(dot, 0f), 0.15f, 1f);
                drivePart *= alignScale;
            }

            if (spinningOut)
                drivePart *= 0.25f; // kill rotation first, driving thrust second

            var adjErr = brakePart + drivePart;
            var adjLen = adjErr.Length();

            // Feed-forward magnitude: saturate against the thrust actually
            // available along the (adjusted) error direction instead of a
            // fixed fraction of cruise speed. Weak ships pin at full input,
            // strong ships get proportional input and stop overshooting.
            var magnitude = 0f;
            if (adjLen > 0.01f)
            {
                var availAccel = EstimateDirectionalAccel(gridUid, body, adjErr / adjLen);
                magnitude = Math.Clamp(adjLen / MathF.Max(availAccel * 1.0f, 1f), 0f, 1f);
            }

            var localErr = adjLen > 0.01f
                ? (-_transform.GetWorldRotation(gridUid)).RotateVec(adjErr / adjLen) * magnitude
                : Vector2.Zero;

            comp.VirtualStrafe = localErr;

            // Anti-spin / heading PD: drive AngularVelocity toward the
            // desired rate. NOTE the sign: MoverController applies
            // torque = -input, so a positive spin error needs positive
            // virtual rotation to damp. The commanded input is slew-rate
            // limited so the loop cannot bang-bang across ticks (a common
            // source of limit-cycle spinning with a loaded spring of a
            // gain straight into a clamped torque).
            var rawRotation = Math.Clamp(spinErr * 1.4f, -1f, 1f);
            var maxRotDelta = 6f * MathF.Max(frameTime, 0f);
            comp.VirtualRotation = Math.Clamp(rawRotation,
                comp.LastVirtualRotation - maxRotDelta,
                comp.LastVirtualRotation + maxRotDelta);
            comp.LastVirtualRotation = comp.VirtualRotation;

            // VirtualBrake only for real deceleration work: braking to a stop,
            // killing a spin, or shedding excess speed along the current
            // velocity vector. The old "errLen < 0.5" station-keeping brake
            // fought the strafe loop and wasted throughputs for no gain.
            comp.VirtualBrake = 0f;
            if (brakingToStop || spinningOut)
            {
                comp.VirtualBrake = 1f;
            }
            else if (speedNow2 > 0.3f)
            {
                var velDirNow = body.LinearVelocity / speedNow2;
                var desiredAlongVel = Vector2.Dot(desiredVel, velDirNow);
                var excessSpeed = speedNow2 - desiredAlongVel;
                if (excessSpeed > 0.4f)
                    comp.VirtualBrake = Math.Clamp(excessSpeed / MathF.Max(maxSpeed * 0.3f, 1f), 0f, 1f);
            }

            // Close to an obstacle while the nose is still aligning (strafe
            // scaled down): brake into the incoming velocity instead of
            // coasting at it.
            if (!brakingToStop && comp.ThreatLevel > 0.75f)
                comp.VirtualBrake = Math.Max(comp.VirtualBrake, 0.5f);

            comp.VirtualActive = true;
        }
        else
        {
            // Pilot-less grid (drone): drive the body directly, accel-limited.
            comp.VirtualActive = false;
            var delta = desiredVel - body.LinearVelocity;
            var maxDelta = MathF.Max(comp.DirectAccel, 0.1f) * frameTime;
            if (delta.Length() > maxDelta)
                delta *= maxDelta / delta.Length();
            _physics.SetLinearVelocity(gridUid, body.LinearVelocity + delta, body: body);

            // Anti-spin/steer: move AngularVelocity toward the desired rate
            // at a fixed angular-accel limit, keep the result inside a
            // hard band around the allowed rate, and snap a genuinely
            // runaway spin straight back into that band instead of letting
            // it coast for seconds.
            var angDelta = Math.Clamp(desiredAngVel - body.AngularVelocity,
                -DirectAngularAccel * frameTime, DirectAngularAccel * frameTime);
            var nextAngVel = body.AngularVelocity + angDelta;
            var hardBand = maxAngSpeed * 1.25f;
            nextAngVel = Math.Clamp(nextAngVel, -hardBand, hardBand);
            if (MathF.Abs(body.AngularVelocity) > maxAngSpeed * 2f + 0.5f)
                nextAngVel = Math.Clamp(nextAngVel, -maxAngSpeed, maxAngSpeed);
            if (MathF.Abs(nextAngVel - body.AngularVelocity) > 0.0001f || body.AngularVelocity != 0f)
                _physics.SetAngularVelocity(gridUid, nextAngVel, body: body);
        }

        // Throttled console refresh so distance/status stay live.
        comp.UiTimer -= frameTime;
        if (comp.UiTimer <= 0f)
        {
            comp.UiTimer = UiRefreshInterval;
            RefreshConsoles(gridUid);
        }
    }

    private void Fail(EntityUid gridUid, AutopilotComponent comp, string reason)
    {
        comp.FailReason = reason;
        comp.FailReasonCounts.TryGetValue(reason, out var failCount);
        comp.FailReasonCounts[reason] = failCount + 1;

        var failSpeed = TryComp<PhysicsComponent>(gridUid, out var failBody)
            ? failBody.LinearVelocity.Length()
            : 0f;
        Log.Info($"Autopilot fail grid={ToPrettyString(gridUid)} reason={reason} count={failCount + 1} distance={comp.DistanceToTarget:F1} speed={failSpeed:F1} desiredSpeed={comp.DesiredVelocity.Length():F1} threat={comp.ThreatLevel:F2} clearance={comp.MinClearance:F1} obstacles={comp.ExtrapolatedObstacles.Count} impacts={comp.ImpactCount} thrust={comp.HasThrust}");
        // Keep actively braking/anti-spinning to a stop instead of dropping
        // the virtual input mid-flight — unless a human just took the helm
        // (manual-input) or there is no body left to settle.
        var stoppable = reason != "manual-input"
            && reason != "lost-body"
            && TryComp<PhysicsComponent>(gridUid, out _);
        Disengage(gridUid, comp, AutopilotStatus.Failed);
        if (stoppable)
            comp.StopAfterFail = true;
    }

    /// <summary>
    /// Desired heading (world rotation) for this tick.
    /// Explicit plan heading always wins. Otherwise the nose is aligned
    /// with the desired velocity: the ship's "forward" pilot axis is local
    /// +Y (StrafeUp), so the target world rotation is the desired-direction
    /// angle minus 90 degrees. The auto-heading only follows changes
    /// larger than a deadband and moves toward the candidate at a limited
    /// rate, so avoidance chatter cannot whip the nose around; at low
    /// desired speed (final approach / arrival) the last heading is held
    /// instead of re-aiming at a jittering near-zero vector. While braking
    /// to a stop the heading is held and only rotation is damped.
    /// </summary>
    private Angle? ResolveHeadingTarget(
        EntityUid gridUid,
        AutopilotComponent comp,
        Vector2 desiredVel,
        float maxSpeed,
        bool holdHeading,
        float frameTime)
    {
        if (comp.DesiredHeading is { } explicitHeading)
            return explicitHeading;

        var current = _transform.GetWorldRotation(gridUid);
        if (holdHeading)
            return comp.AutoHeading ?? current;

        var desiredSpeed = desiredVel.Length();
        var alignThresh = MathF.Max(1.2f, maxSpeed * 0.15f);
        Vector2? candidateDir = null;
        if (desiredSpeed > alignThresh)
            candidateDir = desiredVel / desiredSpeed;
        else if (desiredSpeed > 0.4f && comp.AutoHeading == null)
            candidateDir = desiredVel / desiredSpeed; // initial aim, even on final approach

        if (candidateDir != null)
        {
            var dir = candidateDir.Value;
            var candidate = new Angle(MathF.Atan2(dir.Y, dir.X) - MathF.PI / 2f);
            if (comp.AutoHeading == null)
            {
                comp.AutoHeading = candidate;
            }
            else
            {
                var diff = WrapAngle((float) (candidate - comp.AutoHeading.Value).Theta);
                if (MathF.Abs(diff) > HeadingDeadband)
                {
                    var turnRate = MathF.Max(comp.MaxAngularSpeed, 0.05f) * 0.85f;
                    var step = Math.Clamp(diff, -turnRate * frameTime, turnRate * frameTime);
                    comp.AutoHeading = new Angle(comp.AutoHeading.Value.Theta + step);
                }
            }
        }

        return comp.AutoHeading;
    }

    /// <summary>
    /// Desired angular velocity for a heading target: a P-controller on the
    /// wrapped heading error, capped by the plan's max angular speed and
    /// by the rate that the ship's own angular thrust can brake from again
    /// (sqrt(2 * a * d) profile), which is what stops overshoot oscillation
    /// around the target heading. Null target = hold still (rate zero).
    /// </summary>
    private float GetDesiredAngularVelocity(
        EntityUid gridUid,
        AutopilotComponent comp,
        Angle? headingTarget,
        PhysicsComponent body)
    {
        if (headingTarget is not { } target)
            return 0f;

        var world = _transform.GetWorldRotation(gridUid);
        var diff = WrapAngle((float) (target - world).Theta);
        var maxAng = MathF.Max(comp.MaxAngularSpeed, 0.05f);
        var desired = Math.Clamp(diff * 2.2f, -maxAng, maxAng);

        var angAccel = EstimateAngularAccel(gridUid, body);
        var brakeRate = MathF.Sqrt(2f * angAccel * 0.7f * MathF.Abs(diff));
        return Math.Clamp(desired, -brakeRate, brakeRate);
    }

    /// <summary>
    /// Achievable angular acceleration at full virtual input (rad/s^2):
    /// AngularThrust torque times inverse inertia for piloted shuttles,
    /// the direct-drive limit for pilot-less grids.
    /// </summary>
    private float EstimateAngularAccel(EntityUid gridUid, PhysicsComponent body)
    {
        if (TryComp<ShuttleComponent>(gridUid, out var shuttle) && body.InvI > 0f)
            return Math.Clamp(shuttle.AngularThrust * body.InvI, 0.5f, 25f);

        return DirectAngularAccel;
    }

    private static float WrapAngle(float theta)
    {
        return MathF.Atan2(MathF.Sin(theta), MathF.Cos(theta));
    }

    /// <summary>
    /// Default cruise cap when no explicit MaxSpeed was set: the shuttle's
    /// own thrust/mass/size directional ceiling (MoverController), best over
    /// the cardinal directions and the current velocity direction.
    /// </summary>
    private float GetShuttleSpeedCap(EntityUid gridUid, PhysicsComponent body, Vector2 preferredDir)
    {
        if (!TryComp<ShuttleComponent>(gridUid, out var shuttle)
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return 25f;

        var mass = body.InvMass > 0f ? 1f / body.InvMass : MathF.Max(body.FixturesMass, 1f);
        var area = MathF.Max(grid.LocalAABB.Width * grid.LocalAABB.Height, 1f);

        // Wave K: cap along the direction we actually intend to fly (toward
        // the target). The old "best over cardinals" overestimated the cap
        // whenever the strong axis did not point at the target.
        if (preferredDir.LengthSquared() > 0.01f)
        {
            var dirCap = shuttle.GetDirectionalMaxSpeed(preferredDir, mass, area);
            if (dirCap > 0f)
                return dirCap;
        }

        var best = 0f;
        foreach (var dir in new[]
                 {
                     new Vector2(1f, 0f), new Vector2(-1f, 0f),
                     new Vector2(0f, 1f), new Vector2(0f, -1f),
                     body.LinearVelocity,
                 })
        {
            if (dir.LengthSquared() <= 0f)
                continue;
            best = MathF.Max(best, shuttle.GetDirectionalMaxSpeed(dir, mass, area));
        }

        return best > 0f ? best : shuttle.BaseMaxLinearVelocity * 1.3f;
    }

    /// <summary>
    /// Thrust acceleration (m/s^2) available at full input along a world
    /// direction, from the enabled cardinal thrusters (grid-local mapping,
    /// same index convention as ShuttleComponent.GetDirectionalMaxSpeed).
    /// </summary>
    private float EstimateDirectionalAccel(EntityUid gridUid, PhysicsComponent body, Vector2 worldDir)
    {
        if (worldDir.LengthSquared() <= 0.0001f || !TryComp<ShuttleComponent>(gridUid, out var shuttle))
            return 0f;

        var local = (-_transform.GetWorldRotation(gridUid)).RotateVec(worldDir.Normalized());
        var thrustX = shuttle.LinearThrust[local.X > 0f ? 1 : 3];
        var thrustY = shuttle.LinearThrust[local.Y > 0f ? 2 : 0];
        var thrust = MathF.Sqrt(
            (thrustX * local.X) * (thrustX * local.X)
            + (thrustY * local.Y) * (thrustY * local.Y));
        var mass = body.InvMass > 0f ? 1f / body.InvMass : MathF.Max(body.FixturesMass, 1f);
        return mass > 0f ? thrust / mass : 0f;
    }

    private float EstimateBrakeAccel(EntityUid gridUid, PhysicsComponent body)
    {
        if (!TryComp<ShuttleComponent>(gridUid, out var shuttle))
            return 3f;

        var thrustSum = 0f;
        var count = 0;
        foreach (var thrust in shuttle.LinearThrust)
        {
            if (thrust > 0f)
            {
                thrustSum += thrust;
                count++;
            }
        }

        if (count == 0)
            return 0.5f; // no thrust: braking profile stays very conservative

        var mass = body.InvMass > 0f ? 1f / body.InvMass : MathF.Max(body.FixturesMass, 1f);
        // Average directional thrust / mass * brake coefficient, damped for safety.
        // Clamp raised with the new speed ceiling: fast light hulls brake hard.
        return Math.Clamp(thrustSum / count / mass * ShuttleComponent.BrakeCoefficient * 0.6f, 0.5f, 60f);
    }

    /// <summary>
    /// Braking acceleration available AGAINST the travel direction (i.e. the
    /// thrust that can shed speed while flying that way), instead of an
    /// average over all four axes. <paramref name="travelDir"/> is a unit
    /// world direction (zero = fall back to the axis average).
    /// </summary>
    private float EstimateBrakeAccel(EntityUid gridUid, PhysicsComponent body, Vector2 travelDir)
    {
        if (travelDir.LengthSquared() <= 0.01f)
            return EstimateBrakeAccel(gridUid, body);

        var accel = EstimateDirectionalAccel(gridUid, body, -NormalizedSafe(travelDir))
            * ShuttleComponent.BrakeCoefficient * 0.7f;
        return accel > 0.05f ? Math.Clamp(accel, 0.5f, 60f) : 0.5f;
    }

    private static Vector2 NormalizedSafe(Vector2 value)
    {
        var len = value.Length();
        return len > 0.0001f && float.IsFinite(len) ? value / len : Vector2.Zero;
    }

    /// <summary>
    /// Builds the per-tick extrapolated obstacle view: every cached obstacle
    /// shifted by Velocity * snapshot-age (capped), with a small angular
    /// sweep expansion baked into its box for rotating bodies.
    /// </summary>
    private void BuildExtrapolatedObstacles(AutopilotComponent comp)
    {
        comp.ExtrapolatedObstacles.Clear();
        var age = (float)(_timing.CurTime - comp.ObstacleSnapshotTime).TotalSeconds;
        age = Math.Clamp(age, 0f, 1f);

        foreach (var obs in comp.CachedObstacles)
        {
            if (age <= 0.001f || (obs.Velocity == Vector2.Zero && obs.AngularVelocity == 0f))
            {
                comp.ExtrapolatedObstacles.Add(obs);
                continue;
            }

            var shift = obs.Velocity * age;
            var box = new Box2(obs.Aabb.BottomLeft + shift, obs.Aabb.TopRight + shift);
            var ang = MathF.Abs(obs.AngularVelocity) * age;
            if (ang > 0.001f)
            {
                var radius = obs.Aabb.Size.Length() * 0.5f;
                box = box.Enlarged(radius * Math.Min(ang * 0.35f, 0.75f));
            }

            comp.ExtrapolatedObstacles.Add(new AutopilotObstacle
            {
                Center = obs.Center + shift,
                Aabb = box,
                Velocity = obs.Velocity,
                AngularVelocity = obs.AngularVelocity,
                IsTarget = obs.IsTarget,
            });
        }
    }

    private float ComputeMinClearance(AutopilotComponent comp, Box2 ownAabb)
    {
        var min = float.MaxValue;
        foreach (var obs in comp.ExtrapolatedObstacles)
        {
            if (obs.IsTarget)
                continue;
            var clear = AutopilotSteering.SignedBoxDistance(ownAabb, obs.Aabb.Enlarged(comp.AvoidMargin));
            if (clear < min)
                min = clear;
        }

        return min;
    }

    /// <summary>
    /// Registers an impact: forces an immediate rescan and a short brake
    /// slowdown so the autopilot does not keep thrusting through/pushing the
    /// obstacle it just struck. Clustered impacts fail the flight plan.
    /// </summary>
    private void RegisterImpact(EntityUid gridUid, AutopilotComponent comp, string source)
    {
        var now = _timing.CurTime;
        comp.ImpactCount++;
        comp.ScanTimer = 0f;
        comp.DebrisTimer = 0f;
        comp.ImpactSlowdownUntil = now + TimeSpan.FromSeconds(ImpactSlowdownSeconds);

        if (comp.ImpactWindowCount == 0
            || (now - comp.ImpactWindowStart).TotalSeconds > ImpactWindowSeconds)
        {
            comp.ImpactWindowStart = now;
            comp.ImpactWindowCount = 0;
        }

        comp.ImpactWindowCount++;
        Log.Info($"Autopilot impact grid={ToPrettyString(gridUid)} source={source} count={comp.ImpactCount} windowCount={comp.ImpactWindowCount} clearance={comp.MinClearance:F1} speed={comp.LastSpeed:F1}");

        if (comp.ImpactWindowCount >= MaxImpactsInWindow && comp.Status == AutopilotStatus.Active)
        {
            Fail(gridUid, comp, "impact");
        }
    }

    private void OnAutopilotCollide(EntityUid uid, AutopilotComponent comp, ref StartCollideEvent args)
    {
        if (comp.Status != AutopilotStatus.Active)
            return;

        // Ignore gentle contact (scraping/docking touch): only approach
        // speeds above the threshold count as impacts.
        var relVel = args.OurBody.LinearVelocity - args.OtherBody.LinearVelocity;
        var normal = args.WorldNormal;
        var approach = normal.LengthSquared() > 0.0001f
            ? MathF.Abs(Vector2.Dot(relVel, normal.Normalized()))
            : relVel.Length();
        if (approach < ImpactApproachSpeed)
            return;

        // Ignore our own docked partner / same-grid fixtures.
        var otherGrid = ResolveEntityGrid(args.OtherEntity);
        if (otherGrid == uid)
            return;
        if (otherGrid != null && IsDockedWith(uid, otherGrid.Value))
            return;

        RegisterImpact(uid, comp, "collide");
    }

    private bool IsDockedWith(EntityUid gridUid, EntityUid otherGrid)
    {
        _dockChildren.Clear();
        _lookup.GetChildEntities(gridUid, _dockChildren);
        foreach (var dock in _dockChildren)
        {
            if (dock.Comp.DockedWith is { } withUid
                && TryComp<TransformComponent>(withUid, out var withXform)
                && withXform.GridUid == otherGrid)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Grid owning an entity (itself when the entity is a grid), or null.</summary>
    private EntityUid? ResolveEntityGrid(EntityUid entityUid)
    {
        if (!Exists(entityUid) || !TryComp<TransformComponent>(entityUid, out var xform))
            return null;
        if (xform.GridUid is { } grid)
            return grid;
        return HasComp<MapGridComponent>(entityUid) ? entityUid : null;
    }

    private bool HasPilotOnGrid(EntityUid gridUid, out bool manualInput)
    {
        manualInput = false;
        var found = false;
        var query = EntityQueryEnumerator<PilotComponent>();
        while (query.MoveNext(out var pilotUid, out var pilot))
        {
            if (pilot.Console == null)
                continue;
            if (!TryComp<TransformComponent>(pilot.Console.Value, out var consoleXform))
                continue;
            if (consoleXform.GridUid != gridUid)
                continue;

            found = true;
            if (pilot.HeldButtons != ShuttleButtons.None)
                manualInput = true;
            _ = pilotUid;
        }
        return found;
    }

    private void ScanObstacles(EntityUid gridUid, AutopilotComponent comp, Vector2 ownPos, Box2 ownAabb, MapId mapId, float sensorRange)
    {
        comp.CachedGridObstacles.Clear();
        _scanResults.Clear();
        _nearby.Clear();

        var ownRadius = ownAabb.Size.Length() * 0.5f;
        var searchRadius = sensorRange + ownRadius + 24f;
        var center = ownAabb.Center;
        var searchBox = new Box2(center - new Vector2(searchRadius), center + new Vector2(searchRadius));
        _map.FindGridsIntersecting(mapId, searchBox, ref _scanResults, approx: true, includeMap: false);

        // Ignore self and docked partner grids.
        _ignoreGrids.Clear();
        _ignoreGrids.Add(gridUid);
        _dockChildren.Clear();
        _lookup.GetChildEntities(gridUid, _dockChildren);
        foreach (var dock in _dockChildren)
        {
            if (dock.Comp.DockedWith is { } withUid
                && TryComp<TransformComponent>(withUid, out var withXform)
                && withXform.GridUid is { } withGrid)
            {
                _ignoreGrids.Add(withGrid);
            }
        }

        // Wave K: the target ENTITY's parent grid is excluded from repulsion
        // exactly like a target grid (the ship must be able to reach the
        // entity point on its surface without the station box pushing it off).
        var targetEntityGrid = comp.TargetEntity is { } te ? ResolveEntityGrid(te) : null;

        foreach (var grid in _scanResults)
        {
            var otherUid = grid.Owner;
            if (_ignoreGrids.Contains(otherUid))
                continue;

            var worldBox = _transform.GetWorldMatrix(otherUid).TransformBox(grid.Comp.LocalAABB);
            var dist = (worldBox.Center - ownPos).Length();
            var cutoff = sensorRange + ownRadius + worldBox.Size.Length() * 0.5f + 6f;
            if (dist > cutoff)
                continue;

            Vector2 velocity = Vector2.Zero;
            var angularVelocity = 0f;
            if (TryComp<PhysicsComponent>(otherUid, out var otherBody))
            {
                velocity = otherBody.LinearVelocity;
                angularVelocity = otherBody.AngularVelocity;
            }

            _nearby.Add((dist, new AutopilotObstacle
            {
                Center = worldBox.Center,
                Aabb = worldBox,
                Velocity = velocity,
                AngularVelocity = angularVelocity,
                IsTarget = (comp.TargetGrid != null && otherUid == comp.TargetGrid.Value)
                    || (targetEntityGrid != null && otherUid == targetEntityGrid.Value)
            }));
        }

        _nearby.Sort(static (a, b) => a.Dist.CompareTo(b.Dist));
        foreach (var (_, obs) in _nearby)
            comp.CachedGridObstacles.Add(obs);

        RebuildMergedObstacles(comp, ownAabb);
    }

    /// <summary>
    /// Merges the grid scan and the debris scan into the steering obstacle list.
    /// Wave K: obstacles are ranked by true box clearance to the own AABB, not
    /// by center distance — a huge station whose edge is close (but whose
    /// center is far) must not be evicted from the capped list by small debris.
    /// </summary>
    private void RebuildMergedObstacles(AutopilotComponent comp, Box2 ownAabb)
    {
        comp.CachedObstacles.Clear();
        _nearby.Clear();

        foreach (var obs in comp.CachedGridObstacles)
            _nearby.Add((AutopilotSteering.SignedBoxDistance(ownAabb, obs.Aabb), obs));
        foreach (var obs in comp.CachedDebris)
            _nearby.Add((AutopilotSteering.SignedBoxDistance(ownAabb, obs.Aabb), obs));

        _nearby.Sort(static (a, b) => a.Dist.CompareTo(b.Dist));
        var count = Math.Min(_nearby.Count, MaxObstacles);
        for (var i = 0; i < count; i++)
            comp.CachedObstacles.Add(_nearby[i].Obs);

        comp.ObstacleSnapshotTime = _timing.CurTime;
    }

    /// <summary>
    /// Scans for free-flying physical debris (dynamic bodies not parented to
    /// any grid: scrap, hull chunks, loose cargo) inside sensor range.
    /// Entities sitting on other grids are already covered by the grid scan.
    /// Runs on the slower debris cadence because debris spawns and drifts
    /// into the path between grid scans.
    /// </summary>
    private void ScanDebris(EntityUid gridUid, AutopilotComponent comp, Vector2 ownPos, Box2 ownAabb, MapId mapId, float sensorRange, float ownSpeed)
    {
        comp.CachedDebris.Clear();
        _debris.Clear();

        var ownRadius = ownAabb.Size.Length() * 0.5f;
        // Look one second of own travel past the sensor edge so fast debris
        // drifting in between scans still enters the list in time.
        var range = sensorRange + ownRadius + 32f + ownSpeed * 1.25f;
        foreach (var debrisUid in _lookup.GetEntitiesInRange(new MapCoordinates(ownPos, mapId), range))
            _debris.Add(debrisUid);

        foreach (var uid in _debris)
        {
            if (uid == gridUid || !TryComp<PhysicsComponent>(uid, out var body))
                continue;

            // Static bodies (anchored machines, fixtures) cannot drift into us.
            if (body.BodyType == BodyType.Static)
                continue;

            if (!TryComp<TransformComponent>(uid, out var xform) || xform.MapID != mapId)
                continue;

            // On a grid (ours or another): covered by the grid scan / is us.
            if (xform.GridUid is { } gu && gu != xform.MapUid)
                continue;

            if (HasComp<MapComponent>(uid))
                continue;

            var pos = _transform.GetWorldPosition(uid);
            var aabb = GetDebrisAabb(uid, pos);
            var dist = (aabb.Center - ownPos).Length();
            var cutoff = sensorRange + ownRadius + aabb.Size.Length() * 0.5f + 6f;
            if (dist > cutoff)
                continue;

            comp.CachedDebris.Add(new AutopilotObstacle
            {
                Center = aabb.Center,
                Aabb = aabb,
                Velocity = body.LinearVelocity,
                AngularVelocity = body.AngularVelocity,
                IsTarget = false,
            });
        }
    }

    private Box2 GetDebrisAabb(EntityUid uid, Vector2 pos)
    {
        var fallback = new Box2(pos - new Vector2(0.5f), pos + new Vector2(0.5f));

        if (!TryComp<FixturesComponent>(uid, out var fixtures) || fixtures.Fixtures.Count == 0)
            return fallback;

        var transform = _physics.GetPhysicsTransform(uid);
        Box2? box = null;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            var aabb = fixture.Shape.ComputeAABB(transform, 0).Enlarged(0.25f);
            box = box == null ? aabb : box.Value.Union(aabb);
        }

        return box ?? fallback;
    }

    private void RefreshConsoles(EntityUid gridUid)
    {
        _shuttleConsole.RefreshShuttleConsoles(gridUid);
    }

    // --- interrupt events ---

    private void OnDockChanged(DockEvent args)
    {
        InterruptDocked(args.GridAUid);
        InterruptDocked(args.GridBUid);
    }

    private void OnDockChanged(UndockEvent args)
    {
        InterruptDocked(args.GridAUid);
        InterruptDocked(args.GridBUid);
    }

    private void InterruptDocked(EntityUid gridUid)
    {
        if (TryComp<AutopilotComponent>(gridUid, out var comp)
            && comp.Status == AutopilotStatus.Active)
        {
            Fail(gridUid, comp, "docked");
        }
    }

}
