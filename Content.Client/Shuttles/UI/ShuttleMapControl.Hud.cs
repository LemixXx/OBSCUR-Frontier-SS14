using System.Globalization;
using System.Numerics;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Events;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Shuttles.UI;

/// <summary>
///     OBSCUR HUD MAP: which object labels the sector map draws.
///     Client-side only; affects labels (icons always draw).
/// </summary>
public enum ShuttleMapHudLabelMode : byte
{
    NoNames,
    Important,
    All,
}

/// <summary>
///     OBSCUR HUD MAP formatting shared by <see cref="ShuttleMapControl"/> and <see cref="MapScreen"/>.
/// </summary>
internal static class HudMapFormat
{
    public static string Distance(float meters)
    {
        if (!float.IsFinite(meters))
            return "—";

        var culture = CultureInfo.CurrentCulture;
        if (MathF.Abs(meters) >= 1000f)
        {
            return Loc.GetString("hud-map-distance-km",
                ("value", (meters / 1000f).ToString("0.0", culture)));
        }

        return Loc.GetString("hud-map-distance-meters",
            ("value", meters.ToString("0", culture)));
    }

    public static string Coords(Vector2 position)
    {
        var culture = CultureInfo.CurrentCulture;
        return $"{position.X.ToString("0.0", culture)}, {position.Y.ToString("0.0", culture)}";
    }
}

public sealed partial class ShuttleMapControl
{
    [Dependency] private IClipboardManager _clipboard = default!;

    // OBSCUR HUD MAP palette additions not (yet) in ShuttleHudStyle.
    private static readonly Color HudBlue = Color.FromHex("#4AA3E0");

    private static readonly Color[] HudNebulaColors =
    {
        Color.FromHex("#1E5B3A"), // green
        Color.FromHex("#6B2440"), // pink
        Color.FromHex("#3E2A6B"), // violet
        Color.FromHex("#5B3D22"), // brown
        Color.FromHex("#3A4145"), // grey
    };

    private const float HudNebulaTile = 60000f;

    private static readonly string[] HudChipKeys =
    {
        "hud-map-labels-none",
        "hud-map-labels-important",
        "hud-map-labels-all",
    };

    private static readonly ShuttleMapHudLabelMode[] HudChipModes =
    {
        ShuttleMapHudLabelMode.NoNames,
        ShuttleMapHudLabelMode.Important,
        ShuttleMapHudLabelMode.All,
    };

    private static readonly float[] HudNiceSteps =
    {
        100f, 250f, 500f, 1000f, 2500f, 5000f, 7500f, 10000f, 15000f, 20000f,
        25000f, 50000f, 100000f, 150000f, 200000f, 500000f, 1000000f,
    };

    /// <summary>Current tactical HUD snapshot (null until the shell pushes one via SetHudState).</summary>
    private ShuttleHudState? _hudState;

    /// <summary>Label visibility mode for sector objects; «БЕЗ ИМЁН» is the default.</summary>
    public ShuttleMapHudLabelMode HudLabelMode = ShuttleMapHudLabelMode.NoNames;

    /// <summary>Raised when the player clicks a sector object on the map.</summary>
    public event Action<NetEntity>? HudSelectTargetRequested;

    /// <summary>Fix2: raised when the player clicks empty space on the map (point target).</summary>
    public event Action<MapCoordinates>? HudPointTargetRequested;

    /// <summary>Raised when the player clicks empty space on the map.</summary>
    public event Action? HudClearTargetRequested;

    /// <summary>Wave K: raised on a double LMB click — asks the UI to set the HUD marker only.</summary>
    public event Action<MapCoordinates>? HudMarkerRequested;

    /// <summary>Wave K: raised when the marker was cleared locally (RMB on the marker) — UI toast sync.</summary>
    public event Action? HudMarkerClearedRequested;

    // Wave K: MAP toolbar category toggles (all visible by default; planets
    // and the own ship always stay visible — see HudCategoryVisible).
    public bool HudShowBeaconObjects = true;
    public bool HudShowStationObjects = true;
    public bool HudShowMovableObjects = true;
    public bool HudShowAnomalyObjects = true;

    /// <summary>
    /// Wave K category predicate shared by the map layer, the legacy grid
    /// layer and the MapScreen object list: planets (and the own ship)
    /// always pass; beacons/stations+outposts+fuel/asteroids+debris and
    /// ships+drones+other are toggled by their own button.
    /// </summary>
    public static bool HudCategoryVisible(
        ShuttleHudObject obj,
        bool showBeacons,
        bool showStations,
        bool showObjects,
        bool showAnomalies)
    {
        if (obj.Kind == ShuttleHudObjectKind.Planet || obj.Relation == ShuttleHudRelation.Self)
            return true;

        return obj.Kind switch
        {
            ShuttleHudObjectKind.Beacon => showBeacons,
            ShuttleHudObjectKind.Station or ShuttleHudObjectKind.Outpost or ShuttleHudObjectKind.Fuel => showStations,
            ShuttleHudObjectKind.Asteroid or ShuttleHudObjectKind.Debris => showAnomalies,
            _ => showObjects,
        };
    }

    private bool HudCategoryVisible(ShuttleHudObject obj) =>
        HudCategoryVisible(obj, HudShowBeaconObjects, HudShowStationObjects, HudShowMovableObjects, HudShowAnomalyObjects);

    /// <summary>True when a HUD object for this grid exists but its category is filtered out.</summary>
    private bool IsHudObjectCategoryHidden(EntityUid gridUid)
    {
        if (_hudState == null)
            return false;

        var net = EntManager.GetNetEntity(gridUid);
        foreach (var obj in _hudState.Objects)
        {
            if (obj.Entity == net)
                return !HudCategoryVisible(obj);
        }

        return false;
    }

    // Wave K click/drag discrimination on the sector map (set in KeyBindDown,
    // ShuttleMapControl.xaml.cs): a release further than 5 px from the press
    // is a pan drag, never a click.
    private Vector2? _hudLeftDownPos;
    private Vector2? _hudRightDownPos;
    private double _lastHudClickSeconds = -1;
    private Vector2 _lastHudClickPos;

    private bool HudLeftDragged(Vector2 point) =>
        _hudLeftDownPos is { } down && Vector2.Distance(point, down) > 5f;

    private bool HudRightDragged(Vector2 point) =>
        _hudRightDownPos is { } down && Vector2.Distance(point, down) > 5f;

    /// <summary>Raised by the Alt+RMB context menu for follow/autopilot/info/copy actions.</summary>
    public event Action<ShuttleHudCommandMessage>? HudCommandRequested;

    // Pending local marker/selection: shown immediately on click and kept
    // until the server snapshot confirms it (or expires), so a stale in-flight
    // HudState cannot make the target jump new -> old -> new.
    private const double HudPendingSeconds = 2.0;
    private Vector2? _pendingMarker;
    private double _pendingMarkerTime;
    private bool _pendingMarkerCleared;
    private double _pendingMarkerClearedTime;
    private NetEntity? _pendingSelected;
    private double _pendingSelectedTime;
    private bool _pendingSelectedCleared;
    private double _pendingSelectedClearedTime;

    private Font? _hudMonoFont;
    private bool _hudMonoTried;

    private readonly List<(Vector2 Pos, float Radius, Color Color)> _nebulaBlobs = new();
    private bool _nebulaeGenerated;

    // Rebuilt every draw; used only for click hit-testing in KeyBindUp + the label pass.
    private readonly List<(ShuttleHudObject Obj, Vector2 ScreenPos, bool StarSystemDrawn)> _hudVisible = new();
    private readonly List<(NetEntity Entity, Vector2 ScreenPos, float Radius)> _hudHits = new();
    private readonly List<Vector2> _hudIconVerts = new();
    private ShuttleHudObject? _hudHoverObject;

    // Filter chips drawn top-left; rects recomputed in DrawHudOverlay.
    private readonly UIBox2[] _hudChipRects = new UIBox2[3];

    // Alt+RMB context menu state (drawn, hit-tested by deterministic rect math).
    private bool _hudMenuOpen;
    private Vector2 _hudMenuPos;
    private NetEntity? _hudMenuTarget;
    private Vector2 _hudMenuCoords;

    private Font HudFont => _hudMonoFont ?? _font;

    /// <summary>Pushes the tactical HUD snapshot that drives icons/labels/marker.</summary>
    public void SetHudState(ShuttleHudState? state)
    {
        _hudState = state;
        EnsureHudMonoFont();
        ReconcilePendingHud(state);
    }

    private double HudPendingNow => _timing.RealTime.TotalSeconds;

    private void SetPendingHudMarker(MapCoordinates coords)
    {
        _pendingMarker = coords.Position;
        _pendingMarkerTime = HudPendingNow;
        _pendingMarkerCleared = false;
    }

    private void SetPendingHudSelected(NetEntity entity)
    {
        _pendingSelected = entity;
        _pendingSelectedTime = HudPendingNow;
        _pendingSelectedCleared = false;
    }

    private void ClearPendingHudMarkerLocal()
    {
        _pendingMarker = null;
        _pendingMarkerCleared = true;
        _pendingMarkerClearedTime = HudPendingNow;
    }

    private void ClearPendingHudSelectedLocal()
    {
        _pendingSelected = null;
        _pendingSelectedCleared = true;
        _pendingSelectedClearedTime = HudPendingNow;
    }

    private void ReconcilePendingHud(ShuttleHudState? state)
    {
        var now = HudPendingNow;

        if (_pendingMarker is { } pendingMarker)
        {
            var confirmed = state?.Marker is { } serverMarker
                            && Vector2.Distance(serverMarker, pendingMarker) < 0.5f;
            if (confirmed || now - _pendingMarkerTime > HudPendingSeconds)
                _pendingMarker = null;
        }

        if (_pendingMarkerCleared && (state?.Marker == null || now - _pendingMarkerClearedTime > HudPendingSeconds))
            _pendingMarkerCleared = false;

        if (_pendingSelected is { } pendingSelected)
        {
            var confirmed = state?.SelectedTarget == pendingSelected;
            if (confirmed || now - _pendingSelectedTime > HudPendingSeconds)
                _pendingSelected = null;
        }

        if (_pendingSelectedCleared && (state?.SelectedTarget == null || now - _pendingSelectedClearedTime > HudPendingSeconds))
            _pendingSelectedCleared = false;
    }

    /// <summary>Marker to draw right now: local pending wins over a stale server snapshot.</summary>
    private bool TryGetEffectiveMarker(out Vector2 marker)
    {
        marker = default;
        var now = HudPendingNow;

        if (_pendingMarker is { } pending
            && now - _pendingMarkerTime <= HudPendingSeconds)
        {
            marker = pending;
            return true;
        }

        if (_pendingMarkerCleared && now - _pendingMarkerClearedTime <= HudPendingSeconds)
            return false;

        if (_hudState?.MarkerVisible == true && _hudState.Marker is { } serverMarker)
        {
            marker = serverMarker;
            return true;
        }

        return false;
    }

    private void EnsureHudMonoFont()
    {
        if (_hudMonoTried)
            return;

        _hudMonoTried = true;
        try
        {
            var cache = IoCManager.Resolve<IResourceCache>();
            var resource = cache.GetResource<FontResource>("/Fonts/_LuaM/PTMono/PTM55FT.ttf");
            _hudMonoFont = new VectorFont(resource, 10);
        }
        catch
        {
            _hudMonoFont = null; // fall back to the regular map font
        }
    }

    /// <summary>
    ///     Resolves a HUD object's map position (anchor entity + local offset).
    ///     Falls back to the raw position in the viewed map when the anchor is gone.
    /// </summary>
    internal bool TryGetHudObjectMapPos(ShuttleHudObject obj, out MapCoordinates coords)
    {
        coords = default;

        if (EntManager.TryGetEntity(obj.Coordinates.NetEntity, out var anchor) &&
            EntManager.EntityExists(anchor))
        {
            var entityCoords = new EntityCoordinates(anchor.Value, obj.Coordinates.Position);
            coords = _xformSystem.ToMapCoordinates(entityCoords);
            return true;
        }

        if (ViewingMap != MapId.Nullspace && obj.Coordinates.Position != Vector2.Zero)
        {
            coords = new MapCoordinates(obj.Coordinates.Position, ViewingMap);
            return true;
        }

        return false;
    }

    private Vector2 WorldToScreen(Matrix3x2 matty, Vector2 mapPosition)
    {
        var relative = Vector2.Transform(mapPosition, matty);
        relative = relative with { Y = -relative.Y };
        return ScalePosition(relative);
    }

    private static Color GetHudObjectColor(ShuttleHudObject obj)
    {
        // Unified with the inspector list icons (ShuttleMapIcons): kind colours win
        // for fixed sites (amber stations/depots, blue planets), relation colours
        // for ships, hostile always danger. Never a near-white filled block.
        return ShuttleMapIcons.GetColor(obj);
    }

    private static bool IsHudImportant(ShuttleHudObject obj)
    {
        return obj.Kind is ShuttleHudObjectKind.Ship
            or ShuttleHudObjectKind.Station
            or ShuttleHudObjectKind.Outpost
            or ShuttleHudObjectKind.Fuel
            or ShuttleHudObjectKind.Planet;
    }

    private bool IsHudSelected(ShuttleHudObject obj)
    {
        var now = HudPendingNow;

        if (_pendingSelected is { } pending
            && now - _pendingSelectedTime <= HudPendingSeconds)
        {
            return obj.Entity == pending;
        }

        if (_hudState == null)
            return false;

        if (_pendingSelectedCleared && now - _pendingSelectedClearedTime <= HudPendingSeconds)
            return false;

        return obj.Selected ||
               (_hudState.SelectedTarget != null && obj.Entity == _hudState.SelectedTarget.Value);
    }

    private void EnsureNebulae()
    {
        if (_nebulaeGenerated)
            return;

        _nebulaeGenerated = true;
        var rng = new Random(90210);
        for (var i = 0; i < 16; i++)
        {
            var pos = new Vector2(rng.NextSingle() * HudNebulaTile, rng.NextSingle() * HudNebulaTile);
            var radius = 4000f + rng.NextSingle() * 9000f;
            var color = HudNebulaColors[rng.Next(HudNebulaColors.Length)];
            _nebulaBlobs.Add((pos, radius, color));
        }
    }

    /// <summary>Procedural coloured nebula field, tiled over the visible world rect. No assets.</summary>
    private void DrawHudNebulae(DrawingHandleScreen handle)
    {
        if (_hudState == null || MinimapScale <= 0f || PixelSize.X <= 0 || PixelSize.Y <= 0)
            return;

        EnsureNebulae();
        var matty = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);
        var half = new Vector2(PixelSize.X, PixelSize.Y) / (MinimapScale * 2f);
        var min = Offset - half;
        var max = Offset + half;

        var cellMinX = (int) MathF.Floor(min.X / HudNebulaTile);
        var cellMaxX = (int) MathF.Floor(max.X / HudNebulaTile);
        var cellMinY = (int) MathF.Floor(min.Y / HudNebulaTile);
        var cellMaxY = (int) MathF.Floor(max.Y / HudNebulaTile);

        for (var cx = cellMinX; cx <= cellMaxX; cx++)
        {
            for (var cy = cellMinY; cy <= cellMaxY; cy++)
            {
                var cellOrigin = new Vector2(cx * HudNebulaTile, cy * HudNebulaTile);
                foreach (var (blobPos, blobRadius, blobColor) in _nebulaBlobs)
                {
                    var screenPos = WorldToScreen(matty, cellOrigin + blobPos);
                    var radiusPx = blobRadius * MinimapScale;
                    if (radiusPx < 3f)
                        continue;
                    if (screenPos.X + radiusPx < 0 || screenPos.Y + radiusPx < 0 ||
                        screenPos.X - radiusPx > PixelSize.X || screenPos.Y - radiusPx > PixelSize.Y)
                    {
                        continue;
                    }

                    handle.DrawCircle(screenPos, radiusPx, blobColor.WithAlpha(0.045f));
                    handle.DrawCircle(screenPos, radiusPx * 0.65f, blobColor.WithAlpha(0.06f));
                    handle.DrawCircle(screenPos, radiusPx * 0.35f, blobColor.WithAlpha(0.085f));
                }
            }
        }
    }

    private bool TryGetShipScreenPos(Matrix3x2 matty, out Vector2 pos)
    {
        pos = new Vector2(MidPoint.X, MidPoint.Y);

        if (_shuttleEntity == null ||
            !EntManager.TryGetComponent(_shuttleEntity, out TransformComponent? shuttleXform))
        {
            return false;
        }

        var gridPhysics = _physicsQuery.GetComponent(_shuttleEntity.Value);
        var (gridPos, gridRot) = _xformSystem.GetWorldPositionRotation(shuttleXform);
        gridPos = Maps.GetGridPosition((_shuttleEntity.Value, gridPhysics), gridPos, gridRot);
        pos = WorldToScreen(matty, gridPos);
        return true;
    }

    private static float PickHudStep(float worldRange)
    {
        var target = MathF.Max(worldRange / 3f, 100f);
        foreach (var step in HudNiceSteps)
        {
            if (step >= target)
                return step;
        }

        return HudNiceSteps[^1];
    }

    /// <summary>Axes, compass, scale bar, telemetry position, label-mode chips. No distance rings/zones.</summary>
    private void DrawHudOverlay(DrawingHandleScreen handle, Matrix3x2 matty)
    {
        if (_hudState == null || MinimapScale <= 0f)
            return;

        var font = HudFont;
        TryGetShipScreenPos(matty, out var shipPos);

        if (BssJumpMode)
            DrawBssJumpRing(handle, font, shipPos);

        // Axes through the own ship.
        var axisColor = ShuttleHudStyle.Accent.WithAlpha(0.08f);
        handle.DrawLine(new Vector2(0f, shipPos.Y), new Vector2(PixelSize.X, shipPos.Y), axisColor);
        handle.DrawLine(new Vector2(shipPos.X, 0f), new Vector2(shipPos.X, PixelSize.Y), axisColor);

        DrawHudCompass(handle, font);
        DrawHudScaleBar(handle, font);
        DrawHudFilterChips(handle, font);
    }

    /// <summary>
    /// Wave K: the BSS jump radius (SharedShuttleSystem.FTLRange via
    /// GetFTLRange) around the shuttle while BSS mode is active — translucent
    /// fill, accent outline and a labelled chip on the ring's top. Drawn from
    /// DrawHudOverlay so it shows in both map draw branches; the handle clips
    /// to the control rect when the ring is larger than the viewport.
    /// </summary>
    private void DrawBssJumpRing(DrawingHandleScreen handle, Font font, Vector2 shipPos)
    {
        if (_shuttleEntity is not { } shuttle || MinimapScale <= 0f)
            return;

        var radiusPx = _shuttles.GetFTLRange(shuttle) * MinimapScale;
        if (radiusPx <= 0f)
            return;

        handle.DrawCircle(shipPos, radiusPx, ShuttleHudStyle.Accent.WithAlpha(0.05f));
        handle.DrawCircle(shipPos, radiusPx, ShuttleHudStyle.Accent, filled: false);

        var label = Loc.GetString("shuttle-console-wavek-bss-range-label");
        var dims = handle.GetDimensions(font, label, 1f);
        var labelPos = new Vector2(
            Math.Clamp(shipPos.X - dims.X * 0.5f, 4f, MathF.Max(4f, PixelSize.X - dims.X - 4f)),
            Math.Clamp(shipPos.Y - radiusPx - dims.Y - 4f, 4f, MathF.Max(4f, PixelSize.Y - dims.Y - 4f)));
        ShuttleHudStyle.DrawBackdropLabel(handle, font, labelPos, label, 1f, ShuttleHudStyle.Accent);
    }

    private void DrawHudCompass(DrawingHandleScreen handle, Font font)
    {
        var center = new Vector2(PixelSize.X - 48f, 56f);
        const float radius = 30f;
        if (center.X - radius < 0)
            return;

        handle.DrawCircle(center, radius, ShuttleHudStyle.Muted.WithAlpha(0.7f), filled: false);

        // Cardinal ticks.
        var rimColor = ShuttleHudStyle.TextDim.WithAlpha(0.8f);
        for (var i = 0; i < 4; i++)
        {
            var angle = Math.PI / 2d * i;
            var dir = new Vector2((float) Math.Cos(angle), (float) Math.Sin(angle));
            handle.DrawLine(center + dir * (radius - 6f), center + dir * radius, rimColor);
        }

        DrawCompassLetter(handle, font, center + new Vector2(0f, -radius - 12f), "N", ShuttleHudStyle.Text);
        DrawCompassLetter(handle, font, center + new Vector2(radius + 10f, 0f), "E", ShuttleHudStyle.TextDim);
        DrawCompassLetter(handle, font, center + new Vector2(0f, radius + 12f), "S", ShuttleHudStyle.TextDim);
        DrawCompassLetter(handle, font, center + new Vector2(-radius - 10f, 0f), "W", ShuttleHudStyle.TextDim);

        // Red north marker.
        var north = center + new Vector2(0f, -(radius - 4f));
        _hudIconVerts.Clear();
        _hudIconVerts.Add(north + new Vector2(0f, -5f));
        _hudIconVerts.Add(north + new Vector2(-4f, 3f));
        _hudIconVerts.Add(north + new Vector2(4f, 3f));
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _hudIconVerts, ShuttleHudStyle.Danger);

        // Heading needle from telemetry, when available.
        if (_hudState != null)
        {
            var headingRad = _hudState.Telemetry.HeadingDegrees * MathF.PI / 180f;
            var dir = new Vector2(MathF.Sin(headingRad), -MathF.Cos(headingRad));
            handle.DrawLine(center, center + dir * (radius - 8f), ShuttleHudStyle.Accent);
        }
    }

    private void DrawCompassLetter(DrawingHandleScreen handle, Font font, Vector2 center, string text, Color color)
    {
        var dims = handle.GetDimensions(font, text, 1f);
        handle.DrawString(font, center - dims * 0.5f, text, 1f, color);
    }

    private void DrawHudScaleBar(DrawingHandleScreen handle, Font font)
    {
        // Telemetry position chip (above the scale bar; mouse coords are drawn by DrawData below it).
        if (_hudState != null)
        {
            var telemetry = _hudState.Telemetry;
            var posText = $"{Loc.GetString("hud-map-position-label")}: {HudMapFormat.Coords(telemetry.Position)}";
            ShuttleHudStyle.DrawBackdropLabel(handle, font, new Vector2(6f, PixelSize.Y - 66f),
                posText, 1f, ShuttleHudStyle.Text);
        }

        // Pick the nicest step whose pixel length fits the bar.
        var step = PickHudStep(WorldRange);
        while (step > HudNiceSteps[0] && step * MinimapScale > 180f)
        {
            var index = Array.IndexOf(HudNiceSteps, step);
            step = HudNiceSteps[index - 1];
        }

        var lengthPx = step * MinimapScale;
        if (lengthPx < 24f)
            return;

        var origin = new Vector2(10f, PixelSize.Y - 40f);
        var end = origin + new Vector2(lengthPx, 0f);
        var color = ShuttleHudStyle.TextDim;
        handle.DrawLine(origin, end, color);
        handle.DrawLine(origin + new Vector2(0f, -4f), origin + new Vector2(0f, 4f), color);
        handle.DrawLine(end + new Vector2(0f, -4f), end + new Vector2(0f, 4f), color);
        handle.DrawLine(origin + new Vector2(lengthPx * 0.5f, -3f), origin + new Vector2(lengthPx * 0.5f, 3f), color);

        var label = HudMapFormat.Distance(step);
        var dims = handle.GetDimensions(font, label, 1f);
        handle.DrawString(font, new Vector2(origin.X + lengthPx * 0.5f - dims.X * 0.5f, origin.Y - dims.Y - 5f),
            label, 1f, color);
    }

    private void DrawHudFilterChips(DrawingHandleScreen handle, Font font)
    {
        var pos = new Vector2(8f, 8f);
        for (var i = 0; i < HudChipKeys.Length; i++)
        {
            var text = Loc.GetString(HudChipKeys[i]);
            var dims = handle.GetDimensions(font, text, 1f);
            var rect = new UIBox2(pos.X, pos.Y, pos.X + dims.X + 12f, pos.Y + dims.Y + 6f);
            _hudChipRects[i] = rect;

            var active = HudLabelMode == HudChipModes[i];
            handle.DrawRect(rect, active
                ? ShuttleHudStyle.Accent.WithAlpha(0.22f)
                : ShuttleHudStyle.LabelBackdrop);
            handle.DrawRect(rect, active ? ShuttleHudStyle.Accent : ShuttleHudStyle.BorderDim, filled: false);
            handle.DrawString(font, pos + new Vector2(6f, 3f), text, 1f,
                active ? ShuttleHudStyle.Accent : ShuttleHudStyle.TextDim);

            pos = new Vector2(rect.Right + 6f, pos.Y);
        }
    }

    /// <summary>Draws HUD sector objects (icons/labels/selection/hover/marker) over the legacy grid layer.</summary>
    private void DrawHudObjects(DrawingHandleScreen handle, Matrix3x2 matty)
    {
        _hudHits.Clear();
        _hudVisible.Clear();
        _hudHoverObject = null;

        if (_hudState == null || ViewingMap == MapId.Nullspace)
            return;

        var font = HudFont;
        var mousePos = _inputs.MouseScreenPosition;
        var mouseValid = mousePos.Window != WindowId.Invalid;
        var mouseLocal = mouseValid ? GetLocalPosition(mousePos) : new Vector2(-1000f, -1000f);
        // HUD-FIX: clamp HUD icon size across the widened zoom range.
        var baseSize = Math.Clamp(GetMapObjectRadius() * 0.85f, 7f, 24f);
        var hoverRange = MathF.Max(18f * UIScale, baseSize + 8f);

        float nearestHover = float.MaxValue;
        ShuttleHudObject? hoverObj = null;
        Vector2 hoverScreenPos = default;

        ShuttleHudObject? selectedObj = null;
        Vector2 selectedScreenPos = default;
        float selectedDist = 0f;
        var selectedRingRadius = 0f;
        var hoverRingRadius = 0f;

        foreach (var obj in _hudState.Objects)
        {
            // Wave K: filtered-out categories draw nothing and never enter
            // the hit list, so hidden objects cannot be clicked either.
            if (!HudCategoryVisible(obj))
                continue;

            if (!TryGetHudObjectMapPos(obj, out var mapCoords) || mapCoords.MapId != ViewingMap)
                continue;

            var screenPos = WorldToScreen(matty, mapCoords.Position);
            var size = baseSize * (obj.Kind switch
            {
                ShuttleHudObjectKind.Planet => 1.8f,
                ShuttleHudObjectKind.Asteroid => 1.6f,
                ShuttleHudObjectKind.Station => 1.3f,
                _ => 1f,
            });

            // Wave J: a planet the star-system layer already drew this frame
            // (coloured shader/procedural body, true or edge-clamped position)
            // must not get the flat HUD glyph stamped over it. The hit-list,
            // selection brackets and hover ring below still use its position.
            var isPlanet = obj.Kind == ShuttleHudObjectKind.Planet;
            (string Name, Vector2 Pos, float Radius, bool Edge, Color Color) drawnPlanet =
                (string.Empty, Vector2.Zero, 0f, false, Color.Transparent);
            var starSystemDrawn = isPlanet && TryGetDrawnMapPlanet(screenPos, obj.Name, out drawnPlanet);
            var effectivePos = starSystemDrawn ? drawnPlanet.Pos : screenPos;

            // Planets without a drawn star-system body (no built system, or a
            // body outside it) still get an edge indicator instead of being
            // culled away the moment they leave the viewport.
            if (isPlanet && !starSystemDrawn &&
                (screenPos.X < 0f || screenPos.Y < 0f ||
                 screenPos.X > PixelSize.X || screenPos.Y > PixelSize.Y))
            {
                const float edgeMargin = 20f; // Wave K: matches the larger edge bodies
                effectivePos = new Vector2(
                    Math.Clamp(screenPos.X, edgeMargin, MathF.Max(PixelSize.X - edgeMargin, edgeMargin)),
                    Math.Clamp(screenPos.Y, edgeMargin, MathF.Max(PixelSize.Y - edgeMargin, edgeMargin)));
            }

            if (effectivePos.X < -size - 24f || effectivePos.Y < -size - 24f ||
                effectivePos.X > PixelSize.X + size + 24f || effectivePos.Y > PixelSize.Y + size + 24f)
            {
                continue;
            }

            // Clickable at the drawn body (or its edge marker); the true
            // position stays clickable too while an edge body is near the rim.
            _hudHits.Add((obj.Entity, effectivePos, starSystemDrawn ? MathF.Max(size, drawnPlanet.Radius) : size));
            if (starSystemDrawn && drawnPlanet.Edge && (effectivePos - screenPos).LengthSquared() > 1f)
                _hudHits.Add((obj.Entity, screenPos, size));
            _hudVisible.Add((obj, effectivePos, starSystemDrawn));

            var selected = IsHudSelected(obj);
            if (!starSystemDrawn)
            {
                // Unified vector glyph (same renderer as the inspector list rows).
                // Visual size stays compact (6–17 px) across the whole zoom range;
                // the hit radius above keeps the old generous size for clicking.
                // Wave K: planets without a star-system body get a larger disc.
                var visualSize = isPlanet
                    ? Math.Clamp(size, 12f, 26f)
                    : Math.Clamp(size, 6f, 17f);
                var facing = obj.Velocity.LengthSquared() > 0.01f
                    ? Vector2.Normalize(new Vector2(obj.Velocity.X, -obj.Velocity.Y))
                    : new Vector2(0f, -1f);
                ShuttleMapIcons.Draw(handle, effectivePos, visualSize,
                    ShuttleMapIcons.GetKind(obj), GetHudObjectColor(obj), facing);
            }

            if (selected)
            {
                selectedObj = obj;
                selectedScreenPos = effectivePos;
                selectedDist = obj.Distance;
                selectedRingRadius = starSystemDrawn
                    ? MathF.Max(baseSize * 1.9f, drawnPlanet.Radius + 6f)
                    : baseSize * 1.9f;
            }

            if (mouseValid)
            {
                var distToMouse = (effectivePos - mouseLocal).Length();
                if (distToMouse <= hoverRange && distToMouse < nearestHover)
                {
                    nearestHover = distToMouse;
                    hoverObj = obj;
                    hoverScreenPos = effectivePos;
                    hoverRingRadius = starSystemDrawn
                        ? MathF.Max(baseSize * 1.5f, drawnPlanet.Radius + 4f)
                        : baseSize * 1.5f;
                }
            }
        }

        _hudHoverObject = hoverObj;

        // Autopilot course line: own ship -> selected target while autopilot is active.
        if (selectedObj != null && _hudState.AutopilotActive &&
            TryGetShipScreenPos(matty, out var shipPos))
        {
            handle.DrawDottedLine(shipPos, selectedScreenPos, ShuttleHudStyle.Ok.WithAlpha(0.55f),
                (float) _timing.RealTime.TotalSeconds * 30f);
        }

        // Server marker (or the immediately-shown pending marker after a click).
        if (TryGetEffectiveMarker(out var markerPos))
        {
            var markerScreen = WorldToScreen(matty, markerPos);
            if (ScreenInView(markerScreen))
            {
                var color = ShuttleHudStyle.Accent;
                var s = baseSize;
                _hudIconVerts.Clear();
                _hudIconVerts.Add(markerScreen + new Vector2(0f, -s));
                _hudIconVerts.Add(markerScreen + new Vector2(s, 0f));
                _hudIconVerts.Add(markerScreen + new Vector2(0f, s));
                _hudIconVerts.Add(markerScreen + new Vector2(-s, 0f));
                handle.DrawPrimitives(DrawPrimitiveTopology.LineLoop, _hudIconVerts, color);
                var markerText = Loc.GetString("hud-map-marker");
                var md = handle.GetDimensions(font, markerText, 1f);
                ShuttleHudStyle.DrawBackdropLabel(handle, font,
                    markerScreen - new Vector2(md.X * 0.5f, md.Y + s + 4f), markerText, 1f, color);
            }
        }

        // Labels (mode-gated), drawn after icons so they stay readable.
        foreach (var (obj, screenPos, starSystemDrawn) in _hudVisible)
        {
            // Wave J: the star-system layer already labelled this planet (its
            // name is under the body, or under the edge marker). Drawing the
            // HUD name here too would stamp it twice; the selected-target
            // caption and hover ring below still mark the object.
            if (starSystemDrawn)
                continue;

            var isSelected = IsHudSelected(obj);
            var isHover = obj == hoverObj;
            if (!isSelected && !isHover)
            {
                if (HudLabelMode == ShuttleMapHudLabelMode.NoNames)
                    continue;
                if (HudLabelMode == ShuttleMapHudLabelMode.Important && !IsHudImportant(obj))
                    continue;
            }

            var name = string.IsNullOrWhiteSpace(obj.Name)
                ? Loc.GetString("shuttle-console-unknown")
                : obj.Name;
            var text = isHover && !isSelected
                ? $"{name} · {HudMapFormat.Distance(obj.Distance)}"
                : name;
            var dims = handle.GetDimensions(font, text, 1f);
            ShuttleHudStyle.DrawBackdropLabel(handle, font,
                screenPos + new Vector2(-dims.X * 0.5f, baseSize + 6f),
                text, 1f, GetHudObjectColor(obj));
        }

        // Selected target: green ring + corner brackets + «Цель (dist)» caption.
        if (selectedObj != null)
        {
            var ring = selectedRingRadius > 0f ? selectedRingRadius : baseSize * 1.9f;
            handle.DrawCircle(selectedScreenPos, ring, ShuttleHudStyle.Ok, filled: false);
            DrawHudBrackets(handle, selectedScreenPos, ring + 4f, ShuttleHudStyle.Ok);

            var caption = Loc.GetString("hud-map-target-label",
                ("distance", HudMapFormat.Distance(selectedDist)));
            var dims = handle.GetDimensions(font, caption, 1f);
            ShuttleHudStyle.DrawBackdropLabel(handle, font,
                selectedScreenPos + new Vector2(-dims.X * 0.5f, -ring - dims.Y - 6f),
                caption, 1f, ShuttleHudStyle.Ok);
        }

        if (hoverObj != null && hoverObj != selectedObj)
        {
            handle.DrawCircle(hoverScreenPos, hoverRingRadius > 0f ? hoverRingRadius : baseSize * 1.5f,
                ShuttleHudStyle.TextDim.WithAlpha(0.7f), filled: false);
        }

        DrawHudContextMenu(handle, font);
    }

    private bool ScreenInView(Vector2 pos)
    {
        return pos.X >= -40f && pos.Y >= -40f && pos.X <= PixelSize.X + 40f && pos.Y <= PixelSize.Y + 40f;
    }

    private static void DrawHudBrackets(DrawingHandleScreen handle, Vector2 center, float extent, Color color)
    {
        var arm = extent * 0.35f;
        var corners = new[]
        {
            new Vector2(center.X - extent, center.Y - extent),
            new Vector2(center.X + extent, center.Y - extent),
            new Vector2(center.X - extent, center.Y + extent),
            new Vector2(center.X + extent, center.Y + extent),
        };
        var sx = new[] { 1f, -1f, 1f, -1f };
        var sy = new[] { 1f, 1f, -1f, -1f };

        for (var i = 0; i < corners.Length; i++)
        {
            var corner = corners[i];
            handle.DrawLine(corner, corner + new Vector2(sx[i] * arm, 0f), color);
            handle.DrawLine(corner, corner + new Vector2(0f, sy[i] * arm), color);
        }
    }

    // Icon glyphs: ShuttleMapIcons.Draw (shared with the inspector object list).
    // The old per-kind blocks (filled squares / plain discs) are gone.

    // ---- Alt+RMB context menu (drawn on the map, hit-tested in TryHandleHudClick) ----

    private const float HudMenuWidth = 184f;
    private const float HudMenuItemHeight = 24f;

    private static readonly string[] HudMenuKeys =
    {
        "hud-map-ctx-follow",
        "hud-map-ctx-autopilot",
        "hud-map-ctx-info",
        "hud-map-ctx-copy",
    };

    private UIBox2 GetHudMenuItemRect(int index)
    {
        var top = _hudMenuPos.Y + 4f + index * HudMenuItemHeight;
        return new UIBox2(_hudMenuPos.X + 4f, top, _hudMenuPos.X + HudMenuWidth - 4f, top + HudMenuItemHeight);
    }

    private UIBox2 GetHudMenuBox()
    {
        return new UIBox2(_hudMenuPos.X, _hudMenuPos.Y,
            _hudMenuPos.X + HudMenuWidth, _hudMenuPos.Y + 8f + HudMenuKeys.Length * HudMenuItemHeight);
    }

    private void DrawHudContextMenu(DrawingHandleScreen handle, Font font)
    {
        if (!_hudMenuOpen || _hudMenuTarget == null)
            return;

        var box = GetHudMenuBox();
        // Keep the menu inside the control.
        if (box.Right > PixelSize.X)
        {
            var dx = PixelSize.X - 4f - box.Right;
            _hudMenuPos = _hudMenuPos with { X = _hudMenuPos.X + dx };
            box = GetHudMenuBox();
        }
        if (box.Bottom > PixelSize.Y)
        {
            var dy = PixelSize.Y - 4f - box.Bottom;
            _hudMenuPos = _hudMenuPos with { Y = _hudMenuPos.Y + dy };
            box = GetHudMenuBox();
        }

        handle.DrawRect(box, ShuttleHudStyle.Card);
        handle.DrawRect(box, ShuttleHudStyle.Accent, filled: false);

        // Hover highlight follows the mouse.
        var mouseLocal = GetLocalPosition(_inputs.MouseScreenPosition);

        for (var i = 0; i < HudMenuKeys.Length; i++)
        {
            var rect = GetHudMenuItemRect(i);
            if (RectContains(rect, mouseLocal))
                handle.DrawRect(rect, ShuttleHudStyle.Accent.WithAlpha(0.18f));

            handle.DrawString(font, new Vector2(rect.Left + 6f, rect.Top + 5f),
                Loc.GetString(HudMenuKeys[i]), 1f, ShuttleHudStyle.Text);
        }
    }

    private static bool RectContains(UIBox2 rect, Vector2 point)
    {
        return point.X >= rect.Left && point.Y >= rect.Top && point.X <= rect.Right && point.Y <= rect.Bottom;
    }

    private void SendHudCommand(ShuttleHudCommand command, NetEntity? entity)
    {
        HudCommandRequested?.Invoke(new ShuttleHudCommandMessage
        {
            Command = command,
            Entity = entity,
            TargetEntity = entity,
        });
    }

    private void ExecuteHudMenuAction(int index)
    {
        var target = _hudMenuTarget;

        switch (index)
        {
            case 0: // Follow
                if (target != null)
                    SendHudCommand(ShuttleHudCommand.AutopilotFollowTarget, target);
                break;
            case 1: // Autopilot to object + engage
                if (target != null)
                {
                    SendHudCommand(ShuttleHudCommand.AutopilotToObject, target);
                    SendHudCommand(ShuttleHudCommand.AutopilotEngage, target);
                }
                break;
            case 2: // Info: select (MapScreen centres + fills the card)
                if (target != null)
                    HudSelectTargetRequested?.Invoke(target.Value);
                break;
            case 3: // Copy coordinates
                _clipboard.SetText(HudMapFormat.Coords(_hudMenuCoords));
                break;
        }
    }

    /// <summary>
    ///     Wave K plain-RMB (no Alt, no drag) semantics on the sector map:
    ///     RMB on the marker itself removes only the marker (plus the target
    ///     when the selected object sits exactly there); RMB anywhere else
    ///     cancels the selected target but never touches the marker. With
    ///     nothing selected and no marker hit it is a no-op. Alt+RMB keeps
    ///     the context menu in the caller.
    /// </summary>
    private bool TryHandleHudRightClickClear(Vector2 point)
    {
        if (_hudState == null || ViewingMap == MapId.Nullspace)
            return false;

        var now = HudPendingNow;
        var hitRange = MathF.Max(18f * UIScale, GetMapObjectRadius() + 10f);
        var matty = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);

        var markerHit = false;
        if (TryGetEffectiveMarker(out var markerPos))
        {
            var markerScreen = WorldToScreen(matty, markerPos);
            markerHit = (markerScreen - point).Length() <= hitRange;
        }

        NetEntity? nearest = null;
        var nearestDist = float.MaxValue;
        foreach (var (entity, screenPos, radius) in _hudHits)
        {
            var dist = (screenPos - point).Length();
            var range = MathF.Max(radius + 8f, 18f * UIScale);
            if (dist <= range && dist < nearestDist)
            {
                nearestDist = dist;
                nearest = entity;
            }
        }

        NetEntity? selected = null;
        if (_pendingSelected is { } pendingSelected && now - _pendingSelectedTime <= HudPendingSeconds)
            selected = pendingSelected;
        else if (!_pendingSelectedCleared || now - _pendingSelectedClearedTime > HudPendingSeconds)
            selected = _hudState.SelectedTarget;

        var selectedHit = selected != null && nearest == selected;

        if (markerHit)
        {
            ClearPendingHudMarkerLocal();
            SendHudCommand(ShuttleHudCommand.ClearMarker, null);
            HudMarkerClearedRequested?.Invoke();

            // An object target sharing the clicked spot is cancelled together
            // with the marker; a target elsewhere keeps living.
            if (selectedHit)
            {
                ClearPendingHudSelectedLocal();
                HudClearTargetRequested?.Invoke();
            }

            return true;
        }

        if (selected == null)
            return false;

        ClearPendingHudSelectedLocal();
        HudClearTargetRequested?.Invoke();
        return true;
    }

    /// <summary>
    ///     Handles HUD-map clicks when not in FTL preview mode (Wave K):
    ///     drag = pan (release swallowed), single LMB on an object = select
    ///     target, double LMB = set marker only, plain RMB on the marker =
    ///     clear marker, plain RMB elsewhere = clear target, filter chips,
    ///     Alt+RMB context menu. Returns true when the click was consumed.
    /// </summary>
    private bool TryHandleHudClick(GUIBoundKeyEventArgs args)
    {
        if (_hudState == null || ViewingMap == MapId.Nullspace)
            return false;

        var point = args.RelativePixelPosition;
        if (point.X < 0 || point.Y < 0 || point.X > PixelSize.X || point.Y > PixelSize.Y)
            return false;

        // Context menu open: item click executes, any other click closes.
        if (_hudMenuOpen)
        {
            _hudMenuOpen = false;
            if (args.Function == EngineKeyFunctions.UIClick)
            {
                for (var i = 0; i < HudMenuKeys.Length; i++)
                {
                    if (RectContains(GetHudMenuItemRect(i), point))
                    {
                        ExecuteHudMenuAction(i);
                        break;
                    }
                }
            }

            return true;
        }

        if (args.Function == EngineKeyFunctions.UIRightClick)
        {
            // Wave K: a dragged RMB release is a pan, never a menu/clear.
            if (HudRightDragged(point))
                return true;

            var altHeld = _inputs.IsKeyDown(Keyboard.Key.Alt);
            if (!altHeld)
                return TryHandleHudRightClickClear(point);

            // Open the menu on the nearest object under the cursor.
            NetEntity? best = null;
            var bestDist = float.MaxValue;
            Vector2 bestCoords = default;
            var matty = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);
            foreach (var obj in _hudState.Objects)
            {
                if (!HudCategoryVisible(obj))
                    continue;

                if (!TryGetHudObjectMapPos(obj, out var mapCoords) || mapCoords.MapId != ViewingMap)
                    continue;

                var screenPos = WorldToScreen(matty, mapCoords.Position);
                var dist = (screenPos - point).Length();
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = obj.Entity;
                    bestCoords = mapCoords.Position;
                }
            }

            var hitRange = MathF.Max(18f * UIScale, GetMapObjectRadius() + 10f);
            if (best != null && bestDist <= hitRange)
            {
                _hudMenuOpen = true;
                _hudMenuPos = point;
                _hudMenuTarget = best;
                _hudMenuCoords = bestCoords;
                return true;
            }

            return false;
        }

        if (args.Function != EngineKeyFunctions.UIClick)
            return false;

        // Wave K: a dragged LMB release panned the map — never a click.
        if (HudLeftDragged(point))
            return true;

        // Filter chips (top-left).
        for (var i = 0; i < _hudChipRects.Length; i++)
        {
            if (RectContains(_hudChipRects[i], point))
            {
                HudLabelMode = HudChipModes[i];
                return true;
            }
        }

        // Nearest object wins.
        NetEntity? nearest = null;
        var nearestDist = float.MaxValue;
        foreach (var (entity, screenPos, radius) in _hudHits)
        {
            var dist = (screenPos - point).Length();
            var range = MathF.Max(radius + 8f, 18f * UIScale);
            if (dist <= range && dist < nearestDist)
            {
                nearestDist = dist;
                nearest = entity;
            }
        }

        // Wave K: reached only by a non-dragged release (drag = pan, handled
        // in the caller gate below via HudLeftDragged). Single click on an
        // object selects it as target; single click on empty space does
        // nothing; a double click additionally sets the marker (only).
        var now = _timing.RealTime.TotalSeconds;
        var doubleClicked = now - _lastHudClickSeconds < 0.4
                            && Vector2.Distance(point, _lastHudClickPos) < 10f;
        _lastHudClickSeconds = now;
        _lastHudClickPos = point;

        if (nearest != null)
        {
            SetPendingHudSelected(nearest.Value);
            HudSelectTargetRequested?.Invoke(nearest.Value);

            if (doubleClicked)
            {
                var markerCoords = new MapCoordinates(InverseMapPosition(args.RelativePosition), ViewingMap);
                foreach (var obj in _hudState.Objects)
                {
                    if (obj.Entity == nearest.Value && TryGetHudObjectMapPos(obj, out var objCoords))
                    {
                        markerCoords = objCoords;
                        break;
                    }
                }

                SetPendingHudMarker(markerCoords);
                HudMarkerRequested?.Invoke(markerCoords);
            }
        }
        else if (doubleClicked)
        {
            var coords = new MapCoordinates(InverseMapPosition(args.RelativePosition), ViewingMap);
            SetPendingHudMarker(coords);
            HudMarkerRequested?.Invoke(coords);
        }

        return true;
    }
}
