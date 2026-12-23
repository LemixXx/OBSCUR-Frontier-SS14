using System.Numerics;
using Content.Shared.Shuttles.BUIStates;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.Client.Shuttles.UI;

/// <summary>
///     OBSCUR HUD MAP: unified vector icon set for sector-map objects.
///     One <see cref="Draw"/> implementation feeds both the map
///     (<see cref="ShuttleMapControl"/>) and the inspector object list
///     (<see cref="MapScreen"/> via <see cref="ShuttleMapIconControl"/>), so an
///     object looks the same in both places. All glyphs are drawn with
///     <see cref="DrawingHandleScreen"/> primitives — no textures, no font
///     glyphs (the old ■/◆/● label glyphs rendered as blank squares).
///     Colours come from <see cref="GetColor"/>: kind wins for fixed sites,
///     HOSTILE always reads as danger (DESIGN palette: cyan #52E0CF,
///     success #66E88F, amber #FFBE55, danger #FF6464, muted #8098A8,
///     blue #4AA3E0).
/// </summary>
public enum ShuttleMapIconKind : byte
{
    Unknown,
    Ship,
    Station,
    Outpost,
    Fuel,
    Planet,
    Star,
    BlackHole,
    Asteroid,
    Debris,
    Drone,
    Beacon,
    Anomaly,
    Other,
}

public static class ShuttleMapIcons
{
    /// <summary>Maps a HUD snapshot object to its icon kind (relation-aware for ships).</summary>
    public static ShuttleMapIconKind GetKind(ShuttleHudObject obj)
    {
        return obj.Kind switch
        {
            ShuttleHudObjectKind.Ship => ShuttleMapIconKind.Ship,
            ShuttleHudObjectKind.Station => ShuttleMapIconKind.Station,
            ShuttleHudObjectKind.Outpost => ShuttleMapIconKind.Outpost,
            ShuttleHudObjectKind.Fuel => ShuttleMapIconKind.Fuel,
            ShuttleHudObjectKind.Planet => ShuttleMapIconKind.Planet,
            ShuttleHudObjectKind.Asteroid => ShuttleMapIconKind.Asteroid,
            ShuttleHudObjectKind.Debris => ShuttleMapIconKind.Debris,
            ShuttleHudObjectKind.Drone => ShuttleMapIconKind.Drone,
            ShuttleHudObjectKind.Beacon => ShuttleMapIconKind.Beacon,
            ShuttleHudObjectKind.Other => ShuttleMapIconKind.Other,
            _ => ShuttleMapIconKind.Unknown,
        };
    }

    /// <summary>
    ///     Icon colour for a HUD object: hostile contacts are always danger;
    ///     stations/outposts/fuel are amber, planets are blue, beacons cyan;
    ///     ships follow their relation.
    /// </summary>
    public static Color GetColor(ShuttleHudObject obj)
    {
        if (obj.Relation == ShuttleHudRelation.Hostile)
            return ShuttleHudStyle.Danger;

        switch (obj.Kind)
        {
            case ShuttleHudObjectKind.Station:
            case ShuttleHudObjectKind.Outpost:
            case ShuttleHudObjectKind.Fuel:
            case ShuttleHudObjectKind.Asteroid:
                return ShuttleHudStyle.Warning;
            case ShuttleHudObjectKind.Planet:
                return ShuttleHudStyle.Blue;
            case ShuttleHudObjectKind.Drone:
                return ShuttleHudStyle.Danger;
            case ShuttleHudObjectKind.Beacon:
                return ShuttleHudStyle.Accent;
        }

        switch (obj.Relation)
        {
            case ShuttleHudRelation.Self:
                return ShuttleHudStyle.Accent;
            case ShuttleHudRelation.Ally:
                return ShuttleHudStyle.Blue;
            case ShuttleHudRelation.Neutral:
                return ShuttleHudStyle.Text;
            case ShuttleHudRelation.Unaffiliated:
                return ShuttleHudStyle.TextDim;
        }

        return obj.Color != Color.White && obj.Color.A > 0
            ? obj.Color
            : ShuttleHudStyle.TextDim;
    }

    /// <summary>
    ///     Draws one icon centred at <paramref name="center"/>; <paramref name="size"/>
    ///     is the half-extent in pixels (8–16 on the sector map, ~10 in list rows).
    ///     <paramref name="dir"/> is the facing/velocity direction used by Ship/Drone
    ///     (defaults to up). Unknown/Other always draw a hollow diamond + core dot —
    ///     never a filled block.
    /// </summary>
    public static void Draw(DrawingHandleScreen handle, Vector2 center, float size,
        ShuttleMapIconKind kind, Color color, Vector2? dir = null)
    {
        var r = MathF.Max(size, 2f);
        var facing = dir is { } d && d.LengthSquared() > 0.001f ? Vector2.Normalize(d) : new Vector2(0f, -1f);
        var perp = new Vector2(-facing.Y, facing.X);

        switch (kind)
        {
            case ShuttleMapIconKind.Ship:
                // Chevron arrowhead pointing along travel, notched tail.
                var nose = center + facing * (r * 1.15f);
                var wingL = center - facing * (r * 0.75f) + perp * (r * 0.95f);
                var wingR = center - facing * (r * 0.75f) - perp * (r * 0.95f);
                var tail = center - facing * (r * 0.35f);
                DrawPoly(handle, color.WithAlpha(0.55f), fill: true, closed: true, nose, wingL, tail, wingR);
                DrawPoly(handle, color, fill: false, closed: true, nose, wingL, tail, wingR);
                return;

            case ShuttleMapIconKind.Station:
                // Square hull with a core dot and an antenna mast.
                var boxHalf = r * 0.72f;
                var rect = new UIBox2(center.X - boxHalf, center.Y - boxHalf,
                    center.X + boxHalf, center.Y + boxHalf);
                handle.DrawRect(rect, color.WithAlpha(0.16f));
                handle.DrawRect(rect, color, false);
                handle.DrawCircle(center, MathF.Max(1.4f, r * 0.24f), color);
                var mastTop = center + new Vector2(0f, -boxHalf - r * 0.34f);
                handle.DrawLine(center + new Vector2(0f, -boxHalf), mastTop, color);
                handle.DrawCircle(mastTop, MathF.Max(1.2f, r * 0.16f), color);
                return;

            case ShuttleMapIconKind.Outpost:
                // House/dome: pitched roof over a square body, small antenna.
                var roofTop = center + new Vector2(0f, -r * 0.95f);
                var roofL = center + new Vector2(-r * 0.85f, r * 0.05f);
                var roofR = center + new Vector2(r * 0.85f, r * 0.05f);
                var bodyRect = new UIBox2(center.X - r * 0.5f, center.Y + r * 0.05f,
                    center.X + r * 0.5f, center.Y + r * 0.8f);
                handle.DrawRect(bodyRect, color.WithAlpha(0.16f));
                handle.DrawRect(bodyRect, color, false);
                DrawPoly(handle, color.WithAlpha(0.4f), fill: true, closed: true, roofTop, roofR, roofL);
                DrawPoly(handle, color, fill: false, closed: true, roofTop, roofR, roofL);
                handle.DrawCircle(center + new Vector2(0f, r * 0.4f), MathF.Max(1.2f, r * 0.18f), color);
                return;

            case ShuttleMapIconKind.Fuel:
                // Droplet: round belly + pointed tip.
                var belly = center + new Vector2(0f, r * 0.28f);
                var tip = center + new Vector2(0f, -r);
                var shoulderL = center + new Vector2(-r * 0.42f, -r * 0.08f);
                var shoulderR = center + new Vector2(r * 0.42f, -r * 0.08f);
                handle.DrawCircle(belly, r * 0.58f, color.WithAlpha(0.3f));
                handle.DrawCircle(belly, r * 0.58f, color, false);
                DrawPoly(handle, color.WithAlpha(0.3f), fill: true, closed: true, tip, shoulderR, shoulderL);
                DrawPoly(handle, color, fill: false, closed: false, tip, shoulderL);
                DrawPoly(handle, color, fill: false, closed: false, tip, shoulderR);
                return;

            case ShuttleMapIconKind.Planet:
                // Disc with a tilted ring ellipse (Saturn-style), reads as a planet at any zoom.
                handle.DrawCircle(center, r * 0.72f, color.WithAlpha(0.35f));
                handle.DrawCircle(center, r * 0.72f, color, false);
                DrawEllipse(handle, center, r * 1.08f, r * 0.34f, -0.38f, color.WithAlpha(0.85f));
                handle.DrawCircle(center + new Vector2(-r * 0.22f, -r * 0.2f), MathF.Max(1.1f, r * 0.16f),
                    Color.White.WithAlpha(0.55f));
                return;

            case ShuttleMapIconKind.Star:
                // Four-point sparkle star.
                var top = center + new Vector2(0f, -r);
                var right = center + new Vector2(r, 0f);
                var bottom = center + new Vector2(0f, r);
                var left = center + new Vector2(-r, 0f);
                var c = r * 0.26f;
                DrawPoly(handle, color.WithAlpha(0.9f), fill: true, closed: true,
                    top,
                    center + new Vector2(c, -c), right,
                    center + new Vector2(c, c), bottom,
                    center + new Vector2(-c, c), left,
                    center + new Vector2(-c, -c));
                return;

            case ShuttleMapIconKind.BlackHole:
                // Black core disc inside a glowing accretion ring + tilted disk ellipse.
                handle.DrawCircle(center, r * 0.52f, new Color(0, 0, 0, 255));
                handle.DrawCircle(center, r * 0.52f, Color.White.WithAlpha(0.9f), false);
                handle.DrawCircle(center, r * 0.8f, color.WithAlpha(0.9f), false);
                handle.DrawCircle(center, r * 1.02f, color.WithAlpha(0.45f), false);
                DrawEllipse(handle, center, r * 1.15f, r * 0.3f, -0.32f, color.WithAlpha(0.7f));
                return;

            case ShuttleMapIconKind.Beacon:
                // Hollow diamond in a thin range ring (mockup-map beacon marker).
                handle.DrawCircle(center, r * 1.05f, color.WithAlpha(0.55f), false);
                DrawDiamond(handle, center, r * 0.72f, color, fillAlpha: 0.3f);
                handle.DrawCircle(center, MathF.Max(1.2f, r * 0.18f), color);
                return;

            case ShuttleMapIconKind.Asteroid:
                // Irregular rock: deterministic jagged polygon + two crater pits.
                var rock = GetAsteroidPoints(center, r);
                DrawPoly(handle, color.WithAlpha(0.32f), fill: true, closed: true, rock);
                DrawPoly(handle, color, fill: false, closed: true, rock);
                handle.DrawCircle(center + new Vector2(-r * 0.25f, -r * 0.1f), MathF.Max(1.1f, r * 0.18f),
                    color.WithAlpha(0.8f), false);
                handle.DrawCircle(center + new Vector2(r * 0.28f, r * 0.3f), MathF.Max(1f, r * 0.13f),
                    color.WithAlpha(0.8f), false);
                return;

            case ShuttleMapIconKind.Debris:
                // Broken X cross with stray shards.
                var dd = r * 0.8f;
                handle.DrawLine(center + new Vector2(-dd, -dd), center + new Vector2(dd, dd), color);
                handle.DrawLine(center + new Vector2(dd, -dd), center + new Vector2(-dd, dd), color);
                handle.DrawCircle(center, MathF.Max(1.2f, r * 0.2f), color);
                handle.DrawCircle(center + new Vector2(r * 0.85f, -r * 0.55f), MathF.Max(1.1f, r * 0.16f), color);
                handle.DrawCircle(center + new Vector2(-r * 0.75f, r * 0.6f), MathF.Max(1f, r * 0.13f), color);
                return;

            case ShuttleMapIconKind.Drone:
                // X frame with rotor dots at the corners, nose along travel.
                var dr = r * 0.72f;
                var corners = new[]
                {
                    center + (facing + perp) * dr,
                    center + (facing - perp) * dr,
                    center - (facing + perp) * dr,
                    center - (facing - perp) * dr,
                };
                handle.DrawLine(corners[0], corners[2], color);
                handle.DrawLine(corners[1], corners[3], color);
                foreach (var corner in corners)
                    handle.DrawCircle(corner, MathF.Max(1.2f, r * 0.2f), color);
                handle.DrawCircle(center, MathF.Max(1.3f, r * 0.24f), color);
                return;

            case ShuttleMapIconKind.Anomaly:
                // Open spiral arc curling into a core dot.
                DrawArc(handle, center, r * 0.8f, -0.6f, MathF.Tau * 0.85f, color);
                handle.DrawCircle(center, MathF.Max(1.2f, r * 0.2f), color);
                var arcEnd = center + new Vector2(
                    MathF.Cos(-0.6f + MathF.Tau * 0.85f), MathF.Sin(-0.6f + MathF.Tau * 0.85f)) * r * 0.8f;
                handle.DrawCircle(arcEnd, MathF.Max(1.1f, r * 0.16f), color);
                return;

            default:
                // Unknown/Other: hollow diamond with a core dot — never a filled block.
                DrawDiamond(handle, center, r * 0.78f, color, fillAlpha: 0.12f);
                handle.DrawCircle(center, MathF.Max(1.2f, r * 0.22f), color);
                return;
        }
    }

    private static Vector2[] GetAsteroidPoints(Vector2 center, float r)
    {
        // Deterministic jitter from the centre so a given rock keeps its shape frame to frame.
        var seed = (uint) (center.X * 73856093f) ^ (uint) (center.Y * 19349663f) ^ 0x9E3779B9u;
        var points = new Vector2[9];
        for (var i = 0; i < 8; i++)
        {
            seed = seed * 1664525u + 1013904223u;
            var jitter = 0.72f + ((seed >> 8) & 0xFF) / 255f * 0.45f;
            var angle = MathF.Tau * i / 8f + 0.2f;
            points[i] = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (r * jitter);
        }

        points[8] = points[0];
        return points;
    }

    private static void DrawDiamond(DrawingHandleScreen handle, Vector2 center, float r, Color color, float fillAlpha)
    {
        var points = new[]
        {
            center + new Vector2(0f, -r),
            center + new Vector2(r, 0f),
            center + new Vector2(0f, r),
            center + new Vector2(-r, 0f),
        };
        DrawPoly(handle, color.WithAlpha(fillAlpha), fill: true, closed: true, points);
        DrawPoly(handle, color, fill: false, closed: true, points);
    }

    private static void DrawPoly(DrawingHandleScreen handle, Color color, bool fill, bool closed, params Vector2[] points)
    {
        if (points.Length == 0)
            return;

        if (fill)
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, points, color);

        var count = closed ? points.Length : points.Length - 1;
        for (var i = 0; i < count; i++)
        {
            var next = points[(i + 1) % points.Length];
            handle.DrawLine(points[i], next, color);
        }
    }

    private static void DrawEllipse(DrawingHandleScreen handle, Vector2 center, float rx, float ry, float tilt, Color color)
    {
        var cosTilt = MathF.Cos(tilt);
        var sinTilt = MathF.Sin(tilt);
        const int segments = 28;
        var prev = EllipsePoint(center, rx, ry, 0f, cosTilt, sinTilt);
        for (var i = 1; i <= segments; i++)
        {
            var point = EllipsePoint(center, rx, ry, MathF.Tau * i / segments, cosTilt, sinTilt);
            handle.DrawLine(prev, point, color);
            prev = point;
        }
    }

    private static void DrawArc(DrawingHandleScreen handle, Vector2 center, float radius, float startAngle, float sweep, Color color)
    {
        const int segments = 22;
        var prev = center + new Vector2(MathF.Cos(startAngle), MathF.Sin(startAngle)) * radius;
        for (var i = 1; i <= segments; i++)
        {
            var angle = startAngle + sweep * i / segments;
            var point = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            handle.DrawLine(prev, point, color);
            prev = point;
        }
    }

    private static Vector2 EllipsePoint(Vector2 center, float rx, float ry, float t, float cosTilt, float sinTilt)
    {
        var x = MathF.Cos(t) * rx;
        var y = MathF.Sin(t) * ry;
        return center + new Vector2(x * cosTilt - y * sinTilt, x * sinTilt + y * cosTilt);
    }
}

/// <summary>
///     Inspector-list icon: a fixed-size control drawing the shared
///     <see cref="ShuttleMapIcons"/> glyph so list rows match the map exactly.
/// </summary>
public sealed class ShuttleMapIconControl : Control
{
    public ShuttleMapIconKind IconKind { get; set; } = ShuttleMapIconKind.Unknown;

    public Color IconColor { get; set; } = ShuttleHudStyle.TextDim;

    /// <summary>Facing for Ship/Drone glyphs; up when no velocity is known.</summary>
    public Vector2 IconDir { get; set; } = new(0f, -1f);

    public ShuttleMapIconControl(float size = 26f)
    {
        MouseFilter = MouseFilterMode.Ignore;
        MinSize = new Vector2(size, size);
        HorizontalAlignment = HAlignment.Center;
        VerticalAlignment = VAlignment.Center;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var center = PixelSize / 2f;
        var radius = MathF.Max(MathF.Min(PixelSize.X, PixelSize.Y) / 2f - 3f, 2f);
        ShuttleMapIcons.Draw(handle, center, radius, IconKind, IconColor, IconDir);
    }
}

/// <summary>
///     Compact crosshair button for inspector rows: circle + four ticks + core dot,
///     drawn in code (the old "◎" text glyph rendered as a blank disc in PT Mono).
///     Clicks raise <see cref="Pressed"/> and are consumed so the row is not also selected.
/// </summary>
public sealed class ShuttleMapCrosshairControl : Control
{
    public event Action? Pressed;

    private bool _hovered;

    public ShuttleMapCrosshairControl(float size = 26f)
    {
        MouseFilter = MouseFilterMode.Stop;
        MinSize = new Vector2(size, size);
        HorizontalAlignment = HAlignment.Center;
        VerticalAlignment = VAlignment.Center;

        OnMouseEntered += _ =>
        {
            _hovered = true;
        };
        OnMouseExited += _ =>
        {
            _hovered = false;
        };
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function == EngineKeyFunctions.UIClick)
        {
            Pressed?.Invoke();
            args.Handle();
        }
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var center = PixelSize / 2f;
        var radius = MathF.Min(PixelSize.X, PixelSize.Y) / 2f - 5f;
        if (radius < 3f)
            return;

        var color = _hovered ? ShuttleHudStyle.Accent : ShuttleHudStyle.TextDim;
        handle.DrawCircle(center, radius, color, false);
        handle.DrawCircle(center, MathF.Max(1.2f, radius * 0.18f), color);

        for (var i = 0; i < 4; i++)
        {
            var dir = new Vector2(MathF.Cos(MathF.PI / 2f * i), MathF.Sin(MathF.PI / 2f * i));
            handle.DrawLine(center + dir * (radius + 1f), center + dir * (radius + 3.5f), color);
        }
    }
}

/// <summary>
///     Clickable inspector row for one HUD object: shared icon, name/subtitle labels
///     and a distance readout, with a selected/hover frame. Reused across refreshes
///     (fields updated via <see cref="Update"/>) so clicks/hover never flicker.
/// </summary>
public sealed class HudObjectRowControl : PanelContainer
{
    public event Action? Pressed;

    public NetEntity Entity { get; private set; }

    public ShuttleMapIconControl IconControl { get; } = new();

    public Label NameLabel { get; } = new();

    public Label DetailLabel { get; } = new();

    public Label DistanceLabel { get; } = new();

    public ShuttleMapCrosshairControl Crosshair { get; } = new();

    private bool _selected;
    private bool _hovered;

    public HudObjectRowControl()
    {
        MouseFilter = MouseFilterMode.Stop;
        HorizontalExpand = true;
        Margin = new Thickness(0, 0, 0, 2);

        OnMouseEntered += _ =>
        {
            _hovered = true;
            RefreshStyle();
        };
        OnMouseExited += _ =>
        {
            _hovered = false;
            RefreshStyle();
        };

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            Margin = new Thickness(4, 3, 4, 3),
        };

        NameLabel.HorizontalExpand = true;
        NameLabel.ClipText = true;
        NameLabel.FontOverride = ShuttleHudStyle.MonoFont(11);
        NameLabel.FontColorOverride = ShuttleHudStyle.Text;
        NameLabel.VerticalAlignment = VAlignment.Center;

        DetailLabel.ClipText = true;
        DetailLabel.FontOverride = ShuttleHudStyle.MonoFont(10);
        DetailLabel.FontColorOverride = ShuttleHudStyle.TextDim;
        DetailLabel.Margin = new Thickness(0, 1, 0, 0);

        var middle = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
        };
        middle.AddChild(NameLabel);
        middle.AddChild(DetailLabel);

        DistanceLabel.FontOverride = ShuttleHudStyle.MonoFont(11);
        DistanceLabel.FontColorOverride = ShuttleHudStyle.TextDim;
        DistanceLabel.Margin = new Thickness(4, 0, 2, 0);
        DistanceLabel.VerticalAlignment = VAlignment.Center;
        DistanceLabel.HorizontalAlignment = HAlignment.Right;
        DistanceLabel.MinWidth = 58;

        box.AddChild(IconControl);
        box.AddChild(middle);
        box.AddChild(DistanceLabel);
        box.AddChild(Crosshair);
        AddChild(box);

        RefreshStyle();
    }

    /// <summary>Updates all visible fields in place (no recreation → stable hover/clicks).</summary>
    public void Update(NetEntity entity, ShuttleHudObject obj, string displayName, string detailText,
        string distanceText, bool selected, string? nameToolTip, string? crosshairToolTip)
    {
        Entity = entity;

        IconControl.IconKind = ShuttleMapIcons.GetKind(obj);
        IconControl.IconColor = ShuttleMapIcons.GetColor(obj);
        IconControl.IconDir = obj.Velocity.LengthSquared() > 0.01f
            ? Vector2.Normalize(new Vector2(obj.Velocity.X, -obj.Velocity.Y))
            : new Vector2(0f, -1f);

        NameLabel.Text = displayName;
        NameLabel.ToolTip = nameToolTip ?? string.Empty;
        DetailLabel.Text = detailText;
        DetailLabel.ToolTip = detailText;
        DistanceLabel.Text = distanceText;

        Crosshair.ToolTip = crosshairToolTip ?? string.Empty;

        if (_selected != selected)
        {
            _selected = selected;
            RefreshStyle();
        }
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function == EngineKeyFunctions.UIClick)
        {
            Pressed?.Invoke();
            args.Handle();
        }
    }

    private void RefreshStyle()
    {
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = _selected
                ? ShuttleHudStyle.Accent.WithAlpha(0.16f)
                : _hovered
                    ? new Color(20, 36, 48, 255)
                    : Color.Transparent,
            BorderColor = _selected ? ShuttleHudStyle.Accent : Color.Transparent,
            BorderThickness = new Thickness(1),
        };
    }
}
