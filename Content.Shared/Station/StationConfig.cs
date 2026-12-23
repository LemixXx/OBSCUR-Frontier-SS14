using Robust.Shared.Prototypes;

namespace Content.Shared.Station;

/// <summary>
/// A config for a station. Specifies name and component modifications.
/// </summary>
[DataDefinition]
public sealed partial class StationConfig
{
    [DataField("stationProto", required: true)]
    public EntProtoId StationPrototype;

    [DataField("components", required: true)]
    public ComponentRegistry StationComponentOverrides = default!;

    /// <summary>
    /// Extra components added to every grid of the station, like POI addComponents.
    /// Used for grid markers such as CyberpsychosisBlocker.
    /// </summary>
    [DataField("gridComponents")]
    public ComponentRegistry GridComponents = new();
}

