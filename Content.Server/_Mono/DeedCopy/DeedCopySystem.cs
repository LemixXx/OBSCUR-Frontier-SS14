using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared._NF.Shipyard;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Interaction;
using Content.Server.Popups;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._Mono.DeedCopy;

/// <summary>
/// System for copying deeds between ID cards through interaction.
/// Copies are tracked copies, not permanent duplicates: the copy stores the
/// original deed holder in <see cref="ShuttleDeedComponent.DeedCopySource"/>
/// (the root source, even for copies of copies) and is revoked automatically
/// when the original deed component is removed from its holder.
/// </summary>
public sealed partial class DeedCopySystem : EntitySystem
{
    [Dependency] private SharedIdCardSystem _idCardSystem = default!;
    [Dependency] private SharedShipyardSystem _shipyard = default!;
    [Dependency] private PopupSystem _popupSystem = default!;
    [Dependency] private ISerializationManager _serializationManager = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<IdCardComponent, AfterInteractUsingEvent>(OnAfterInteractUsing);
        SubscribeLocalEvent<ShuttleDeedComponent, ComponentRemove>(OnDeedRemoved);
    }

    /// <summary>
    /// Handle interaction when using one ID card on another to copy deed.
    /// </summary>
    private void OnAfterInteractUsing(EntityUid uid, IdCardComponent component, AfterInteractUsingEvent args)
    {
        // Only proceed if the used item has a deed
        if (!TryComp<ShuttleDeedComponent>(args.Used, out var sourceDeed) || !args.CanReach)
            return;

        // Check if target is an ID card
        if (!HasComp<IdCardComponent>(uid))
            return;

        // Check if target already has a deed
        if (HasComp<ShuttleDeedComponent>(uid))
        {
            _popupSystem.PopupEntity(
                Loc.GetString("deed-copy-target-has-deed"),
                uid,
                args.User
            );
            return;
        }

        // A tracked copy whose original is already gone must not spawn a fresh permanent deed.
        var rootSource = sourceDeed.DeedCopySource ?? args.Used;
        if (sourceDeed.DeedCopySource != null
            && (!Exists(rootSource) || !HasComp<ShuttleDeedComponent>(rootSource)))
        {
            _popupSystem.PopupEntity(
                Loc.GetString("deed-copy-source-gone"),
                uid,
                args.User
            );
            return;
        }

        // Perform the deed copy from the used item to the target
        CopyDeedToTarget(args.Used, sourceDeed, rootSource, uid, args.User);
    }

    /// <summary>
    /// Copy deed properties from source to target ID card as a tracked copy of the root source.
    /// </summary>
    private void CopyDeedToTarget(EntityUid sourceEntity, ShuttleDeedComponent sourceDeed, EntityUid rootSource, EntityUid targetId, EntityUid user)
    {
        // Remove any existing deed component first
        RemComp<ShuttleDeedComponent>(targetId);

        // Create a deep copy of the source deed component using serialization
        var copiedDeed = _serializationManager.CreateCopy(sourceDeed, notNullableOverride: true);

        // Track the copy against the original holder so it can be revoked with the original.
        _shipyard.MarkDeedAsCopyOf(copiedDeed, rootSource);

        // Add the copied component to the target entity
        AddComp(targetId, copiedDeed, overwrite: true);

        // Success message
        _popupSystem.PopupEntity(
            Loc.GetString("deed-copy-success", ("ship", sourceDeed.ShuttleName ?? "Unknown")),
            targetId,
            user
        );
    }

    /// <summary>
    /// When an original deed is removed (revoked, transferred away or its holder deleted),
    /// revoke every tracked copy derived from it instead of leaving permanent duplicates.
    /// </summary>
    private void OnDeedRemoved(Entity<ShuttleDeedComponent> ent, ref ComponentRemove args)
    {
        var toRevoke = new List<EntityUid>();
        var query = EntityQueryEnumerator<ShuttleDeedComponent>();
        while (query.MoveNext(out var uid, out var deed))
        {
            if (uid == ent.Owner)
                continue;

            if (deed.DeedCopySource == ent.Owner)
                toRevoke.Add(uid);
        }

        foreach (var uid in toRevoke)
            RemComp<ShuttleDeedComponent>(uid);
    }
}
