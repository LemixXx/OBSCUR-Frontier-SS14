using Content.Shared.Shuttles.Components;

namespace Content.Server._Mono.Detection;

[RegisterComponent]
public sealed partial class ApplyIFFFlagsToDockedShipsComponent : Component
{
    [DataField(required: true)]
    public IFFFlags Flags;
}

/// <summary>
///     Tracks IFF flags that were added to a grid because it docked with a ship
///     carrying <see cref="ApplyIFFFlagsToDockedShipsComponent"/>, so undocking
///     only removes those. (Inlined from donor <c>Content.Server._LuaM.Shuttles</c>.)
/// </summary>
[RegisterComponent]
public sealed partial class DockingIFFFlagsComponent : Component
{
    [DataField]
    public IFFFlags Flags;
}