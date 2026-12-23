using Content.Client._NF.Shipyard.UI;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._NF.Shipyard.Events;
using Content.Shared._NF.Shipyard.Prototypes;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Client._NF.Shipyard.BUI;

public sealed class ShipyardConsoleBoundUserInterface : BoundUserInterface
{
    private ShipyardConsoleMenu? _menu;
    public int Balance { get; private set; }

    public int? ShipSellValue { get; private set; }

    public ShipyardConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        if (_menu == null)
        {
            _menu = this.CreateWindow<ShipyardConsoleMenu>();
            _menu.OnOrderApproved += ApproveOrder;
            _menu.OnVesselSelected += vessel => SendMessage(new ShipyardConsoleSelectVesselMessage(vessel));
            _menu.OnSellShip += SellShip;
            _menu.OnRenameShip += name => SendMessage(new ShipyardConsoleRenameMessage(name));
            _menu.OnResaveBlueprint += () => SendMessage(new ShipyardConsoleResaveBlueprintMessage());
            _menu.OnInstantRepair += () => SendMessage(new ShipyardConsoleInstantRepairMessage());
            _menu.OnDetachDeed += () => SendMessage(new ShipyardConsoleDetachDeedMessage());
            _menu.TargetIdButton.OnPressed += _ => SendMessage(new ItemSlotButtonPressedEvent("ShipyardConsole-targetId"));
        }
    }

    private void Populate(List<string> availablePrototypes, List<string> unavailablePrototypes, bool freeListings, bool validId, List<ProtoId<ShuttleAtmospherePrototype>>? atmospheres)
    {
        if (_menu == null)
            return;

        _menu.PopulateProducts(availablePrototypes, unavailablePrototypes, freeListings, validId);
        _menu.PopulateCategories(availablePrototypes, unavailablePrototypes);
        _menu.PopulateClasses(availablePrototypes, unavailablePrototypes);
        _menu.PopulateEngines(availablePrototypes, unavailablePrototypes);
        _menu.PopulateAtmos(atmospheres);
        _menu.PopulateSortByTypes();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not ShipyardConsoleInterfaceState cState)
            return;

        Balance = cState.Balance;
        ShipSellValue = cState.ShipSellValue;
        Populate(
            cState.ShipyardPrototypes.available,
            cState.ShipyardPrototypes.unavailable,
            cState.FreeListings,
            cState.IsTargetIdPresent,
            cState.AtmosPrototypes
        );
        _menu?.UpdateState(cState);
    }

    private void ApproveOrder(ShipyardConsoleMenu.OrderApprovedEventArgs args)
    {
        SendMessage(new ShipyardConsolePurchaseMessage(args.Vessel, args.Atmosphere, args.Dock));
    }

    private void SellShip()
    {
        SendMessage(new ShipyardConsoleSellMessage());
    }
}
