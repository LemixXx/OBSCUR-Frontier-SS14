using System.Linq;
using System.Numerics;
using Content.Shared._Mono.FireControl;
using Robust.Shared.Map;

namespace Content.Client.Shuttles.UI;

/// <summary>
/// Weapons on the shuttle console (console v2): the selection/reload UI now lives in
/// the <see cref="WeaponsDock"/> under the radar. Firing stays exactly as before:
/// the radar cursor is the aim point, LMB press/hold fires the selected weapons and
/// cursor movement steers guided missiles (<see cref="ShuttleNavControl"/> gunnery).
/// </summary>
public sealed partial class NavScreen
{
    public event Action? OnFireControlRefresh;
    public event Action<List<NetEntity>, NetCoordinates>? OnGunneryFire;

    private static readonly List<NetEntity> EmptySelectedWeapons = new();

    private bool _gunneryConnected;

    private void InitializeGunnery()
    {
        WeaponsDockControl.OnFireControlRefresh += () => OnFireControlRefresh?.Invoke();
        WeaponsDockControl.OnSelectionChanged += () =>
            NavRadar.SetGunnerySelection(WeaponsDockControl.GetSelectedWeapons().ToHashSet());

        NavRadar.OnRadarClick += OnGunneryRadarClick;
        NavRadar.OnGunneryCursorMove += OnGunneryCursorMove;
        NavRadar.OnRadarTargetRequested += OnRadarTargetRequested;
    }

    /// <summary>
    /// Forwards the fire-control snapshot to the combat dock (visible only while connected).
    /// </summary>
    public void UpdateWeapons(bool connected, FireControllableEntry[]? weapons)
    {
        _gunneryConnected = connected;
        WeaponsDockControl.UpdateWeapons(connected, weapons);
        NavRadar.DefaultCursorShape = connected ? Robust.Client.UserInterface.Control.CursorShape.Crosshair : Robust.Client.UserInterface.Control.CursorShape.Arrow;
        NavRadar.SetGunneryControllables(connected ? weapons : null);
        NavRadar.SetGunnerySelection(WeaponsDockControl.GetSelectedWeapons().ToHashSet());
    }

    private void OnGunneryRadarClick(EntityCoordinates coordinates)
    {
        if (!_gunneryConnected || !NavRadar.GunneryMouseDown)
            return;

        var selected = WeaponsDockControl.GetSelectedWeapons();
        if (selected.Count == 0)
            return;

        OnGunneryFire?.Invoke(selected, _entManager.GetNetCoordinates(coordinates));
    }

    /// <summary>
    /// Sends the cursor with no weapons selected: nothing fires, guided missiles just follow it.
    /// </summary>
    private void OnGunneryCursorMove(EntityCoordinates coordinates)
    {
        if (!_gunneryConnected)
            return;

        OnGunneryFire?.Invoke(EmptySelectedWeapons, _entManager.GetNetCoordinates(coordinates));
    }

    /// <summary>
    /// Empty-space click without fire control (or Shift+LMB with it, handled in the
    /// radar control): assign the local course target. Never fires.
    /// </summary>
    private void OnRadarTargetRequested(Vector2 localPosition)
    {
        SetTargetFromRadarClick(localPosition);
    }
}
