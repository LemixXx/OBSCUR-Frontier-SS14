// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: uses this fork's UpdateSprite(Entity<HumanoidAppearanceComponent, SpriteComponent>) signature.
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;

namespace Content.Client.Humanoid;

public sealed partial class HumanoidAppearanceSystem
{
    /// <summary>Rebuild a local announcement doll after restoring its full appearance snapshot.</summary>
    public void RefreshAnnouncementAppearance(Entity<HumanoidAppearanceComponent> doll)
    {
        if (!IsClientSide(doll.Owner))
            return;
        UpdateSprite((doll.Owner, doll.Comp, Comp<SpriteComponent>(doll.Owner)));
    }
}
