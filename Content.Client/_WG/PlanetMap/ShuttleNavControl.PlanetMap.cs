using System.Numerics;
using Content.Client._WG.PlanetMap;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._WG.PlanetMap;
using Robust.Client.Graphics;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// The planet under the radar: on a planet network's layers the local scope
/// used to be empty, because the sector star-system layer only draws on
/// sector maps (Wave L keeps it there, capped) and the planet body is not a
/// grid on this map. This draws the network's sampled terrain map
/// (<see cref="WGPlanetMapComponent"/>) in the radar's world frame under the
/// contacts — base disc, patches, roads, dashed landing ring, sites — plus a
/// centre/edge range cue clamped to the scope edge when the centre itself is
/// off it, so the way down is readable at a glance. Sector maps keep their
/// HUD planet discs (Wave J/K); this layer never draws there.
/// </summary>
public partial class ShuttleNavControl
{
    /// <summary>Wave K orbit visibility: the planet terrain layer on the local radar (the Map toggle UI is not wired yet).</summary>
    public bool ShowWgPlanetMap = true;

    private WGPlanetMapResolver? _wgPlanetResolver;
    private readonly WGPlanetMapMeshCache _wgPlanetMeshes = new();
    private readonly List<Vector2> _wgPlanetScratch = new();

    /// <summary>Draws the planet terrain under the radar contacts; no-op off planet networks and on sector maps.</summary>
    private void DrawWgPlanetMap(DrawingHandleScreen handle, Matrix3x2 worldToView, Vector2 ownMapPos, MapId ownMapId)
    {
        if (!ShowWgPlanetMap || ownMapId == MapId.Nullspace || PixelSize.X <= 0 || PixelSize.Y <= 0)
            return;

        var mapUid = _maps.GetMapOrInvalid(ownMapId);
        if (mapUid == EntityUid.Invalid || EntManager.HasComponent<StarSystemMapComponent>(mapUid))
            return;

        _wgPlanetResolver ??= new WGPlanetMapResolver(EntManager);
        var resolved = _wgPlanetResolver.TryResolve(mapUid, out _, out var mapComp, out var orbit);

        Vector2 centre;
        float radius;
        if (resolved && mapComp != null)
        {
            if (!_wgPlanetResolver.TryGetBounds(mapUid, mapComp, orbit, out centre, out radius))
                return;
        }
        else if (!_wgPlanetResolver.TryGetBounds(mapUid, null, orbit, out centre, out radius))
        {
            return;
        }

        var pixelsPerMetre = new Vector2(worldToView.M11, worldToView.M12).Length();
        if (pixelsPerMetre <= 0f)
            return;

        var centrePx = Vector2.Transform(centre, worldToView);
        var radiusPx = radius * pixelsPerMetre;
        var viewBox = new UIBox2(new Vector2(-80f), PixelSize + new Vector2(160f));

        if (mapComp != null)
        {
            _wgPlanetMeshes.Ensure(mapComp);
            DrawWgPlanetTerrain(handle, worldToView, viewBox, mapComp, pixelsPerMetre);
        }
        else
        {
            var disc = WGPlanetMapMesh.Disc(centre, radius, 72);
            TransformWgTris(worldToView, disc);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgPlanetScratch,
                WGPlanetMapColors.GroundColor(WGPlanetMapGround.Grass).WithAlpha(0.85f));
        }

        if (radiusPx > 0f && radiusPx < PixelSize.Length * 2f)
            handle.DrawCircle(centrePx, radiusPx, WGPlanetMapColors.AtmosphereRim.WithAlpha(0.6f), filled: false);

        if (mapComp != null)
            DrawWgPlanetSites(handle, worldToView, viewBox, mapComp);

        DrawWgPlanetCentreCue(handle, worldToView, ownMapPos, centre, radius, centrePx);
    }

    /// <summary>Sampled terrain under the contacts: base disc, patches, roads, landing ring.</summary>
    private void DrawWgPlanetTerrain(DrawingHandleScreen handle, Matrix3x2 worldToView, UIBox2 viewBox,
        WGPlanetMapComponent mapComp, float pixelsPerMetre)
    {
        if (_wgPlanetMeshes.Disc.Length > 0)
        {
            TransformWgTris(worldToView, _wgPlanetMeshes.Disc);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgPlanetScratch,
                WGPlanetMapColors.BaseColor(mapComp.Terrain).WithAlpha(0.9f));
        }

        foreach (var patch in _wgPlanetMeshes.Patches)
        {
            if (!WgBoundsOnScreen(worldToView, patch.Bounds, viewBox))
                continue;

            TransformWgTris(worldToView, patch.Triangles);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgPlanetScratch,
                WGPlanetMapColors.GroundColor(patch.Ground).WithAlpha(0.9f));
        }

        foreach (var line in _wgPlanetMeshes.LineMeshes)
        {
            if (!WgBoundsOnScreen(worldToView, line.Bounds, viewBox))
                continue;

            TransformWgTris(worldToView, line.Triangles);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgPlanetScratch, WgPlanetLineColor(line));
        }

        if (_wgPlanetMeshes.LandingRing.Count > 0)
        {
            TransformWgTris(worldToView, _wgPlanetMeshes.LandingRing);
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _wgPlanetScratch,
                WGPlanetMapColors.Landing.WithAlpha(0.85f));

            if (mapComp.LandingRadius * pixelsPerMetre > 10f)
            {
                var centrePx = Vector2.Transform(mapComp.Centre, worldToView);
                var label = Loc.GetString("wg-planet-map-landing");
                var dims = handle.GetDimensions(HudFont, label, UIScale);
                var labelPos = ClampHudPixelPos(
                    centrePx + new Vector2(0f, -mapComp.LandingRadius * pixelsPerMetre - dims.Y - 4f), 4f);
                ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, label, UIScale, WGPlanetMapColors.Landing);
            }
        }
    }

    /// <summary>Site glyphs: "?" for unknown signals, kind diamonds (and names when revealed) otherwise.</summary>
    private void DrawWgPlanetSites(DrawingHandleScreen handle, Matrix3x2 worldToView, UIBox2 viewBox, WGPlanetMapComponent mapComp)
    {
        _wgPlanetScratch.Clear();
        foreach (var site in mapComp.Sites)
        {
            var pos = new Vector2(site.Position.X + 0.5f, site.Position.Y + 0.5f);
            var px = Vector2.Transform(pos, worldToView);
            if (!viewBox.Contains(px))
                continue;

            var color = WGPlanetMapColors.SiteColor(site.Kind);
            handle.DrawCircle(px, site.Kind == WGPlanetMapSiteKind.City ? 6f : 4f, color, filled: false);

            if (site.Kind == WGPlanetMapSiteKind.Unknown)
            {
                var text = Loc.GetString("wg-planet-map-unknown");
                var dims = handle.GetDimensions(HudFont, text, UIScale);
                handle.DrawString(HudFont, px + new Vector2(-dims.X / 2f, -dims.Y - 6f), text, UIScale, color);
            }
            else if (!string.IsNullOrEmpty(site.Name) && Loc.TryGetString(site.Name, out var siteName))
            {
                var dims = handle.GetDimensions(HudFont, siteName, UIScale);
                var labelPos = px + new Vector2(-dims.X / 2f, 8f);
                if (labelPos.X + dims.X <= PixelSize.X - 4f)
                    ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, siteName, UIScale, color);
            }
        }
    }

    /// <summary>
    /// Centre cross + range label (distance to the centre inside the disc, to
    /// the limb outside it), clamped to the scope edge with a guide line from
    /// the ship when the centre is off-scope — the "which way is down" cue.
    /// </summary>
    private void DrawWgPlanetCentreCue(DrawingHandleScreen handle, Matrix3x2 worldToView, Vector2 ownMapPos,
        Vector2 centre, float radius, Vector2 centrePx)
    {
        var centreDistance = Vector2.Distance(ownMapPos, centre);
        var onScreen = centrePx.X >= 0f && centrePx.Y >= 0f
                       && centrePx.X <= PixelSize.X && centrePx.Y <= PixelSize.Y;
        var cuePos = onScreen ? centrePx : ClampHudPixelPos(centrePx, 16f);
        var color = WGPlanetMapColors.AtmosphereRim;

        if (!onScreen)
        {
            var shipPx = Vector2.Transform(ownMapPos, worldToView);
            handle.DrawDottedLine(shipPx, cuePos, color.WithAlpha(0.55f), 0f);
        }

        var cross = 6f * UIScale;
        handle.DrawLine(cuePos + new Vector2(-cross, 0f), cuePos + new Vector2(cross, 0f), color);
        handle.DrawLine(cuePos + new Vector2(0f, -cross), cuePos + new Vector2(0f, cross), color);

        var label = radius > 0f && centreDistance > radius
            ? Loc.GetString("wg-orbit-visibility-edge",
                ("distance", FormatHudDistance(centreDistance - radius)))
            : Loc.GetString("wg-orbit-visibility-centre",
                ("distance", FormatHudDistance(centreDistance)));
        var dims = handle.GetDimensions(HudFont, label, UIScale);
        var labelPos = cuePos + new Vector2(10f * UIScale, -dims.Y / 2f);
        if (labelPos.X + dims.X > PixelSize.X - 4f)
            labelPos = cuePos + new Vector2(-10f * UIScale - dims.X, -dims.Y / 2f);

        ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, label, UIScale, color);
    }

    private void TransformWgTris(Matrix3x2 worldToView, IReadOnlyList<Vector2> worldTriangles)
    {
        _wgPlanetScratch.Clear();
        foreach (var vertex in worldTriangles)
            _wgPlanetScratch.Add(Vector2.Transform(vertex, worldToView));
    }

    /// <summary>True when a world box reaches the (generously enlarged) scope rect.</summary>
    private static bool WgBoundsOnScreen(Matrix3x2 worldToView, Box2 bounds, UIBox2 viewBox)
    {
        var corners = WGPlanetMapMesh.BoxCorners(bounds.BottomLeft, bounds.TopRight, worldToView);
        foreach (var corner in corners)
        {
            if (viewBox.Contains(corner))
                return true;
        }

        // The box can swallow the whole scope even with every corner outside it.
        var min = corners[0];
        var max = corners[0];
        foreach (var corner in corners)
        {
            min = Vector2.Min(min, corner);
            max = Vector2.Max(max, corner);
        }

        return max.X > viewBox.Left && min.X < viewBox.Right && max.Y > viewBox.Top && min.Y < viewBox.Bottom;
    }

    private static Color WgPlanetLineColor(WGPlanetMapMeshCache.LineMesh line)
    {
        if (line.Shoulder)
            return WGPlanetMapColors.Shoulder.WithAlpha(0.8f);

        return line.Kind switch
        {
            WGPlanetMapLineKind.Road => WGPlanetMapColors.Road.WithAlpha(0.85f),
            WGPlanetMapLineKind.Trail => WGPlanetMapColors.Trail.WithAlpha(0.7f),
            _ => WGPlanetMapColors.Tunnel.WithAlpha(0.85f),
        };
    }
}
