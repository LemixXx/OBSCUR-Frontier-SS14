using Content.Shared._WG.PlanetMap;
using Robust.Shared.Maths;

namespace Content.Client._WG.PlanetMap;

/// <summary>
/// Colours for the stylised planet map (terrain, roads, landing ring, sites),
/// shared by the world overlay on orbit/air layers and the shuttle console
/// MAP/NAV scopes. Muted so the map reads under HUD symbology instead of
/// competing with the terrain itself at ground level.
/// </summary>
public static class WGPlanetMapColors
{
    /// <summary>Base colour of one terrain ground kind.</summary>
    public static Color GroundColor(WGPlanetMapGround ground)
    {
        return ground switch
        {
            WGPlanetMapGround.Outside => Color.Transparent,
            WGPlanetMapGround.Void => Color.FromHex("#14181F"),
            WGPlanetMapGround.Grass => Color.FromHex("#527A3E"),
            WGPlanetMapGround.Dry => Color.FromHex("#B49B62"),
            WGPlanetMapGround.Snow => Color.FromHex("#D9E6EF"),
            WGPlanetMapGround.Rock => Color.FromHex("#7D766B"),
            WGPlanetMapGround.Vegetation => Color.FromHex("#2F6B45"),
            WGPlanetMapGround.Formation => Color.FromHex("#8F7358"),
            WGPlanetMapGround.Water => Color.FromHex("#2F6FB4"),
            WGPlanetMapGround.Lava => Color.FromHex("#E85D26"),
            WGPlanetMapGround.Plasma => Color.FromHex("#B45CE0"),
            WGPlanetMapGround.Flesh => Color.FromHex("#A84B63"),
            _ => Color.Gray,
        };
    }

    /// <summary>The world's base colour (its most common ground), drawn under every patch.</summary>
    public static Color BaseColor(WGPlanetMapTerrain? terrain)
    {
        if (terrain == null)
            return GroundColor(WGPlanetMapGround.Grass);

        return terrain.Base == WGPlanetMapGround.Outside
            ? GroundColor(WGPlanetMapGround.Void)
            : GroundColor(terrain.Base);
    }

    /// <summary>Pale atmosphere rim round the world's edge.</summary>
    public static readonly Color AtmosphereRim = Color.FromHex("#86CDEE");

    /// <summary>Landing-zone ring round the world's centre.</summary>
    public static readonly Color Landing = Color.FromHex("#62E07F");

    /// <summary>Road centreline.</summary>
    public static readonly Color Road = Color.FromHex("#CBB27F");

    /// <summary>Road shoulder under the centreline.</summary>
    public static readonly Color Shoulder = Color.FromHex("#6B5F4C");

    /// <summary>Footpath dashes.</summary>
    public static readonly Color Trail = Color.FromHex("#D8CF9F");

    /// <summary>Tunnel strip.</summary>
    public static readonly Color Tunnel = Color.FromHex("#454B57");

    /// <summary>Unidentified site signal.</summary>
    public static readonly Color SiteUnknown = Color.FromHex("#D8DEE8");

    /// <summary>City / cargo depot site, visible from orbit.</summary>
    public static readonly Color SiteCity = Color.FromHex("#F2B84B");

    /// <summary>Colour of one site marker by kind.</summary>
    public static Color SiteColor(WGPlanetMapSiteKind kind)
    {
        return kind switch
        {
            WGPlanetMapSiteKind.City or WGPlanetMapSiteKind.Depot => SiteCity,
            WGPlanetMapSiteKind.Unknown => SiteUnknown,
            _ => Color.FromHex("#BFE3F2"),
        };
    }
}
