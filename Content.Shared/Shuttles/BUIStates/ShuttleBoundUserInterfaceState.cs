using Content.Shared.Shuttles.UI.MapObjects;
using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.BUIStates;

[Serializable, NetSerializable]
public sealed class ShuttleBoundUserInterfaceState : BoundUserInterfaceState
{
    public NavInterfaceState NavState;
    public ShuttleMapInterfaceState MapState;
    public DockingInterfaceState DockState;

    // Lua: gunnery inside the shuttle console
    public bool FireControlConnected;
    public Content.Shared._Mono.FireControl.FireControllableEntry[]? FireControllables;

    // OBSCUR tactical HUD snapshot (telemetry, sector objects, target, marker).
    public ShuttleHudState HudState = new();

    public ShuttleBoundUserInterfaceState(NavInterfaceState navState, ShuttleMapInterfaceState mapState, DockingInterfaceState dockState)
    {
        NavState = navState;
        MapState = mapState;
        DockState = dockState;
    }
}
