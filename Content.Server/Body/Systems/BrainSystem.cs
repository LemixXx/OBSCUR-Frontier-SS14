using Content.Server.Body.Components;
using Content.Server.Ghost.Components;
using Content.Shared.Body.Events;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Pointing;

namespace Content.Server.Body.Systems;

public sealed partial class BrainSystem : EntitySystem
{
    [Dependency] private SharedMindSystem _mindSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BrainComponent, OrganAddedToBodyEvent>((uid, _, args) => HandleMind(args.Body, uid));
        SubscribeLocalEvent<BrainComponent, OrganRemovedFromBodyEvent>((uid, _, args) => HandleMind(uid, args.OldBody));
        SubscribeLocalEvent<BrainComponent, PointAttemptEvent>(OnPointAttempt);
    }

    private void HandleMind(EntityUid newEntity, EntityUid oldEntity)
    {
        if (TerminatingOrDeleted(newEntity) || TerminatingOrDeleted(oldEntity))
            return;

        EnsureComp<MindContainerComponent>(newEntity);
        EnsureComp<MindContainerComponent>(oldEntity);

        if (HasComp<BrainComponent>(newEntity))
        {
            // The mind is moving onto the loose brain item itself (extracted from a body).
            // The player must stay bound to the brain so it can be transplanted (new body, MMI,
            // borg) - ghost-on-move would throw them out of the brain on the first movement key,
            // because a brain item has no MobState for MustBeDead to check. Ghosting remains
            // available through the regular ghost UI for players who want it.
            RemComp<GhostOnMoveComponent>(newEntity);
        }
        else
        {
            var ghostOnMove = EnsureComp<GhostOnMoveComponent>(newEntity);
            ghostOnMove.MustBeDead = HasComp<MobStateComponent>(newEntity); // Don't ghost living players out of their bodies.
        }

        if (!_mindSystem.TryGetMind(oldEntity, out var mindId, out var mind))
            return;

        _mindSystem.TransferTo(mindId, newEntity, mind: mind);
    }

    private void OnPointAttempt(Entity<BrainComponent> ent, ref PointAttemptEvent args)
    {
        args.Cancel();
    }
}

