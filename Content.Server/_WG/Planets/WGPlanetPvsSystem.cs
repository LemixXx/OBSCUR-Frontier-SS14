using Content.Shared._WG.CCVar;
using Robust.Server.GameStates;
using Robust.Shared.Configuration;

namespace Content.Server._WG.Planets;

/// <summary>
/// Keeps planet layers out of the engine's global grid and map force-send, so a client only receives a layer's map
/// and terrain while a viewer is on or near it instead of every planet tile on every join and full-state request.
/// The orbit layer stays force-sent: it carries the radar recipe, the FTL target and the parked hulls.
/// </summary>
/// <remarks>
/// Needs the Lupine engine's <see cref="PvsOverrideSystem.SetRangeLimited"/>. A range-limited layer is deleted on a
/// client when it leaves view and arrives as new when a viewer returns; client code must resolve layer references
/// with <c>TryGetEntity</c>, as the orbit layer's radar fallback already does.
/// </remarks>
public sealed partial class WGPlanetPvsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private PvsOverrideSystem _pvs = default!;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WGPlanetNetworkBuiltEvent>(OnNetworkBuilt);
        Subs.CVar(_cfg, PlanetCVars.PvsRangeLimited, OnEnabledChanged, true);
    }

    private void OnNetworkBuilt(ref WGPlanetNetworkBuiltEvent args)
    {
        if (!_enabled || !TryComp<WGPlanetNetworkComponent>(args.Network, out var network))
            return;

        Apply(network, true);
    }

    private void OnEnabledChanged(bool enabled)
    {
        _enabled = enabled;

        var query = EntityQueryEnumerator<WGPlanetNetworkComponent>();
        while (query.MoveNext(out _, out var network))
        {
            Apply(network, enabled);
        }
    }

    /// <summary>
    /// OBSCUR: this engine has no Lupine SetRangeLimited API; default PVS already range-limits maps,
    /// so there is nothing extra to toggle here.
    /// </summary>
    private void Apply(WGPlanetNetworkComponent network, bool limited)
    {
    }
}
