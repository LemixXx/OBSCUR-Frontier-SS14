#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Server._NF.Subscriptions;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Subscriptions;
using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._NF.Subscriptions;

/// <summary>
/// Verifies the website subscription base layer: the group prototypes exist, the donations snapshot
/// is parsed (valid tiers applied, unknown tiers / bad ids skipped, tier case normalized), the
/// priority-based <c>HasGroup</c> checks work, and a missing/broken snapshot file does not crash
/// the sync or drop the previously loaded groups.
/// </summary>
[TestFixture]
public sealed class SubscriptionSystemTest
{
    private static readonly Guid HonkUser = Guid.Parse("e435d072-b0a9-4934-871d-7649f7e99782");
    private static readonly Guid PulsarUser = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid UnknownTierUser = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid NoTierUser = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static string WriteTempSnapshot(string contents)
    {
        var path = Path.Combine(Path.GetTempPath(), $"subscriptions-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, contents);
        return path;
    }

    [Test]
    public async Task SnapshotSyncAppliesGroupsAndSkipsBadEntries()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        var entManager = server.ResolveDependency<IEntityManager>();
        var cfg = server.ResolveDependency<IConfigurationManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var subscriptions = entManager.System<SubscriptionSystem>();

        // Group prototypes are indexed with the expected priorities.
        Assert.That(proto.TryIndex<SubscriptionGroupPrototype>("honk", out var honk) && honk.Priority == 10, Is.True, "honk group (priority 10) missing.");
        Assert.That(proto.TryIndex<SubscriptionGroupPrototype>("carp", out var carp) && carp.Priority == 20, Is.True, "carp group (priority 20) missing.");
        Assert.That(proto.TryIndex<SubscriptionGroupPrototype>("shark", out var shark) && shark.Priority == 30, Is.True, "shark group (priority 30) missing.");
        Assert.That(proto.TryIndex<SubscriptionGroupPrototype>("pulsar", out var pulsar) && pulsar.Priority == 40, Is.True, "pulsar group (priority 40) missing.");

        var snapshotPath = WriteTempSnapshot($$"""
            {
              "version": 1,
              "updatedAt": "2026-12-22T00:00:00.000Z",
              "users": {
                "{{HonkUser}}": { "tier": "honk", "syncedAt": "2026-12-22T00:00:00.000Z" },
                "{{PulsarUser}}": { "tier": "PULSAR", "syncedAt": "2026-12-22T00:00:00.000Z" },
                "{{UnknownTierUser}}": { "tier": "platinum-gold" },
                "{{NoTierUser}}": {},
                "not-a-guid": { "tier": "honk" }
              }
            }
            """);

        EntityUid moc = default;
        MapId mapId = default;

        try
        {
            await server.WaitPost(() =>
            {
                cfg.SetCVar(SubscriptionCVars.Enabled, true);
                cfg.SetCVar(SubscriptionCVars.SyncFile, snapshotPath);
                subscriptions.ReloadNow();

                var honkId = new NetUserId(HonkUser);
                var pulsarId = new NetUserId(PulsarUser);
                var unknownId = new NetUserId(UnknownTierUser);
                var noTierId = new NetUserId(NoTierUser);
                var strangerId = new NetUserId(Guid.NewGuid());

                Assert.That(subscriptions.TryGetGroup(honkId, out var honkGroup) && honkGroup.Id == "honk", Is.True, "honk user has no honk group.");
                Assert.That(subscriptions.GetGroupId(honkId), Is.EqualTo("honk"));
                Assert.That(subscriptions.GetPriority(honkId), Is.EqualTo(10));
                Assert.That(subscriptions.HasGroup(honkId, "honk"), Is.True, "honk user should have honk.");
                Assert.That(subscriptions.HasGroup(honkId, "carp"), Is.False, "honk user must not have carp.");

                // Tier case is normalized; pulsar includes every lower group.
                Assert.That(subscriptions.GetGroupId(pulsarId), Is.EqualTo("pulsar"));
                Assert.That(subscriptions.GetPriority(pulsarId), Is.EqualTo(40));
                Assert.That(subscriptions.HasGroup(pulsarId, "honk"), Is.True, "pulsar user should include honk.");
                Assert.That(subscriptions.HasGroup(pulsarId, "shark"), Is.True, "pulsar user should include shark.");
                Assert.That(subscriptions.HasGroup(pulsarId, "pulsar"), Is.True, "pulsar user should have pulsar.");

                // Unknown tier / missing tier / garbage ids are skipped.
                Assert.That(subscriptions.TryGetGroup(unknownId, out _), Is.False, "unknown-tier entry must be skipped.");
                Assert.That(subscriptions.TryGetGroup(noTierId, out _), Is.False, "tier-less entry must be skipped.");
                Assert.That(subscriptions.TryGetGroup(strangerId, out _), Is.False);
                Assert.That(subscriptions.GetGroupId(strangerId), Is.Null);
                Assert.That(subscriptions.GetPriority(strangerId), Is.EqualTo(0));
                Assert.That(subscriptions.HasGroup(strangerId, "honk"), Is.False);
                Assert.That(subscriptions.HasGroup(honkId, "no-such-group"), Is.False, "unknown required group must never match.");

                // Entity overload: no component and no attached session -> false;
                // with a component attached -> priority comparison against the component.
                var mapSystem = entManager.System<SharedMapSystem>();
                mapSystem.CreateMap(out mapId);
                moc = entManager.SpawnEntity("Paper", new MapCoordinates(0, 0, mapId));
                Assert.That(subscriptions.HasGroup(moc, "honk"), Is.False, "plain entity must have no group.");

                var comp = entManager.EnsureComponent<PlayerSubscriptionComponent>(moc);
                comp.Group = "shark";
                comp.Priority = 30;
                Assert.That(subscriptions.HasGroup(moc, "carp"), Is.True, "shark component should include carp.");
                Assert.That(subscriptions.HasGroup(moc, "pulsar"), Is.False, "shark component must not include pulsar.");
            });

            await server.WaitPost(() =>
            {
                entManager.DeleteEntity(moc);
                entManager.System<SharedMapSystem>().DeleteMap(mapId);
            });

            // A missing file afterwards must not crash the sync or drop the loaded groups.
            var missingPath = Path.Combine(Path.GetTempPath(), $"subscriptions-missing-{Guid.NewGuid():N}.json");
            Assert.That(File.Exists(missingPath), Is.False);

            await server.WaitPost(() =>
            {
                cfg.SetCVar(SubscriptionCVars.SyncFile, missingPath);
                subscriptions.ReloadNow();
                Assert.That(subscriptions.GetGroupId(new NetUserId(HonkUser)), Is.EqualTo("honk"),
                    "missing snapshot file must keep the previous groups.");
            });

            // A broken file must not crash either; previous groups stay.
            var brokenPath = WriteTempSnapshot("{ this is not json");
            try
            {
                await server.WaitPost(() =>
                {
                    cfg.SetCVar(SubscriptionCVars.SyncFile, brokenPath);
                    subscriptions.ReloadNow();
                    Assert.That(subscriptions.GetGroupId(new NetUserId(HonkUser)), Is.EqualTo("honk"),
                        "broken snapshot file must keep the previous groups.");
                });
            }
            finally
            {
                File.Delete(brokenPath);
            }
        }
        finally
        {
            // Leave the pooled server with an empty snapshot and the default CVar values.
            var emptyPath = WriteTempSnapshot("""{ "version": 1, "updatedAt": "2026-12-22T00:00:00.000Z", "users": {} }""");
            try
            {
                await server.WaitPost(() =>
                {
                    cfg.SetCVar(SubscriptionCVars.SyncFile, emptyPath);
                    subscriptions.ReloadNow();
                    cfg.SetCVar(SubscriptionCVars.SyncFile, SubscriptionCVars.SyncFile.DefaultValue);
                    cfg.SetCVar(SubscriptionCVars.Enabled, SubscriptionCVars.Enabled.DefaultValue);
                    subscriptions.ReloadNow();
                });
            }
            finally
            {
                File.Delete(emptyPath);
                File.Delete(snapshotPath);
            }
        }

        await pair.CleanReturnAsync();
    }
}
