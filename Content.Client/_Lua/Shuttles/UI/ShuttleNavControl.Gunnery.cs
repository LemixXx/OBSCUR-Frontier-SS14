using System.Numerics;
using Content.Shared._Mono.FireControl;
using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Aim lines for the weapons selected in the shuttle console / gunnery console.
/// Simplified port of the Monolith gunnery radar overlay (no radar blips, no LOS/physics).
/// </summary>
public partial class ShuttleNavControl
{
    private static readonly TimeSpan GunneryCursorInterval = TimeSpan.FromSeconds(0.1);

    private FireControllableEntry[]? _gunneryControllables;
    private HashSet<NetEntity> _gunnerySelected = new();
    private TimeSpan _nextGunneryCursor;
    private Vector2? _lastSentGunneryCursor;

    /// <summary>
    /// Whether the fire button is held over the radar.
    /// </summary>
    public bool GunneryMouseDown => _isMouseDown;

    /// <summary>
    /// Raised while the cursor moves over the radar without firing, so guided missiles can follow it.
    /// </summary>
    public event Action<EntityCoordinates>? OnGunneryCursorMove;

    /// <summary>
    /// Console v2: empty-space click asks to assign the local course target
    /// (without fire control always; with it only on Shift+LMB or via the context
    /// bar). The argument is in WORLD (map) coordinates — the same space the
    /// server radar target, HUD marker, sector map and manual Target X/Y use.
    /// </summary>
    public event Action<Vector2>? OnRadarTargetRequested;

    /// <summary>
    /// Wave K: double LMB click (no drag) set the HUD marker at this WORLD
    /// (map) position — marker only, target selection stays a single click.
    /// </summary>
    public event Action<Vector2>? OnRadarMarkerRequested;

    /// <summary>Wave K: plain RMB click on the drawn marker — clear the marker only.</summary>
    public event Action? OnRadarMarkerClearRequested;

    /// <summary>Wave K: plain RMB click elsewhere — clear the selected target only (marker untouched).</summary>
    public event Action? OnRadarTargetClearRequested;

    /// <summary>
    ///     World (map) position under a radar-relative pixel position. Same
    ///     conversion as firing under the cursor: screen offset + pan, rotated
    ///     by the console rotation, offset from the console, then to map space.
    ///     (Previously a ship-local offset was returned, so the radar target
    ///     landed at a different world point on the sector map.) Falls back to
    ///     the ship-local offset when no console matrix is known yet.
    /// </summary>
    public Vector2 GetLocalTargetPosition(Vector2 relativePosition)
    {
        var a = InverseScalePosition(relativePosition);
        var relativeWorldPos = new Vector2(a.X + Offset.X, -a.Y + Offset.Y);

        if (_coordinates is { } coords && _rotation is { } rotation)
        {
            var rotated = rotation.RotateVec(relativeWorldPos);
            var entityCoords = coords.Offset(rotated);
            return _transform.ToMapCoordinates(entityCoords).Position;
        }

        return relativeWorldPos;
    }

    protected void UpdateGunneryCursor()
    {
        // While firing every shot already carries the cursor.
        if (_gunneryControllables == null || _coordinates == null || _rotation == null ||
            _isMouseDown || !_isMouseInside || OnGunneryCursorMove == null)
        {
            return;
        }

        var now = Timing.RealTime;
        if (now < _nextGunneryCursor)
            return;

        // Only send cursor updates when the mouse actually moved.
        if (_lastSentGunneryCursor == _lastMousePos)
            return;

        _nextGunneryCursor = now + GunneryCursorInterval;
        _lastSentGunneryCursor = _lastMousePos;
        OnGunneryCursorMove(GetGunneryMouseCoordinates(_lastMousePos));
    }

    public void SetGunneryControllables(FireControllableEntry[]? controllables)
    {
        _gunneryControllables = controllables;
        if (controllables == null)
            _lastSentGunneryCursor = null;
    }

    public void SetGunnerySelection(HashSet<NetEntity> selected)
    {
        _gunnerySelected = selected;
    }

    private EntityCoordinates GetGunneryMouseCoordinates(Vector2 relativePosition)
    {
        if (_coordinates == null || _rotation == null)
            return EntityCoordinates.Invalid;

        var a = InverseScalePosition(relativePosition);
        // OBSCUR: include the pan offset, matching TryFireAtPosition/Draw.
        var relativeWorldPos = new Vector2(a.X + Offset.X, -a.Y + Offset.Y);
        relativeWorldPos = _rotation.Value.RotateVec(relativeWorldPos);
        return _coordinates.Value.Offset(relativeWorldPos);
    }

    private void DrawGunneryLines(DrawingHandleScreen handle, Matrix3x2 worldToView, MapId mapId)
    {
        _ = mapId; // LOS checks are not implemented in this simplified port

        if (_gunneryControllables == null || _gunnerySelected.Count == 0 || !_isMouseInside)
            return;

        var cursorViewPos = ScalePosition(InverseScalePosition(_lastMousePos));
        var lineColor = Color.LightSkyBlue.WithAlpha(0.35f);

        foreach (var controllable in _gunneryControllables)
        {
            if (!_gunnerySelected.Contains(controllable.NetEntity))
                continue;

            var coords = EntManager.GetCoordinates(controllable.Coordinates);
            var worldPos = _transform.ToMapCoordinates(coords).Position;
            handle.DrawLine(Vector2.Transform(worldPos, worldToView), cursorViewPos, lineColor);
        }
    }
}
