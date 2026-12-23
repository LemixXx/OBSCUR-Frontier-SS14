using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.BUIStates;
using Robust.Shared.Physics.Components;
using System.Numerics;
using Content.Shared.Shuttles.Components;
using Robust.Client.Graphics;
using Robust.Shared.Collections;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using Content.Shared._NF.Radar;
using Content.Client._NF.Radar;
using Content.Client.Station;

// Purposefully colliding with base namespace.
namespace Content.Client.Shuttles.UI;

public partial class ShuttleNavControl
{
    // Dependency
    private readonly StationSystem _station;
    private readonly RadarBlipSystem _blips;

    // Constants for gunnery system
    // These 2 handle timing updates
    private const float RadarUpdateInterval = 0f;
    private const float FireRateLimit = 0.03f; // ~33 shots/s, allows 20-25 rps ship guns
    private static readonly Color TargetColor = Color.FromHex("#66E88F"); // Console v2 palette: success green target (cyan own/selected, red hostile)
    private float _updateAccumulator = 0f;

    private bool _isMouseDown;
    private bool _isMouseInside;
    private Vector2 _lastMousePos;
    private float _lastFireTime;

    // Console v2: right-click menu candidate (released with <5px drag = menu, else pan)
    private Vector2? _rightDownPos;
    private Vector2 _rightDownOffset;
    private double _lastTargetClickSeconds = -1;
    private Vector2 _lastTargetClickPos;

    // Wave K: LMB click/drag discrimination. A press starts a candidate
    // click (HUD select / course target on release, double-click = marker);
    // moving > 5 px turns it into a pan drag and cancels the click. Gunnery
    // plain-LMB (fire/aim) and drone single-click orders never pan.
    private Vector2? _leftDownPos;
    private bool _leftPanCandidate;
    private bool _leftDragged;
    private NetEntity? _pendingHudDownEntity;
    private Vector2? _pendingTargetDownLocal;

    [Dependency] private Robust.Client.Input.IInputManager? _inputs;

    // Constants for IFF system
    public float MaximumIFFDistance { get; set; } = -1f;
    public bool HideCoords { get; set; } = false;
    private static Color _dockLabelColor = Color.White;
    public bool HideTarget { get; set; } = false;
    public Vector2? Target { get; set; } = null;

    /// <summary>OBSCUR HUD: autopilot waypoint from the last nav state (null = none set).</summary>
    public Vector2? AutopilotTarget { get; private set; }
    public bool AutopilotActive { get; private set; }
    public NetEntity? TargetEntity { get; set; } = null;

    // Pending local target (world/map coordinates, same space as the server
    // RadarConsole target and the HUD marker): shown immediately on click and
    // kept until the server NavState confirms it, so stale in-flight states
    // cannot make the target jump new -> old -> new.
    private const double PendingTargetSeconds = 2.0;
    private Vector2? _pendingTarget;
    private NetEntity? _pendingTargetEntity;
    private double _pendingTargetTime;
    private bool _pendingTargetActive;
    private bool _pendingTargetCleared;
    private double _pendingTargetClearedTime;

    private static double PendingTargetNow => IoCManager.Resolve<Robust.Shared.Timing.IGameTiming>().RealTime.TotalSeconds;

    /// <summary>Sets the radar target locally (world position) and marks it pending server confirmation.</summary>
    public void SetLocalTarget(Vector2 worldPosition, NetEntity? entity = null)
    {
        Target = worldPosition;
        TargetEntity = entity ?? NetEntity.Invalid;
        HideTarget = false;

        _pendingTarget = worldPosition;
        _pendingTargetEntity = entity;
        _pendingTargetTime = PendingTargetNow;
        _pendingTargetActive = true;
        _pendingTargetCleared = false;
    }

    /// <summary>Clears the radar target locally; a stale server echo must not resurrect it briefly.</summary>
    public void ClearLocalTarget()
    {
        Target = null;
        TargetEntity = NetEntity.Invalid;
        HideTarget = true;

        _pendingTarget = null;
        _pendingTargetEntity = null;
        _pendingTargetActive = false;
        _pendingTargetCleared = true;
        _pendingTargetClearedTime = PendingTargetNow;
    }

    public InertiaDampeningMode DampeningMode { get; set; }
    public ServiceFlags ServiceFlags { get; set; } = ServiceFlags.None;

    /// <summary>
    /// Updates the radar UI with the latest navigation state and sets additional NF-specific state.
    /// </summary>
    /// <param name="state">The navigation interface state.</param>
    private void NFUpdateState(NavInterfaceState state)
    {
        if (state.MaxIffRange != null)
            MaximumIFFDistance = state.MaxIffRange.Value;
        HideCoords = state.HideCoords;
        AutopilotTarget = state.AutopilotTarget;
        AutopilotActive = state.AutopilotStatus == Content.Shared.Shuttles.BUIStates.AutopilotStatus.Active;
        Target = state.Target;
        TargetEntity = state.TargetEntity;
        HideTarget = state.HideTarget;

        if (!EntManager.GetCoordinates(state.Coordinates).HasValue ||
            !EntManager.TryGetComponent(EntManager.GetCoordinates(state.Coordinates).GetValueOrDefault().EntityId, out TransformComponent? transform) ||
            !EntManager.HasComponent<PhysicsComponent>(transform.GridUid))
        {
            return;
        }

        DampeningMode = state.DampeningMode;
        ServiceFlags = state.ServiceFlags;

        // A just-clicked local target wins over stale in-flight NavStates:
        // keep it until the server echoes the same world position (or expiry).
        if (_pendingTargetActive && _pendingTarget is { } pendingTarget)
        {
            var confirmed = Target is { } localTarget
                            && Vector2.Distance(localTarget, pendingTarget) < 0.5f
                            && state.Target is { } serverTarget
                            && Vector2.Distance(serverTarget, pendingTarget) < 0.5f;
            if (confirmed)
            {
                _pendingTargetActive = false;
            }
            else if (PendingTargetNow - _pendingTargetTime <= PendingTargetSeconds)
            {
                Target = pendingTarget;
                TargetEntity = _pendingTargetEntity ?? NetEntity.Invalid;
                HideTarget = false;
            }
            else
            {
                _pendingTargetActive = false;
            }
        }
        else if (_pendingTargetCleared)
        {
            if (state.Target == null || PendingTargetNow - _pendingTargetClearedTime > PendingTargetSeconds)
            {
                _pendingTargetCleared = false;
            }
            else
            {
                Target = null;
                TargetEntity = NetEntity.Invalid;
                HideTarget = true;
            }
        }
    }

    /// <summary>
    /// Checks if an IFF marker should be drawn based on distance and maximum IFF range.
    /// </summary>
    /// <param name="shouldDrawIff">Whether the IFF marker would otherwise be drawn.</param>
    /// <param name="distance">The distance vector to the object.</param>
    /// <returns>True if the IFF marker should be drawn, false otherwise.</returns>
    private bool NFCheckShouldDrawIffRangeCondition(bool shouldDrawIff, Vector2 distance)
    {
        if (shouldDrawIff && MaximumIFFDistance >= 0.0f)
        {
            if (distance.Length() > MaximumIFFDistance)
            {
                shouldDrawIff = false;
            }
        }
        return shouldDrawIff;
    }

    /// <summary>
    /// Adds a blip to the blip data list for later drawing.
    /// </summary>
    private static void NFAddBlipToList(List<BlipData> blipDataList, bool isOutsideRadarCircle, Vector2 uiPosition, int uiXCentre, int uiYCentre, Color color)
    {
        blipDataList.Add(new BlipData
        {
            IsOutsideRadarCircle = isOutsideRadarCircle,
            UiPosition = uiPosition,
            VectorToPosition = uiPosition - new Vector2(uiXCentre, uiYCentre),
            Color = color
        });
    }

    /// <summary>
    /// Adds blip style triangles that are on ships or pointing towards ships on the edges of the radar.
    /// Draws blips at the BlipData's uiPosition and uses VectorToPosition to rotate to point towards ships.
    /// </summary>
    private void NFDrawBlips(DrawingHandleBase handle, List<BlipData> blipDataList)
    {
        var blipValueList = new Dictionary<Color, ValueList<Vector2>>();

        foreach (var blipData in blipDataList)
        {
            var triangleShapeVectorPoints = new[]
            {
                new Vector2(0, 0),
                new Vector2(RadarBlipSize, 0),
                new Vector2(RadarBlipSize * 0.5f, RadarBlipSize)
            };

            if (blipData.IsOutsideRadarCircle)
            {
                // Calculate the angle of rotation
                var angle = (float)Math.Atan2(blipData.VectorToPosition.Y, blipData.VectorToPosition.X) + -1.6f;

                // Manually create a rotation matrix
                var cos = (float)Math.Cos(angle);
                var sin = (float)Math.Sin(angle);
                float[,] rotationMatrix = { { cos, -sin }, { sin, cos } };

                // Rotate each vertex
                for (var i = 0; i < triangleShapeVectorPoints.Length; i++)
                {
                    var vertex = triangleShapeVectorPoints[i];
                    var x = vertex.X * rotationMatrix[0, 0] + vertex.Y * rotationMatrix[0, 1];
                    var y = vertex.X * rotationMatrix[1, 0] + vertex.Y * rotationMatrix[1, 1];
                    triangleShapeVectorPoints[i] = new Vector2(x, y);
                }
            }

            var triangleCenterVector =
                (triangleShapeVectorPoints[0] + triangleShapeVectorPoints[1] + triangleShapeVectorPoints[2]) / 3;

            // Calculate the vectors from the center to each vertex
            var vectorsFromCenter = new Vector2[3];
            for (int i = 0; i < 3; i++)
            {
                vectorsFromCenter[i] = (triangleShapeVectorPoints[i] - triangleCenterVector) * UIScale;
            }

            // Calculate the vertices of the new triangle
            var newVerts = new Vector2[3];
            for (var i = 0; i < 3; i++)
            {
                newVerts[i] = (blipData.UiPosition * UIScale) + vectorsFromCenter[i];
            }

            if (!blipValueList.TryGetValue(blipData.Color, out var valueList))
            {
                valueList = new ValueList<Vector2>();

            }
            valueList.Add(newVerts[0]);
            valueList.Add(newVerts[1]);
            valueList.Add(newVerts[2]);
            blipValueList[blipData.Color] = valueList;
        }

        // One draw call for every color we have
        foreach (var color in blipValueList)
        {
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, color.Value.Span, color.Key);
        }
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);

        // Wave K: LMB drag (> 5 px from the press) pans when this press is a
        // pan candidate (no fire control, or the press started on a HUD
        // object / with Shift) — same pan math as the RMB drag below.
        var leftDragging = _leftDownPos is { } leftDown
                           && _leftPanCandidate
                           && Vector2.Distance(args.RelativePosition, leftDown) > 5f;
        if (leftDragging)
            _leftDragged = true;

        if ((Panning && (_rightDownPos == null || Vector2.Distance(args.RelativePosition, _rightDownPos.Value) > 5f))
            || leftDragging)
        {
            Recentering = false;
            var newOffset = new Vector2(args.Relative.X, -args.Relative.Y) / MidPoint * WorldRange;
            if (!RescaleMap)
                newOffset *= PixelSize / (float) SizeFull;
            Offset -= newOffset;
            if (Offset.LengthSquared() > 4096f * 4096f)
                Offset = Offset.Normalized() * 4096f;
            args.Handle();
            return;
        }

        _lastMousePos = args.RelativePosition;
        _isMouseInside = true;
    }

    private void HandleMouseEntered(GUIMouseHoverEventArgs args)
    {
        _isMouseInside = true;
    }

    private void HandleMouseExited(GUIMouseHoverEventArgs args)
    {
        _isMouseInside = false;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function == EngineKeyFunctions.UIRightClick)
        {
            Panning = true;
            _rightDownPos = args.RelativePosition;
            _rightDownOffset = Offset;
            _isMouseDown = false;
            args.Handle();
            return;
        }

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _isMouseDown = true;
        _lastMousePos = args.RelativePosition;

        // Wave K: record the press; target/HUD selection fires on RELEASE
        // (KeyBindUp) so a > 5 px drag pans instead of selecting. Fire-control
        // plain LMB and drone single-click orders keep firing on press below.
        _leftDownPos = args.RelativePosition;
        _leftDragged = false;
        _pendingHudDownEntity = null;
        _pendingTargetDownLocal = null;

        var gunneryConnected = _gunneryControllables != null;
        var shiftHeld = _inputs?.IsKeyDown(Keyboard.Key.Shift) == true;
        _leftPanCandidate = !RadarSingleClickOrders && (!gunneryConnected || shiftHeld);

        // OBSCUR HUD: clicking a server HUD object selects it instead of firing.
        // Wave K: the selection itself is deferred to release (see above);
        // _isMouseDown stays false so a held press never starts firing.
        // In drone single-click order mode clicks always issue orders instead.
        if (!RadarSingleClickOrders && TryHitHudObject(args.RelativePosition, out var hudEntity))
        {
            _isMouseDown = false;
            _pendingHudDownEntity = hudEntity;
            _leftPanCandidate = true; // dragging off an object pans, release selects
            args.Handle();
            return;
        }

        // Console v2: course-target assignment never fires. Without fire control an
        // empty-space click sets the target; with it only Shift+LMB does (plain LMB
        // keeps the existing gunnery behaviour below, untouched).
        if (!RadarSingleClickOrders && (!gunneryConnected || shiftHeld))
        {
            _isMouseDown = false;
            _pendingTargetDownLocal = GetLocalTargetPosition(args.RelativePosition);

            // Fix3: double-click must not move the camera (pan stays drag/wheel only).
            args.Handle();
            return;
        }

        TryFireAtPosition(args.RelativePosition);
    }

    // NOTE: KeyBindUp lives in the base partial (ShuttleNavControl.xaml.cs);
    // the v2 right-click context-bar logic was merged there.

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _updateAccumulator += args.DeltaSeconds;

        if (_updateAccumulator >= RadarUpdateInterval)
        {
            _updateAccumulator = 0; // I'm not subtracting because frame updates can majorly lag in a way normal ones cannot.

            if (_consoleEntity != null)
                _blips.RequestBlips((EntityUid)_consoleEntity);
        }

        UpdateGunneryCursor(); // Lua: guided missiles follow the cursor

        // OBSCUR drones: single-click orders must not stream while held.
        if (_isMouseDown && _isMouseInside && !RadarSingleClickOrders)
        {
            var currentTime = IoCManager.Resolve<IGameTiming>().CurTime.TotalSeconds;
            if (currentTime - _lastFireTime >= FireRateLimit)
            {
                var mousePos = UserInterfaceManager.MousePositionScaled;
                var relativePos = mousePos.Position - GlobalPosition;
                if (relativePos != _lastMousePos)
                {
                    _lastMousePos = relativePos;
                }
                TryFireAtPosition(relativePos);
                _lastFireTime = (float)currentTime;
            }
        }
    }
    private void TryFireAtPosition(Vector2 relativePosition)
    {
        if (_coordinates == null || _rotation == null || OnRadarClick == null)
            return;

        var a = InverseScalePosition(relativePosition);
        var relativeWorldPos = new Vector2(a.X + Offset.X, -a.Y + Offset.Y);
        relativeWorldPos = _rotation.Value.RotateVec(relativeWorldPos);
        var coords = _coordinates.Value.Offset(relativeWorldPos);
        OnRadarClick?.Invoke(coords);
    }

    private void DrawBlipShape(DrawingHandleScreen handle, Vector2 position, float size, Color color, RadarBlipShape shape)
    {
        switch (shape)
        {
            case RadarBlipShape.Circle:
                // Fix3: round mass-scanner blips (the green/blue/red balls) are not drawn.
                break;
            case RadarBlipShape.Square:
                var halfSize = size / 2;
                var rect = new UIBox2(
                    position.X - halfSize,
                    position.Y - halfSize,
                    position.X + halfSize,
                    position.Y + halfSize
                );
                handle.DrawRect(rect, color);
                break;
            case RadarBlipShape.Triangle:
                var points = new Vector2[]
                {
                position + new Vector2(0, -size),
                position + new Vector2(-size * 0.866f, size * 0.5f),
                position + new Vector2(size * 0.866f, size * 0.5f)
                };
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, points, color);
                break;
            case RadarBlipShape.Star:
                DrawStar(handle, position, size, color);
                break;
            case RadarBlipShape.Diamond:
                var diamondPoints = new Vector2[]
                {
                position + new Vector2(0, -size),
                position + new Vector2(size, 0),
                position + new Vector2(0, size),
                position + new Vector2(-size, 0)
                };
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, diamondPoints, color);
                break;
            case RadarBlipShape.Hexagon:
                DrawHexagon(handle, position, size, color);
                break;
            case RadarBlipShape.Arrow:
                DrawArrow(handle, position, size, color);
                break;
        }
    }

    private void DrawStar(DrawingHandleScreen handle, Vector2 position, float size, Color color)
    {
        const int points = 5;
        const float innerRatio = 0.4f;
        var vertices = new Vector2[points * 2 + 2]; // outer and inner point, five times, plus a center point and the original drawn point

        vertices[0] = position;
        for (var i = 0; i <= points * 2; i++)
        {
            var angle = i * Math.PI / points;
            var radius = i % 2 == 0 ? size : size * innerRatio;
            vertices[i + 1] = position + new Vector2(
                (float)Math.Sin(angle) * radius,
                -(float)Math.Cos(angle) * radius
            );
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, vertices, color);
    }

    private void DrawHexagon(DrawingHandleScreen handle, Vector2 position, float size, Color color)
    {
        var vertices = new Vector2[6];
        for (var i = 0; i < 6; i++)
        {
            var angle = i * Math.PI / 3;
            vertices[i] = position + new Vector2(
                (float)Math.Sin(angle) * size,
                -(float)Math.Cos(angle) * size
            );
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, vertices, color);
    }

    private void DrawArrow(DrawingHandleScreen handle, Vector2 position, float size, Color color)
    {
        var vertices = new Vector2[]
        {
        position + new Vector2(0, -size),           // Tip
        position + new Vector2(-size * 0.5f, 0),    // Left wing
        position + new Vector2(0, size * 0.5f),     // Bottom
        position + new Vector2(size * 0.5f, 0)      // Right wing
        };

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, vertices, color);
    }
}
