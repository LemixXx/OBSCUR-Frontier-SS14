using Robust.Shared.Serialization;

namespace Content.Shared._NF.Bank.BUI;

[NetSerializable, Serializable]
public sealed class BankATMMenuInterfaceState : BoundUserInterfaceState
{
    /// <summary>
    /// bank balance of the character using the atm
    /// </summary>
    public int Balance;

    /// <summary>
    /// are the buttons enabled
    /// </summary>
    public bool Enabled;

    /// <summary>
    /// how much cash is inserted
    /// </summary>
    public int Deposit;

    /// <summary>
    /// Bank storage cells of the character using the ATM (empty in legacy states
    /// sent by withdraw/deposit handlers; the client keeps its last known list then).
    /// </summary>
    public List<BankStorageCellInfo> Cells = new();

    public BankATMMenuInterfaceState(int balance, bool enabled, int deposit)
    {
        Balance = balance;
        Enabled = enabled;
        Deposit = deposit;
    }
}
