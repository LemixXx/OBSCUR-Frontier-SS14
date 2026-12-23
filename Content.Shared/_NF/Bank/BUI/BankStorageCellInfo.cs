using Robust.Shared.Serialization;

namespace Content.Shared._NF.Bank.BUI;

/// <summary>
///     Snapshot of a single bank storage cell for the ATM menu: whether it is occupied
///     and the display name of the stored item (captured at store time).
/// </summary>
[NetSerializable, Serializable]
public sealed class BankStorageCellInfo
{
    public int CellIndex;
    public bool Occupied;
    public string? ItemName;

    public BankStorageCellInfo(int cellIndex, bool occupied, string? itemName)
    {
        CellIndex = cellIndex;
        Occupied = occupied;
        ItemName = itemName;
    }
}
