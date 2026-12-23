using Robust.Shared.Serialization;

namespace Content.Shared._NF.Bank.Events;

/// <summary>
///     Raised on a client bank storage put request: store the item held in the active
///     hand into the given (free) cell. Validation happens server-side.
/// </summary>
[Serializable, NetSerializable]
public sealed class BankStoragePutMessage : BoundUserInterfaceMessage
{
    public int CellIndex;

    public BankStoragePutMessage(int cellIndex)
    {
        CellIndex = cellIndex;
    }
}

/// <summary>
///     Raised on a client bank storage take request: retrieve the item from the given
///     cell into a free hand (or onto the floor next to the player).
/// </summary>
[Serializable, NetSerializable]
public sealed class BankStorageTakeMessage : BoundUserInterfaceMessage
{
    public int CellIndex;

    public BankStorageTakeMessage(int cellIndex)
    {
        CellIndex = cellIndex;
    }
}
