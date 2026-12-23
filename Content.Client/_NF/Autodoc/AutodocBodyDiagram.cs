using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client.Shuttles.UI;
using Content.Shared._NF.Autodoc;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.Client._NF.Autodoc;

/// <summary>
/// Drawn front-facing body scheme for the autodoc window (concept: autodoc-concept-obscur).
/// Clickable zones: head, torso, left/right arm, hand, leg and foot. Present parts are solid
/// red outlines, the selected part is bright red-white, missing or prosthetic parts are dimmed
/// with a dotted outline. Clicking head/torso selects that region's organs; clicking a present
/// limb selects it for amputation and a missing limb for attaching a replacement (the window
/// performs the actual selection/start wiring).
///
/// Geometry lives in a fixed 360x470 design space (the concept mockup) and is scaled to the
/// control size; hover/click hit-testing uses the same transform. Patient state is only
/// replaced when <see cref="SetPatientState"/> is called with new data, and drawing itself is
/// allocation-free (scratch buffers are reused).
/// </summary>
public sealed partial class AutodocBodyDiagram : Control
{
    /// <summary>Raised with the clicked part (null when a zone without part info was clicked).</summary>
    public event Action<AutodocBodyPartInfo?>? PartClicked;

    private static readonly Color ZoneFill = new Color(255, 77, 77, 26);
    private static readonly Color ZoneFillHover = new Color(255, 77, 77, 71);
    private static readonly Color ZoneFillSelected = new Color(255, 77, 77, 115);
    private static readonly Color ZoneStroke = Color.FromHex("#FF6B6B");
    private static readonly Color ZoneStrokeSelected = Color.FromHex("#FFECEC");
    private static readonly Color ZoneStrokeHover = Color.FromHex("#FFB3B3");
    private static readonly Color ZoneStrokeMissing = Color.FromHex("#7A4A4A");
    private static readonly Color ZoneFillMissing = new Color(255, 255, 255, 8);
    private static readonly Color LabelText = Color.FromHex("#D6BCBC");
    private static readonly Color LabelTextSelected = Color.FromHex("#FFECEC");
    private static readonly Color LabelTextMissing = Color.FromHex("#967575");
    private static readonly Color LabelBackdrop = new Color(20, 9, 9, 210);
    private static readonly Color LabelBorder = Color.FromHex("#3D2222");
    private static readonly Color GridLine = new Color(255, 77, 77, 10);

    private const float DesignWidth = 360f;
    private const float DesignHeight = 470f;
    private const float ClickDragThreshold = 6f;

    private enum ZoneKind
    {
        Head,
        Torso,
        Arm,
        Hand,
        Leg,
        Foot,
    }

    private sealed class Zone
    {
        public required ZoneKind Kind;
        public required string Symmetry; // "Left" / "Right" / "" for head & torso
        public required string FallbackNameKey;
        public required Vector2[] Points; // design space; head uses a single center point
        public required Vector2 LabelAnchor; // design space
        public required LabelAlign LabelAlign;
        public float Radius; // head only
    }

    private enum LabelAlign
    {
        Left,
        Center,
        Right,
    }

    private static readonly Zone[] Zones =
    {
        new()
        {
            Kind = ZoneKind.Head, Symmetry = string.Empty, FallbackNameKey = "surgery-part-head",
            Points = new[] { new Vector2(180, 62) }, Radius = 34,
            LabelAnchor = new Vector2(180, 4), LabelAlign = LabelAlign.Center,
        },
        new()
        {
            Kind = ZoneKind.Torso, Symmetry = string.Empty, FallbackNameKey = "surgery-part-torso",
            Points = Polygon(138, 108, 222, 108, 236, 176, 228, 268, 132, 268, 124, 176),
            LabelAnchor = new Vector2(180, 178), LabelAlign = LabelAlign.Center,
        },
        new()
        {
            Kind = ZoneKind.Arm, Symmetry = "Left", FallbackNameKey = "surgery-part-left-arm",
            Points = Polygon(138, 112, 104, 128, 76, 214, 82, 244, 112, 238, 126, 186, 132, 150),
            LabelAnchor = new Vector2(2, 168), LabelAlign = LabelAlign.Left,
        },
        new()
        {
            Kind = ZoneKind.Arm, Symmetry = "Right", FallbackNameKey = "surgery-part-right-arm",
            Points = Polygon(222, 112, 256, 128, 284, 214, 278, 244, 248, 238, 234, 186, 228, 150),
            LabelAnchor = new Vector2(358, 168), LabelAlign = LabelAlign.Right,
        },
        new()
        {
            Kind = ZoneKind.Hand, Symmetry = "Left", FallbackNameKey = "surgery-part-left-hand",
            Points = Polygon(74, 248, 112, 240, 116, 286, 92, 300, 70, 282),
            LabelAnchor = new Vector2(2, 260), LabelAlign = LabelAlign.Left,
        },
        new()
        {
            Kind = ZoneKind.Hand, Symmetry = "Right", FallbackNameKey = "surgery-part-right-hand",
            Points = Polygon(286, 248, 248, 240, 244, 286, 268, 300, 290, 282),
            LabelAnchor = new Vector2(358, 260), LabelAlign = LabelAlign.Right,
        },
        new()
        {
            Kind = ZoneKind.Leg, Symmetry = "Left", FallbackNameKey = "surgery-part-left-leg",
            Points = Polygon(134, 274, 178, 274, 176, 372, 168, 392, 122, 392, 116, 368),
            LabelAnchor = new Vector2(66, 332), LabelAlign = LabelAlign.Center,
        },
        new()
        {
            Kind = ZoneKind.Leg, Symmetry = "Right", FallbackNameKey = "surgery-part-right-leg",
            Points = Polygon(226, 274, 182, 274, 184, 372, 192, 392, 238, 392, 244, 368),
            LabelAnchor = new Vector2(294, 332), LabelAlign = LabelAlign.Center,
        },
        new()
        {
            Kind = ZoneKind.Foot, Symmetry = "Left", FallbackNameKey = "surgery-part-left-foot",
            Points = Polygon(118, 398, 170, 398, 170, 432, 104, 432, 102, 414),
            LabelAnchor = new Vector2(4, 408), LabelAlign = LabelAlign.Left,
        },
        new()
        {
            Kind = ZoneKind.Foot, Symmetry = "Right", FallbackNameKey = "surgery-part-right-foot",
            Points = Polygon(242, 398, 190, 398, 190, 432, 256, 432, 258, 414),
            LabelAnchor = new Vector2(356, 408), LabelAlign = LabelAlign.Right,
        },
    };

    private static Vector2[] Polygon(params float[] coords)
    {
        var points = new Vector2[coords.Length / 2];
        for (var i = 0; i < points.Length; i++)
            points[i] = new Vector2(coords[i * 2], coords[i * 2 + 1]);
        return points;
    }

    private readonly List<AutodocBodyPartInfo> _parts = new();
    private string _signature = string.Empty;
    private string? _selectedRegion;
    private string? _selectedSlotId;
    private bool _hasPatient;
    private int _hoveredZone = -1;
    private Vector2 _downPixel;
    private bool _hasDown;

    // Reused every frame while filling zone polygons (centroid fan).
    private readonly Vector2[] _fillScratch = new Vector2[16];

    private Font? _font;
    private Font LabelFont => _font ??= ShuttleHudStyle.MonoFont(11);

    public AutodocBodyDiagram()
    {
        MouseFilter = MouseFilterMode.Stop;
        MinSize = new Vector2(300, 340);
        VerticalExpand = true;
        HorizontalExpand = true;
    }

    /// <summary>
    /// Replaces the patient state shown by the scheme. No-op (apart from keeping the current
    /// state) when the incoming data is identical to what is already shown.
    /// </summary>
    /// <param name="parts">Body parts of the patient (present ones plus missing limb slots).</param>
    /// <param name="hasPatient">False when nobody is buckled in (dim silhouette + placeholder).</param>
    /// <param name="selectedRegion">"head"/"torso" when that region's organs are shown.</param>
    /// <param name="selectedSlotId">Slot id of a limb selected for amputate/attach, highlight only.</param>
    public void SetPatientState(IReadOnlyList<AutodocBodyPartInfo> parts, bool hasPatient,
        string? selectedRegion, string? selectedSlotId)
    {
        var signature = BuildSignature(parts, hasPatient, selectedRegion, selectedSlotId);
        if (signature == _signature)
            return;

        _signature = signature;
        _parts.Clear();
        if (parts != null)
            _parts.AddRange(parts);
        _hasPatient = hasPatient;
        _selectedRegion = selectedRegion;
        _selectedSlotId = selectedSlotId;

        if (_hoveredZone >= 0 && ResolvePart(Zones[_hoveredZone]) == null && !hasPatient)
            _hoveredZone = -1;
    }

    private static string BuildSignature(IReadOnlyList<AutodocBodyPartInfo> parts, bool hasPatient,
        string? selectedRegion, string? selectedSlotId)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(hasPatient ? '1' : '0').Append('|').Append(selectedRegion).Append('|').Append(selectedSlotId);
        if (parts != null)
        {
            foreach (var part in parts)
            {
                builder.Append('|').Append(part.SlotId).Append(',').Append(part.PartType).Append(',')
                    .Append(part.Symmetry).Append(',').Append(part.Present ? '1' : '0').Append(',')
                    .Append(part.Name);
            }
        }

        return builder.ToString();
    }

    #region Drawing

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var transform = GetTransform();
        DrawGrid(handle, transform);
        DrawZones(handle, transform);
        DrawLabels(handle, transform);
        DrawLegend(handle);

        if (!_hasPatient)
            DrawCenteredText(handle, Loc.GetString("autodoc-hud2-diagram-no-patient"), Color.FromHex("#967575"));
    }

    private (Vector2 Offset, float Scale) GetTransform()
    {
        var scale = Math.Min(PixelSize.X / DesignWidth, PixelSize.Y / DesignHeight);
        if (scale <= 0f)
            scale = 1f;

        var offset = new Vector2(
            (PixelSize.X - DesignWidth * scale) / 2f,
            (PixelSize.Y - DesignHeight * scale) / 2f);
        return (offset, scale);
    }

    private static Vector2 ToScreen(Vector2 design, Vector2 offset, float scale)
    {
        return offset + design * scale;
    }

    private void DrawGrid(DrawingHandleScreen handle, (Vector2 Offset, float Scale) transform)
    {
        var (offset, scale) = transform;
        var width = DesignWidth * scale;
        var height = DesignHeight * scale;

        for (var x = 0f; x <= DesignWidth; x += 32f)
        {
            var px = offset.X + x * scale;
            handle.DrawLine(new Vector2(px, offset.Y), new Vector2(px, offset.Y + height), GridLine);
        }

        for (var y = 0f; y <= DesignHeight; y += 32f)
        {
            var py = offset.Y + y * scale;
            handle.DrawLine(new Vector2(offset.X, py), new Vector2(offset.X + width, py), GridLine);
        }
    }

    private void DrawZones(DrawingHandleScreen handle, (Vector2 Offset, float Scale) transform)
    {
        var (offset, scale) = transform;

        for (var i = 0; i < Zones.Length; i++)
        {
            var zone = Zones[i];
            var part = ResolvePart(zone);
            var missing = !_hasPatient || (part != null && !part.Present) || IsProsthetic(part);
            var selected = IsSelected(zone, part);
            var hovered = _hoveredZone == i && _hasPatient && part != null;

            if (zone.Kind == ZoneKind.Head)
            {
                var center = ToScreen(zone.Points[0], offset, scale);
                var radius = zone.Radius * scale;
                var fill = !_hasPatient ? new Color(255, 77, 77, 10)
                    : missing ? ZoneFillMissing
                    : selected ? ZoneFillSelected
                    : hovered ? ZoneFillHover
                    : ZoneFill;
                var stroke = !_hasPatient ? ZoneStrokeMissing.WithAlpha(0.5f)
                    : missing ? ZoneStrokeMissing
                    : selected ? ZoneStrokeSelected
                    : hovered ? ZoneStrokeHover
                    : ZoneStroke;

                handle.DrawCircle(center, radius, fill);
                if (missing)
                    DrawDottedCircle(handle, center, radius, stroke, scale);
                else
                    handle.DrawCircle(center, radius, stroke, false);
                continue;
            }

            // Fill via a centroid triangle fan (zones are star-convex).
            var centroid = Vector2.Zero;
            foreach (var point in zone.Points)
                centroid += point;
            centroid /= zone.Points.Length;

            var count = 0;
            _fillScratch[count++] = ToScreen(centroid, offset, scale);
            foreach (var point in zone.Points)
                _fillScratch[count++] = ToScreen(point, offset, scale);
            _fillScratch[count++] = _fillScratch[1];

            var fanFill = !_hasPatient ? new Color(255, 77, 77, 10)
                : missing ? ZoneFillMissing
                : selected ? ZoneFillSelected
                : hovered ? ZoneFillHover
                : ZoneFill;
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _fillScratch.AsSpan(0, count), fanFill);

            var edgeColor = !_hasPatient ? ZoneStrokeMissing.WithAlpha(0.5f)
                : missing ? ZoneStrokeMissing
                : selected ? ZoneStrokeSelected
                : hovered ? ZoneStrokeHover
                : ZoneStroke;

            for (var p = 0; p < zone.Points.Length; p++)
            {
                var from = ToScreen(zone.Points[p], offset, scale);
                var to = ToScreen(zone.Points[(p + 1) % zone.Points.Length], offset, scale);
                if (missing)
                    handle.DrawDottedLine(from, to, edgeColor, dashSize: 7f * scale, gapSize: 5f * scale);
                else
                    handle.DrawLine(from, to, edgeColor);
            }
        }
    }

    private static void DrawDottedCircle(DrawingHandleScreen handle, Vector2 center, float radius, Color color, float scale)
    {
        const int segments = 36;
        var previous = center + new Vector2(radius, 0);
        for (var i = 1; i <= segments; i++)
        {
            var angle = i / (float) segments * MathF.PI * 2f;
            var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            handle.DrawDottedLine(previous, next, color, dashSize: 7f * scale, gapSize: 5f * scale);
            previous = next;
        }
    }

    private void DrawLabels(DrawingHandleScreen handle, (Vector2 Offset, float Scale) transform)
    {
        var (offset, scale) = transform;
        var font = LabelFont;

        for (var i = 0; i < Zones.Length; i++)
        {
            var zone = Zones[i];
            var part = ResolvePart(zone);
            var missing = part != null && !part.Present;
            var selected = IsSelected(zone, part);

            var text = part?.Name;
            if (string.IsNullOrWhiteSpace(text))
                text = Loc.GetString(zone.FallbackNameKey);
            if (missing)
                text = Loc.GetString("autodoc-hud2-part-missing-label", ("part", text));

            var dims = handle.GetDimensions(font, text, 1f);
            var anchor = ToScreen(zone.LabelAnchor, offset, scale);
            var pos = zone.LabelAlign switch
            {
                LabelAlign.Center => new Vector2(anchor.X - dims.X / 2f, anchor.Y),
                LabelAlign.Right => new Vector2(anchor.X - dims.X, anchor.Y),
                _ => anchor,
            };

            // Keep the whole label inside the control: shift instead of clipping/overlapping.
            pos.X = Math.Clamp(pos.X, 2f, Math.Max(2f, PixelSize.X - dims.X - 2f));
            pos.Y = Math.Clamp(pos.Y, 2f, Math.Max(2f, PixelSize.Y - dims.Y - 2f));

            var backdrop = new UIBox2(pos.X - 4f, pos.Y - 2f, pos.X + dims.X + 4f, pos.Y + dims.Y + 2f);
            handle.DrawRect(backdrop, LabelBackdrop);
            handle.DrawRect(backdrop, selected ? ZoneStroke : LabelBorder, false);

            var color = selected ? LabelTextSelected : missing ? LabelTextMissing : LabelText;
            handle.DrawString(font, pos, text, 1f, color);
        }
    }

    private void DrawLegend(DrawingHandleScreen handle)
    {
        var font = LabelFont;
        var text = Loc.GetString("autodoc-hud2-diagram-legend");
        var y = Math.Max(2f, PixelSize.Y - 20f);
        var x = 8f;
        var square = 9f;
        var gap = 5f;

        handle.DrawRect(new UIBox2(x, y + 2f, x + square, y + 2f + square), ZoneFillSelected);
        handle.DrawRect(new UIBox2(x, y + 2f, x + square, y + 2f + square), ZoneStroke, false);
        x += square + gap;

        // The legend text contains a separator dot between the two swatches; measure the first
        // half so the dotted swatch lands between "часть тела" and "ампутирована/заменена".
        var separator = text.IndexOf('·');
        var firstHalf = separator > 0 ? text[..separator].TrimEnd() : text;
        var firstDims = handle.GetDimensions(font, firstHalf, 1f);
        handle.DrawString(font, new Vector2(x, y), firstHalf, 1f, Color.FromHex("#967575"));
        x += firstDims.X + 8f;

        handle.DrawRect(new UIBox2(x, y + 2f, x + square, y + 2f + square), ZoneFillMissing);
        handle.DrawDottedLine(new Vector2(x, y + 2f), new Vector2(x + square, y + 2f), ZoneStrokeMissing, dashSize: 3f, gapSize: 2f);
        handle.DrawDottedLine(new Vector2(x + square, y + 2f), new Vector2(x + square, y + 2f + square), ZoneStrokeMissing, dashSize: 3f, gapSize: 2f);
        handle.DrawDottedLine(new Vector2(x + square, y + 2f + square), new Vector2(x, y + 2f + square), ZoneStrokeMissing, dashSize: 3f, gapSize: 2f);
        handle.DrawDottedLine(new Vector2(x, y + 2f + square), new Vector2(x, y + 2f), ZoneStrokeMissing, dashSize: 3f, gapSize: 2f);
        x += square + gap;

        var secondHalf = separator > 0 && separator + 1 < text.Length ? text[(separator + 1)..].TrimStart() : string.Empty;
        if (secondHalf.Length > 0)
            handle.DrawString(font, new Vector2(x, y), secondHalf, 1f, Color.FromHex("#967575"));
    }

    private void DrawCenteredText(DrawingHandleScreen handle, string text, Color color)
    {
        var font = LabelFont;
        var dims = handle.GetDimensions(font, text, 1f);
        var pos = PixelSize / 2f - dims / 2f + new Vector2(0, 60f);
        handle.DrawString(font, pos, text, 1f, color);
    }

    #endregion

    #region Part resolution / hit testing

    private AutodocBodyPartInfo? ResolvePart(Zone zone)
    {
        foreach (var part in _parts)
        {
            if (IsPart(part, zone))
                return part;
        }

        return null;
    }

    private bool IsSelected(Zone zone, AutodocBodyPartInfo? part)
    {
        if (zone.Kind == ZoneKind.Head)
            return string.Equals(_selectedRegion, "head", StringComparison.OrdinalIgnoreCase);

        if (zone.Kind == ZoneKind.Torso)
            return string.Equals(_selectedRegion, "torso", StringComparison.OrdinalIgnoreCase);

        return part != null
               && !string.IsNullOrEmpty(_selectedSlotId)
               && string.Equals(part.SlotId, _selectedSlotId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPart(AutodocBodyPartInfo part, Zone zone)
    {
        var normalized = Normalize(part.SlotId);

        if (zone.Kind == ZoneKind.Head)
            return normalized.Contains("head") || string.Equals(part.PartType, "Head", StringComparison.OrdinalIgnoreCase);

        if (zone.Kind == ZoneKind.Torso)
            return normalized.Contains("torso") || string.Equals(part.PartType, "Torso", StringComparison.OrdinalIgnoreCase);

        if (!string.Equals(part.PartType, zone.Kind.ToString(), StringComparison.OrdinalIgnoreCase))
            return false;

        var symmetry = part.Symmetry;
        if ((string.IsNullOrEmpty(symmetry) || string.Equals(symmetry, "None", StringComparison.OrdinalIgnoreCase))
            && normalized.Contains("left"))
            symmetry = "Left";
        if ((string.IsNullOrEmpty(symmetry) || string.Equals(symmetry, "None", StringComparison.OrdinalIgnoreCase))
            && normalized.Contains("right"))
            symmetry = "Right";

        return string.Equals(symmetry, zone.Symmetry, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string slotId)
    {
        return (slotId ?? string.Empty).ToLowerInvariant().Replace("_", string.Empty).Replace(" ", string.Empty);
    }

    /// <summary>Prosthetic/cyber parts are drawn dimmed like missing ones (name-based heuristic).</summary>
    private static bool IsProsthetic(AutodocBodyPartInfo? part)
    {
        if (part == null || !part.Present)
            return false;

        var name = part.Name ?? string.Empty;
        return name.Contains("кибер", StringComparison.OrdinalIgnoreCase)
               || name.Contains("протез", StringComparison.OrdinalIgnoreCase)
               || name.Contains("cyber", StringComparison.OrdinalIgnoreCase)
               || name.Contains("prosthes", StringComparison.OrdinalIgnoreCase);
    }

    private int FindZoneAt(Vector2 pixelPos)
    {
        if (!_hasPatient)
            return -1;

        var (offset, scale) = GetTransform();
        var design = (pixelPos - offset) / scale;

        // Later zones are more specific (feet over legs visually do not overlap, but keep the
        // most specific first anyway).
        for (var i = Zones.Length - 1; i >= 0; i--)
        {
            var zone = Zones[i];
            if (ResolvePart(zone) == null)
                continue;

            if (zone.Kind == ZoneKind.Head)
            {
                if ((design - zone.Points[0]).Length() <= zone.Radius)
                    return i;
                continue;
            }

            if (PointInPolygon(design, zone.Points))
                return i;
        }

        return -1;
    }

    private static bool PointInPolygon(Vector2 point, Vector2[] polygon)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var xi = polygon[i].X;
            var yi = polygon[i].Y;
            var xj = polygon[j].X;
            var yj = polygon[j].Y;

            var intersect = (yi > point.Y) != (yj > point.Y)
                            && point.X < (xj - xi) * (point.Y - yi) / (yj - yi) + xi;
            if (intersect)
                inside = !inside;
        }

        return inside;
    }

    #endregion

    #region Input

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        var found = FindZoneAt(args.RelativePixelPosition);
        if (found != _hoveredZone)
            _hoveredZone = found;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function == EngineKeyFunctions.Use || args.Function == EngineKeyFunctions.UIClick)
        {
            _downPixel = args.RelativePixelPosition;
            _hasDown = true;
        }
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);

        if (!_hasDown || (args.Function != EngineKeyFunctions.Use && args.Function != EngineKeyFunctions.UIClick))
            return;

        _hasDown = false;

        if ((args.RelativePixelPosition - _downPixel).Length() > ClickDragThreshold * UIScale)
            return;

        var zoneIndex = FindZoneAt(args.RelativePixelPosition);
        if (zoneIndex < 0)
            return;

        PartClicked?.Invoke(ResolvePart(Zones[zoneIndex]));
    }

    #endregion
}
