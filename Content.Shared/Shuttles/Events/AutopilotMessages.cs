using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.Events;

/// <summary>
/// Raised by the pilot console when the pilot sets the autopilot target waypoint
/// (map position, same frame as the radar target X/Y fields).
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleAutopilotSetTargetMessage : BoundUserInterfaceMessage
{
    public Vector2 Target;
    public NetEntity? TargetEntity;
}

/// <summary>
/// Raised by the pilot console to engage or stop the autopilot.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleAutopilotSetEnabledMessage : BoundUserInterfaceMessage
{
    public bool Enabled;
}
