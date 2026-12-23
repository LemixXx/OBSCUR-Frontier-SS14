using System.Globalization;
using System.Numerics;
using Content.Client._LuaM.StarSystem;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._FarHorizons.StarSystem.Helpers;
using Content.Shared.Shuttles.BUIStates;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components; // OBSCUR drones: MapGridComponent for highlight rings
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components; // OBSCUR drones: PhysicsComponent.LocalCenter
using Robust.Shared.Prototypes;

namespace Content.Client.Shuttles.UI;

/// <summary>
///     OBSCUR tactical HUD overlay for the navigation radar: scope furniture
///     (grid, range rings, bearing rose, crosshair, mini-compass)
///     and the server-sent <see cref="ShuttleHudState"/> object layer
///     (icons, labels, trails, marker, click-to-select). Drawn on top of the
///     existing detail rendering (own/other grids, docks, star system,
///     shields, gunnery lines) which is left untouched.
/// </summary>
public partial class ShuttleNavControl
{
    private Font? _hudFont;
    private readonly List<(NetEntity Entity, Vector2 PixelPos)> _hudHits = new();

    // Wave K: radar planet disc radius clamp (was 6–10 px) and the last drawn
    // marker screen position (RMB-on-marker hit test in KeyBindUp).
    private const float HudRadarPlanetMinRadius = 12f;
    private const float HudRadarPlanetMaxRadius = 18f;
    private Vector2? _hudMarkerScreenPos;

    /// <summary>Wave K: true when the point is on the currently drawn HUD marker.</summary>
    private bool TryHitRadarMarker(Vector2 relativePosition)
    {
        return _hudMarkerScreenPos is { } markerPos
               && Vector2.Distance(relativePosition, markerPos) <= MathF.Max(18f * UIScale, 16f);
    }

    private static readonly string[] HudBearingLabels =
    {
        "0°", "30°", "60°", "90°", "120°", "150°",
        "180°", "210°", "240°", "270°", "300°", "330°"
    };

    private static readonly float[] HudRingSteps =
    {
        25f, 50f, 100f, 200f, 250f, 500f,
        1000f, 2000f, 5000f, 10000f, 20000f, 50000f
    };

    /// <summary>PT Mono for HUD labels, falling back to the base control font.</summary>
    private Font HudFont
    {
        get
        {
            if (_hudFont != null)
                return _hudFont;

            try
            {
                var resource = IoCManager.Resolve<IResourceCache>()
                    .GetResource<FontResource>("/Fonts/_LuaM/PTMono/PTM55FT.ttf");
                _hudFont = new VectorFont(resource, 11);
            }
            catch
            {
                _hudFont = Font;
            }

            return _hudFont;
        }
    }

    /// <summary>
    ///     Resets the tactical view: clears pan offset (animated recenter onto
    ///     the shuttle), stops panning and restores the server radar range.
    /// </summary>
    public void ResetHudView()
    {
        Panning = false;
        TargetOffset = Vector2.Zero;
        Recentering = true;
        ActualRadarRange = WorldRange;
    }

    private bool HudContainsEntity(NetEntity entity)
    {
        var state = HudState;
        if (state?.Objects == null)
            return false;

        foreach (var obj in state.Objects)
        {
            if (obj.Entity == entity)
                return true;
        }

        return false;
    }

    /// <summary>The legacy Target reticle is drawn by the HUD layer instead when it duplicates the selected HUD object.</summary>
    private bool HudDuplicatesTarget()
    {
        var selected = HudState?.SelectedTarget;
        return selected != null && TargetEntity != null && selected.Value == TargetEntity.Value;
    }

    /// <summary>Hit-tests the last drawn HUD objects. Pure test — does not raise the selection event.</summary>
    private bool TryHitHudObject(Vector2 relativePosition, out NetEntity entity)
    {
        entity = default;
        var radius = MathF.Max(18f, 20f * UIScale); // Wave K: covers the larger planet discs

        // Later entries were drawn on top, so test them first.
        for (var i = _hudHits.Count - 1; i >= 0; i--)
        {
            var hit = _hudHits[i];
            if (Vector2.Distance(relativePosition, hit.PixelPos) <= radius)
            {
                entity = hit.Entity;
                return true;
            }
        }

        return false;
    }

    private static string FormatHudDistance(float distance)
    {
        if (distance < 1000f)
            return Loc.GetString("shuttle-hud-radar-dist-m", ("value", $"{distance:0}"));

        var km = (distance / 1000f).ToString("0.0", CultureInfo.CurrentCulture);
        return Loc.GetString("shuttle-hud-radar-dist-km", ("value", km));
    }

    private static float GetHudRingStep(float range)
    {
        foreach (var step in HudRingSteps)
        {
            if (step * 4f >= range)
                return step;
        }

        return HudRingSteps[^1];
    }

    /// <summary>Scope furniture replacing the legacy circle set on the nav radar (the map control keeps its own).</summary>
    private void DrawHudScope(DrawingHandleScreen handle)
    {
        // Refresh the click hit-list every frame (repopulated by DrawHudObjects);
        // clearing here also drops stale hits when Draw returns early (no coords).
        _hudHits.Clear();

        handle.DrawRect(PixelSizeBox, ShuttleHudStyle.Background);

        var origin = ScalePosition(-new Vector2(Offset.X, -Offset.Y));
        var step = GetHudRingStep(MathF.Max(WorldRange, WorldMinRange));

        if (ShowHudGrid)
        {
            DrawHudCartesianGrid(handle, origin, step);
            DrawHudSpokes(handle, origin);
        }

        if (ShowHudRings)
            DrawHudRings(handle, origin, step);

        DrawHudCrosshair(handle, origin);
        DrawHudCompass(handle);

        // Existing scope frame (border + corner brackets), drawn last.
        DrawHudBorder(handle);
    }

    private void DrawHudCartesianGrid(DrawingHandleScreen handle, Vector2 origin, float stepMeters)
    {
        var stepPx = stepMeters * MinimapScale;
        if (stepPx < 10f)
            return;

        var color = ShuttleHudStyle.Border.WithAlpha(0.22f);

        var startX = origin.X % stepPx;
        for (var x = startX; x <= PixelSize.X; x += stepPx)
            handle.DrawLine(new Vector2(x, 0f), new Vector2(x, PixelSize.Y), color);
        for (var x = startX - stepPx; x >= 0f; x -= stepPx)
            handle.DrawLine(new Vector2(x, 0f), new Vector2(x, PixelSize.Y), color);

        var startY = origin.Y % stepPx;
        for (var y = startY; y <= PixelSize.Y; y += stepPx)
            handle.DrawLine(new Vector2(0f, y), new Vector2(PixelSize.X, y), color);
        for (var y = startY - stepPx; y >= 0f; y -= stepPx)
            handle.DrawLine(new Vector2(0f, y), new Vector2(PixelSize.X, y), color);
    }

    private void DrawHudSpokes(DrawingHandleScreen handle, Vector2 origin)
    {
        var rimRadius = (float)ScaledMinimapRadius;
        var extent = PixelSize.Length;
        var spokeColor = ShuttleHudStyle.Border.WithAlpha(0.18f);
        var tickColor = ShuttleHudStyle.Teal.WithAlpha(0.5f);
        var labelColor = ShuttleHudStyle.TextDim.WithAlpha(0.8f);
        var labelScale = MathF.Max(0.7f, 0.8f * UIScale);

        handle.DrawCircle(origin, rimRadius, ShuttleHudStyle.Border.WithAlpha(0.8f), false);

        for (var i = 0; i < HudBearingLabels.Length; i++)
        {
            var rad = MathF.PI / 6f * i; // 30 degrees per segment, 0 = north (up)
            var dir = new Vector2(MathF.Sin(rad), -MathF.Cos(rad));

            handle.DrawLine(origin - dir * extent, origin + dir * extent, spokeColor);

            var tickLength = i % 3 == 0 ? 9f : 5f;
            handle.DrawLine(origin + dir * (rimRadius - tickLength), origin + dir * rimRadius, tickColor);

            if (!ShowHudRings)
                continue;

            var label = HudBearingLabels[i];
            var dims = handle.GetDimensions(HudFont, label, labelScale);
            var labelPos = origin + dir * (rimRadius - 14f * UIScale) - dims / 2f;
            handle.DrawString(HudFont, labelPos, label, labelScale, labelColor);
        }
    }

    private void DrawHudRings(DrawingHandleScreen handle, Vector2 origin, float stepMeters)
    {
        var corner = PixelSize.Length / 2f;
        var ringColor = ShuttleHudStyle.Border.WithAlpha(0.5f);
        var labelColor = ShuttleHudStyle.TextDim.WithAlpha(0.85f);

        for (var radius = stepMeters; ; radius += stepMeters)
        {
            var radiusPx = radius * MinimapScale;
            if (radiusPx > corner || radiusPx <= 0f)
                break;

            handle.DrawCircle(origin, radiusPx, ringColor, false);

            var text = FormatHudDistance(radius);
            var dims = handle.GetDimensions(HudFont, text, UIScale);
            var labelPos = origin + new Vector2(-dims.X / 2f, -radiusPx - dims.Y - 2f);
            ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, text, UIScale, labelColor);
        }
    }

    private void DrawHudCrosshair(DrawingHandleScreen handle, Vector2 origin)
    {
        var len = 12f * UIScale;
        var gap = 3f * UIScale;
        var color = ShuttleHudStyle.Teal.WithAlpha(0.6f);

        handle.DrawLine(origin + new Vector2(-len - gap, 0f), origin + new Vector2(-gap, 0f), color);
        handle.DrawLine(origin + new Vector2(gap, 0f), origin + new Vector2(len + gap, 0f), color);
        handle.DrawLine(origin + new Vector2(0f, -len - gap), origin + new Vector2(0f, -gap), color);
        handle.DrawLine(origin + new Vector2(0f, gap), origin + new Vector2(0f, len + gap), color);
        handle.DrawCircle(origin, 1.5f, color);
    }

    private void DrawHudCompass(DrawingHandleScreen handle)
    {
        var scale = MathF.Max(UIScale, 0.8f);
        var center = new Vector2(30f * scale, 30f * scale);
        var radius = 15f * scale;

        var northDir = new Vector2(0f, -1f);
        if (_coordinates is { } coords && _rotation is { } rot
            && EntManager.TryGetComponent<TransformComponent>(coords.EntityId, out var xform))
        {
            var ourRot = RotateWithEntity ? _transform.GetWorldRotation(xform) : rot;
            northDir = (ourRot + rot - Math.Tau / 4).ToVec();
            if (northDir.LengthSquared() > 0.001f)
                northDir = northDir.Normalized();
            else
                northDir = new Vector2(0f, -1f);
        }

        handle.DrawCircle(center, radius, ShuttleHudStyle.Border.WithAlpha(0.9f), false);
        handle.DrawLine(center - northDir * radius * 0.5f, center, ShuttleHudStyle.TextDim);
        handle.DrawLine(center, center + northDir * radius * 0.85f, ShuttleHudStyle.Teal);

        var labelScale = MathF.Max(0.7f, 0.8f * UIScale);
        var dims = handle.GetDimensions(HudFont, "N", labelScale);
        var labelPos = center + northDir * (radius + 7f * scale) - dims / 2f;
        handle.DrawString(HudFont, labelPos, "N", labelScale, ShuttleHudStyle.Teal);
    }

    private Vector2 ClampHudPixelPos(Vector2 pos, float margin)
    {
        var x = Math.Clamp(pos.X, margin, MathF.Max(margin, PixelSize.X - margin));
        var y = Math.Clamp(pos.Y, margin, MathF.Max(margin, PixelSize.Y - margin));
        return new Vector2(x, y);
    }

    private void DrawHudObjects(
        DrawingHandleScreen handle,
        Matrix3x2 worldToView,
        Vector2 ownMapPos,
        MapId ownMapId)
    {
        _hudHits.Clear();

        var state = HudState;
        if (state?.Objects is not { Count: > 0 } objects)
        {
            DrawHudMarker(handle, worldToView, ownMapPos);
            return;
        }

        foreach (var obj in objects)
        {
            var isSelf = obj.Relation == ShuttleHudRelation.Self;
            if (isSelf)
            {
                // Own ship is drawn by the centre marker + course line.
                continue;
            }

            if (!ShowHudOthers)
                continue;

            // Console v2 layer chips: beacons / debris are independent radar layers.
            if (!ShowHudBeacons && obj.Kind == ShuttleHudObjectKind.Beacon)
                continue;

            if (!ShowHudDebris && obj.Kind is ShuttleHudObjectKind.Debris or ShuttleHudObjectKind.Asteroid)
                continue;

            // Wave K: the "Суда" chip hides HUD ships/drones too (and their
            // hit-list entries below), not only the legacy IFF labels.
            if (!ShowHudShips && obj.Kind is ShuttleHudObjectKind.Ship or ShuttleHudObjectKind.Drone)
                continue;

            if (!EntManager.TryGetEntity(obj.Coordinates.NetEntity, out _))
                continue;

            var coords = EntManager.GetCoordinates(obj.Coordinates);
            if (!coords.IsValid(EntManager))
                continue;

            if (EntManager.TryGetComponent<TransformComponent>(coords.EntityId, out var objXform)
                && objXform.MapID != ownMapId)
                continue;

            var objMapPos = _transform.ToMapCoordinates(coords).Position;
            var rawPx = Vector2.Transform(objMapPos, worldToView);
            var px = ClampHudPixelPos(rawPx, 12f);

            var selected = obj.Selected
                || (state.SelectedTarget != null && state.SelectedTarget.Value == obj.Entity)
                || (_pendingTargetActive && _pendingTargetEntity is { } pendingEntity && pendingEntity == obj.Entity);
            var color = GetHudObjectColor(obj, selected);
            // Wave K: planets get a larger radar disc than the 7 px glyphs.
            var size = obj.Kind == ShuttleHudObjectKind.Planet ? 14f * UIScale : 7f * UIScale;
            var planetRadiusPx = Math.Clamp(size, HudRadarPlanetMinRadius, HudRadarPlanetMaxRadius);

            // Wave L: a planet the sector layer already drew this frame
            // (capped disc or edge marker, with its own name + distance label)
            // must not get the HUD trail/disc/label stamped over it. Hit-list
            // and selection brackets below still apply. Planets beyond the
            // sector layer's nearest-body limit keep the HUD rendering.
            var starSystemDrawn = obj.Kind == ShuttleHudObjectKind.Planet
                                  && TryGetDrawnNavPlanet(px, obj.Name, objMapPos, out _);

            if (!starSystemDrawn && ShowHudTrails && obj.Velocity.LengthSquared() > 0.01f)
            {
                var trailEndPx = Vector2.Transform(objMapPos + obj.Velocity * 4f, worldToView);
                var trailVec = trailEndPx - px;
                var trailLen = trailVec.Length();
                var maxTrail = 70f * UIScale;
                if (trailLen > maxTrail)
                    trailEndPx = px + trailVec / trailLen * maxTrail;

                handle.DrawDottedLine(px, trailEndPx, color.WithAlpha(0.55f), 0f);
            }

            // Wave J: a radar planet is drawn as its own coloured body
            // (palette, bands/continents, atmosphere rim) at a capped scope
            // radius — same look as the sector map, never a giant disc on a
            // local range (Fix4 caps in the sector layer; planets it already
            // drew this frame are skipped above via starSystemDrawn). Without
            // a matching star-system body the icon falls back to a filled disc.
            var hudPlanet = obj.Kind == ShuttleHudObjectKind.Planet
                ? TryGetHudPlanet(obj, objMapPos)
                : null;
            if (ShowHudIcons && hudPlanet != null && !starSystemDrawn)
            {
                _planetScopeSprite ??= new PlanetScopeSprite(IoCManager.Resolve<IPrototypeManager>());
                _planetScopeSprite.Draw(handle, hudPlanet, px, planetRadiusPx,
                    HudFont, UIScale, new UIBox2(Vector2.Zero, PixelSize), drawLabel: false);
            }
            else if (ShowHudIcons && !starSystemDrawn)
            {
                var iconColor = hudPlanet == null && obj.Kind == ShuttleHudObjectKind.Planet && !selected
                    ? ShuttleHudStyle.Blue
                    : color;
                DrawHudIcon(handle, px, obj.Kind, obj.Velocity, iconColor, size);
            }

            if (selected)
            {
                var bracketRadius = obj.Kind == ShuttleHudObjectKind.Planet
                    ? MathF.Max(13f * UIScale, planetRadiusPx + 4f)
                    : 13f * UIScale;
                DrawHudBrackets(handle, px, color, bracketRadius);
            }

            var distance = obj.Distance > 0f ? obj.Distance : Vector2.Distance(objMapPos, ownMapPos);
            if (!starSystemDrawn)
                DrawHudObjectLabel(handle, px, obj, distance, color);

            _hudHits.Add((obj.Entity, px));
        }

        DrawHudMarker(handle, worldToView, ownMapPos);
    }

    private void DrawHudMarker(DrawingHandleScreen handle, Matrix3x2 worldToView, Vector2 ownMapPos)
    {
        _hudMarkerScreenPos = null; // Wave K: stale marker must not stay clickable
        var state = HudState;
        Vector2 marker;
        var pendingPoint = false;
        if (_pendingTargetActive
            && _pendingTargetEntity == null
            && _pendingTarget is { } pendingTarget
            && PendingTargetNow - _pendingTargetTime <= PendingTargetSeconds)
        {
            marker = pendingTarget;
            pendingPoint = true;
        }
        else if (_pendingTargetCleared && PendingTargetNow - _pendingTargetClearedTime <= PendingTargetSeconds)
        {
            return;
        }
        else if (state?.MarkerVisible == true && state.Marker is { } serverMarker)
        {
            marker = serverMarker;
        }
        else
        {
            return;
        }

        var px = ClampHudPixelPos(Vector2.Transform(marker, worldToView), 12f);
        _hudMarkerScreenPos = px;
        var color = ShuttleHudStyle.Warning;
        var size = 8f * UIScale;

        var verts = new[]
        {
            px + new Vector2(0f, -size),
            px + new Vector2(size, 0f),
            px + new Vector2(0f, size),
            px + new Vector2(-size, 0f),
        };
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, verts, color);
        handle.DrawCircle(px, 2f, color);

        var distance = !pendingPoint && state is { MarkerDistance: > 0f }
            ? state.MarkerDistance
            : Vector2.Distance(marker, ownMapPos);
        var label = Loc.GetString("shuttle-hud-radar-marker", ("distance", FormatHudDistance(distance)));
        var dims = handle.GetDimensions(HudFont, label, UIScale);
        var labelPos = px + new Vector2(size + 6f, -dims.Y / 2f);
        if (labelPos.X + dims.X > PixelSize.X - 4f)
            labelPos = px + new Vector2(-size - 6f - dims.X, -dims.Y / 2f);

        ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, label, UIScale, color);
    }

    /// <summary>
    ///     OBSCUR drones: rings + corner brackets around caller-highlighted
    ///     grids (the drone console's selected drones). No-op when the set is
    ///     empty, so the normal shuttle console is unaffected.
    /// </summary>
    private void DrawHighlightedEntities(DrawingHandleScreen handle, Matrix3x2 worldToView)
    {
        if (HighlightedEntities.Count == 0)
            return;

        var color = ShuttleHudStyle.Warning;
        var ringRadius = MathF.Max(10f, 13f * UIScale);
        var bracketRadius = MathF.Max(12f, 18f * UIScale);

        foreach (var netEnt in HighlightedEntities)
        {
            if (!EntManager.TryGetEntity(netEnt, out var uid) || uid is not { } gridUid)
                continue;

            if (!EntManager.TryGetComponent<MapGridComponent>(gridUid, out _)
                || !EntManager.TryGetComponent<PhysicsComponent>(gridUid, out var body))
                continue;

            var mapPos = _transform.ToMapCoordinates(new EntityCoordinates(gridUid, body.LocalCenter)).Position;
            var px = Vector2.Transform(mapPos, worldToView);

            if (px.X < -bracketRadius || px.Y < -bracketRadius
                || px.X > PixelSize.X + bracketRadius || px.Y > PixelSize.Y + bracketRadius)
                continue;

            handle.DrawCircle(px, ringRadius, color.WithAlpha(0.9f), false);
            DrawHudBrackets(handle, px, color, bracketRadius);
        }
    }

    private void DrawHudObjectLabel(
        DrawingHandleScreen handle,
        Vector2 px,
        ShuttleHudObject obj,
        float distance,
        Color color)
    {
        var text = string.Empty;

        if (ShowHudNames)
        {
            text = string.IsNullOrWhiteSpace(obj.Name)
                ? Loc.GetString("shuttle-hud-radar-unknown")
                : obj.Name;

            if (!string.IsNullOrWhiteSpace(obj.Detail))
                text += $" · {obj.Detail}";
        }

        if (ShowHudDistances)
        {
            var distText = FormatHudDistance(distance);
            text = text.Length == 0 ? distText : $"{text} · {distText}";
        }

        if (text.Length == 0)
            return;

        var dims = handle.GetDimensions(HudFont, text, UIScale);
        var offset = 10f * UIScale;
        var labelPos = px + new Vector2(offset, -dims.Y / 2f);
        if (labelPos.X + dims.X > PixelSize.X - 4f)
            labelPos = px + new Vector2(-offset - dims.X, -dims.Y / 2f);

        ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, labelPos, text, UIScale, color);
    }

    /// <summary>
    ///     Wave J: the star-system <see cref="Planet"/> behind a HUD planet
    ///     object, matched by world position first (planet grids sit on their
    ///     body) and by name second. Null when the map has no built system.
    /// </summary>
    private Planet? TryGetHudPlanet(ShuttleHudObject obj, Vector2 objMapPos)
    {
        var coords = EntManager.GetCoordinates(obj.Coordinates);
        if (!coords.IsValid(EntManager))
            return null;

        if (!EntManager.TryGetComponent<TransformComponent>(coords.EntityId, out var xform) ||
            xform.MapUid is not { } mapUid)
            return null;

        if (!EntManager.TryGetComponent<StarSystemMapComponent>(mapUid, out var starSystem) ||
            starSystem.StarSystem is not { } system)
            return null;

        Planet? byName = null;
        foreach (var planet in system.Planets)
        {
            if ((planet.Position - objMapPos).LengthSquared() < 25f)
                return planet;

            if (byName == null && !string.IsNullOrEmpty(obj.Name) &&
                string.Equals(planet.Name, obj.Name, StringComparison.OrdinalIgnoreCase))
                byName = planet;
        }

        return byName;
    }

    private static Color GetHudObjectColor(ShuttleHudObject obj, bool selected)
    {
        if (selected)
            return ShuttleHudStyle.Teal;

        switch (obj.Relation)
        {
            case ShuttleHudRelation.Self:
                return ShuttleHudStyle.Teal;
            case ShuttleHudRelation.Ally:
                return ShuttleHudStyle.Blue;
            case ShuttleHudRelation.Hostile:
                return ShuttleHudStyle.Danger;
        }

        // Server-provided colour wins over the kind fallback when it is meaningful.
        if (!obj.Color.Equals(Color.White) && !obj.Color.Equals(Color.Transparent))
            return obj.Color;

        return obj.Kind switch
        {
            ShuttleHudObjectKind.Station => ShuttleHudStyle.Warning,
            ShuttleHudObjectKind.Outpost => ShuttleHudStyle.Warning,
            ShuttleHudObjectKind.Fuel => ShuttleHudStyle.Warning,
            ShuttleHudObjectKind.Planet => ShuttleHudStyle.Text,
            ShuttleHudObjectKind.Debris => ShuttleHudStyle.Muted,
            ShuttleHudObjectKind.Asteroid => ShuttleHudStyle.TextDim,
            ShuttleHudObjectKind.Drone => ShuttleHudStyle.Muted,
            ShuttleHudObjectKind.Beacon => ShuttleHudStyle.Ok,
            ShuttleHudObjectKind.Ship => ShuttleHudStyle.TextDim,
            _ => ShuttleHudStyle.TextDim,
        };
    }

    private void DrawHudBrackets(DrawingHandleScreen handle, Vector2 pos, Color color, float radius)
    {
        var tick = 6f * UIScale;
        foreach (var (dx, dy) in HudCornerOffsets)
        {
            var corner = pos + new Vector2(dx * radius, dy * radius);
            handle.DrawLine(corner, corner + new Vector2(-dx * tick, 0f), color);
            handle.DrawLine(corner, corner + new Vector2(0f, -dy * tick), color);
        }
    }

    private static readonly (float X, float Y)[] HudCornerOffsets =
    {
        (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f)
    };

    private void DrawHudIcon(
        DrawingHandleScreen handle,
        Vector2 pos,
        ShuttleHudObjectKind kind,
        Vector2 velocity,
        Color color,
        float size)
    {
        switch (kind)
        {
            case ShuttleHudObjectKind.Ship:
            {
                var verts = new[]
                {
                    new Vector2(0f, -size),
                    new Vector2(size * 0.8f, size * 0.6f),
                    new Vector2(0f, size * 0.3f),
                    new Vector2(-size * 0.8f, size * 0.6f),
                };

                // Orient the chevron along the velocity when the ship is moving.
                if (velocity.LengthSquared() > 0.01f)
                {
                    var angle = MathF.Atan2(velocity.Y, velocity.X) + MathF.PI / 2f;
                    var rot = Matrix3x2.CreateRotation(angle);
                    for (var i = 0; i < verts.Length; i++)
                        verts[i] = Vector2.Transform(verts[i], rot);
                }

                for (var i = 0; i < verts.Length; i++)
                    verts[i] += pos;

                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, verts, color);
                break;
            }
            case ShuttleHudObjectKind.Station:
            case ShuttleHudObjectKind.Outpost:
            {
                var half = size * (kind == ShuttleHudObjectKind.Station ? 1.1f : 0.9f);
                var box = new UIBox2(pos.X - half, pos.Y - half, pos.X + half, pos.Y + half);
                handle.DrawRect(box, color, false);
                handle.DrawCircle(pos, MathF.Max(1.5f, size * 0.25f), color);
                break;
            }
            case ShuttleHudObjectKind.Fuel:
            case ShuttleHudObjectKind.Drone:
            case ShuttleHudObjectKind.Beacon:
            {
                var verts = new[]
                {
                    pos + new Vector2(0f, -size),
                    pos + new Vector2(size, 0f),
                    pos + new Vector2(0f, size),
                    pos + new Vector2(-size, 0f),
                };
                if (kind == ShuttleHudObjectKind.Fuel)
                    handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, verts, color);
                else
                    handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, verts, color);

                handle.DrawCircle(pos, 1.5f, color);
                break;
            }
            case ShuttleHudObjectKind.Planet:
            {
                // Wave J fallback (no star-system body matched): filled disc
                // with a lit highlight instead of a hollow ring + core dot, so
                // planets read as bodies, not empty circles, on the radar.
                handle.DrawCircle(pos, size * 0.85f, color.WithAlpha(0.45f));
                handle.DrawCircle(pos, size * 0.72f, color.WithAlpha(0.9f));
                handle.DrawCircle(pos, size * 0.72f, color, false);
                handle.DrawCircle(pos + new Vector2(-size * 0.25f, -size * 0.25f),
                    MathF.Max(1.2f, size * 0.2f), Color.White.WithAlpha(0.55f));
                break;
            }
            case ShuttleHudObjectKind.Debris:
            {
                handle.DrawCircle(pos, size * 1.2f, color.WithAlpha(0.7f), false);
                DrawHudDot(handle, pos, size * 1.2f, 0f, color);
                DrawHudDot(handle, pos, size * 0.8f, 2.1f, color);
                DrawHudDot(handle, pos, size * 0.9f, 4.2f, color);
                break;
            }
            case ShuttleHudObjectKind.Asteroid:
            {
                handle.DrawCircle(pos, size * 1.1f, color, false);
                var inner = size * 0.6f;
                handle.DrawLine(pos + new Vector2(-inner, 0f), pos + new Vector2(inner, 0f), color.WithAlpha(0.7f));
                handle.DrawLine(pos + new Vector2(0f, -inner), pos + new Vector2(0f, inner), color.WithAlpha(0.7f));
                break;
            }
            default:
            {
                handle.DrawCircle(pos, size * 0.8f, color, false);
                break;
            }
        }
    }

    private static void DrawHudDot(DrawingHandleScreen handle, Vector2 center, float radius, float angle, Color color)
    {
        var pos = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        handle.DrawCircle(pos, 1.5f, color);
    }
}
