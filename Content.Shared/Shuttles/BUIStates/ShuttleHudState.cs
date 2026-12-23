using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.BUIStates;

/// <summary>
///     Coarse object classification used by the tactical shuttle HUD (NAV/MAP).
/// </summary>
[Serializable, NetSerializable]
public enum ShuttleHudObjectKind : byte
{
    Unknown,
    Ship,
    Station,
    Outpost,
    Fuel,
    Planet,
    Debris,
    Asteroid,
    Drone,
    Beacon,
    Other,
}

/// <summary>
///     Relationship of a sector object to the shuttle the console belongs to.
/// </summary>
[Serializable, NetSerializable]
public enum ShuttleHudRelation : byte
{
    Unknown,
    Self,
    Ally,
    Neutral,
    Hostile,
    Unaffiliated,
}

/// <summary>
///     One mapped object in the sector snapshot sent to the shuttle console.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleHudObject
{
    public NetEntity Entity;
    public string Name = string.Empty;
    public string Detail = string.Empty;
    public string ClassId = string.Empty;
    public string GroupName = string.Empty;
    public NetEntity? Group;
    public ShuttleHudObjectKind Kind;
    public ShuttleHudRelation Relation;
    public Color Color = Color.White;
    public NetCoordinates Coordinates;
    public Vector2 Velocity;
    public float Distance;
    public bool Targetable = true;
    public bool Selected;
}

/// <summary>
///     Live telemetry of the ship the console is mounted on.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleHudTelemetry
{
    public Vector2 Position;
    public Vector2 LinearVelocity;
    public float LinearSpeed;
    public float AngularVelocity;
    public float HeadingDegrees;
    public string ShipName = string.Empty;
    public string ClassId = string.Empty;
    public string SectorName = string.Empty;
    public float TimeSeconds;
    public bool HasShield;
    public bool ShieldOnline;
    public float ShieldPercent;
}

/// <summary>
///     Consolidated tactical HUD snapshot for NAV, MAP and DOCK tabs.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleHudState
{
    public ShuttleHudTelemetry Telemetry = new();
    public List<ShuttleHudObject> Objects = new();
    public NetEntity? SelectedTarget;
    public Vector2? Marker;
    public bool MarkerVisible = true;
    public bool BssSync = true;
    public bool HasAutopilotTarget;
    public bool AutopilotFollowTarget;
    public bool AutopilotActive;
    public bool AutopilotCanEngage = true;
    public string AutopilotReason = string.Empty;
    public float MarkerDistance;
    /// <summary>True when this shuttle has an IFF console allowed to toggle HideLabel.</summary>
    public bool HasIffConsole;
    /// <summary>True when the transponder is broadcasting (IFF HideLabel flag not set).</summary>
    public bool IffActive;
    // Wave K append-only autopilot diagnostics (client+server built together).
    /// <summary>Autopilot effective distance to target (0 when no target), metres.</summary>
    public float AutopilotDistance;
    /// <summary>Autopilot strongest obstacle threat (0..1) from the last steering pass.</summary>
    public float AutopilotThreat;
}
