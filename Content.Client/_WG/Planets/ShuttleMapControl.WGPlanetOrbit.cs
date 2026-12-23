using System.Numerics;
using Content.Client._WG.PlanetMap;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._WG.PlanetMap;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Wave K orbit visibility (MAP): on a planet network's layers — orbit and
/// atmosphere included — the sector plot used to be the empty space backdrop,
/// because <see cref="DrawStarSystem"/> only knows sector maps. This draws the
/// world's sampled terrain map (base disc, patches, roads, landing ring,
/// sites) in the console's world frame instead, under the HUD objects and
/// grid layer. Sector maps are untouched: their bodies keep the Wave J/K
/// shader discs and edge markers.
/// </summary>
public sealed partial class ShuttleMapControl
{
    private WGPlanetMapResolver? _wgMapResolver;
    private readonly WGPlanetMapMeshCache _wgMapMeshes = new();
    private readonly List<Vector2> _wgMapScratch = new();

    /// <summary>Draws the planet under the console plot; no-op off planet networks and on sector maps.</summary>
    private void DrawWgPlanetTerrainMap(DrawingHandleScreen handle, EntityUid viewedMapUid)
    {
        if (ViewingMap == MapId.Nullspace || PixelSize.X <= 0 || PixelSize.Y <= 0 || MinimapScale <= 0f)
            return;

        if (EntManager.HasComponent<StarSystemMapComponent>(viewedMapUid))
            return;

        _wgMapResolver ??= new WGPlanetMapResolver(EntManager);
        var resolved = _wgMapResolver.TryResolve(viewedMapUid, out _, out var mapComp, out var orbit);

        Vector2 centre;
        float radius;
        if (resolved && mapComp != null)
        {
            if (!_wgMapResolver.TryGetBounds(viewedMapUid, mapComp, orbit, out centre, out radius))
                return;
        }
        else if (!_wgMapResolver.TryGetBounds(viewedMapUid, null, orbit, out centre, out radius))
        {
            return;
        }

        var matty = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);
        var viewBox = new Box2(Offset - WorldRangeVector, Offset + WorldRangeVector);
        var centreScreen = WorldToScreen(matty, centre);
        var radiusPx = radius * MinimapScale;

        if (mapComp != null)
        {
            _wgMapMeshes.Ensure(mapComp);
            DrawWgTerrainScreen(handle, matty, viewBox, mapComp);
        }
        else
        {
            DrawWgBoundsDiscScreen(handle, matty, centre, radius);
        }

        // Atmosphere rim and landing ring read at any zoom the disc is on screen at.
        if (radiusPx > 0f && radiusPx < PixelSize.Length * 2f)
            handle.DrawCircle(centreScreen, radiusPx, WGPlanetMapColors.AtmosphereRim.WithAlpha(0.6f), filled: false);

        if (mapComp != null && mapComp.LandingRadius > 0f)
        {
            var landingPx = mapComp.LandingRadius * MinimapScale;
            if (landingPx > 6f && landingPx < PixelSize.Length * 2f)
            {
                handle.DrawCircle(centreScreen, landingPx, WGPlanetMapColors.Landing.WithAlpha(0.35f), filled: false);
                var label = Loc.GetString("wg-planet-map-landing");
                var labelPos = new Vector2(
                    centreScreen.X,
                    centreScreen.Y - landingPx - 4f);
                var dims = handle.GetDimensions(HudFont, label, 1f);
                labelPos = new Vector2(
                    Math.Clamp(labelPos.X - dims.X / 2f, 4f, MathF.Max(4f, PixelSize.X - dims.X - 4f)),
                    Math.Clamp(labelPos.Y - dims.Y, 4f, MathF.Max(4f, PixelSize.Y - dims.Y - 4f)));
                ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, label, 1f, WGPlanetMapColors.Landing);
            }
        }

        // Centre caption: map name plus range to the centre, so it is obvious
        // which way (and how far) the world lies even when its disc fills the plot.
        var caption = string.Empty;
        if (EntManager.TryGetComponent<MetaDataComponent>(viewedMapUid, out var meta)
            && !string.IsNullOrWhiteSpace(meta.EntityName))
        {
            caption = meta.EntityName;
        }

        if (_shuttleEntity is { } shuttle
            && EntManager.TryGetComponent<TransformComponent>(shuttle, out var shuttleXform))
        {
            var shuttlePos = _xformSystem.GetWorldPosition(shuttleXform);
            var centreDistance = Vector2.Distance(shuttlePos, centre);
            var distText = Loc.GetString("wg-orbit-visibility-centre",
                ("distance", HudMapFormat.Distance(centreDistance)));
            caption = caption.Length == 0 ? distText : $"{caption} · {distText}";
        }

        if (caption.Length > 0
            && centreScreen.X > -80f && centreScreen.Y > -80f
            && centreScreen.X < PixelSize.X + 80f && centreScreen.Y < PixelSize.Y + 80f)
        {
            var clamped = new Vector2(
                Math.Clamp(centreScreen.X, 40f, MathF.Max(40f, PixelSize.X - 40f)),
                Math.Clamp(centreScreen.Y, 24f, MathF.Max(24f, PixelSize.Y - 24f)));
            var dims = handle.GetDimensions(HudFont, caption, 1f);
            ShuttleHudStyle.DrawBackdropLabel(handle, HudFont,
                new Vector2(clamped.X - dims.X / 2f, clamped.Y + 14f), caption, 1f, ShuttleHudStyle.Text);
        }
    }

    /// <summary>Sampled terrain on the console plot: base disc, patches, roads, landing ring, sites.</summary>
    private void DrawWgTerrainScreen(DrawingHandleScreen handle, Matrix3x2 matty, Box2 viewBox, WGPlanetMapComponent mapComp)
    {
        if (_wgMapMeshes.Disc.Length > 0)
        {
            TransformTrisToScreen(matty, _wgMapMeshes.Disc);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgMapScratch,
                WGPlanetMapColors.BaseColor(mapComp.Terrain).WithAlpha(0.95f));
        }

        foreach (var patch in _wgMapMeshes.Patches)
        {
            if (!patch.Bounds.Intersects(viewBox))
                continue;

            TransformTrisToScreen(matty, patch.Triangles);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgMapScratch,
                WGPlanetMapColors.GroundColor(patch.Ground).WithAlpha(0.95f));
        }

        foreach (var line in _wgMapMeshes.LineMeshes)
        {
            if (!line.Bounds.Intersects(viewBox))
                continue;

            TransformTrisToScreen(matty, line.Triangles);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgMapScratch, WgLineColor(line));
        }

        if (_wgMapMeshes.LandingRing.Count > 0)
        {
            TransformTrisToScreen(matty, _wgMapMeshes.LandingRing);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgMapScratch,
                WGPlanetMapColors.Landing.WithAlpha(0.9f));
        }

        DrawWgSitesScreen(handle, matty, viewBox, mapComp);
    }

    /// <summary>Bounds-only fallback disc while the terrain has not been sampled.</summary>
    private void DrawWgBoundsDiscScreen(DrawingHandleScreen handle, Matrix3x2 matty, Vector2 centre, float radius)
    {
        var disc = WGPlanetMapMesh.Disc(centre, radius, 72);
        TransformTrisToScreen(matty, disc);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgMapScratch,
            WGPlanetMapColors.GroundColor(WGPlanetMapGround.Grass).WithAlpha(0.85f));
    }

    private void DrawWgSitesScreen(DrawingHandleScreen handle, Matrix3x2 matty, Box2 viewBox, WGPlanetMapComponent mapComp)
    {
        foreach (var site in mapComp.Sites)
        {
            var pos = new Vector2(site.Position.X + 0.5f, site.Position.Y + 0.5f);
            if (!viewBox.Contains(pos))
                continue;

            var screen = WorldToScreen(matty, pos);
            var color = WGPlanetMapColors.SiteColor(site.Kind);
            var size = site.Kind == WGPlanetMapSiteKind.City ? 8f : 5f;
            _wgMapScratch.Clear();
            _wgMapScratch.Add(screen + new Vector2(0f, -size));
            _wgMapScratch.Add(screen + new Vector2(size, 0f));
            _wgMapScratch.Add(screen + new Vector2(0f, size));
            _wgMapScratch.Add(screen + new Vector2(-size, 0f));
            handle.DrawPrimitives(DrawPrimitiveTopology.LineLoop, _wgMapScratch, color);

            if (site.Kind == WGPlanetMapSiteKind.Unknown)
            {
                var text = Loc.GetString("wg-planet-map-unknown");
                var dims = handle.GetDimensions(HudFont, text, 1f);
                handle.DrawString(HudFont, screen - new Vector2(dims.X / 2f, size + dims.Y + 2f), text, 1f, color);
            }
            else if (!string.IsNullOrEmpty(site.Name) && Loc.TryGetString(site.Name, out var siteName))
            {
                ShuttleHudStyle.DrawBackdropLabel(handle, HudFont,
                    screen + new Vector2(-handle.GetDimensions(HudFont, siteName, 1f).X / 2f, size + 3f),
                    siteName, 1f, color);
            }
        }
    }

    private void TransformTrisToScreen(Matrix3x2 matty, IReadOnlyList<Vector2> worldTriangles)
    {
        _wgMapScratch.Clear();
        foreach (var vertex in worldTriangles)
            _wgMapScratch.Add(WorldToScreen(matty, vertex));
    }

    private static Color WgLineColor(WGPlanetMapMeshCache.LineMesh line)
    {
        if (line.Shoulder)
            return WGPlanetMapColors.Shoulder.WithAlpha(0.85f);

        return line.Kind switch
        {
            WGPlanetMapLineKind.Road => WGPlanetMapColors.Road.WithAlpha(0.9f),
            WGPlanetMapLineKind.Trail => WGPlanetMapColors.Trail.WithAlpha(0.75f),
            _ => WGPlanetMapColors.Tunnel.WithAlpha(0.9f),
        };
    }
}
