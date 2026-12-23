using Robust.Shared.Serialization;

namespace Content.Shared._WG.Planets.Flight;

/// <summary>
/// Sent by the shuttle console's flight panel while its ascend/descend hold buttons are pressed;
/// mirrors the pilot's AscendZ/DescendZ held buttons, which have no keybinds in this fork.
/// </summary>
[Serializable, NetSerializable]
public sealed class WGPilotVerticalMessage : BoundUserInterfaceMessage
{
    /// <summary>The console the request came from; the server re-resolves the pilot from it.</summary>
    public NetEntity Console;

    /// <summary>True for ascend, false for descend.</summary>
    public bool Ascend;

    /// <summary>True while the button is held down, false on release.</summary>
    public bool Held;

    public WGPilotVerticalMessage(NetEntity console, bool ascend, bool held)
    {
        Console = console;
        Ascend = ascend;
        Held = held;
    }
}
