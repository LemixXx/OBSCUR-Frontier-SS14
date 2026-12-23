using Content.Shared.Holopad;

namespace Content.Client.Holopad;

/// <summary>
/// LuaM: rebuilds the sprite of a hologram that is only drawn through a UI (the HoloComms window).
/// In the world this happens before every draw. Ported from Monolith-DS as a partial so the
/// upstream HolopadSystem file stays untouched.
/// </summary>
public sealed partial class HolopadSystem
{
    public void RefreshHologram(Entity<HolopadHologramComponent> hologram)
    {
        UpdateHologramSprite(hologram.Owner, hologram.Comp.LinkedEntity);
    }
}
