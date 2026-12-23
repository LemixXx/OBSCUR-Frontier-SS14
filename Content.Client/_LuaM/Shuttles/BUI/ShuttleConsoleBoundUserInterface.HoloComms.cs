using Content.Shared._LuaM.HoloComms;

namespace Content.Client.Shuttles.BUI;

/// <summary>
/// LuaM: wires the comms button of the shuttle console window to the HoloComms window toggle.
/// Ported from Monolith-DS (ShuttleConsoleBoundUserInterface.LuaM.cs), radar-menu parts omitted.
/// </summary>
public sealed partial class ShuttleConsoleBoundUserInterface
{
    /// <summary>
    /// The comms window keeps itself above this one.
    /// </summary>
    public Content.Client.Shuttles.UI.ShuttleConsoleWindow? Window => _window;

    private void HoloCommsOpen()
    {
        if (_window == null)
            return;

        _window.OnHoloCommsPressed += () => SendMessage(new HoloCommsToggleWindowMessage());
    }
}
