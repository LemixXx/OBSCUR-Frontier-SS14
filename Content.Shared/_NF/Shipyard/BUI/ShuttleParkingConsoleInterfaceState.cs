using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.BUI;

[NetSerializable, Serializable]
public sealed class ShuttleParkingConsoleInterfaceState : BoundUserInterfaceState
{
    public readonly bool IsTargetIdPresent;
    public readonly bool HasActiveShuttle;
    public readonly bool HasParkedShuttle;
    public readonly string? ShuttleName;

    /// <summary>
    ///     Docking ports of the station this console sits on, for the client-side station map.
    /// </summary>
    public readonly List<ShipyardDockState> Docks;

    /// <summary>
    ///     Station dock the linked active shuttle is currently docked to, if any.
    /// </summary>
    public readonly NetEntity? CurrentDock;

    /// <summary>
    ///     Deflated+base64 YAML of the parked shuttle grid, for the client-side preview.
    /// </summary>
    public readonly string? PreviewMapData;

    public ShuttleParkingConsoleInterfaceState(
        bool isTargetIdPresent,
        bool hasActiveShuttle,
        bool hasParkedShuttle,
        string? shuttleName,
        List<ShipyardDockState>? docks = null,
        NetEntity? currentDock = null,
        string? previewMapData = null)
    {
        IsTargetIdPresent = isTargetIdPresent;
        HasActiveShuttle = hasActiveShuttle;
        HasParkedShuttle = hasParkedShuttle;
        ShuttleName = shuttleName;
        Docks = docks ?? new List<ShipyardDockState>();
        CurrentDock = currentDock;
        PreviewMapData = previewMapData;
    }
}
