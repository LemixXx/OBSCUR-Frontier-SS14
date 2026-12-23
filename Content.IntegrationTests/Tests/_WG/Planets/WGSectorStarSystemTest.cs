#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Server._FarHorizons.StarSystem;
using Content.Server._WG.Planets;
using Content.Server._WG.Planets.Hop;
using Content.Server.Shuttles.Components;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._FarHorizons.StarSystem.Prototypes;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Planets;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.Planets;

/// <summary>
/// Regression for the Kyphrus sector layout: <c>SystemKyphrus</c> must resolve to the
/// <c>WGSystemKyphrus</c> planet-network variant (Verda at 11500 m), a sector map that had no
/// system when the star-system rule started gets configured from that rule, and a shuttle
/// console near Fervidus can hop into its orbit and back out (Aerumna stays a no-network
/// decoration; a hull out of orbit range is refused).
///
/// Planet networks are built with <c>wg.planet_radius</c> shrunk and preloading off so the
/// test does not generate whole worlds. The post-load path is driven through
/// <c>StarSystemMapSystem.SetSystem</c> with the rule entity's system — the same call the
/// fixed <c>OnPostMapLoad</c> makes — because raising a synthetic
/// <c>PostGameMapLoad</c> also runs StationSystem's handler, whose "no station grids"
/// error log fails the test harness.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class WGSectorStarSystemTest
{
    private TestPair _pair = default!;
    private IEntityManager _entMan = default!;
    private IPrototypeManager _proto = default!;
    private IConfigurationManager _cfg = default!;
    private SharedMapSystem _mapSys = default!;
    private SharedTransformSystem _xformSys = default!;
    private StarSystemMapSystem _starMapSys = default!;
    private WGPlanetRegistrySystem _registry = default!;
    private WGOrbitEntrySystem _orbitEntry = default!;

    private EntityUid _sectorMap;
    private MapId _sectorMapId;
    private EntityUid _ruleUid;
    private EntityUid _fervidus;
    private EntityUid _aerumna;
    private EntityUid _orbitMap;
    private EntityUid _grid;
    private EntityUid _console;

    [SetUp]
    public async Task Setup()
    {
        _pair = await PoolManager.GetServerClient();
        var server = _pair.Server;

        _entMan = server.ResolveDependency<IEntityManager>();
        _proto = server.ResolveDependency<IPrototypeManager>();
        _cfg = server.ResolveDependency<IConfigurationManager>();
        _mapSys = _entMan.System<SharedMapSystem>();
        _xformSys = _entMan.System<SharedTransformSystem>();
        _starMapSys = _entMan.System<StarSystemMapSystem>();
        _registry = _entMan.System<WGPlanetRegistrySystem>();
        _orbitEntry = _entMan.System<WGOrbitEntrySystem>();
    }

    [TearDown]
    public async Task TearDownInternal()
    {
        // CVar changes survive on a pooled server; always put the defaults back.
        var server = _pair.Server;
        await server.WaitPost(() =>
        {
            _cfg.SetCVar(PlanetCVars.Radius, 0);
            _cfg.SetCVar(PlanetCVars.Preload, true);
        });
        await _pair.CleanReturnAsync();
    }

    /// <summary>Creates a sector map with no system preset and configures it from the round's rule entity.</summary>
    private async Task SetupSectorAsync()
    {
        var server = _pair.Server;
        await server.WaitPost(() =>
        {
            _cfg.SetCVar(PlanetCVars.Radius, 8);
            _cfg.SetCVar(PlanetCVars.Preload, false);

            _sectorMap = _mapSys.CreateMap(out _sectorMapId);
            var comp = _entMan.AddComponent<StarSystemMapComponent>(_sectorMap);
            Assert.That(comp.System, Is.Null, "fresh sector map must start without a system");

            // The round's star-system rule, spawned after the map exists but never "started"
            // (exactly the late-map situation the post-load fix handles).
            _ruleUid = _entMan.SpawnEntity("StarSystemKyphrus", MapCoordinates.Nullspace);

            var rule = _entMan.GetComponent<StarSystemRuleComponent>(_ruleUid);
            _starMapSys.SetSystem((_sectorMap, comp), rule.System);
        });
    }

    private bool Exists(EntityUid uid) =>
        uid.IsValid() && _entMan.TryGetComponent<MetaDataComponent>(uid, out _);

    private async Task CleanupSectorAsync()
    {
        var server = _pair.Server;
        await server.WaitPost(() =>
        {
            if (Exists(_grid))
                _entMan.DeleteEntity(_grid);
            if (Exists(_ruleUid))
                _entMan.DeleteEntity(_ruleUid);
            if (_sectorMap.IsValid() && Exists(_sectorMap))
                _mapSys.DeleteMap(_sectorMapId);
        });
    }

    private async Task<bool> WaitUntilAsync(Func<bool> predicate, int batches = 45)
    {
        var server = _pair.Server;
        for (var i = 0; i < batches; i++)
        {
            var ok = false;
            await server.WaitAssertion(() => ok = predicate());
            if (ok)
                return true;
            await server.WaitRunTicks(60);
        }

        return false;
    }

    [Test]
    public async Task SectorLayoutIsWGSystemKyphrusWithVerda()
    {
        var server = _pair.Server;

        await server.WaitAssertion(() =>
        {
            var proto = _proto.Index<StarSystemPrototype>("SystemKyphrus");
            Assert.That(proto.PlanetNetworkVariant?.Id, Is.EqualTo("WGSystemKyphrus"),
                "SystemKyphrus must name WGSystemKyphrus as its planet network variant");

            Assert.That(_registry.SectorLayout("SystemKyphrus").Id, Is.EqualTo("WGSystemKyphrus"));

            var built = _starMapSys.BuildPlanetarySystem("WGSystemKyphrus");
            Assert.That(built, Is.Not.Null);
            Assert.That(built!.Planets.Count, Is.EqualTo(5));
            Assert.That(built.Planets.Select(p => p.Name), Does.Contain("Verda"));

            var expected = new[] { 6200f, 9400f, 11500f, 14000f, 14500f };
            var actual = built.Planets.Select(p => p.Position.Length()).OrderBy(d => d).ToArray();
            Assert.That(actual.Length, Is.EqualTo(expected.Length));
            for (var i = 0; i < expected.Length; i++)
                Assert.That(actual[i], Is.EqualTo(expected[i]).Within(1f), $"planet #{i} distance");
        });

        await SetupSectorAsync();
        try
        {
            await server.WaitAssertion(() =>
            {
                var comp = _entMan.GetComponent<StarSystemMapComponent>(_sectorMap);
                Assert.That(comp.System?.Id, Is.EqualTo("WGSystemKyphrus"));
                Assert.That(comp.StarSystem, Is.Not.Null);
                Assert.That(comp.StarSystem!.Planets.Count, Is.EqualTo(5));
                Assert.That(comp.StarSystem.Planets.Select(p => p.Name), Does.Contain("Verda"));
            });
        }
        finally
        {
            await CleanupSectorAsync();
        }
    }

    [Test]
    public async Task OrbitHopEntersAndLeavesFervidusOrbit()
    {
        var server = _pair.Server;
        await SetupSectorAsync();

        try
        {
            await server.WaitPost(() =>
            {
                Assert.Multiple(() =>
                {
                    var bodies = _entMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
                    while (bodies.MoveNext(out var uid, out var meta, out var xform))
                    {
                        if (xform.MapUid != _sectorMap)
                            continue;
                        if (meta.EntityName == "Fervidus")
                            _fervidus = uid;
                        else if (meta.EntityName == "Aerumna")
                            _aerumna = uid;
                    }

                    Assert.That(_fervidus, Is.Not.EqualTo(EntityUid.Invalid), "Fervidus body was not spawned");
                    Assert.That(_aerumna, Is.Not.EqualTo(EntityUid.Invalid), "Aerumna body was not spawned");

                    var sector = _entMan.GetComponent<WGSectorPlanetComponent>(_fervidus);
                    Assert.That(sector.OrbitMap, Is.Not.Null, "Fervidus network/orbit map was not built");
                    _orbitMap = _entMan.GetEntity(sector.OrbitMap!.Value);
                    Assert.That(_entMan.HasComponent<WGOrbitLayerComponent>(_orbitMap), Is.True);
                });

                // Minimal hull on the sector map, parked at the star (6200 m from Fervidus).
                var grid = _mapSys.CreateGridEntity(_sectorMapId);
                _grid = grid.Owner;
                _mapSys.SetTiles(_grid, grid.Comp,
                    new List<(Vector2i, Tile)> { (Vector2i.Zero, new Tile(1)) });
                _entMan.EnsureComponent<ShuttleComponent>(_grid);
                _xformSys.SetLocalPosition(_grid, Vector2.Zero);
                _console = _entMan.SpawnEntity("ComputerShuttle", new EntityCoordinates(_grid, Vector2.Zero));
                Assert.That(_entMan.GetComponent<TransformComponent>(_console).GridUid, Is.EqualTo(_grid));

                Assert.Multiple(() =>
                {
                    // Aerumna is a decoration by design: no network, no orbit entry.
                    var enteredAerumna = _orbitEntry.TryEnterOrbit(_console, _aerumna, out var aerumnaReason);
                    Assert.That(enteredAerumna, Is.False);
                    Assert.That(aerumnaReason, Does.Contain("Aerumna"));

                    // Fervidus at 6200 m is outside the 2000 m orbit range.
                    var enteredFar = _orbitEntry.TryEnterOrbit(_console, _fervidus, out var farReason);
                    Assert.That(enteredFar, Is.False);
                    Assert.That(farReason, Does.Contain("Fervidus"));
                });

                // Move inside orbit range and enter for real.
                var fervidusPos = _xformSys.GetWorldPosition(_fervidus);
                _xformSys.SetLocalPosition(_grid, fervidusPos + new Vector2(500f, 0f));
                var entered = _orbitEntry.TryEnterOrbit(_console, _fervidus, out var reason);
                Assert.That(entered, Is.True, reason ?? string.Empty);
            });

            var landed = await WaitUntilAsync(() =>
                _entMan.GetComponent<TransformComponent>(_grid).MapUid == _orbitMap
                && !_entMan.HasComponent<WGPlanetHopComponent>(_grid));
            Assert.That(landed, Is.True, "grid never landed on Fervidus orbit map");

            await server.WaitPost(() =>
            {
                var left = _orbitEntry.TryLeaveOrbit(_console, out var reason);
                Assert.That(left, Is.True, reason ?? string.Empty);
            });

            var back = await WaitUntilAsync(() =>
                _entMan.GetComponent<TransformComponent>(_grid).MapUid == _sectorMap
                && !_entMan.HasComponent<WGPlanetHopComponent>(_grid));
            Assert.That(back, Is.True, "grid never landed back on the sector map");
        }
        finally
        {
            await CleanupSectorAsync();
        }
    }
}
