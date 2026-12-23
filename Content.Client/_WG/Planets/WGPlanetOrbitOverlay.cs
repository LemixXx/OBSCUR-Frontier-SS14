using System.Numerics;
using Content.Client._CE.ZLevels.Core;
using Content.Client._WG.PlanetMap;
using Content.Client.Parallax;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.PlanetMap;
using Content.Shared._WG.Planets;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Client._WG.Planets;

/// <summary>
/// Draws the planet itself under the pilot on layers where the ground grid is
/// not in PVS: the orbit layer (vacuum over an occluding cloud deck), the
/// transit hops into and out of the atmosphere, and the higher air layers.
/// The picture is the network's sampled terrain map
/// (<see cref="WGPlanetMapComponent"/>, carried on the orbit layer) drawn in
/// world space below everything else, so the world's disc, patches, roads and
/// landing ring sit exactly where the ground will stream in. Close above the
/// ground — where the real terrain pass already renders — the overlay steps
/// aside, and on the ground layer itself it never draws.
/// </summary>
public sealed class WGPlanetOrbitOverlay : Overlay
{
    private readonly IEntityManager _entMan;
    private readonly IPlayerManager _player;
    private readonly WGPlanetMapResolver _resolver;
    private readonly WGPlanetMapMeshCache _meshes = new();

    /// <summary>How far above the ground (in z-levels) the sampled disc replaces the streamed ground.</summary>
    private const float LevelsAboveGround = 1.5f;

    private const float Alpha = 0.9f;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowWorld;

    public WGPlanetOrbitOverlay(IEntityManager entMan, IPlayerManager player)
    {
        ZIndex = ParallaxSystem.ParallaxZIndex + 2;
        _entMan = entMan;
        _player = player;
        _resolver = new WGPlanetMapResolver(entMan);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        // Only the eye's own pass: the CEZ renderer runs this overlay once per
        // layer pass, and the disc belongs under the pilot's own picture.
        if (_player.LocalEntity is not { } player
            || !_entMan.TryGetComponent(player, out TransformComponent? playerXform)
            || playerXform.MapUid is not { } playerMap
            || playerMap != args.MapUid)
        {
            return false;
        }

        // The ground layer draws its real grid; sector maps draw their bodies.
        var isTransit = _entMan.HasComponent<CEZTransitMapComponent>(args.MapUid);
        if (!isTransit
            && !_entMan.HasComponent<WGOrbitLayerComponent>(args.MapUid)
            && _entMan.HasComponent<MapGridComponent>(args.MapUid))
        {
            return false;
        }

        if (!_resolver.TryResolve(args.MapUid, out _, out var mapComp, out var orbit) || mapComp == null)
        {
            // Not sampled yet: a plain bounds disc still beats empty space.
            return _resolver.TryGetBounds(args.MapUid, null, orbit, out _, out _);
        }

        var isOrbit = _entMan.HasComponent<WGOrbitLayerComponent>(args.MapUid);
        if (isOrbit || isTransit)
            return true;

        // Air/cloud layers: keep the sampled disc only while the ground below
        // is not the pass being rendered (a cloud deck occludes it entirely,
        // and two levels up its tiles have not streamed in).
        var altitude = _entMan.System<CEClientZLevelsSystem>().GetAbsoluteAltitude(player);
        if (TryGetGroundDepth(orbit, out var groundDepth))
            return altitude - groundDepth >= LevelsAboveGround;

        return true;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_resolver.TryResolve(args.MapUid, out _, out var mapComp, out var orbit))
        {
            DrawBoundsDisc(args.WorldHandle, args.MapUid, orbit);
            return;
        }

        if (mapComp == null)
        {
            DrawBoundsDisc(args.WorldHandle, args.MapUid, orbit);
            return;
        }

        _meshes.Ensure(mapComp);
        var handle = args.WorldHandle;
        var view = args.WorldAABB;

        if (_meshes.Disc.Length > 0)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _meshes.Disc, WGPlanetMapColors.BaseColor(mapComp.Terrain).WithAlpha(Alpha));

        foreach (var patch in _meshes.Patches)
        {
            if (!patch.Bounds.Intersects(view))
                continue;

            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, patch.Triangles,
                WGPlanetMapColors.GroundColor(patch.Ground).WithAlpha(Alpha));
        }

        foreach (var line in _meshes.LineMeshes)
        {
            if (!line.Bounds.Intersects(view))
                continue;

            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, line.Triangles, LineColor(line).WithAlpha(Alpha));
        }

        if (_meshes.LandingRing.Count > 0)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _meshes.LandingRing, WGPlanetMapColors.Landing.WithAlpha(0.85f));

        DrawSites(handle, mapComp, view);

        if (mapComp.Radius > 0f)
        {
            handle.DrawCircle(mapComp.Centre, mapComp.Radius, WGPlanetMapColors.AtmosphereRim.WithAlpha(0.55f), filled: false);
            handle.DrawCircle(mapComp.Centre, mapComp.Radius * 1.03f, WGPlanetMapColors.AtmosphereRim.WithAlpha(0.25f), filled: false);
        }
    }

    /// <summary>Plain disc from the world's bounds while its terrain has not been sampled.</summary>
    private void DrawBoundsDisc(DrawingHandleWorld handle, EntityUid map, WGOrbitLayerComponent? orbit)
    {
        if (!_resolver.TryGetBounds(map, null, orbit, out var centre, out var radius) || radius <= 0f)
            return;

        var disc = WGPlanetMapMesh.Disc(centre, radius, 72);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, disc,
            WGPlanetMapColors.GroundColor(WGPlanetMapGround.Grass).WithAlpha(Alpha * 0.85f));
        handle.DrawCircle(centre, radius, WGPlanetMapColors.AtmosphereRim.WithAlpha(0.55f), filled: false);
    }

    private static void DrawSites(DrawingHandleWorld handle, WGPlanetMapComponent mapComp, Box2 view)
    {
        foreach (var site in mapComp.Sites)
        {
            var pos = new Vector2(site.Position.X + 0.5f, site.Position.Y + 0.5f);
            if (!view.Contains(pos))
                continue;

            var color = WGPlanetMapColors.SiteColor(site.Kind);
            var radius = site.Kind == WGPlanetMapSiteKind.City ? 5f : 2.5f;
            handle.DrawCircle(pos, radius, color.WithAlpha(0.9f), filled: false);
            handle.DrawCircle(pos, radius * 0.35f, color.WithAlpha(0.9f));
        }
    }

    private static Color LineColor(WGPlanetMapMeshCache.LineMesh line)
    {
        if (line.Shoulder)
            return WGPlanetMapColors.Shoulder;

        return line.Kind switch
        {
            WGPlanetMapLineKind.Road => WGPlanetMapColors.Road,
            WGPlanetMapLineKind.Trail => WGPlanetMapColors.Trail,
            _ => WGPlanetMapColors.Tunnel,
        };
    }

    /// <summary>Depth of the network's ground layer, from the orbit layer's radar ground reference.</summary>
    private bool TryGetGroundDepth(WGOrbitLayerComponent? orbit, out int depth)
    {
        depth = 0;
        if (orbit?.RadarGround is not { } groundNet)
            return false;

        if (!_entMan.TryGetEntity(groundNet, out var ground))
            return false;

        if (!_entMan.TryGetComponent<CEZMapComponent>(ground, out var groundZ))
            return false;

        depth = groundZ.Depth;
        return true;
    }
}
