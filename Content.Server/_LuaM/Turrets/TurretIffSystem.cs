using Content.Server.Construction;
using Content.Server.NPC.HTN;
using Content.Shared._LuaM.Turrets;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Access.Components;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA;
using Robust.Shared.Containers;

namespace Content.Server._LuaM.Turrets;

/// <summary>
///     OBSCUR adaptation of the Monolith-DS turret IFF system.
///     Dropped: Company IFF (no <c>CompanyPrototype</c> in this fork), ship-guest access
///     (<c>ShipGuestAccessComponent</c> absent) and the Monolith <c>ShipAccessReaderSystem</c>
///     (replaced by a minimal inventory/hands scan for ID cards and deeds below).
/// </summary>
public sealed partial class TurretIffSystem : SharedTurretIffSystem
{
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TurretIffComponent, SpawnedAfterInteractEvent>(OnSpawned);
        SubscribeLocalEvent<TurretIffComponent, GetConstructionToolUseDurationEvent>(OnGetToolUseDuration);
    }

    private void OnSpawned(Entity<TurretIffComponent> ent, ref SpawnedAfterInteractEvent args)
    {
        var cards = GetCards(args.User);
        ent.Comp.Ship = FindShip(Transform(ent).GridUid, args.User, cards);
        _faction.IgnoreEntity(ent.Owner, args.User);
    }

    private void OnGetToolUseDuration(Entity<TurretIffComponent> ent, ref GetConstructionToolUseDurationEvent args)
    {
        args.Duration *= GetDelayMultiplier(ent, args.User);
    }

    public override bool IsFriendly(Entity<TurretIffComponent> ent, EntityUid target)
    {
        if (_faction.IsIgnored(ent.Owner, target)
            || TryComp<GhostComponent>(target, out var ghost) && ghost.CanGhostInteract)
            return true;

        if (ent.Comp.Ship is not { } ship)
            return false;

        return IsCrew(ship, target, GetCards(target));
    }

    protected override void SetFiringEnabled(Entity<TurretIffComponent> ent, bool enabled)
    {
        if (TryComp<HTNComponent>(ent, out var htn))
            _htn.SetHTNEnabled((ent, htn), enabled);
    }

    /// <summary>
    ///     Minimal replacement for Monolith's ShipAccessReader: collects ID cards, deeds and
    ///     vouchers from the user's inventory slots, hands and any carried containers
    ///     (backpack/bag/belt/PDA), recursively.
    /// </summary>
    private HashSet<EntityUid> GetCards(EntityUid user)
    {
        var cards = new HashSet<EntityUid>();
        var visited = new HashSet<EntityUid>();

        var enumerator = _inventory.GetSlotEnumerator(user);
        while (enumerator.MoveNext(out var container))
        {
            if (container?.ContainedEntity is not { } item)
                continue;

            AddCardRecursive(cards, visited, item);
        }

        foreach (var handId in _hands.EnumerateHands(user))
        {
            if (_hands.TryGetHeldItem(user, handId, out var held) && held != null)
                AddCardRecursive(cards, visited, held.Value);
        }

        // Anything carried directly in a container of the user (e.g. worn storage itself is covered above).
        AddCardRecursive(cards, visited, user);

        return cards;
    }

    private void AddCardRecursive(HashSet<EntityUid> cards, HashSet<EntityUid> visited, EntityUid item)
    {
        if (!visited.Add(item))
        {
            AddCard(cards, item);
            return;
        }

        AddCard(cards, item);

        if (TryComp<ContainerManagerComponent>(item, out var containerMgr))
        {
            foreach (var container in containerMgr.Containers.Values)
            {
                foreach (var contained in container.ContainedEntities)
                    AddCardRecursive(cards, visited, contained);
            }
        }
    }

    private void AddCard(HashSet<EntityUid> cards, EntityUid item)
    {
        if (HasComp<IdCardComponent>(item) || HasComp<ShuttleDeedComponent>(item))
            cards.Add(item);

        if (TryComp<PdaComponent>(item, out var pda) && pda.ContainedId is { } containedId)
            cards.Add(containedId);
    }

    private EntityUid? FindShip(EntityUid? grid, EntityUid user, HashSet<EntityUid> cards)
    {
        if (grid != null && HasComp<ShuttleDeedComponent>(grid) && IsCrew(grid.Value, user, cards))
            return grid;

        foreach (var card in cards)
        {
            if (TryComp<ShuttleDeedComponent>(card, out var deed) && Exists(deed.ShuttleUid))
                return deed.ShuttleUid;
        }

        return null;
    }

    private bool IsCrew(EntityUid ship, EntityUid user, HashSet<EntityUid> cards)
    {
        foreach (var card in cards)
        {
            if (TryComp<ShuttleDeedComponent>(card, out var deed) && deed.ShuttleUid == ship)
                return true;
        }

        return false;
    }
}
