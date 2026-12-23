using Content.Client._NF.Bank.UI;
using Content.Shared._NF.Bank.BUI;
using Content.Shared._NF.Bank.Events;
using Robust.Client.UserInterface;

namespace Content.Client.Cargo.BUI;

public sealed class BankATMMenuBoundUserInterface : BoundUserInterface
{
    private BankATMMenu? _menu;

    public BankATMMenuBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey) {}

    protected override void Open()
    {
        base.Open();

        if (_menu == null)
        {
            _menu = this.CreateWindow<BankATMMenu>();
            _menu.WithdrawRequest += OnWithdraw;
            _menu.DepositRequest += OnDeposit;
            _menu.StoragePutRequest += OnStoragePut;
            _menu.StorageTakeRequest += OnStorageTake;
        }
    }

    private void OnWithdraw()
    {
        if (_menu?.Amount is not int amount)
            return;

        SendMessage(new BankWithdrawMessage(amount));
    }

    private void OnDeposit()
    {
        SendMessage(new BankDepositMessage());
    }

    private void OnStoragePut(int cellIndex)
    {
        SendMessage(new BankStoragePutMessage(cellIndex));
    }

    private void OnStorageTake(int cellIndex)
    {
        SendMessage(new BankStorageTakeMessage(cellIndex));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not BankATMMenuInterfaceState bankState)
            return;

        _menu?.SetEnabled(bankState.Enabled);
        _menu?.SetBalance(bankState.Balance);
        _menu?.SetDeposit(bankState.Deposit);

        // Legacy withdraw/deposit states carry no cells; keep the last known list then.
        if (bankState.Cells.Count > 0)
            _menu?.SetCells(bankState.Cells, bankState.Enabled);
    }
}
