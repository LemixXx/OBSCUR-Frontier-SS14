using Content.Server._Mono.FireControl;
using Content.Server.Power.EntitySystems;
using Content.Shared._Mono.FireControl;
using Content.Shared.Shuttles.BUIStates;
using Content.Server.Shuttles.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// Gunnery inside the shuttle console: weapon list in the state, firing and refreshing.
/// </summary>
public sealed partial class ShuttleConsoleSystem
{
    [Dependency] private FireControlSystem _fireControl = default!;

    private void InitializeFireControl()
    {
        Subs.BuiEvents<ShuttleConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<ShuttleConsoleFireMessage>(OnShuttleConsoleFire);
            subs.Event<ShuttleConsoleRefreshFireControlMessage>(OnShuttleConsoleRefreshFireControl);
        });
    }

    /// <summary>
    /// Re-sends the UI state of a single shuttle console.
    /// </summary>
    public void UpdateConsoleUi(EntityUid console)
    {
        DockingInterfaceState? dockState = null;
        UpdateState(console, ref dockState);
    }

    private ShuttleBoundUserInterfaceState WithFireControl(EntityUid console, ShuttleBoundUserInterfaceState state)
    {
        var weapons = _fireControl.GetShuttleConsoleWeapons(console);
        state.FireControlConnected = weapons != null;
        state.FireControllables = weapons;
        return state;
    }

    private bool CanUseShuttleConsoleGunnery(EntityUid uid, EntityUid? actor)
    {
        if (actor is not { } user)
            return false;

        if (!this.IsPowered(uid, EntityManager) ||
            !Transform(uid).Anchored ||
            !_blocker.CanInteract(user, uid) ||
            !_access.IsAllowed(user, uid))
            return false;

        return TryComp<PilotComponent>(user, out var pilot) && pilot.Console == uid;
    }

    private void OnShuttleConsoleFire(EntityUid uid, ShuttleConsoleComponent component, ShuttleConsoleFireMessage args)
    {
        if (args.Selected == null || args.Selected.Count > 256)
            return;

        if (!CanUseShuttleConsoleGunnery(uid, args.Actor))
            return;

        _fireControl.FireFromShuttleConsole(uid, args.Actor, args.Selected, args.Coordinates);
    }

    private void OnShuttleConsoleRefreshFireControl(EntityUid uid, ShuttleConsoleComponent component, ShuttleConsoleRefreshFireControlMessage args)
    {
        _fireControl.RefreshShuttleConsoleWeapons(uid);
        UpdateConsoleUi(uid);
    }
}
