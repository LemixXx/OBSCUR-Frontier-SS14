#nullable enable
using System.Linq;
using Content.IntegrationTests.Pair;
using Content.Server._NF.Persistence.Systems;
using Content.Server.Database;
using Content.Server.Maps;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._NF.Shipyard.Prototypes;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._NF.Persistence;

/// <summary>
///     Verifies shuttle persistence between rounds: a deed-owned shuttle grid (with a crate
///     containing an item) is saved to the database, the original is deleted, and restoring
///     brings the shuttle back with its container contents intact and without duplicates.
/// </summary>
[TestFixture]
public sealed class ShuttlePersistenceTest
{
    private static void SetDeedField(ShuttleDeedComponent deed, string fieldName, object? value)
        => deed.GetType().GetField(fieldName)!.SetValue(deed, value);

    private static async Task<T> PumpUntilDone<T>(TestPair pair, Task<T> task)
    {
        for (var i = 0; i < 300 && !task.IsCompleted; i++)
        {
            await pair.Server.WaitRunTicks(1);
            await Task.Delay(10);
        }

        return await task;
    }

    [Test]
    public async Task PersistedShuttleRoundTripsWithContainerContents()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var protoManager = server.ResolveDependency<IPrototypeManager>();
        var db = server.ResolveDependency<IServerDbManager>();
        var mapLoader = entManager.System<MapLoaderSystem>();
        var mapSystem = entManager.System<SharedMapSystem>();
        var persistence = entManager.System<ShuttlePersistenceSystem>();
        var stationSystem = entManager.System<StationSystem>();
        var containers = entManager.System<SharedContainerSystem>();

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var ownerName = $"PersistOwner{suffix}";
        var shuttleName = $"PersistShuttle{suffix}";

        MapId shuttleMapId = default;
        ResPath shuttlePath = default;
        EntityUid shuttleUid = default;

        await server.WaitPost(() =>
        {
            // Load the cheapest vessel that has a ShuttleComponent.
            foreach (var vessel in protoManager.EnumeratePrototypes<VesselPrototype>().OrderBy(p => p.Price))
            {
                mapSystem.CreateMap(out var mapId);
                if (mapLoader.TryLoadGrid(mapId, vessel.ShuttlePath, out var grid)
                    && grid != null
                    && entManager.HasComponent<ShuttleComponent>(grid.Value.Owner))
                {
                    shuttleMapId = mapId;
                    shuttlePath = vessel.ShuttlePath;
                    shuttleUid = grid.Value.Owner;
                    break;
                }

                mapSystem.DeleteMap(mapId);
            }

            Assert.That(shuttleUid.IsValid(), Is.True, "No vessel shuttle grid could be loaded.");

            var deed = entManager.EnsureComponent<ShuttleDeedComponent>(shuttleUid);
            // RA0002: tests do not have write access to ShuttleDeedComponent; set fields via reflection.
            SetDeedField(deed, nameof(ShuttleDeedComponent.ShuttleName), shuttleName);
            SetDeedField(deed, nameof(ShuttleDeedComponent.ShuttleNameSuffix), null);
            SetDeedField(deed, nameof(ShuttleDeedComponent.ShuttleOwner), ownerName);
            SetDeedField(deed, nameof(ShuttleDeedComponent.ShuttleUid), shuttleUid);
            SetDeedField(deed, nameof(ShuttleDeedComponent.ParkedShuttleId), null);
            entManager.DirtyEntity(shuttleUid);

            // Put a paper inside a cardboard box on a tile of the shuttle.
            var gridComp = entManager.GetComponent<MapGridComponent>(shuttleUid);
            var tile = mapSystem.GetAllTiles(shuttleUid, gridComp).First();
            var coords = new EntityCoordinates(shuttleUid, tile.GridIndices);

            var crateUid = entManager.SpawnEntity("BoxCardboard", coords);
            var paperUid = entManager.SpawnEntity("Paper", coords);
            var container = containers.GetAllContainers(crateUid).First();
            Assert.That(containers.Insert(paperUid, container), Is.True, "Could not insert paper into the box.");
        });

        // Save (async DB write; pump ticks so server-thread continuations can run).
        Task<int> saveTask = null!;
        await server.WaitPost(() => saveTask = persistence.SaveAllPersistedShuttlesAsync());
        var saved = await PumpUntilDone(pair, saveTask);
        Assert.That(saved, Is.GreaterThanOrEqualTo(1), "No shuttle was persisted.");

        // Upsert: saving again must not create a duplicate row for this shuttle.
        await server.WaitPost(() => saveTask = persistence.SaveAllPersistedShuttlesAsync());
        await PumpUntilDone(pair, saveTask);

        var records = await db.GetAllPersistedShuttlesAsync();
        var matching = records.Where(r => r.OwnerName == ownerName && r.ShuttleName == shuttleName).ToList();
        Assert.That(matching.Count, Is.EqualTo(1), "Expected exactly one persisted row for the test shuttle.");
        Assert.That(matching[0].GridYaml, Does.Contain("Paper"), "Serialized grid YAML should contain the container contents.");

        // Delete the original shuttle and create a fresh "main station" grid with a station.
        MapId mainMapId = default;
        await server.WaitPost(() =>
        {
            mapSystem.DeleteMap(shuttleMapId);

            var gameMap = protoManager.EnumeratePrototypes<GameMapPrototype>()
                .FirstOrDefault(p => p.Stations.Count > 0);
            Assert.That(gameMap, Is.Not.Null, "No GameMapPrototype with stations found.");
            var stationConfig = gameMap!.Stations.Values.First();

            mapSystem.CreateMap(out mainMapId);
            Assert.That(mapLoader.TryLoadGrid(mainMapId, shuttlePath, out var mainGrid), Is.True);
            stationSystem.InitializeNewStation(stationConfig, new[] { mainGrid!.Value.Owner }, "PersistMainStation");
        });

        // Restore and verify the shuttle (and its contents) are back; a second restore is a no-op.
        Task<int> restoreTask = null!;
        await server.WaitPost(() => restoreTask = persistence.RestorePersistedShuttlesAsync());
        var restored = await PumpUntilDone(pair, restoreTask);
        Assert.That(restored, Is.EqualTo(1), "Expected exactly one shuttle to be restored.");

        await server.WaitPost(() => restoreTask = persistence.RestorePersistedShuttlesAsync());
        var restoredAgain = await PumpUntilDone(pair, restoreTask);
        Assert.That(restoredAgain, Is.EqualTo(0), "Second restore must not duplicate the shuttle.");

        await server.WaitAssertion(() =>
        {
            var deedQuery = entManager.EntityQueryEnumerator<ShuttleDeedComponent>();
            var foundShuttles = 0;
            EntityUid foundPaper = default;
            var foundCrate = false;

            while (deedQuery.MoveNext(out var uid, out var deed))
            {
                if (deed.ShuttleOwner == ownerName && deed.ShuttleName == shuttleName
                    && entManager.HasComponent<ShuttleComponent>(uid)
                    && entManager.HasComponent<MapGridComponent>(uid))
                {
                    foundShuttles++;
                }
            }

            var metaQuery = entManager.EntityQueryEnumerator<MetaDataComponent>();
            while (metaQuery.MoveNext(out var uid, out var meta))
            {
                var protoId = meta.EntityPrototype?.ID;
                if (protoId == "Paper")
                    foundPaper = uid;
                else if (protoId == "BoxCardboard")
                    foundCrate = true;
            }

            Assert.That(foundShuttles, Is.EqualTo(1), "Restored shuttle grid with deed not found exactly once.");
            Assert.That(foundCrate, Is.True, "Restored shuttle lost its crate.");
            Assert.That(foundPaper.IsValid(), Is.True, "Restored shuttle lost the paper inside the crate.");
            Assert.That(containers.TryGetContainingContainer(foundPaper, out _), Is.True,
                "Paper was not restored inside a container.");
        });

        await pair.CleanReturnAsync();
    }
}
