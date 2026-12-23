using Robust.Shared.GameStates;

namespace Content.Shared.Shuttles.Components;

/// <summary>
///     Marks a shuttle console as locked: its bound UI cannot be opened and any
///     current pilot is removed until the console is unlocked again.
///     Added on demand by <c>ShuttleConsoleLockSystem.Lock</c> (e.g. when a
///     shuttle is handed over in the shipyard) or by swiping one's own ID card/PDA.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ShuttleConsoleLockComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Locked;
}
