using System.Linq;
using Content.Server._NF.Surgery;
using Content.Server.Power.Components;
using Content.Shared._NF.Autodoc;
using Content.Shared._NF.Surgery;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Interaction;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.IntegrationTests.Tests._NF.Autodoc;

[TestFixture]
public sealed class AutodocTest
{
    [Test]
    public async Task SelfExtractAndImplantHeartWhileCritical()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var ent = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        EntityUid machine = default;
        EntityUid human = default;
        EntityUid observer = default;

        await server.WaitPost(() =>
        {
            machine = ent.SpawnEntity("AutodocMachine", map.GridCoords);
            human = ent.SpawnEntity("MobHuman", map.GridCoords);
            observer = ent.SpawnEntity("AdminObserver", map.GridCoords);

            var receiver = ent.GetComponent<ApcPowerReceiverComponent>(machine);
            receiver.NeedsPower = false;
            receiver.Powered = true;

            // LMB with an empty hand must open the autodoc UI, not buckle the player into it.
            ent.System<SharedInteractionSystem>().InteractHand(human, machine);
            Assert.That(ent.GetComponent<BuckleComponent>(human).Buckled, Is.False, "LMB buckled the user instead of opening UI");
            Assert.That(server.System<UserInterfaceSystem>().IsUiOpen(machine, AutodocUiKey.Key, human),
                Is.True, "LMB did not open the autodoc UI");

            var buckle = ent.System<SharedBuckleSystem>();
            Assert.That(buckle.TryBuckle(human, human, machine, ent.GetComponent<BuckleComponent>(human)));

            // The autodoc must hold the patient upright, not lay them down like the parent bed.
            Assert.That(ent.System<StandingStateSystem>().IsDown(human), Is.False, "patient lies down in autodoc");
            Assert.That(ent.GetComponent<StrapComponent>(machine).Position, Is.EqualTo(StrapPosition.Stand));

            var actions = ent.GetComponent<Content.Shared.Actions.Components.ActionsComponent>(human);
            var actionIds = actions.Actions.Select(a => ent.GetComponent<MetaDataComponent>(a).EntityPrototype?.ID).ToList();
            Assert.That(actionIds, Does.Contain("AutodocOpenUIAction"), "patient did not get the open-autodoc action");
            Assert.That(actionIds, Does.Not.Contain("ActionSleep"), "inherited bed sleep action was not removed");

            var ui = server.System<UserInterfaceSystem>();
            ui.OpenUi(machine, AutodocUiKey.Key, human);
            ui.OpenUi(machine, AutodocUiKey.Key, observer);
        });

        await server.WaitRunTicks(2);

        await server.WaitPost(() =>
        {
            var surgery = ent.System<SurgerySystem>();
            var ui = server.System<UserInterfaceSystem>();
            var ops = surgery.GetOperationInfos(machine);
            var extract = ops.FirstOrDefault(o => o.Kind == "extract" && o.SlotId == "heart");
            Assert.That(extract, Is.Not.Null, "extract heart op missing");

            ui.RaiseUiMessage(machine, AutodocUiKey.Key,
                new AutodocStartMessage(extract!.Id) { Actor = observer });
        });

        await server.WaitRunTicks(800);

        EntityUid heart = default;

        await server.WaitPost(() =>
        {
            Assert.That(ent.System<SharedContainerSystem>().TryGetContainer(machine, "autodoc_input", out var storage));
            Assert.That(storage!.ContainedEntities.Count, Is.EqualTo(1), "extract did not store heart");
            heart = storage.ContainedEntities[0];

            Assert.That(ent.System<MobStateSystem>().IsCritical(human) || ent.System<MobStateSystem>().IsDead(human),
                Is.True, "removing the heart must make the patient critical");

            var surgery = ent.System<SurgerySystem>();
            var ui = server.System<UserInterfaceSystem>();
            var ops = surgery.GetOperationInfos(machine);
            var insert = ops.FirstOrDefault(o => o.Kind == "insert" && o.SlotId == "heart");
            Assert.That(insert, Is.Not.Null, "insert heart op missing");

            // Exact target compatibility is computed server-side (never guessed by organ name).
            var compatible = surgery.GetCompatibleOperationsForItem(human, heart);
            Assert.That(compatible, Does.Contain(insert!.Id));

            // The patient is Critical here (no heart) and still buckles themselves: the autodoc
            // UI must accept their message even though generic interaction validation would not.
            ui.RaiseUiMessage(machine, AutodocUiKey.Key,
                new AutodocStartMessage(insert.Id, ent.GetNetEntity(heart)) { Actor = human });
        });

        await server.WaitRunTicks(800);

        await server.WaitPost(() =>
        {
            Assert.That(ent.System<SharedContainerSystem>().TryGetContainer(machine, "autodoc_input", out var storage));
            Assert.That(storage!.ContainedEntities.Count, Is.EqualTo(0), "heart still in storage after self implant");

            var body = ent.GetComponent<BodyComponent>(human);
            var torso = ent.System<SharedBodySystem>().GetRootPartOrNull(human, body)!.Value.Entity;
            var heartContainer = SharedBodySystem.GetOrganContainerId("heart");
            Assert.That(ent.System<SharedContainerSystem>().TryGetContainer(torso, heartContainer, out var bodyHeartContainer));
            Assert.That(bodyHeartContainer!.ContainedEntities.Count, Is.EqualTo(1), "heart not implanted");
        });

        await pair.CleanReturnAsync();
    }
}
