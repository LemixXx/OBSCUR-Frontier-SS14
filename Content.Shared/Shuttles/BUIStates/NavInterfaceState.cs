using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.Components; // Frontier
using Content.Shared._Crescent.ShipShields; // Forge
using System.Numerics; // Frontier - InertiaDampeningMode access

namespace Content.Shared.Shuttles.BUIStates;

[Serializable, NetSerializable]
public sealed class NavInterfaceState
{
    public float MaxRange;

    /// <summary>
    /// The relevant coordinates to base the radar around.
    /// </summary>
    public NetCoordinates? Coordinates;

    /// <summary>
    /// The relevant rotation to rotate the angle around.
    /// </summary>
    public Angle? Angle;

    public Dictionary<NetEntity, List<DockingPortState>> Docks;

    public bool RotateWithEntity = true;

    // Frontier fields
    /// <summary>
    /// Frontier - the state of the shuttle's inertial dampeners
    /// </summary>
    public InertiaDampeningMode DampeningMode;

    /// <summary>
    /// Frontier: settable maximum IFF range
    /// </summary>
    public float? MaxIffRange = null;

    /// <summary>
    /// Frontier: settable coordinate visibility
    /// </summary>
    public bool HideCoords = false;

    /// <summary>
    /// Service Flags
    /// </summary>
    public ServiceFlags ServiceFlags { get; set; }

    /// <summary>
    /// A settable target to show on radar
    /// </summary>
    public Vector2? Target { get; set; }

    /// <summary>
    /// A settable target to show on radar
    /// </summary>
    public NetEntity? TargetEntity { get; set; }

    /// <summary>
    /// Frontier: whether or not to show the target coords
    /// </summary>
    public bool HideTarget = true;
    // End Frontier fields

    // Forge-Change-Start
    /// <summary>
    /// Current shield state of the grid the console is mounted on.
    /// </summary>
    public ShipShieldState ShieldState;
    // Forge-Change-End

    // Autopilot snapshot (server-computed, read-only for the client).
    public AutopilotStatus AutopilotStatus;
    public float AutopilotDistance;
    public Vector2? AutopilotTarget;

    // Wave K append-only diagnostics: localized autopilot fail/denial reason
    // (empty when healthy). Lets the NAV screen show WHY the autopilot
    // stopped instead of a generic "error".
    public string AutopilotReason = string.Empty;
    /// <summary>Strongest obstacle threat (0..1) from the last steering pass.</summary>
    public float AutopilotThreat;

    public NavInterfaceState(
        float maxRange,
        NetCoordinates? coordinates,
        Angle? angle,
        Dictionary<NetEntity, List<DockingPortState>> docks,
        InertiaDampeningMode dampeningMode, // Frontier
        ServiceFlags serviceFlags, // Frontier
        Vector2? target, // Frontier
        NetEntity? targetEntity, // Frontier
        bool hideTarget, // Frontier
        AutopilotStatus autopilotStatus = AutopilotStatus.Idle,
        float autopilotDistance = 0f,
        Vector2? autopilotTarget = null,
        string autopilotReason = "") // Wave K append-only
    {
        MaxRange = maxRange;
        Coordinates = coordinates;
        Angle = angle;
        Docks = docks;
        DampeningMode = dampeningMode; // Frontier
        ServiceFlags = serviceFlags; // Frontier
        Target = target; // Frontier
        TargetEntity = targetEntity; // Frontier
        HideTarget = hideTarget; // Frontier
        AutopilotStatus = autopilotStatus;
        AutopilotDistance = autopilotDistance;
        AutopilotTarget = autopilotTarget;
        AutopilotReason = autopilotReason;
    }
}

[Serializable, NetSerializable]
public enum RadarConsoleUiKey : byte
{
    Key
}

/// <summary>Autopilot state shown on the pilot console.</summary>
[Serializable, NetSerializable]
public enum AutopilotStatus : byte
{
    Idle,
    Active,
    Arrived,
    Failed
}
