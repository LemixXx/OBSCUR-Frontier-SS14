using Content.Shared._NF.Shipyard.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.Events;

/// <summary>
///     Select a vessel in the console list so the server can report which station docks it fits.
/// </summary>
[Serializable, NetSerializable]
public sealed class ShipyardConsoleSelectVesselMessage : BoundUserInterfaceMessage
{
    public readonly ProtoId<VesselPrototype> Vessel;

    public ShipyardConsoleSelectVesselMessage(ProtoId<VesselPrototype> vessel)
    {
        Vessel = vessel;
    }
}
