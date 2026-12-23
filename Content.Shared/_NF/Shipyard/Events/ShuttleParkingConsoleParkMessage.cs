using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.Events;

/// <summary>
/// Park the shuttle linked to the ID card inserted in the console.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleParkingConsoleParkMessage : BoundUserInterfaceMessage
{
    /// <summary>
    ///     Station dock the shuttle is expected to be docked to, or null to park from any dock
    ///     of the console's station (legacy behaviour).
    /// </summary>
    public readonly NetEntity? Dock;

    public ShuttleParkingConsoleParkMessage(NetEntity? dock = null)
    {
        Dock = dock;
    }
}
