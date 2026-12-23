using Content.Client.Shuttles.UI;
using Content.Shared._Mono.FireControl;
using Robust.Client.UserInterface;
using Robust.Shared.Map;

namespace Content.Client._Mono.FireControl.UI;

/// <summary>
/// Radar control of the gunnery console: draws aim lines for the selected weapons.
/// Simplified port of the Monolith FireControlNavControl (no radar blips, ship shields or LOS).
/// </summary>
public sealed class FireControlNavControl : ShuttleNavControl
{
    public FireControlNavControl() : base(64f, 512f, 512f)
    {
        IoCManager.InjectDependencies(this);

        // Cursor updates (without firing) are forwarded through the same radar click event
        // as the fire button; the BUI decides whether it is a shot or a cursor update.
        OnGunneryCursorMove += coords => OnRadarClick?.Invoke(coords);
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        UpdateGunneryCursor(); // base throttles the cursor update rate
    }

    public void UpdateControllables(EntityUid console, FireControllableEntry[]? controllables)
    {
        SetConsole(console);
        SetGunneryControllables(controllables);
    }

    public void UpdateSelectedWeapons(HashSet<NetEntity> selectedWeapons)
    {
        SetGunnerySelection(selectedWeapons);
    }

    /// <summary>
    /// Returns true if the mouse button is currently pressed down.
    /// </summary>
    public bool IsMouseDown() => GunneryMouseDown;
}
