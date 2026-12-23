using Content.Shared.Holopad;

namespace Content.Server.Holopad;

/// <summary>
/// LuaM: shows the given user through every holopad this one is connected to, or nobody.
/// Ported from Monolith-DS as a partial over the existing LinkHolopadToUser.
/// </summary>
public sealed partial class HolopadSystem
{
    public void SetHolopadUser(Entity<HolopadComponent> holopad, EntityUid? user)
    {
        LinkHolopadToUser(holopad, user);
    }
}
