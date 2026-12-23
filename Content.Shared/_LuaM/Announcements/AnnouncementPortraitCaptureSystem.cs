// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: ToggleableClothing in this fork does not store replaced headwear containers,
// so equipped suit helmets are captured as the visible headwear.
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Inventory;

namespace Content.Shared._LuaM.Announcements;

/// <summary>Copies visible appearance without changing the speaker or reading carried storage.</summary>
public sealed partial class AnnouncementPortraitCaptureSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;

    public AnnouncementPortraitSnapshot? Capture(EntityUid? speaker)
    {
        if (speaker is not { } uid || !Exists(uid) ||
            !TryComp<HumanoidAppearanceComponent>(uid, out var appearance))
            return null;

        var snapshot = new AnnouncementPortraitSnapshot
        {
            Name = Name(uid),
            Prototype = MetaData(uid).EntityPrototype?.ID ?? string.Empty,
            Species = appearance.Species.Id,
            Sex = appearance.Sex,
            Gender = appearance.Gender,
            Age = appearance.Age,
            SkinColor = appearance.SkinColor,
            EyeColor = appearance.EyeColor,
            Markings = new MarkingSet(appearance.MarkingSet),
            CustomBaseLayers = new(appearance.CustomBaseLayers),
            PermanentlyHidden = new(appearance.PermanentlyHidden),
        };

        if (!_inventory.TryGetSlots(uid, out var slots))
            return snapshot;

        foreach (var slot in slots)
        {
            // Pockets, suit storage and hidden utility slots are not worn visual clothing.
            if ((slot.SlotFlags & (SlotFlags.POCKET | SlotFlags.SUITSTORAGE | SlotFlags.WALLET | SlotFlags.PREVENTEQUIP)) != 0 ||
                !_inventory.TryGetSlotEntity(uid, slot.Name, out var item))
                continue;

            var clothingUid = item.Value;
            if (!TryComp<ClothingComponent>(clothingUid, out var clothing) ||
                (clothing.Slots & slot.SlotFlags) == 0 ||
                MetaData(clothingUid).EntityPrototype is not { } prototype)
                continue;

            snapshot.Equipment.Add(new AnnouncementPortraitItem
            {
                Slot = slot.Name,
                Prototype = prototype.ID,
                EquippedPrefix = clothing.EquippedPrefix,
            });
        }

        return snapshot;
    }
}
