using System.Numerics;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Systems;
using Robust.Shared.Maths;

namespace Content.Server.Shuttles.Components;

/// <summary>
/// Server-side autopilot state living on a shuttle/drone grid.
/// Driven by AutopilotSystem; for piloted shuttles the computed virtual
/// input is consumed by MoverController, for pilot-less grids (drones) the
/// system drives the physics body directly.
/// </summary>
[RegisterComponent]
public sealed partial class AutopilotComponent : Component
{
    // --- tunables (set from console engagement or the drone HTN operator) ---

    [DataField]
    [ViewVariables]
    public float MaxSpeed;

    [DataField]
    [ViewVariables]
    public float SensorRange = 40f;

    [DataField]
    [ViewVariables]
    public float AvoidMargin = 5f;

    /// <summary>Stop this far from the target point / target grid AABB.</summary>
    [DataField]
    [ViewVariables]
    public float ArriveMargin = 3f;

    [DataField]
    [ViewVariables]
    public float ArriveSpeed = 1f;

    /// <summary>Conservative braking acceleration estimate, m/s^2.</summary>
    [DataField]
    [ViewVariables]
    public float BrakeAccel = 3f;

    /// <summary>Acceleration limit for direct (pilot-less) driving, m/s^2.</summary>
    [DataField]
    [ViewVariables]
    public float DirectAccel = 12f;

    // --- flight plan ---

    [ViewVariables]
    public bool Active;

    [ViewVariables]
    public AutopilotStatus Status = AutopilotStatus.Idle;

    [ViewVariables]
    public bool HasTarget;

    [ViewVariables]
    public Vector2 TargetPosition;

    /// <summary>Target GRID followed live; arrival is measured to its whole AABB.</summary>
    [ViewVariables]
    public EntityUid? TargetGrid;

    /// <summary>
    /// Specific target ENTITY (e.g. a beacon entity sitting on a station
    /// grid). When set (and different from <see cref="TargetGrid"/>), the
    /// target point is tracked live and arrival is measured to the entity
    /// itself, not to its whole parent grid.
    /// </summary>
    [ViewVariables]
    public EntityUid? TargetEntity;

    [ViewVariables]
    public Angle? DesiredHeading;

    [ViewVariables]
    public float MaxAngularSpeed = 1.5f;

    // --- per-tick outputs ---

    [ViewVariables]
    public float DistanceToTarget;

    [ViewVariables]
    public Vector2 DesiredVelocity;

    /// <summary>Virtual pilot input in grid-local axes, consumed by MoverController.</summary>
    [ViewVariables]
    public Vector2 VirtualStrafe;

    [ViewVariables]
    public float VirtualRotation;

    [ViewVariables]
    public float VirtualBrake;

    [ViewVariables]
    public bool VirtualActive;

    [ViewVariables]
    public bool Piloted;

    [ViewVariables]
    public bool StopComplete;

    [ViewVariables]
    public string? FailReason;

    /// <summary>Times the autopilot failed per reason string (diagnostics).</summary>
    [ViewVariables]
    public readonly Dictionary<string, int> FailReasonCounts = new();

    /// <summary>True while any enabled linear thruster contributes thrust.</summary>
    [ViewVariables]
    public bool HasThrust;

    /// <summary>Minimum signed clearance to a non-target obstacle box (margin included), m.</summary>
    [ViewVariables]
    public float MinClearance = float.MaxValue;

    /// <summary>Impact (StartCollide above the approach-speed threshold) count since engage.</summary>
    [ViewVariables]
    public int ImpactCount;

    // --- bookkeeping (reused buffers, no per-tick allocation) ---

    [ViewVariables]
    public float ScanTimer;

    [ViewVariables]
    public float DebrisTimer;

    [ViewVariables]
    public float UiTimer;

    [ViewVariables]
    public float BestDistance = float.MaxValue;

    [ViewVariables]
    public TimeSpan LastProgressTime;

    [ViewVariables]
    public TimeSpan EngageTime;

    [ViewVariables]
    public int AvoidSide;

    /// <summary>Seconds left of the locked avoidance passing side (see AutopilotSteering).</summary>
    [ViewVariables]
    public float AvoidSideTimer;

    /// <summary>
    /// Smoothed auto-heading (world rotation) used when no explicit
    /// DesiredHeading was given: the nose is steered along the desired
    /// velocity with a deadband and rate limit so it does not jitter.
    /// Null until a meaningful desired velocity is seen.
    /// </summary>
    [ViewVariables]
    public Angle? AutoHeading;

    /// <summary>Strongest obstacle threat (0..1) from the last steering pass.</summary>
    [ViewVariables]
    public float ThreatLevel;

    /// <summary>Angular velocity commanded this tick (heading PD output, rad/s).</summary>
    [ViewVariables]
    public float DesiredAngularVelocity;

    /// <summary>Last tick's virtual rotation input, for slew-rate limiting.</summary>
    [ViewVariables]
    public float LastVirtualRotation;

    [ViewVariables]
    public List<AutopilotObstacle> CachedObstacles = new();

    /// <summary>Free-flying debris obstacles from the last debris scan (merged into CachedObstacles).</summary>
    [ViewVariables]
    public List<AutopilotObstacle> CachedDebris = new();

    /// <summary>Grid obstacles from the last 5 Hz grid scan (merged into CachedObstacles).</summary>
    [ViewVariables]
    public List<AutopilotObstacle> CachedGridObstacles = new();

    /// <summary>
    /// Per-tick extrapolated view of <see cref="CachedObstacles"/>: obstacle
    /// boxes shifted by Velocity * (now - ObstacleSnapshotTime) so steering
    /// never works on stale positions between scans.
    /// </summary>
    [ViewVariables]
    public List<AutopilotObstacle> ExtrapolatedObstacles = new();

    /// <summary>Simulation time at which the cached obstacle snapshot was taken.</summary>
    [ViewVariables]
    public TimeSpan ObstacleSnapshotTime;

    /// <summary>True while a failed autopilot is actively braking and killing rotation to a stop.</summary>
    [ViewVariables]
    public bool StopAfterFail;

    // --- Wave K watchdog / diagnostics bookkeeping ---

    /// <summary>Sustained manual-input start time (grace + sustain filter), null when clean.</summary>
    [ViewVariables]
    public TimeSpan? ManualInputSince;

    /// <summary>Seconds spent wanting thrust while no enabled thruster exists.</summary>
    [ViewVariables]
    public float ThrustLossTime;

    /// <summary>Distance travelled since the last progress-timer reset (detour credit), m.</summary>
    [ViewVariables]
    public float PathAccumulator;

    /// <summary>Cumulative absolute heading change since the last progress-timer reset, rad.</summary>
    [ViewVariables]
    public float TurnAccumulator;

    [ViewVariables]
    public Vector2 LastPosition;

    [ViewVariables]
    public bool HasLastPosition;

    [ViewVariables]
    public Angle? LastWorldRotation;

    [ViewVariables]
    public float LastSpeed;

    /// <summary>Simulation time until which post-impact slowdown (brake + rescan) is forced.</summary>
    [ViewVariables]
    public TimeSpan ImpactSlowdownUntil;

    /// <summary>Start of the current clustered-impact window (repeated-impact fail).</summary>
    [ViewVariables]
    public TimeSpan ImpactWindowStart;

    [ViewVariables]
    public int ImpactWindowCount;

    /// <summary>Last AvoidSide value seen by the logger (change logging only).</summary>
    [ViewVariables]
    public int LastLoggedAvoidSide;
}
