using System.Linq;
using Content.Server.Access.Systems;
using Content.Server.Administration.Logs;
using Content.Server.Shuttles.Components;
using Content.Server._Mono.ShipRepair;
using Content.Server._NF.Station.Components;
using Content.Shared._LuaM.Shipyard;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared._NF.Bank.Components;
using Content.Shared._NF.Shipyard;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._NF.Shipyard.Events;
using Content.Shared._NF.Shipyard.Prototypes;
using Content.Shared.Access.Components;
using Content.Shared.Database;
using Content.Shared.Mobs.Components;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._NF.Shipyard.Systems;

/// <summary>
/// Tactical shipyard menu (HUD) server logic: catalog snapshot with tier limits,
/// owned-shuttle action availability, and the rename / detach / blueprint /
/// instant-repair console actions. All actions re-validate console access,
/// card ownership and deed/shuttle liveness server-side; parked shuttles are
/// refused for every action here (their file/index lives in the parking system).
/// </summary>
public sealed partial class ShipyardSystem
{
    [Dependency] private VesselTierSystem _vesselTier = default!;
    [Dependency] private ShipRepairSystem _shipRepair = default!;

    // Flat blueprint re-save fee (credits), charged via the actor's bank account.
    private const int HudBlueprintSaveCost = 500;
    // Instant repair pricing: per restorable missing tile / entity, with a floor
    // and a cap at the vessel's purchase price.
    private const int HudRepairTileCost = 15;
    private const int HudRepairEntityCost = 75;
    private const int HudRepairMinCost = 50;

    private static readonly TimeSpan HudCacheTtl = TimeSpan.FromSeconds(5);

    // Shared faction/tier pool usage, recomputed at most once per TTL.
    private readonly Dictionary<(string Faction, string TierKey), int> _tierUsage = new();
    private TimeSpan _tierUsageComputedAt;

    // Instant-repair quotes per shuttle grid, recomputed at most once per TTL.
    private readonly Dictionary<EntityUid, (TimeSpan At, int Cost, int Tiles, int Entities, bool HasSnapshot)> _repairCostCache = new();

    #region Catalog

    private static (string Faction, string TierKey) TierPoolKey(VesselTier tier)
        => (tier.Faction, tier.Name ?? tier.Tier.ToString());

    private void RefreshTierUsageCache()
    {
        var now = _timing.CurTime;
        if (now - _tierUsageComputedAt < HudCacheTtl)
            return;

        _tierUsageComputedAt = now;
        _tierUsage.Clear();

        var shuttleUids = new HashSet<EntityUid>();
        var deedEnumerator = EntityQueryEnumerator<ShuttleDeedComponent>();
        while (deedEnumerator.MoveNext(out _, out var deed))
        {
            if (deed.ShuttleUid is { } shuttleUid && Exists(shuttleUid) && !Deleted(shuttleUid))
                shuttleUids.Add(shuttleUid);
        }

        foreach (var shuttleUid in shuttleUids)
        {
            var vesselId = ResolveVesselId(shuttleUid);
            if (vesselId == null)
                continue;

            if (_vesselTier.TryGetTierLimit(vesselId.Value, out var tier))
            {
                var key = TierPoolKey(tier);
                _tierUsage[key] = _tierUsage.GetValueOrDefault(key) + 1;
            }
        }
    }

    private ProtoId<VesselPrototype>? ResolveVesselId(EntityUid shuttleUid)
    {
        if (_station.GetOwningStation(shuttleUid) is { Valid: true } station
            && TryComp<ExtraShuttleInformationComponent>(station, out var stationInfo)
            && stationInfo.Vessel is { } stationVessel)
            return stationVessel;

        if (TryComp<ExtraShuttleInformationComponent>(shuttleUid, out var gridInfo)
            && gridInfo.Vessel is { } gridVessel)
            return gridVessel;

        if (_shuttleRecordsSystem.TryGetRecord(GetNetEntity(shuttleUid), out var record)
            && !string.IsNullOrEmpty(record.VesselPrototypeId))
            return new ProtoId<VesselPrototype>(record.VesselPrototypeId);

        return null;
    }

    private List<ShipyardCatalogEntryState> BuildHudCatalog(
        EntityUid? targetId,
        (List<string> available, List<string> unavailable) prototypes)
    {
        var catalog = new List<ShipyardCatalogEntryState>();
        var unavailableSet = new HashSet<string>(prototypes.unavailable);
        var alreadyDeeded = targetId is { Valid: true } && HasComp<ShuttleDeedComponent>(targetId.Value);

        RefreshTierUsageCache();

        foreach (var vesselId in prototypes.available)
            catalog.Add(BuildCatalogEntry(vesselId, false));
        foreach (var vesselId in prototypes.unavailable)
            catalog.Add(BuildCatalogEntry(vesselId, true));

        return catalog;

        ShipyardCatalogEntryState BuildCatalogEntry(string id, bool listedUnavailable)
        {
            var entry = new ShipyardCatalogEntryState { VesselId = id };

            if (!_prototypeManager.TryIndex<VesselPrototype>(id, out var vessel))
            {
                entry.Available = false;
                entry.UnavailableReason = "shipyard-hud-reason-vessel-access";
                return entry;
            }

            entry.Price = vessel.Price;

            var tierLimited = false;
            if (_vesselTier.TryGetTierLimit(id, out var tier))
            {
                var used = _tierUsage.GetValueOrDefault(TierPoolKey(tier));
                entry.LimitTotal = tier.Limit;
                entry.LimitLeft = Math.Max(0, tier.Limit - used);
                tierLimited = entry.LimitLeft <= 0;
            }

            // Mirror OnPurchaseMessage: deeded card, non-positive price, vessel
            // access and shared tier limit all refuse the purchase.
            if (alreadyDeeded)
            {
                entry.Available = false;
                entry.UnavailableReason = "shipyard-hud-reason-already-deeded";
            }
            else if (vessel.Price <= 0)
            {
                entry.Available = false;
                entry.UnavailableReason = "shipyard-hud-reason-not-for-sale";
            }
            else if (listedUnavailable || unavailableSet.Contains(id))
            {
                entry.Available = false;
                entry.UnavailableReason = "shipyard-hud-reason-vessel-access";
            }
            else if (tierLimited)
            {
                entry.Available = false;
                entry.UnavailableReason = "shipyard-hud-reason-tier-limited";
            }
            else
            {
                entry.Available = true;
            }

            return entry;
        }
    }

    #endregion

    #region Owned shuttle state

    private (int Cost, int Tiles, int Entities, bool HasSnapshot) GetInstantRepairQuote(EntityUid shuttleUid)
    {
        var now = _timing.CurTime;
        if (_repairCostCache.TryGetValue(shuttleUid, out var cached) && now - cached.At < HudCacheTtl)
            return (cached.Cost, cached.Tiles, cached.Entities, cached.HasSnapshot);

        int cost = 0, tiles = 0, entities = 0;
        var hasSnapshot = _shipRepair.TryCountRepairDamage(shuttleUid, out tiles, out entities);

        if (hasSnapshot && tiles + entities > 0)
        {
            cost = Math.Max(tiles * HudRepairTileCost + entities * HudRepairEntityCost, HudRepairMinCost);

            if (ResolveVesselId(shuttleUid) is { } vesselId
                && _prototypeManager.TryIndex(vesselId, out var vessel)
                && vessel.Price > 0)
                cost = Math.Min(cost, vessel.Price);
        }

        _repairCostCache[shuttleUid] = (now, cost, tiles, entities, hasSnapshot);
        return (cost, tiles, entities, hasSnapshot);
    }

    private bool CardOwnerMatchesHud(EntityUid cardUid, EntityUid player, string? expectedOwner)
    {
        if (string.IsNullOrWhiteSpace(expectedOwner))
            return false;

        var expected = expectedOwner.Trim();

        if (TryComp<IdCardComponent>(cardUid, out var idCard))
        {
            var cardName = idCard.FullName?.Trim();
            if (!string.IsNullOrEmpty(cardName)
                && string.Equals(cardName, expected, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return string.Equals(Name(player).Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsShuttleDockedToConsoleStation(EntityUid consoleUid, EntityUid shuttleUid)
    {
        if (_station.GetOwningStation(consoleUid) is not { Valid: true } stationUid
            || !TryComp<StationDataComponent>(stationUid, out var stationData))
            return false;

        var stationDocks = new HashSet<EntityUid>();
        foreach (var gridUid in stationData.Grids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
                stationDocks.Add(dock.Owner);
        }

        foreach (var shuttleDock in _docking.GetDocks(shuttleUid))
        {
            if (shuttleDock.Comp.DockedWith is { } stationDock && stationDocks.Contains(stationDock))
                return true;
        }

        return false;
    }

    private bool ShuttleHasOwnStation(EntityUid shuttleUid, out EntityUid stationUid)
    {
        stationUid = default;

        if (_station.GetOwningStation(shuttleUid) is not { Valid: true } station
            || !TryComp<StationDataComponent>(station, out var stationData))
            return false;

        var stationGrids = stationData.Grids;
        if (stationGrids.Count != 1 || !stationGrids.Contains(shuttleUid))
            return false;

        stationUid = station;
        return true;
    }

    private ShipyardOwnedShuttleState BuildOwnedShuttleState(
        EntityUid uid,
        ShipyardConsoleUiKey uiKey,
        EntityUid? targetId,
        EntityUid? actor,
        int balance)
    {
        var state = new ShipyardOwnedShuttleState();

        void DenyAll(string reason)
        {
            state.RenameReason = reason;
            state.DetachReason = reason;
            state.BlueprintReason = reason;
            state.RepairReason = reason;
        }

        if (targetId is not { Valid: true } || !HasComp<IdCardComponent>(targetId.Value))
        {
            DenyAll("shipyard-hud-reason-no-card");
            return state;
        }

        if (!TryComp<ShuttleDeedComponent>(targetId.Value, out var deed))
        {
            DenyAll("shipyard-hud-reason-no-deed");
            return state;
        }

        state.HasDeed = true;
        state.Name = GetFullName(deed);
        state.IsParked = !string.IsNullOrEmpty(deed.ParkedShuttleId);
        state.BlueprintSaveCost = HudBlueprintSaveCost;

        var shuttleUid = deed.ShuttleUid;
        var shuttleAlive = !state.IsParked
            && shuttleUid is { } aliveUid
            && Exists(aliveUid)
            && !Deleted(aliveUid);

        if (shuttleAlive)
            state.ClassId = ResolveVesselId(shuttleUid!.Value)?.Id ?? string.Empty;

        var accessAllowed = actor is { Valid: true } actorUid
            && !(TryComp<AccessReaderComponent>(uid, out var accessReader)
                 && !_access.IsAllowed(actorUid, uid, accessReader));
        var ownerMatches = actor is { Valid: true } ownerActor
            && CardOwnerMatchesHud(targetId.Value, ownerActor, deed.ShuttleOwner);

        string CommonBlocker()
        {
            if (state.IsParked)
                return "shipyard-hud-reason-parked";
            if (!shuttleAlive)
                return "shipyard-hud-reason-no-shuttle";
            if (!accessAllowed)
                return "shipyard-hud-reason-access";
            if (!ownerMatches)
                return "shipyard-hud-reason-not-owner";
            return string.Empty;
        }

        var common = CommonBlocker();

        // Rename (mirrors the handler: own station required so the main station
        // is never renamed through TryRenameShuttle).
        state.RenameReason = common;
        if (state.RenameReason.Length == 0 && shuttleAlive && !ShuttleHasOwnStation(shuttleUid!.Value, out _))
            state.RenameReason = "shipyard-hud-reason-no-station";
        state.CanRename = state.RenameReason.Length == 0;

        // Detach.
        state.DetachReason = common;
        state.CanDetach = common.Length == 0;

        // Blueprint re-save.
        state.BlueprintReason = common;
        if (state.BlueprintReason.Length == 0 && shuttleAlive && !HasComp<MapGridComponent>(shuttleUid!.Value))
            state.BlueprintReason = "shipyard-hud-reason-no-shuttle";
        if (state.BlueprintReason.Length == 0 && balance < HudBlueprintSaveCost)
            state.BlueprintReason = "shipyard-hud-reason-insufficient-funds";
        state.CanResaveBlueprint = state.BlueprintReason.Length == 0;

        // Instant repair.
        var quote = shuttleAlive
            ? GetInstantRepairQuote(shuttleUid!.Value)
            : (Cost: 0, Tiles: 0, Entities: 0, HasSnapshot: false);
        state.InstantRepairCost = quote.HasSnapshot ? quote.Cost : 0;

        state.RepairReason = common;
        if (state.RepairReason.Length == 0 && !quote.HasSnapshot)
            state.RepairReason = "shipyard-hud-reason-no-blueprint";
        else if (state.RepairReason.Length == 0 && quote.Tiles + quote.Entities == 0)
            state.RepairReason = "shipyard-hud-reason-no-damage";
        else if (state.RepairReason.Length == 0 && balance < quote.Cost)
            state.RepairReason = "shipyard-hud-reason-insufficient-funds";
        state.CanInstantRepair = state.RepairReason.Length == 0;

        // Sell mirrors OnSellMessage preconditions (docked, no organics, no
        // sale blockers, console access). Bearer-card sale keeps the existing
        // behaviour of not requiring the card owner to be the actor.
        if (shuttleAlive && accessAllowed)
        {
            var sellShuttleUid = shuttleUid!.Value;
            var noBlockers = FindDisableShipyardSaleObjects(
                sellShuttleUid,
                uiKey,
                GetEntityQuery<ShipyardSellConditionComponent>(),
                GetEntityQuery<TransformComponent>()) == null;
            var noOrganics = FoundOrganics(
                sellShuttleUid,
                GetEntityQuery<MobStateComponent>(),
                GetEntityQuery<TransformComponent>()) == null;

            state.CanSell = HasComp<ShuttleComponent>(sellShuttleUid)
                && IsShuttleDockedToConsoleStation(uid, sellShuttleUid)
                && noBlockers
                && noOrganics;
        }

        return state;
    }

    #endregion

    #region Console actions

    private bool TryValidateHudAction(
        EntityUid uid,
        ShipyardConsoleComponent component,
        EntityUid actor,
        out EntityUid targetId,
        out ShuttleDeedComponent deed,
        out EntityUid shuttleUid)
    {
        targetId = default;
        deed = null!;
        shuttleUid = default;

        if (TryComp<AccessReaderComponent>(uid, out var accessReader)
            && !_access.IsAllowed(actor, uid, accessReader))
        {
            ConsolePopup(actor, Loc.GetString("comms-console-permission-denied"));
            PlayDenySound(actor, uid, component);
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(actor):actor} was denied shipyard console access at {ToPrettyString(uid):entity}");
            return false;
        }

        var contained = component.TargetIdSlot.ContainerSlot?.ContainedEntity;
        if (contained is not { Valid: true } || !HasComp<IdCardComponent>(contained.Value))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-console-no-idcard"));
            PlayDenySound(actor, uid, component);
            return false;
        }

        if (!TryComp<ShuttleDeedComponent>(contained.Value, out var deedComp))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-console-no-deed"));
            PlayDenySound(actor, uid, component);
            return false;
        }

        if (!CardOwnerMatchesHud(contained.Value, actor, deedComp.ShuttleOwner))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-not-owner"));
            PlayDenySound(actor, uid, component);
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(actor):actor} tried to use a shipyard deed that is not theirs via {ToPrettyString(uid):entity}");
            return false;
        }

        if (!string.IsNullOrEmpty(deedComp.ParkedShuttleId))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-parked"));
            PlayDenySound(actor, uid, component);
            return false;
        }

        if (deedComp.ShuttleUid is not { } aliveUid || !Exists(aliveUid) || Deleted(aliveUid))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-no-shuttle"));
            PlayDenySound(actor, uid, component);
            return false;
        }

        targetId = contained.Value;
        deed = deedComp;
        shuttleUid = aliveUid;
        return true;
    }

    private void OnRenameMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleRenameMessage args)
    {
        if (args.Actor is not { Valid: true } actor)
            return;

        var uiKey = (ShipyardConsoleUiKey)args.UiKey;

        if (!TryValidateHudAction(uid, component, actor, out var targetId, out var deed, out var shuttleUid))
        {
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (!ShuttleHasOwnStation(shuttleUid, out _))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-no-station"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var sanitized = SanitizeShipName(args.Name);
        if (sanitized.Length is < 1 or > ShuttleDeedComponent.MaxNameLength)
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-invalid-name"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var oldName = deed.ShuttleName;
        var oldSuffix = deed.ShuttleNameSuffix;

        TryParseShuttleName(deed, sanitized);
        var renamed = TryRenameShuttle(targetId, deed, deed.ShuttleName, deed.ShuttleNameSuffix);

        if (!renamed)
        {
            deed.ShuttleName = oldName;
            deed.ShuttleNameSuffix = oldSuffix;
            Dirty(targetId, deed);
            ConsolePopup(actor, Loc.GetString("shipyard-hud-rename-failed"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        // Keep the grid's own deed copy in sync (TryRenameShuttle handles the
        // station, grid entity name and shuttle record).
        if (TryComp<ShuttleDeedComponent>(shuttleUid, out var gridDeed))
        {
            gridDeed.ShuttleName = deed.ShuttleName;
            gridDeed.ShuttleNameSuffix = deed.ShuttleNameSuffix;
            Dirty(shuttleUid, gridDeed);
        }

        var fullName = GetFullName(deed);
        ConsolePopup(actor, Loc.GetString("shipyard-hud-renamed", ("name", fullName)));
        PlayConfirmSound(actor, uid, component);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(actor):actor} renamed shuttle {ToPrettyString(shuttleUid):entity} to \"{fullName}\" via {ToPrettyString(uid):entity}");

        RefreshUiForActor(uid, component, actor, uiKey);
    }

    private static string SanitizeShipName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var cleaned = new string(raw.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        return string.Join(' ', cleaned.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private void OnDetachDeedMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleDetachDeedMessage args)
    {
        if (args.Actor is not { Valid: true } actor)
            return;

        var uiKey = (ShipyardConsoleUiKey)args.UiKey;

        if (!TryValidateHudAction(uid, component, actor, out var targetId, out var deed, out var shuttleUid))
        {
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var fullName = GetFullName(deed);
        var shuttleNetEntity = GetNetEntity(shuttleUid);

        // Unregister only: card deed and grid deed go away, the shuttle (and its
        // station) stay in the world unowned. The record is marked sold so it is
        // no longer treated as an active/eligible registration.
        RemComp<ShuttleDeedComponent>(targetId);

        if (HasComp<ShuttleDeedComponent>(shuttleUid))
            RemComp<ShuttleDeedComponent>(shuttleUid);

        _shuttleRecordsSystem.TrySetSaleTime(shuttleNetEntity);

        ConsolePopup(actor, Loc.GetString("shipyard-hud-detached", ("name", fullName)));
        PlayConfirmSound(actor, uid, component);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(actor):actor} detached the deed from shuttle {fullName} ({ToPrettyString(shuttleUid):entity}) via {ToPrettyString(uid):entity}");

        RefreshUiForActor(uid, component, actor, uiKey);
    }

    private void OnResaveBlueprintMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleResaveBlueprintMessage args)
    {
        if (args.Actor is not { Valid: true } actor)
            return;

        var uiKey = (ShipyardConsoleUiKey)args.UiKey;

        if (!TryValidateHudAction(uid, component, actor, out _, out var deed, out var shuttleUid))
        {
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (!HasComp<MapGridComponent>(shuttleUid))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-blueprint-failed"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (!TryComp<BankAccountComponent>(actor, out _))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-console-no-bank"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (!_bank.TryBankWithdraw(actor, HudBlueprintSaveCost))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-insufficient-funds", ("cost", HudBlueprintSaveCost)));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var saved = false;
        try
        {
            _shipRepair.GenerateRepairData(shuttleUid);
            saved = TryComp<ShipRepairDataComponent>(shuttleUid, out var data) && data.Chunks.Count > 0;
        }
        catch (Exception e)
        {
            _sawmill.Error($"Resaving repair blueprint for {ToPrettyString(shuttleUid):entity} failed: {e}");
        }

        if (!saved)
        {
            _bank.TryBankDeposit(actor, HudBlueprintSaveCost);
            ConsolePopup(actor, Loc.GetString("shipyard-hud-blueprint-failed"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        _repairCostCache.Remove(shuttleUid);
        var fullName = GetFullName(deed);
        ConsolePopup(actor, Loc.GetString("shipyard-hud-blueprint-saved", ("name", fullName), ("cost", HudBlueprintSaveCost)));
        PlayConfirmSound(actor, uid, component);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(actor):actor} re-saved the repair blueprint for shuttle {fullName} ({ToPrettyString(shuttleUid):entity}) for {HudBlueprintSaveCost} credits via {ToPrettyString(uid):entity}");

        RefreshUiForActor(uid, component, actor, uiKey);
    }

    private void OnInstantRepairMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleInstantRepairMessage args)
    {
        if (args.Actor is not { Valid: true } actor)
            return;

        var uiKey = (ShipyardConsoleUiKey)args.UiKey;

        if (!TryValidateHudAction(uid, component, actor, out _, out var deed, out var shuttleUid))
        {
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (!TryComp<ShipRepairDataComponent>(shuttleUid, out var data) || data.Chunks.Count == 0)
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-no-blueprint"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var quote = GetInstantRepairQuote(shuttleUid);
        if (!quote.HasSnapshot)
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-no-blueprint"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (quote.Tiles + quote.Entities == 0)
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-no-damage"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var cost = quote.Cost;

        if (!TryComp<BankAccountComponent>(actor, out _))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-console-no-bank"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        if (cost > 0 && !_bank.TryBankWithdraw(actor, cost))
        {
            ConsolePopup(actor, Loc.GetString("shipyard-hud-insufficient-funds", ("cost", cost)));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        var repaired = false;
        var restoredTiles = 0;
        var restoredEntities = 0;
        try
        {
            repaired = _shipRepair.TryInstantRepairGrid(shuttleUid, out restoredTiles, out restoredEntities)
                && restoredTiles + restoredEntities > 0;
        }
        catch (Exception e)
        {
            _sawmill.Error($"Instant repair of {ToPrettyString(shuttleUid):entity} failed: {e}");
        }

        if (!repaired)
        {
            if (cost > 0)
                _bank.TryBankDeposit(actor, cost);

            ConsolePopup(actor, Loc.GetString("shipyard-hud-repair-failed"));
            PlayDenySound(actor, uid, component);
            RefreshUiForActor(uid, component, actor, uiKey);
            return;
        }

        _repairCostCache.Remove(shuttleUid);
        var fullName = GetFullName(deed);
        ConsolePopup(actor, Loc.GetString("shipyard-hud-repair-done",
            ("name", fullName), ("cost", cost), ("tiles", restoredTiles), ("entities", restoredEntities)));
        PlayConfirmSound(actor, uid, component);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(actor):actor} instant-repaired shuttle {fullName} ({ToPrettyString(shuttleUid):entity}) for {cost} credits (tiles {restoredTiles}, entities {restoredEntities}) via {ToPrettyString(uid):entity}");

        RefreshUiForActor(uid, component, actor, uiKey);
    }

    #endregion
}
