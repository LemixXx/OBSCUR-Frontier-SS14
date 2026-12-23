using System.Numerics;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.PlanetMap;
using Content.Shared._WG.Planets;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Client._WG.PlanetMap;

/// <summary>
/// Finds a planet network's orbit layer (and its sampled <see cref="WGPlanetMapComponent"/>)
/// from any member map: the orbit layer itself, a lower planet layer, or a transit
/// map between two layers. The orbit layer is the one map of the stack that is
/// force-sent to clients, so resolving through it works from orbit and from the
/// air layers without the ground grid ever entering PVS.
/// Resolutions are cached per source map and re-checked against live entities,
/// so a deleted/rebuilt network cannot hand back a stale orbit map.
/// </summary>
public sealed class WGPlanetMapResolver
{
    private readonly IEntityManager _entMan;
    private readonly Dictionary<EntityUid, EntityUid> _orbitBySource = new();

    public WGPlanetMapResolver(IEntityManager entMan)
    {
        _entMan = entMan;
    }

    /// <summary>
    /// Resolves the planet map carried by <paramref name="map"/>'s network.
    /// Returns true only when a sampled map component exists; on false,
    /// <paramref name="orbit"/> may still hold the orbit layer so callers can
    /// fall back to its bounds disc.
    /// </summary>
    public bool TryResolve(EntityUid map, out EntityUid orbitMap, out WGPlanetMapComponent? mapComp,
        out WGOrbitLayerComponent? orbit)
    {
        orbitMap = default;
        mapComp = null;
        orbit = null;

        if (!_entMan.EntityExists(map))
            return false;

        // Standing on the orbit layer itself: the map component rides this map.
        if (_entMan.TryGetComponent(map, out WGPlanetMapComponent? direct))
        {
            orbitMap = map;
            mapComp = direct;
            _entMan.TryGetComponent(map, out orbit);
            return true;
        }

        if (_orbitBySource.TryGetValue(map, out var cached)
            && _entMan.TryGetComponent(cached, out WGOrbitLayerComponent? cachedOrbit)
            && _entMan.TryGetComponent(cached, out WGPlanetMapComponent? cachedMap))
        {
            orbitMap = cached;
            mapComp = cachedMap;
            orbit = cachedOrbit;
            return true;
        }

        var network = GetNetwork(map);
        if (network == null)
        {
            if (_entMan.TryGetComponent(map, out WGOrbitLayerComponent? selfOrbit))
            {
                orbitMap = map;
                orbit = selfOrbit;
            }

            return false;
        }

        var query = _entMan.AllEntityQueryEnumerator<WGOrbitLayerComponent>();
        while (query.MoveNext(out var uid, out var candidate))
        {
            if (candidate.Network != network)
                continue;

            orbitMap = uid;
            orbit = candidate;
            if (_entMan.TryGetComponent(uid, out WGPlanetMapComponent? found))
            {
                mapComp = found;
                _orbitBySource[map] = uid;
                return true;
            }

            return false; // Orbit layer found, terrain not sampled yet.
        }

        return false;
    }

    /// <summary>
    /// The world's circle (centre, radius) for a map: from the sampled planet
    /// map first, then the orbit layer's radar copy of the bounds, then a
    /// bounds component on the map (or the layer below a transit map).
    /// An unbounded world (zero radius) still resolves once its terrain is
    /// sampled; without either, this returns false.
    /// </summary>
    public bool TryGetBounds(EntityUid map, WGPlanetMapComponent? mapComp, WGOrbitLayerComponent? orbit,
        out Vector2 centre, out float radius)
    {
        centre = Vector2.Zero;
        radius = 0f;

        // An unbounded world has radius zero but a sampled terrain extent:
        // its centre is still meaningful and its patches still draw.
        if (mapComp != null && (mapComp.Radius > 0f || mapComp.Terrain != null))
        {
            centre = mapComp.Centre;
            radius = mapComp.Radius;
            return true;
        }

        if (orbit != null && orbit.BoundsRadius > 0f)
        {
            centre = orbit.BoundsCentre;
            radius = orbit.BoundsRadius;
            return true;
        }

        var current = map;
        for (var i = 0; i < 4; i++)
        {
            if (_entMan.TryGetComponent(current, out WGPlanetBoundsComponent? bounds) && bounds.Radius > 0f)
            {
                centre = bounds.Centre;
                radius = bounds.Radius;
                return true;
            }

            if (_entMan.TryGetComponent(current, out CEZTransitMapComponent? transit))
            {
                if (transit.LowerMap is { } lower)
                {
                    current = lower;
                    continue;
                }

                if (transit.UpperMap is { } upper)
                {
                    current = upper;
                    continue;
                }
            }

            break;
        }

        return false;
    }

    /// <summary>The planet network a map belongs to, walking down a transit map if needed.</summary>
    private NetEntity? GetNetwork(EntityUid map)
    {
        var current = map;
        for (var i = 0; i < 4; i++)
        {
            if (_entMan.TryGetComponent(current, out WGOrbitLayerComponent? orbit) && orbit.Network is { } orbitNet)
                return orbitNet;

            if (_entMan.TryGetComponent(current, out WGPlanetLayerComponent? layer) && layer.Network is { } layerNet)
                return layerNet;

            if (_entMan.TryGetComponent(current, out CEZTransitMapComponent? transit))
            {
                if (transit.LowerMap is { } lower)
                {
                    current = lower;
                    continue;
                }

                if (transit.UpperMap is { } upper)
                {
                    current = upper;
                    continue;
                }
            }

            return null;
        }

        return null;
    }
}
