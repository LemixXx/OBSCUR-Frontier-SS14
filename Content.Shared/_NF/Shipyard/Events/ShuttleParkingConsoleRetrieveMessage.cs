using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.Events;

/// <summary>
/// Retrieve the parked shuttle linked to the ID card inserted in the console.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShuttleParkingConsoleRetrieveMessage : BoundUserInterfaceMessage
{
    /// <summary>
    ///     Station dock the shuttle should appear at, or null to dock to the station's
    ///     largest grid at any fitting dock (legacy behaviour).
    /// </summary>
    public readonly NetEntity? Dock;

    public ShuttleParkingConsoleRetrieveMessage(NetEntity? dock = null)
    {
        Dock = dock;
    }
}
