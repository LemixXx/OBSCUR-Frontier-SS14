using Content.Shared.Containers.ItemSlots;
using Content.Shared._NF.Shipyard.Components;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard;

[NetSerializable, Serializable]
public enum ShuttleParkingConsoleUiKey : byte
{
    Parking
}

public abstract partial class SharedShuttleParkingSystem : EntitySystem
{
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, ComponentRemove>(OnComponentRemove);
    }

    private void OnComponentInit(EntityUid uid, ShuttleParkingConsoleComponent component, ComponentInit args)
    {
        _itemSlotsSystem.AddItemSlot(uid, ShuttleParkingConsoleComponent.TargetIdCardSlotId, component.TargetIdSlot);
    }

    private void OnComponentRemove(EntityUid uid, ShuttleParkingConsoleComponent component, ComponentRemove args)
    {
        _itemSlotsSystem.RemoveItemSlot(uid, component.TargetIdSlot);
    }
}
