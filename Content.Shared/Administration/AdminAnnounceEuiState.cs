using Content.Shared._LuaM.Announcements; // LuaM
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration
{
    public enum AdminAnnounceType
    {
        Station,
        Server,
        Antag, // Frontier
    }

    // LuaM-start: screen announcement presentation options (ported from Monolith-DS, without faction styles).
    public static class AdminAnnounceStyles
    {
        // Frontier: TSF/Vanguard/USSP artwork is not shipped and falls back to System in the card renderer.
        public static bool IsAvailable(ScreenAnnouncementStyle style) => style is not (
            ScreenAnnouncementStyle.Tsf or ScreenAnnouncementStyle.Vanguard or ScreenAnnouncementStyle.Ussp);
    }

    // LuaM: portrait sources are resolved and validated by the server.
    [Serializable, NetSerializable]
    public enum AdminAnnouncePortraitMode : byte
    {
        None,
        Self,
        Entity,
    }
    // LuaM-end

    [Serializable, NetSerializable]
    public sealed class AdminAnnounceEuiState : EuiStateBase
    {
        public string ErrorMessage = string.Empty; // LuaM
    }

    public static class AdminAnnounceEuiMsg
    {
        [Serializable, NetSerializable]
        public sealed class DoAnnounce : EuiMessageBase
        {
            public bool CloseAfter;
            public string Announcer = default!;
            public string Announcement = default!;
            public AdminAnnounceType AnnounceType;
            // LuaM-start
            public ScreenAnnouncementStyle ScreenStyle = ScreenAnnouncementStyle.System;
            public AdminAnnouncePortraitMode PortraitMode;
            public string PortraitEntity = string.Empty;
            public string PortraitName = string.Empty;
            public bool PlaySound = true;
            // LuaM-end
        }
    }
}
