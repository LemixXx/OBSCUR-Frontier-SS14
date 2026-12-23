using Content.Client._NF.Shipyard.UI;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._NF.Shipyard.Events;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.Client._NF.Shipyard.BUI;

public sealed class ShuttleParkingConsoleBoundUserInterface : BoundUserInterface
{
    private ShuttleParkingConsoleMenu? _menu;

    public ShuttleParkingConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        if (_menu == null)
        {
            _menu = this.CreateWindow<ShuttleParkingConsoleMenu>();
            _menu.OnParkRequested += ParkShuttle;
            _menu.OnRetrieveRequested += RetrieveShuttle;
            _menu.TargetIdButton.OnPressed += _ => SendMessage(new ItemSlotButtonPressedEvent("ParkingConsole-targetId"));
        }
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not ShuttleParkingConsoleInterfaceState parkingState)
            return;

        _menu?.UpdateState(parkingState);
    }

    private void ParkShuttle(NetEntity? dock)
    {
        SendMessage(new ShuttleParkingConsoleParkMessage(dock));
    }

    private void RetrieveShuttle(NetEntity? dock)
    {
        SendMessage(new ShuttleParkingConsoleRetrieveMessage(dock));
    }
}
