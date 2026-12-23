using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.Server._NF.Surgery;

/// <summary>
/// Vital-organ consequences for our own surgery system. Vanilla body organs are mostly
/// metabolizers with no life-support role: removing a heart (e.g. by extracting it with the
/// surgery UI or the autodoc) used to be completely consequence-free for every species -
/// the bloodstream kept running and the mob stayed happily Alive.
///
/// This system makes a missing heart critical through the existing mob-state/damage-threshold
/// mechanics for every body whose parts declare a "heart" organ slot (all body prototypes that
/// have a heart do; heartless species such as slimes/diona/skeletons have no such slot record
/// and are unaffected):
/// - losing the heart forces Critical (or Dead for mobs that cannot enter Critical);
/// - while heartless, UpdateMobStateEvent results of Alive are vetoed to Critical, and a
///   periodic sweep re-applies Critical, so healing/threshold updates cannot resurrect a
///   heartless body to Alive;
/// - implanting a heart again re-runs the normal threshold check, so the body returns to
///   whatever state its damage dictates (Alive when the damage is low enough).
/// Identification is by organ slot id ("heart"), which every heart-bearing body prototype uses,
/// and by the slot record staying present-but-empty after extraction - no prototype lists.
/// </summary>
public sealed partial class VitalOrganSystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private float _sweepTimer;

    private const float SweepInterval = 1f;
    private const string HeartSlotId = "heart";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<OrganComponent, OrganRemovedFromBodyEvent>(OnOrganRemoved);
        SubscribeLocalEvent<OrganComponent, OrganAddedToBodyEvent>(OnOrganAdded);
        // Run after MobThresholdSystem so our heartless veto is the final word on the state
        // (MobThreshold would otherwise overwrite the veto back to Alive from damage thresholds).
        SubscribeLocalEvent<MobStateComponent, UpdateMobStateEvent>(OnUpdateMobState, after: new[] { typeof(MobThresholdSystem) });
    }

    public override void Update(float frameTime)
    {
        _sweepTimer += frameTime;
        if (_sweepTimer < SweepInterval)
            return;
        _sweepTimer = 0f;

        var query = EntityQueryEnumerator<BodyComponent, MobStateComponent>();
        while (query.MoveNext(out var bodyUid, out var body, out var mobState))
        {
            if (mobState.CurrentState == MobState.Alive && IsHeartless(bodyUid, body))
                ForceCritical(bodyUid, mobState);
        }
    }

    private void OnOrganRemoved(Entity<OrganComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        var bodyUid = args.OldBody;
        if (Deleted(bodyUid) || !TryComp<BodyComponent>(bodyUid, out var body))
            return;

        if (!IsHeartless(bodyUid, body))
            return;

        if (TryComp<MobStateComponent>(bodyUid, out var mobState)
            && mobState.CurrentState is MobState.Alive or MobState.Critical)
        {
            ForceCritical(bodyUid, mobState);
        }

        // Only announce it when the removed organ actually was the heart, not on every later
        // organ removal while the body is already heartless.
        var protoId = TryComp<MetaDataComponent>(ent.Owner, out var meta) ? meta.EntityPrototype?.ID : null;
        if (protoId != null && protoId.Contains(HeartSlotId, StringComparison.OrdinalIgnoreCase))
            _popup.PopupEntity(Loc.GetString("surgery-popup-heart-removed"), bodyUid, bodyUid, PopupType.Medium);
    }

    private void OnOrganAdded(Entity<OrganComponent> ent, ref OrganAddedToBodyEvent args)
    {
        var bodyUid = args.Body;
        if (Deleted(bodyUid) || !TryComp<BodyComponent>(bodyUid, out var body))
            return;

        if (IsHeartless(bodyUid, body))
            return;

        // Only react to organ changes on the part that carries the heart slot.
        if (!TryComp<BodyPartComponent>(args.Part, out var part))
            return;

        var organs = part.Organs;
        if (!organs.ContainsKey(HeartSlotId))
            return;

        // A heart is present again: let the normal damage thresholds decide the state.
        if (HasComp<MobThresholdsComponent>(bodyUid))
        {
            _mobState.UpdateMobState(bodyUid);
        }
        else if (_mobState.IsCritical(bodyUid))
        {
            _mobState.ChangeMobState(bodyUid, MobState.Alive);
        }
    }

    private void OnUpdateMobState(Entity<MobStateComponent> ent, ref UpdateMobStateEvent args)
    {
        if (args.State != MobState.Alive)
            return;

        if (TryComp<BodyComponent>(ent.Owner, out var body) && IsHeartless(ent.Owner, body))
            args.State = MobState.Critical;
    }

    private void ForceCritical(EntityUid bodyUid, MobStateComponent mobState)
    {
        if (mobState.CurrentState == MobState.Critical)
            return;

        if (_mobState.HasState(bodyUid, MobState.Critical, mobState))
            _mobState.ChangeMobState(bodyUid, MobState.Critical, mobState);
        else if (_mobState.HasState(bodyUid, MobState.Dead, mobState))
            _mobState.ChangeMobState(bodyUid, MobState.Dead, mobState);
    }

    /// <summary>
    /// True when the body declares a heart organ slot on any of its parts (i.e. its body
    /// prototype has a heart) but that slot currently holds no organ.
    /// </summary>
    private bool IsHeartless(EntityUid bodyUid, BodyComponent body)
    {
        foreach (var (partUid, part) in _body.GetBodyChildren(bodyUid, body))
        {
            var organs = part.Organs;
            if (!organs.ContainsKey(HeartSlotId))
                continue;

            var containerId = SharedBodySystem.GetOrganContainerId(HeartSlotId);
            if (!_containers.TryGetContainer(partUid, containerId, out var container))
                return true;

            var hasHeart = false;
            foreach (var contained in container.ContainedEntities)
            {
                if (HasComp<OrganComponent>(contained))
                {
                    hasHeart = true;
                    break;
                }
            }

            if (!hasHeart)
                return true;
        }

        return false;
    }
}
