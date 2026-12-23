using System.Linq;
using System.Numerics;
using Content.Client.Shuttles.UI;
using Content.Shared._NF.Shipyard.BUI;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client._NF.Shipyard.UI;

/// <summary>
///     Radar-style docking scheme: a dark circle with rings/radials, a central
///     teal station/ship marker and one marker per reported docking port.
///     Markers are placed from the ports' grid-local positions (evenly spaced
///     around the ring when no usable position is reported). A click on a
///     marker raises <see cref="DockClicked"/>; hovering one raises
///     <see cref="DockHovered"/>.
/// </summary>
public sealed class ShipyardDockSchemeControl : Control
{
    private static readonly Color PinkAccent = Color.FromHex("#E0407A");

    private readonly List<ShipyardDockState> _docks = new();
    private readonly List<(NetEntity Dock, Vector2 Screen, float Radius)> _drawn = new();
    private NetEntity? _selectedDock;
    private NetEntity? _hoveredDock;

    private Vector2 _downPixel;
    private bool _hasDown;

    private const float ClickDragThreshold = 6f;

    /// <summary>Raised when a docking port marker is clicked.</summary>
    public event Action<NetEntity>? DockClicked;

    /// <summary>Raised when the port under the cursor changes (null when none).</summary>
    public event Action<NetEntity?>? DockHovered;

    public ShipyardDockSchemeControl()
    {
        MouseFilter = MouseFilterMode.Stop;
    }

    /// <summary>Replaces the ports shown on the scheme and which one is selected.</summary>
    public void SetDocks(IReadOnlyList<ShipyardDockState> docks, NetEntity? selectedDock)
    {
        _docks.Clear();
        if (docks != null)
            _docks.AddRange(docks);
        _selectedDock = selectedDock;

        if (_hoveredDock != null && _docks.All(d => d.Entity != _hoveredDock.Value))
        {
            _hoveredDock = null;
            DockHovered?.Invoke(null);
        }
    }

    private static Color MarkerColor(ShipyardDockState dock)
    {
        return dock.Status switch
        {
            ShipyardDockStatus.Available => PinkAccent,
            ShipyardDockStatus.Occupied => ShuttleHudStyle.Gold,
            ShipyardDockStatus.TooLarge => ShuttleHudStyle.Danger,
            ShipyardDockStatus.TypeMismatch => ShuttleHudStyle.Blue,
            _ => ShuttleHudStyle.Muted,
        };
    }

    private Vector2 MarkerScreenPos(ShipyardDockState dock, int index, Vector2 center, float ringRadius)
    {
        var pos = dock.LocalPosition;

        if (pos.LengthSquared() < 0.01f)
        {
            var angle = (_docks.Count == 0 ? 0f : index * (MathF.PI * 2f / Math.Max(1, _docks.Count))) - MathF.PI / 2f;
            return center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * ringRadius;
        }

        var angleG = MathF.Atan2(pos.Y, pos.X);
        return center + new Vector2(MathF.Cos(angleG), -MathF.Sin(angleG)) * ringRadius;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var center = PixelSize / 2f;
        var radius = Math.Max(20f, Math.Min(PixelSize.X, PixelSize.Y) / 2f - 14f * UIScale);

        // Backing + rings.
        handle.DrawRect(PixelSizeBox, ShuttleHudStyle.Background);
        handle.DrawCircle(center, radius, ShuttleHudStyle.CardAlt);
        handle.DrawCircle(center, radius * 0.99f, ShuttleHudStyle.Border, false);
        handle.DrawCircle(center, radius * 0.66f, ShuttleHudStyle.Border.WithAlpha(0.55f), false);
        handle.DrawCircle(center, radius * 0.33f, ShuttleHudStyle.Border.WithAlpha(0.55f), false);

        // Radial spokes.
        var spokeColor = ShuttleHudStyle.Border.WithAlpha(0.35f);
        for (var i = 0; i < 8; i++)
        {
            var a = i * MathF.PI / 4f;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            handle.DrawLine(center + dir * radius * 0.33f, center + dir * radius, spokeColor);
        }

        // Central station/ship schematic: teal core with crosshair ticks.
        var core = Math.Max(5f, radius * 0.09f);
        handle.DrawCircle(center, core * 1.6f, ShuttleHudStyle.Accent.WithAlpha(0.35f));
        handle.DrawCircle(center, core, ShuttleHudStyle.Accent);
        handle.DrawLine(center - new Vector2(core * 3f, 0f), center + new Vector2(core * 3f, 0f),
            ShuttleHudStyle.Accent.WithAlpha(0.6f));
        handle.DrawLine(center - new Vector2(0f, core * 3f), center + new Vector2(0f, core * 3f),
            ShuttleHudStyle.Accent.WithAlpha(0.6f));

        _drawn.Clear();

        if (_docks.Count == 0)
        {
            var font = ShuttleHudStyle.MonoFont(11);
            var text = Loc.GetString("hud-shipyard-dock-none");
            var dims = handle.GetDimensions(font, text, 1f);
            ShuttleHudStyle.DrawBackdropLabel(handle, font, center - dims / 2f,
                text, 1f, ShuttleHudStyle.TextDim);
            return;
        }

        var ringRadius = radius * 0.82f;

        for (var i = 0; i < _docks.Count; i++)
        {
            var dock = _docks[i];
            var screen = MarkerScreenPos(dock, i, center, ringRadius);
            var selected = _selectedDock != null && dock.Entity == _selectedDock.Value;
            var hovered = _hoveredDock != null && dock.Entity == _hoveredDock.Value;

            var markerRadius = Math.Clamp(radius * 0.09f, 6f, 11f) * UIScale;
            if (selected || hovered)
                markerRadius *= 1.3f;

            _drawn.Add((dock.Entity, screen, markerRadius));

            // Stem from the centre out to the marker.
            handle.DrawLine(center, screen, MarkerColor(dock).WithAlpha(selected ? 0.9f : 0.35f));

            handle.DrawCircle(screen, markerRadius, MarkerColor(dock));
            handle.DrawCircle(screen, markerRadius, ShuttleHudStyle.LabelBackdrop, false);
            handle.DrawCircle(screen, Math.Max(1.5f, markerRadius * 0.35f), Color.White.WithAlpha(0.9f));

            if (selected)
                handle.DrawCircle(screen, markerRadius + 3f * UIScale, ShuttleHudStyle.Accent, false);
            else if (hovered)
                handle.DrawCircle(screen, markerRadius + 3f * UIScale, Color.White, false);

            if (hovered || selected)
            {
                var font = ShuttleHudStyle.MonoFont(11);
                var dims = handle.GetDimensions(font, dock.Label, 1f);
                var labelX = Math.Clamp(screen.X - dims.X / 2f, 2f, Math.Max(2f, PixelSize.X - dims.X - 2f));
                var labelPos = new Vector2(labelX, Math.Max(2f, screen.Y - markerRadius - dims.Y - 6f * UIScale));
                ShuttleHudStyle.DrawBackdropLabel(handle, font, labelPos, dock.Label, 1f,
                    selected ? ShuttleHudStyle.AccentLight : ShuttleHudStyle.Text);
            }
        }
    }

    private NetEntity? FindNearest(Vector2 pixelPos)
    {
        NetEntity? best = null;
        var bestDistance = float.MaxValue;

        foreach (var (dock, screen, radius) in _drawn)
        {
            var distance = (screen - pixelPos).Length();
            var threshold = Math.Max(radius + 6f * UIScale, 20f * UIScale);

            if (distance <= threshold && distance < bestDistance)
            {
                bestDistance = distance;
                best = dock;
            }
        }

        return best;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        var found = FindNearest(args.RelativePixelPosition);

        if (found != _hoveredDock)
        {
            _hoveredDock = found;
            DockHovered?.Invoke(found);
        }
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

        var dock = FindNearest(args.RelativePixelPosition);

        if (dock != null)
            DockClicked?.Invoke(dock.Value);
    }
}
