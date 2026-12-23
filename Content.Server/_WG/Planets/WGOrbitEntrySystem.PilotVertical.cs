using Content.Server.Shuttles.Components;
using Content.Shared._WG.Planets.Flight;
using Content.Shared.Movement.Systems;
using Content.Shared.Shuttles.Components;

namespace Content.Server._WG.Planets;

/// <summary>Console flight-panel ascend/descend hold buttons, feeding the pilot's held vertical input.</summary>
public sealed partial class WGOrbitEntrySystem
{
    /// <summary>Sets or clears the pilot's AscendZ/DescendZ held bit; the actor must pilot this console.</summary>
    private void OnPilotVerticalMessage(EntityUid uid, ShuttleConsoleComponent component, WGPilotVerticalMessage args)
    {
        if (GetEntity(args.Console) != uid || !IsPilot(args.Actor, uid))
            return;

        if (!TryComp<PilotComponent>(args.Actor, out var pilot))
            return;

        var button = args.Ascend ? ShuttleButtons.AscendZ : ShuttleButtons.DescendZ;

        pilot.HeldButtons = args.Held
            ? pilot.HeldButtons | button
            : pilot.HeldButtons & ~button;
    }
}
