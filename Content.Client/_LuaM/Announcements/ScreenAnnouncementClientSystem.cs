// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: OverwatchAnnouncementEvent routing is not ported.
using Content.Shared._LuaM.Announcements;
using Robust.Client.UserInterface;

namespace Content.Client._LuaM.Announcements;

public sealed partial class ScreenAnnouncementClientSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<ScreenAnnouncementEvent>(OnAnnouncement);
    }

    private void OnAnnouncement(ScreenAnnouncementEvent args) =>
        _ui.GetUIController<ScreenAnnouncementUIController>().Enqueue(args);

    public override void Shutdown()
    {
        _ui.GetUIController<ScreenAnnouncementUIController>().Clear();
        base.Shutdown();
    }
}
