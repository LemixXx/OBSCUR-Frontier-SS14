using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Shared.Shuttles.Systems;

/// <summary>Snapshot of one obstacle grid for the steering calculation.</summary>
public struct AutopilotObstacle
{
    public Vector2 Center;
    public Box2 Aabb;
    public Vector2 Velocity;
    /// <summary>World angular velocity of the obstacle body (rad/s), 0 when static/unknown.</summary>
    public float AngularVelocity;
    public bool IsTarget;
}

/// <summary>
/// Pure autopilot steering: braking-profile approach to a target point/box
/// plus local obstacle avoidance. No ECS access, safe to unit-test and to
/// reuse from both the shuttle autopilot and the drone HTN operator.
///
/// Avoidance is predictive: every obstacle is tested now and at its
/// closest-approach point over an adaptive horizon (both ships moving), the
/// passing side is chosen by scoring both candidate velocities against the
/// predicted positions of *all* nearby obstacles (so a side that leads into
/// a second obstacle loses), and the chosen side is locked for a few seconds
/// (plus a spatial hysteresis band) instead of being re-decided — and
/// possibly flipped — every tick. When the strongest threat is close, the
/// velocity component toward it is capped by the braking profile for the
/// remaining clearance, so the ship slows down instead of only shoving
/// sideways into the obstacle.
///
/// Wave K geometry rules:
///  - Clearance is a true box-vs-box distance around the CENTER of the own
///    world AABB (not a point-circle around the grid origin, which misses
///    nose/tail on grids whose origin is offset from their AABB center).
///    The single avoid margin expands obstacle boxes; the own box is never
///    inflated by a bounding radius.
///  - Candidate scoring is a swept check: the own box is stepped along the
///    candidate velocity with a step of at most margin/2 (clamped), so fast
///    flight cannot tunnel through a thin obstacle between samples.
///  - The prediction horizon grows with speed/braking time, and cruise speed
///    is capped so the ship can always stop within sensor range
///    (sqrt(2 * a * sensorRange)): unseen obstacles cannot be reacted to.
///  - A corridor between two expanded obstacle boxes narrower than the own
///    hull plus 2x margin is treated as blocked: forward speed into it is
///    capped by the braking profile and an exit push toward the nearer
///    outside edge is commanded instead of squeezing through.
public static class AutopilotSteering
{
    /// <summary>Minimum closest-approach search horizon, seconds.</summary>
    private const float PredictHorizon = 2.5f;

    /// <summary>Maximum prediction horizon, seconds (adaptive, speed-based).</summary>
    private const float MaxPredictHorizon = 5f;

    /// <summary>How long the chosen passing side stays locked while threatened.</summary>
    private const float SideLockSeconds = 2.5f;

    /// <summary>Threat weight above which an obstacle counts as active (not just hysteresis).</summary>
    private const float ActiveThreat = 0.03f;

    public static Vector2 ComputeDesiredVelocity(
        Vector2 ownPos,
        Vector2 ownVelocity,
        Box2 ownAabb,
        Vector2 targetPos,
        Box2? targetAabb,
        float maxSpeed,
        float brakeAccel,
        float arriveMargin,
        float sensorRange,
        float avoidMargin,
        IReadOnlyList<AutopilotObstacle> obstacles,
        ref int avoidSide,
        out float effectiveDistance)
    {
        // Legacy entry point: no tick time, so the side lock degenerates to
        // the spatial hysteresis band (side is only dropped once nothing is
        // within sensorRange * 1.35 any more).
        var timer = 0f;
        return ComputeDesiredVelocity(
            ownPos, ownVelocity, ownAabb, targetPos, targetAabb,
            maxSpeed, brakeAccel, arriveMargin, sensorRange, avoidMargin,
            obstacles, ref avoidSide, ref timer, 0f,
            out effectiveDistance, out _);
    }

    /// <summary>
    /// Computes the desired velocity (map space).
    /// <paramref name="effectiveDistance"/> is the clearance to the target
    /// point or, when <paramref name="targetAabb"/> is given, the true
    /// box-to-box gap between the own AABB and that box. The own reference
    /// point is the CENTER of <paramref name="ownAabb"/>; the
    /// <paramref name="ownPos"/> argument is kept for signature compatibility
    /// (callers historically passed the grid origin, which is offset from the
    /// AABB center on many grids and caused nose/tail misses).
    /// <paramref name="avoidSide"/> (-1/0/1) and
    /// <paramref name="avoidSideTimer"/> (seconds of side lock left) carry the
    /// passing-side hysteresis across ticks; pass the real frame time as
    /// <paramref name="dt"/> so the lock can expire.
    /// <paramref name="threatLevel"/> reports the strongest obstacle threat
    /// (0 = none) for callers that want to damp thrust while avoiding.
    /// </summary>
    public static Vector2 ComputeDesiredVelocity(
        Vector2 ownPos,
        Vector2 ownVelocity,
        Box2 ownAabb,
        Vector2 targetPos,
        Box2? targetAabb,
        float maxSpeed,
        float brakeAccel,
        float arriveMargin,
        float sensorRange,
        float avoidMargin,
        IReadOnlyList<AutopilotObstacle> obstacles,
        ref int avoidSide,
        ref float avoidSideTimer,
        float dt,
        out float effectiveDistance,
        out float threatLevel)
    {
        threatLevel = 0f;
        // Wave K: all own-ship geometry is anchored at the AABB center.
        var ownCenter = ownAabb.Center;
        var accel = MathF.Max(brakeAccel, 0.1f);

        if (dt > 0f)
            avoidSideTimer = MathF.Max(avoidSideTimer - dt, 0f);

        // Adaptive horizon: at least the time needed to shed cruise speed
        // under braking (capped), so fast closing geometry is predicted
        // before the braking profile would run out of room.
        var ownSpeed = ownVelocity.Length();
        var horizon = Math.Clamp(
            MathF.Max(PredictHorizon, MathF.Max(ownSpeed, maxSpeed * 0.5f) / accel * 0.7f),
            PredictHorizon,
            MaxPredictHorizon);

        // Aim point and effective distance.
        Vector2 aimPos;
        if (targetAabb is { } tbox)
        {
            aimPos = ClosestPointOnBox(ownCenter, tbox);
            effectiveDistance = BoxDistance(ownAabb, tbox);
        }
        else
        {
            aimPos = targetPos;
            effectiveDistance = (targetPos - ownCenter).Length();
        }

        var toTarget = aimPos - ownCenter;
        var distToAim = toTarget.Length();
        var toTargetDir = distToAim > 0.01f ? toTarget / distToAim : Vector2.Zero;

        // Travel direction used for corridor checks: toward the target, or
        // along the current velocity when already on top of the aim point.
        var travelDir = toTargetDir;
        if (travelDir.LengthSquared() <= 0.01f && ownSpeed > 0.01f)
            travelDir = ownVelocity / ownSpeed;

        // Braking profile: v = sqrt(2 * a * d) so we glide to a stop at the margin.
        var brakeDist = MathF.Max(effectiveDistance - arriveMargin, 0f);
        var profileSpeed = MathF.Sqrt(2f * accel * brakeDist);
        var desiredSpeed = MathF.Min(maxSpeed, profileSpeed);

        // Sensor-limited cruise cap: never go faster than we can stop within
        // sensor range. Obstacles beyond the sensor are invisible, so cruise
        // speed on open space is bounded by the same braking physics.
        if (sensorRange > 20f)
        {
            var sensorCap = MathF.Sqrt(2f * accel * MathF.Max(sensorRange - avoidMargin, 0f));
            desiredSpeed = MathF.Min(desiredSpeed, sensorCap);
        }

        var desired = toTargetDir * desiredSpeed;

        // First pass: strongest threat + whether anything is inside the
        // hysteresis band (keeps the side from flickering at the edge).
        var anyThreat = false;
        var sideKeep = false;
        var strongW = 0f;
        var hasStrong = false;

        for (var i = 0; i < obstacles.Count; i++)
        {
            var obs = obstacles[i];
            // Target grid never repels: the braking profile already stops at its AABB.
            if (obs.IsTarget)
                continue;

            if (!TryGetThreat(ownAabb, ownCenter, ownVelocity, obs, avoidMargin, sensorRange, horizon,
                    -toTargetDir, out var w, out _, out _))
                continue;

            sideKeep = true;
            if (w > ActiveThreat)
            {
                anyThreat = true;
                if (w > strongW)
                {
                    strongW = w;
                    hasStrong = true;
                }
            }
        }

        if (anyThreat)
        {
            threatLevel = Math.Clamp(strongW, 0f, 1f);

            var candPos = BuildAvoidanceVelocity(desired, ownAabb, ownCenter, ownVelocity, obstacles,
                sensorRange, avoidMargin, maxSpeed, horizon, -toTargetDir, 1, out _);
            var candNeg = BuildAvoidanceVelocity(desired, ownAabb, ownCenter, ownVelocity, obstacles,
                sensorRange, avoidMargin, maxSpeed, horizon, -toTargetDir, -1, out _);

            var scorePos = ScoreCandidate(candPos, ownAabb, ownCenter, aimPos, obstacles, avoidMargin, horizon, out var clearPos);
            var scoreNeg = ScoreCandidate(candNeg, ownAabb, ownCenter, aimPos, obstacles, avoidMargin, horizon, out var clearNeg);

            int chosen;
            var locked = avoidSide != 0 && avoidSideTimer > 0f;
            if (locked)
            {
                // Keep the locked side unless it now predicts a hit and the
                // other side is clearly better — never flip on a coin toss.
                chosen = avoidSide;
                var lockedClear = chosen > 0 ? clearPos : clearNeg;
                var otherClear = chosen > 0 ? clearNeg : clearPos;
                var lockedScore = chosen > 0 ? scorePos : scoreNeg;
                var otherScore = chosen > 0 ? scoreNeg : scorePos;
                if (lockedClear < avoidMargin * 0.5f
                    && otherClear > lockedClear + 6f
                    && otherScore > lockedScore)
                {
                    chosen = -chosen;
                }
            }
            else
            {
                chosen = scorePos > scoreNeg ? 1 : -1;
                if (scorePos == scoreNeg && avoidSide != 0)
                    chosen = avoidSide;
            }

            if (chosen != avoidSide)
            {
                avoidSide = chosen;
                avoidSideTimer = SideLockSeconds;
            }
            else
            {
                avoidSideTimer = Math.Max(avoidSideTimer, SideLockSeconds);
            }

            desired = chosen > 0 ? candPos : candNeg;

            // Approach caps: never command a closing speed the brakes cannot
            // shed within the remaining clearance to any threatened obstacle
            // (accounting for the obstacle's own motion). This turns "push
            // sideways harder" into actual braking, per obstacle, not only
            // for the single strongest threat.
            if (hasStrong && strongW > 0.05f)
            {
                for (var i = 0; i < obstacles.Count; i++)
                {
                    var obs = obstacles[i];
                    if (obs.IsTarget)
                        continue;

                    if (!TryGetThreat(ownAabb, ownCenter, ownVelocity, obs, avoidMargin, sensorRange, horizon,
                            -toTargetDir, out var w, out var pushDir, out var clearEff))
                        continue;

                    if (w <= 0.05f)
                        continue;

                    var toward = -pushDir;
                    var compToward = Vector2.Dot(desired, toward);
                    var allowedClear = MathF.Max(clearEff, 0f);
                    var allowed = MathF.Sqrt(2f * accel * allowedClear);
                    // Relative closing: an obstacle moving toward us eats into
                    // the allowance; one receding grants more.
                    allowed += Vector2.Dot(obs.Velocity, toward);
                    allowed = MathF.Max(allowed, 0f);

                    if (compToward > allowed)
                        desired -= toward * (compToward - allowed);
                }

                // And slow the whole ship down a bit while threatened.
                var capSpeed = maxSpeed * (1f - 0.3f * Math.Clamp(strongW, 0f, 1f));
                var len = desired.Length();
                if (len > capSpeed && len > 0.01f)
                    desired *= capSpeed / len;
            }
        }
        else if (!sideKeep)
        {
            // Nothing within the hysteresis band: safe to forget the side.
            avoidSide = 0;
            avoidSideTimer = 0f;
        }
        else if (dt > 0f && avoidSideTimer <= 0f)
        {
            // Lock expired and no active threat: drop the side so the next
            // encounter picks fresh by score instead of by stale habit.
            avoidSide = 0;
        }

        // Corridor check: a gap between two expanded obstacle boxes that is
        // narrower than hull + 2*margin must not be entered head-on. The
        // per-obstacle push/tangent sum cancels inside such a symmetric gap;
        // the corridor exit push breaks the symmetry toward the nearer side.
        if (travelDir.LengthSquared() > 0.01f
            && TryGetBlockedCorridor(ownAabb, ownCenter, travelDir, obstacles, avoidMargin, sensorRange,
                out var exitDir, out var corridorClear))
        {
            var strength = Math.Clamp(
                1f - MathF.Max(corridorClear, 0f) / MathF.Max(sensorRange * 0.5f, 1f),
                0.3f,
                1f);
            desired += exitDir * (maxSpeed * 0.55f * strength);

            var fwdComp = Vector2.Dot(desired, travelDir);
            var allowedFwd = MathF.Sqrt(2f * accel * MathF.Max(corridorClear, 0f));
            if (fwdComp > allowedFwd)
                desired -= travelDir * (fwdComp - allowedFwd);

            threatLevel = Math.Clamp(MathF.Max(threatLevel, 0.2f + 0.55f * strength), 0f, 1f);
        }

        // Cap total speed at maxSpeed (avoidance may stack vectors).
        var speed = desired.Length();
        if (speed > maxSpeed && speed > 0.01f)
            desired *= maxSpeed / speed;

        return desired;
    }

    /// <summary>
    /// Threat weight of one obstacle: current box clearance into sensor range,
    /// boosted by the predicted closest-approach clearance when the ships
    /// are converging. Clearance is signed box distance to the obstacle box
    /// expanded by the (single) avoid margin only. Returns false when the
    /// obstacle is outside the hysteresis band (sensorRange * 1.35) and
    /// irrelevant this tick.
    /// </summary>
    private static bool TryGetThreat(
        Box2 ownAabb,
        Vector2 ownCenter,
        Vector2 ownVelocity,
        AutopilotObstacle obs,
        float avoidMargin,
        float sensorRange,
        float horizon,
        Vector2 fallbackPushDir,
        out float weight,
        out Vector2 pushDir,
        out float clearEff)
    {
        weight = 0f;
        pushDir = Vector2.Zero;
        clearEff = float.MaxValue;

        var expanded = obs.Aabb.Enlarged(avoidMargin);
        var clearNow = SignedBoxDistance(ownAabb, expanded);

        // Closest approach of the two centers within the horizon, then the
        // clearance of our predicted box to the predicted obstacle box there.
        var relPos = obs.Center - ownCenter;
        var relVel = obs.Velocity - ownVelocity;
        var relVelSq = relVel.LengthSquared();
        var tca = 0f;
        if (relVelSq > 0.0001f)
            tca = Math.Clamp(-Vector2.Dot(relPos, relVel) / relVelSq, 0f, horizon);

        var ownPred = Shifted(ownAabb, ownVelocity * tca);
        var predBox = PredictedObstacleBox(obs, tca, avoidMargin);
        var clearCa = SignedBoxDistance(ownPred, predBox);
        clearEff = Math.Min(clearNow, clearCa);

        var range = MathF.Max(sensorRange, 0.01f);
        if (clearNow > range * 1.35f && clearEff > range * 1.35f)
            return false;

        // Push direction from the closest points of the two boxes.
        var onObs = ClosestPointOnBox(ownCenter, expanded);
        var onOwn = ClosestPointOnBox(onObs, ownAabb);
        var toObs = onOwn - onObs;
        var toObsDist = toObs.Length();
        if (toObsDist > 0.01f)
        {
            pushDir = toObs / toObsDist;
        }
        else
        {
            // Boxes overlap (inside the margin zone): push away from the center.
            var fromCenter = ownCenter - obs.Center;
            pushDir = fromCenter.LengthSquared() > 0.01f ? fromCenter.Normalized() : fallbackPushDir;
        }

        var u = 1f - Math.Clamp(clearNow / range, 0f, 1f);
        var wNow = u * u; // quadratic: gentle far away, firm up close

        var wCa = 0f;
        var converging = Vector2.Dot(relPos, ownVelocity - obs.Velocity) > 0f;
        if (converging)
        {
            var caRange = MathF.Max(avoidMargin * 2.5f, range * 0.45f);
            var v = 1f - Math.Clamp(clearCa / caRange, 0f, 1f);
            wCa = v * v * 0.95f;
        }

        weight = Math.Max(wNow, wCa);
        return true;
    }

    /// <summary>
    /// Base velocity plus push/tangent avoidance for one passing side.
    /// Also cancels the closing-velocity component toward each obstacle.
    /// </summary>
    private static Vector2 BuildAvoidanceVelocity(
        Vector2 baseVel,
        Box2 ownAabb,
        Vector2 ownCenter,
        Vector2 ownVelocity,
        IReadOnlyList<AutopilotObstacle> obstacles,
        float sensorRange,
        float avoidMargin,
        float maxSpeed,
        float horizon,
        Vector2 fallbackPushDir,
        int side,
        out float maxWeight)
    {
        var vel = baseVel;
        maxWeight = 0f;

        for (var i = 0; i < obstacles.Count; i++)
        {
            var obs = obstacles[i];
            if (obs.IsTarget)
                continue;

            if (!TryGetThreat(ownAabb, ownCenter, ownVelocity, obs, avoidMargin, sensorRange, horizon,
                    fallbackPushDir, out var w, out var pushDir, out _))
                continue;

            if (w <= ActiveThreat)
                continue;

            maxWeight = Math.Max(maxWeight, w);
            var tangent = new Vector2(-pushDir.Y, pushDir.X) * side;

            vel += pushDir * (w * maxSpeed * 0.95f);
            vel += tangent * (w * maxSpeed * 0.75f);

            // Cancel closing velocity toward the obstacle proportional to threat.
            var toward = -pushDir;
            var closing = Vector2.Dot(ownVelocity, toward);
            if (closing > 0f)
                vel -= toward * (closing * w * 0.9f);
        }

        var len = vel.Length();
        if (len > maxSpeed && len > 0.01f)
            vel *= maxSpeed / len;

        return vel;
    }

    /// <summary>
    /// Swept simulation of a candidate velocity (constant-velocity
    /// extrapolation): the own box is stepped along the candidate path with a
    /// step of at most avoidMargin/2 (clamped to a sane range) so thin
    /// obstacles cannot be tunneled through at cruise speed, and scored by
    /// worst predicted clearance to any non-target obstacle plus progress
    /// toward the aim. A side whose extrapolation runs into a second
    /// obstacle (or through a gap narrower than hull + 2*margin) scores
    /// badly even if it clears the first one.
    /// </summary>
    private static float ScoreCandidate(
        Vector2 vel,
        Box2 ownAabb,
        Vector2 ownCenter,
        Vector2 aimPos,
        IReadOnlyList<AutopilotObstacle> obstacles,
        float avoidMargin,
        float horizon,
        out float minClearance)
    {
        minClearance = float.MaxValue;
        var stepLen = Math.Clamp(avoidMargin * 0.5f, 0.75f, 3f);
        var travel = vel.Length() * horizon;
        var samples = (int)Math.Clamp(MathF.Ceiling(travel / stepLen), 3f, 24f);
        var finalPos = ownCenter;

        for (var s = 1; s <= samples; s++)
        {
            var t = horizon * s / samples;
            var ownPred = Shifted(ownAabb, vel * t);
            if (s == samples)
                finalPos = ownCenter + vel * t;

            for (var i = 0; i < obstacles.Count; i++)
            {
                var obs = obstacles[i];
                if (obs.IsTarget)
                    continue;

                var box = PredictedObstacleBox(obs, t, avoidMargin);
                var c = SignedBoxDistance(ownPred, box);
                if (c < minClearance)
                    minClearance = c;
            }
        }

        var progress = (aimPos - finalPos).Length();
        var clearScore = Math.Clamp(minClearance, -20f, 60f);
        var score = clearScore * 3f - progress * 0.12f;
        if (minClearance < 0f)
            score -= 50f; // predicted margin violation / collision beats any progress gain
        return score;
    }

    /// <summary>
    /// Detects a blocked corridor: two nearby non-target obstacles on opposite
    /// sides of the travel line whose expanded boxes (expanded by the own
    /// hull half-extent across the travel direction plus the avoid margin on
    /// each side) overlap across the line, i.e. the free gap between them is
    /// narrower than hull + 2*margin. Returns the exit direction (toward the
    /// nearer outside edge) and the braking clearance to the nearer box.
    /// </summary>
    private static bool TryGetBlockedCorridor(
        Box2 ownAabb,
        Vector2 ownCenter,
        Vector2 travelDir,
        IReadOnlyList<AutopilotObstacle> obstacles,
        float avoidMargin,
        float sensorRange,
        out Vector2 exitDir,
        out float brakeClearance)
    {
        exitDir = Vector2.Zero;
        brakeClearance = float.MaxValue;

        var travelLen = travelDir.Length();
        if (travelLen <= 0.01f)
            return false;
        travelDir /= travelLen;
        var perp = new Vector2(-travelDir.Y, travelDir.X);

        var ownPerpHalf = ProjectedHalfExtent(ownAabb.Size, perp);
        var ownFwdHalf = ProjectedHalfExtent(ownAabb.Size, travelDir);

        for (var i = 0; i < obstacles.Count; i++)
        {
            var a = obstacles[i];
            if (a.IsTarget)
                continue;
            var clearA = SignedBoxDistance(ownAabb, a.Aabb.Enlarged(avoidMargin));
            if (clearA > sensorRange)
                continue;
            var relA = a.Center - ownCenter;
            var fwdA = Vector2.Dot(relA, travelDir);
            var latA = Vector2.Dot(relA, perp);
            var aFwdHalf = ProjectedHalfExtent(a.Aabb.Size, travelDir);
            var aPerpHalf = ProjectedHalfExtent(a.Aabb.Size, perp);
            if (fwdA < -ownFwdHalf - aFwdHalf - avoidMargin * 2f
                || fwdA > sensorRange + aFwdHalf)
                continue;

            for (var j = i + 1; j < obstacles.Count; j++)
            {
                var b = obstacles[j];
                if (b.IsTarget)
                    continue;
                var clearB = SignedBoxDistance(ownAabb, b.Aabb.Enlarged(avoidMargin));
                if (clearB > sensorRange)
                    continue;
                var relB = b.Center - ownCenter;
                var fwdB = Vector2.Dot(relB, travelDir);
                var latB = Vector2.Dot(relB, perp);
                var bFwdHalf = ProjectedHalfExtent(b.Aabb.Size, travelDir);
                var bPerpHalf = ProjectedHalfExtent(b.Aabb.Size, perp);
                if (fwdB < -ownFwdHalf - bFwdHalf - avoidMargin * 2f
                    || fwdB > sensorRange + bFwdHalf)
                    continue;

                // The pair must straddle our line of travel.
                if (latA == 0f || latB == 0f || Math.Sign(latA) == Math.Sign(latB))
                    continue;

                // The pair must actually overlap along the travel direction,
                // otherwise it is a slalom, not a corridor wall.
                if (MathF.Abs(fwdA - fwdB) > aFwdHalf + bFwdHalf + 2f * ownFwdHalf)
                    continue;

                var lowerLat = Math.Min(latA, latB);
                var lowerPerpHalf = latA < latB ? aPerpHalf : bPerpHalf;
                var upperLat = Math.Max(latA, latB);
                var upperPerpHalf = latA < latB ? bPerpHalf : aPerpHalf;

                // Expanded inner edges: each box grown by hull half-extent + margin.
                var lowerEdge = lowerLat + lowerPerpHalf + ownPerpHalf + avoidMargin;
                var upperEdge = upperLat - upperPerpHalf - ownPerpHalf - avoidMargin;
                if (upperEdge - lowerEdge > 0f)
                    continue; // free gap is wider than hull + 2*margin: passable

                brakeClearance = Math.Min(clearA, clearB);
                // Exit toward the nearer outside edge (own lateral coord is 0).
                exitDir = MathF.Abs(lowerEdge) < MathF.Abs(upperEdge) ? -perp : perp;
                return true;
            }
        }

        return false;
    }

    /// <summary>Half-extent of an axis-aligned box projected onto a unit direction.</summary>
    private static float ProjectedHalfExtent(Vector2 size, Vector2 dir)
    {
        return size.X * 0.5f * MathF.Abs(dir.X) + size.Y * 0.5f * MathF.Abs(dir.Y);
    }

    /// <summary>
    /// Obstacle box at future time t: linearly shifted by its velocity,
    /// expanded by the avoid margin and by an angular-sweep allowance for
    /// rotating obstacles (a rotating long hull sweeps a larger footprint
    /// than its current AABB).
    /// </summary>
    private static Box2 PredictedObstacleBox(AutopilotObstacle obs, float t, float avoidMargin)
    {
        var expand = avoidMargin + AngularSweepExpansion(obs, t);
        return Shifted(obs.Aabb, obs.Velocity * t).Enlarged(expand);
    }

    private static float AngularSweepExpansion(AutopilotObstacle obs, float t)
    {
        var ang = MathF.Abs(obs.AngularVelocity) * t;
        if (ang <= 0.001f)
            return 0f;
        var radius = obs.Aabb.Size.Length() * 0.5f;
        // Corner sweep approximation: bounding-box growth of a rotating box is
        // bounded by r*(1-cos) per side plus the tangential arc component;
        // r*min(ang*0.35, 0.75) is a conservative middle ground.
        return radius * Math.Min(ang * 0.35f, 0.75f);
    }

    private static Box2 Shifted(Box2 box, Vector2 offset)
    {
        return new Box2(box.BottomLeft + offset, box.TopRight + offset);
    }

    public static Vector2 ClosestPointOnBox(Vector2 point, Box2 box)
    {
        return new Vector2(
            Math.Clamp(point.X, box.Left, box.Right),
            Math.Clamp(point.Y, box.Bottom, box.Top));
    }

    /// <summary>
    /// Signed distance between two axis-aligned boxes: positive gap when
    /// separated, 0..negative penetration depth (shallowest axis) when
    /// overlapping.
    /// </summary>
    public static float SignedBoxDistance(Box2 a, Box2 b)
    {
        var dx = MathF.Max(a.Left - b.Right, b.Left - a.Right);
        var dy = MathF.Max(a.Bottom - b.Top, b.Bottom - a.Top);
        if (dx > 0f || dy > 0f)
        {
            var sx = MathF.Max(dx, 0f);
            var sy = MathF.Max(dy, 0f);
            return MathF.Sqrt(sx * sx + sy * sy);
        }

        return MathF.Max(dx, dy);
    }

    /// <summary>Distance (gap) between two boxes, 0 when overlapping.</summary>
    public static float BoxDistance(Box2 a, Box2 b)
    {
        return MathF.Max(SignedBoxDistance(a, b), 0f);
    }

    /// <summary>Distance from a point to a box (0 when inside).</summary>
    public static float DistanceToBox(Vector2 point, Box2 box)
    {
        return (ClosestPointOnBox(point, box) - point).Length();
    }
}
