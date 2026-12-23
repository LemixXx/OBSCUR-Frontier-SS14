using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.Events;

[Serializable, NetSerializable]
public enum ShuttleHudCommand : byte
{
    Refresh = 0,
    SelectTarget = 1,
    ClearTarget = 2,
    SetMarker = 3,
    ClearMarker = 4,
    ToggleMarkerVisible = 5,
    SetBssSync = 6,
    AutopilotFollowTarget = 7,
    AutopilotToObject = 8,
    AutopilotEngage = 9,
    AutopilotStop = 10,
    Dock = 11,
    Undock = 12,
    UndockAll = 13,
    ToggleIff = 14,
}

/// <summary>
///     Generic command from the tactical shuttle HUD. All commands are validated
///     server-side (pilot, access, power, anchor, range, map) before being applied.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleHudCommandMessage : BoundUserInterfaceMessage
{
    public ShuttleHudCommand Command;
    public NetEntity? Entity;
    public NetEntity? TargetEntity;
    public Vector2? Position;
    public Vector2? Marker;
    public bool? BoolValue;
    public List<NetEntity>? Entities;
    public int IntValue;
}
