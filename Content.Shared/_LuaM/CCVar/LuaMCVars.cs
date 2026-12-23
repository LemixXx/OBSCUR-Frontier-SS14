// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: only the CVars needed by the ported features are kept.
using Robust.Shared.Configuration;

namespace Content.Shared._LuaM.CCVar;

[CVarDefs]
public sealed class LuaMCVars
{
    public static readonly CVarDef<bool> BloodEffects =
        CVarDef.Create("luam.blood_effects", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    // LuaM: bank transfers (YUPI) and delivery payouts. Replaces Monolith's _Mono CVar DepositEnabled.
    public static readonly CVarDef<bool> DepositsEnabled =
        CVarDef.Create("luam.deposits_enabled", true, CVar.SERVER | CVar.REPLICATED);

    // LuaM: delivery cartridge favorites, stored on the client.
    public static readonly CVarDef<string> DeliveryFavorites =
        CVarDef.Create("luam.delivery_favorites", string.Empty, CVar.ARCHIVE | CVar.CLIENTONLY);

    // LuaM: throw sweep (fast thrown items hitting walls) and shuttle impact throw speed cap.
    public static readonly CVarDef<float> ThrowSweepSpeed =
        CVarDef.Create("luam.throw_sweep_speed", 6f, CVar.SERVERONLY);

    public static readonly CVarDef<float> ImpactThrowMax =
        CVarDef.Create("luam.impact_throw_max", 12f, CVar.SERVERONLY);

    // LuaM: screen announcements (ported from Monolith-DS). Client-side layout and audio settings.
    public const float DefaultScreenAnnouncementX = 0.5f;
    public const float DefaultScreenAnnouncementY = 0.024074074f;
    public const float DefaultLocationAnnouncementX = 0.5f;
    public const float DefaultLocationAnnouncementY = 0.11203704f;

    public static readonly CVarDef<float> ScreenAnnouncementScale =
        CVarDef.Create("luam.screen_announcement_scale", 1f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> ScreenAnnouncementsEnabled =
        CVarDef.Create("luam.screen_announcements_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> ScreenAnnouncementX =
        CVarDef.Create("luam.screen_announcement_x", DefaultScreenAnnouncementX, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> ScreenAnnouncementY =
        CVarDef.Create("luam.screen_announcement_y", DefaultScreenAnnouncementY, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<int> ScreenAnnouncementAlignment =
        CVarDef.Create("luam.screen_announcement_alignment", 1, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> LocationAnnouncementScale =
        CVarDef.Create("luam.location_announcement_scale", 1f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<int> LocationAnnouncementAlignment =
        CVarDef.Create("luam.location_announcement_alignment", 1, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> LocationAnnouncementX =
        CVarDef.Create("luam.location_announcement_x", DefaultLocationAnnouncementX, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> LocationAnnouncementY =
        CVarDef.Create("luam.location_announcement_y", DefaultLocationAnnouncementY, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> AnnouncementVolume =
        CVarDef.Create("luam.announcement_volume", 1f, CVar.ARCHIVE | CVar.CLIENTONLY);

    // LuaM: round intro splash on joining the round (ported from Monolith-DS).
    public static readonly CVarDef<bool> RoundIntroEnabled =
        CVarDef.Create("luam.round_intro_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    // LuaM: RP panel (ported from Monolith-DS). Replicated so the server can honor the player's toggle.
    public static readonly CVarDef<bool> RpPanelEnabled =
        CVarDef.Create("luam.rp_panel_enabled", true, CVar.CLIENT | CVar.ARCHIVE | CVar.REPLICATED);

    public static readonly CVarDef<bool> RpLungeEnabled =
        CVarDef.Create("luam.rp_lunge_enabled", true, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<string> RpFavoriteInteractions =
        CVarDef.Create("luam.rp_favorite_interactions", string.Empty, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> OffPlanetDormancy =
        CVarDef.Create("luam.off_planet_dormancy", false, CVar.SERVERONLY);

    // LuaM/Wolfgate: Z-level mechanics and planet networks (ported with the CE ZLevels / WG Planets layer).
    public static readonly CVarDef<bool> ZLevelsGridNetworks =
        CVarDef.Create("luam.zlevels_grid_networks", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> PlanetNetworks =
        CVarDef.Create("luam.planet_networks", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> PlanetVerda =
        CVarDef.Create("luam.planet_verda", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float> ZLevelOffset =
        CVarDef.Create("luam.zlevel_offset", 0.70f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> ZLevelShadow =
        CVarDef.Create("luam.zlevel_shadow", 0.6f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> ZLevelBlur =
        CVarDef.Create("luam.zlevel_blur", 0.4f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> RoofIndoorLight =
        CVarDef.Create("luam.roof_indoor_light", 0f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<string> PlanetClockPosition =
        CVarDef.Create("luam.planet_clock_pos", "", CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> MouseWheelZoom =
        CVarDef.Create("luam.mouse_wheel_zoom", true, CVar.ARCHIVE | CVar.CLIENTONLY);
}
