#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Server._NF.Bank;
using Content.Server.Database;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._NF.Bank;

/// <summary>
///     Verifies bank storage cells: an item with container contents can be serialized,
///     round-tripped through the database and spawned back with its contents intact;
///     ammo containers are rejected by the store validation.
/// </summary>
[TestFixture]
public sealed class BankStorageTest
{
    private static async Task<T> PumpUntilDone<T>(TestPair pair, Task<T> task)
    {
        for (var i = 0; i < 300 && !task.IsCompleted; i++)
        {
            await pair.Server.WaitRunTicks(1);
            await Task.Delay(10);
        }

        return await task;
    }

    private static async Task PumpUntilDone(TestPair pair, Task task)
    {
        for (var i = 0; i < 300 && !task.IsCompleted; i++)
        {
            await pair.Server.WaitRunTicks(1);
            await Task.Delay(10);
        }

        await task;
    }

    [Test]
    public async Task BankCellItemRoundTripsWithContainerContents()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var db = server.ResolveDependency<IServerDbManager>();
        var bank = entManager.System<BankSystem>();
        var containers = entManager.System<SharedContainerSystem>();
        var mapSystem = entManager.System<SharedMapSystem>();

        var userId = Guid.NewGuid();
        MapId mapId = default;
        EntityUid boxUid = default;
        EntityUid magazineUid = default;
        string yaml = string.Empty;

        await server.WaitPost(() =>
        {
            mapSystem.CreateMap(out mapId);
            var coords = new MapCoordinates(0, 0, mapId);
            boxUid = entManager.SpawnEntity("BoxCardboard", coords);
            var paperUid = entManager.SpawnEntity("Paper", coords);
            var container = containers.GetAllContainers(boxUid).First();
            Assert.That(containers.Insert(paperUid, container), Is.True, "Could not insert paper into the box.");

            // An ammo container (BallisticAmmoProvider without GunComponent, like a
            // magazine) must be rejected, even nested inside a storable container.
            magazineUid = entManager.SpawnEntity("Paper", coords);
            entManager.AddComponent<BallisticAmmoProviderComponent>(magazineUid);

            // Ordinary container items are storable; ammo containers are not.
            Assert.That(bank.CanStoreItemInBankCell(boxUid), Is.True, "Cardboard box with paper should be storable.");
            Assert.That(bank.CanStoreItemInBankCell(magazineUid), Is.False, "An ammo container must not be storable.");

            Assert.That(bank.TrySerializeItemForStorage(boxUid, out yaml), Is.True, "Box serialization failed.");
            Assert.That(yaml, Does.Contain("Paper"), "Serialized YAML should contain the container contents.");
        });

        // DB round-trip: upsert, read back, upsert again (no duplicate), delete.
        var record = new BankStorageItemRecord(0, userId, 0, yaml, "Cardboard Box", "BoxCardboard", DateTimeOffset.UtcNow, yaml.Length);

        Task upsertTask = null!;
        await server.WaitPost(() => upsertTask = db.UpsertBankStorageItemAsync(record));
        await PumpUntilDone(pair, upsertTask);

        await server.WaitPost(() => upsertTask = db.UpsertBankStorageItemAsync(record));
        await PumpUntilDone(pair, upsertTask);

        Task<List<BankStorageItemRecord>> getTask = null!;
        await server.WaitPost(() => getTask = db.GetBankStorageItemsAsync(userId));
        var items = await PumpUntilDone(pair, getTask);
        Assert.That(items.Count, Is.EqualTo(1), "Expected exactly one stored bank cell item.");
        Assert.That(items[0].CellIndex, Is.EqualTo(0));
        Assert.That(items[0].ItemYaml, Does.Contain("Paper"));

        // Delete the originals, then spawn the stored item back from YAML.
        EntityUid restoredBox = default;
        await server.WaitPost(() =>
        {
            mapSystem.DeleteMap(mapId);
            Assert.That(bank.TrySpawnStoredItem(yaml, out restoredBox), Is.True, "Stored item failed to load back.");
        });

        await server.WaitAssertion(() =>
        {
            Assert.That(restoredBox.IsValid(), Is.True);
            var meta = entManager.GetComponent<MetaDataComponent>(restoredBox);
            Assert.That(meta.EntityPrototype?.ID, Is.EqualTo("BoxCardboard"), "Restored root entity should be the box.");

            var restoredPaper = false;
            var query = entManager.EntityQueryEnumerator<MetaDataComponent>();
            while (query.MoveNext(out var uid, out var paperMeta))
            {
                if (paperMeta.EntityPrototype?.ID == "Paper"
                    && containers.TryGetContainingContainer(uid, out var containing)
                    && containing.Owner == restoredBox)
                {
                    restoredPaper = true;
                }
            }

            Assert.That(restoredPaper, Is.True, "Paper was not restored inside the box container.");
        });

        await server.WaitPost(() => entManager.DeleteEntity(restoredBox));

        Task<bool> deleteTask = null!;
        await server.WaitPost(() => deleteTask = db.DeleteBankStorageItemAsync(userId, 0));
        Assert.That(await PumpUntilDone(pair, deleteTask), Is.True, "Expected the stored cell to be deleted.");

        await server.WaitPost(() => getTask = db.GetBankStorageItemsAsync(userId));
        Assert.That((await PumpUntilDone(pair, getTask)).Count, Is.EqualTo(0), "Cell should be empty after deletion.");

        await pair.CleanReturnAsync();
    }
}
