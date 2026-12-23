using Content.Shared._NF.Shipyard.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.BUI;

[NetSerializable, Serializable]
public sealed class ShipyardConsoleInterfaceState : BoundUserInterfaceState
{
    public int Balance;
    public readonly bool AccessGranted;
    public readonly string? ShipDeedTitle;
    public int ShipSellValue;
    public readonly bool IsTargetIdPresent;
    public readonly byte UiKey;
    public readonly List<ProtoId<ShuttleAtmospherePrototype>>? AtmosPrototypes;

    public readonly (List<string> available, List<string> unavailable) ShipyardPrototypes;
    public readonly string ShipyardName;
    public readonly bool FreeListings;
    public readonly float SellRate;
    public readonly List<ShipyardDockState> Docks;
    public readonly ProtoId<VesselPrototype>? SelectedVessel;
    /// <summary>Deflated+base64 shuttle map YAML used by the client-side shipyard preview.</summary>
    public readonly string? PreviewMapData;

    // OBSCUR tactical shipyard menu snapshot.
    public readonly List<ShipyardCatalogEntryState> Catalog;
    public readonly ShipyardOwnedShuttleState OwnedShuttle;

    public ShipyardConsoleInterfaceState(
        int balance,
        bool accessGranted,
        string? shipDeedTitle,
        int shipSellValue,
        bool isTargetIdPresent,
        byte uiKey,
        (List<string> available, List<string> unavailable) shipyardPrototypes,
        string shipyardName,
        bool freeListings,
        float sellRate,
        List<ProtoId<ShuttleAtmospherePrototype>>? atmosPrototypes,
        List<ShipyardDockState>? docks = null,
        ProtoId<VesselPrototype>? selectedVessel = null,
        string? previewMapData = null,
        List<ShipyardCatalogEntryState>? catalog = null,
        ShipyardOwnedShuttleState? ownedShuttle = null)
    {
        Balance = balance;
        AccessGranted = accessGranted;
        ShipDeedTitle = shipDeedTitle;
        ShipSellValue = shipSellValue;
        IsTargetIdPresent = isTargetIdPresent;
        UiKey = uiKey;
        ShipyardPrototypes = shipyardPrototypes;
        ShipyardName = shipyardName;
        FreeListings = freeListings;
        SellRate = sellRate;
        AtmosPrototypes = atmosPrototypes;
        Docks = docks ?? new List<ShipyardDockState>();
        SelectedVessel = selectedVessel;
        PreviewMapData = previewMapData;
        Catalog = catalog ?? new List<ShipyardCatalogEntryState>();
        OwnedShuttle = ownedShuttle ?? new ShipyardOwnedShuttleState();
    }
}
