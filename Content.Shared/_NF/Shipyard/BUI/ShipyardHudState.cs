using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.BUI;

/// <summary>
///     Per-vessel catalog metadata for the tactical shipyard menu (limits/availability/price).
/// </summary>
[Serializable, NetSerializable]
public sealed class ShipyardCatalogEntryState
{
    public string VesselId = string.Empty;
    public int Price;
    /// <summary>Remaining listings for this vessel; -1 means unlimited/unrestricted.</summary>
    public int LimitLeft = -1;
    /// <summary>Total listings for this vessel; -1 means unlimited/unrestricted.</summary>
    public int LimitTotal = -1;
    public bool Available = true;
    public string UnavailableReason = string.Empty;
}

/// <summary>
///     Registered (deed) shuttle snapshot and availability of shipyard service actions.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShipyardOwnedShuttleState
{
    public bool HasDeed;
    public string Name = string.Empty;
    public string ClassId = string.Empty;
    public bool IsParked;
    public bool CanSell;
    public bool CanRename;
    public bool CanDetach;
    public bool CanResaveBlueprint;
    public bool CanInstantRepair;
    public int InstantRepairCost;
    public int BlueprintSaveCost;
    public string RenameReason = string.Empty;
    public string DetachReason = string.Empty;
    public string BlueprintReason = string.Empty;
    public string RepairReason = string.Empty;
}
