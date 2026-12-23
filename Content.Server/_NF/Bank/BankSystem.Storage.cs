/*
 * New Frontiers - This file is licensed under AGPLv3
 * Copyright (c) 2024 New Frontiers Contributors
 * See AGPLv3.txt for details.
 */
using System.IO;
using System.Linq;
using System.Text;
using Content.Server.Administration.Logs;
using Content.Shared._NF.Bank.BUI;
using Content.Shared._NF.Bank.Components;
using Content.Shared._NF.Bank.Events;
using Content.Shared._NF.CCVar;
using Content.Shared.Chemistry.Components;
using Content.Shared.Database;
using Content.Shared.Explosion.Components;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._NF.Bank;

/// <summary>
///     Bank storage cells (OBSCUR): persistent per-account item storage (keyed by the
///     account UserId, like the bank balance) that survives rounds and server restarts.
///     Items are serialized with <see cref="MapLoaderSystem.TrySaveEntity"/> (container
///     contents included, same approach as shuttle persistence) and stored in the
///     <c>bank_storage_item</c> table. Storing is transactional: the DB write must succeed
///     before the world entity is deleted. Taking loads the entity first, deletes the DB
///     row only after a successful spawn, and only then hands it to the player (or drops
///     it next to them when both hands are full).
/// </summary>
public sealed partial class BankSystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private SharedItemSystem _itemSystem = default!;

    private ItemSizePrototype? _hugeItemSize;

    private bool BankStorageEnabled => _cfg.GetCVar(NFCCVars.BankStorageEnabled);

    /// <summary>Number of storage cells per account (clamped to 0..64).</summary>
    public int BankStorageCellCount
    {
        get
        {
            var cells = _cfg.GetCVar(NFCCVars.BankStorageCells);
            return Math.Clamp(cells, 0, 64);
        }
    }

    private void InitializeStorage()
    {
        SubscribeLocalEvent<BankATMComponent, BankStoragePutMessage>(OnStoragePut);
        SubscribeLocalEvent<BankATMComponent, BankStorageTakeMessage>(OnStorageTake);

        try
        {
            _hugeItemSize = _itemSystem.GetSizePrototype((ProtoId<ItemSizePrototype>) "Huge");
        }
        catch (Exception e)
        {
            _log.Warning($"Could not resolve 'Huge' item size prototype for bank storage: {e.Message}");
            _hugeItemSize = null;
        }
    }

    #region UI handlers

    private async void OnStoragePut(EntityUid uid, BankATMComponent component, BankStoragePutMessage args)
    {
        var player = args.Actor;
        var uiKey = args.UiKey;

        try
        {
            if (player is not { Valid: true } || !BankStorageEnabled)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-disabled"));
                return;
            }

            if (!_playerManager.TryGetSessionByEntity(player, out var session))
            {
                ConsolePopup(player, Loc.GetString("bank-atm-menu-no-bank"));
                return;
            }

            var userId = session.UserId.UserId;
            var cellIndex = args.CellIndex;

            if (cellIndex < 0 || cellIndex >= BankStorageCellCount)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-invalid-cell"));
                return;
            }

            if (!_hands.TryGetActiveItem(player, out var heldItem) || heldItem is not { } item)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-no-held-item"));
                return;
            }

            if (!CanStoreItemInBankCell(item))
            {
                ConsolePopup(player, Loc.GetString("bank-storage-blocked"));
                return;
            }

            if (!TrySerializeItemForStorage(item, out var yaml))
            {
                ConsolePopup(player, Loc.GetString("bank-storage-blocked"));
                return;
            }

            var sizeBytes = Encoding.UTF8.GetByteCount(yaml);
            var maxBytes = Math.Max(0, _cfg.GetCVar(NFCCVars.BankStorageMaxSizeKb)) * 1024;
            if (maxBytes > 0 && sizeBytes > maxBytes)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-too-large"));
                return;
            }

            // The target cell must be free; never overwrite a stored item.
            var existing = await _db.GetBankStorageItemAsync(userId, cellIndex);
            if (existing != null)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-cell-occupied-error"));
                RefreshBankStorageStateAsync(uid, uiKey, player);
                return;
            }

            var record = new Database.BankStorageItemRecord(
                0,
                userId,
                cellIndex,
                yaml,
                Name(item),
                MetaData(item).EntityPrototype?.ID,
                DateTimeOffset.UtcNow,
                sizeBytes);

            try
            {
                await _db.UpsertBankStorageItemAsync(record);
            }
            catch (Exception e)
            {
                _log.Error($"Failed to store item in bank cell {cellIndex} for {userId}: {e}");
                ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
                return;
            }

            // DB write succeeded: the world entity can now be removed. Re-validate first,
            // in case the held item changed while the DB call was in flight.
            if (!Exists(item) || !_hands.TryGetActiveItem(player, out var nowHeld) || nowHeld.Value != item)
            {
                _log.Warning($"Bank storage put for {userId} cell {cellIndex}: held item changed during DB write; item left in the world and cell {cellIndex} kept.");
                RefreshBankStorageStateAsync(uid, uiKey, player);
                return;
            }

            var itemName = Name(item);
            QueueDel(item);
            _adminLogger.Add(LogType.BankStorage, LogImpact.Low,
                $"{ToPrettyString(player):actor} stored '{itemName}' in bank cell {cellIndex} at {ToPrettyString(uid):entity}");
            ConsolePopup(player, Loc.GetString("bank-storage-put-success", ("index", cellIndex + 1)));
            RefreshBankStorageStateAsync(uid, uiKey, player);
        }
        catch (Exception e)
        {
            _log.Error($"Bank storage put failed for {player}: {e}");
            ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
            RefreshBankStorageStateAsync(uid, uiKey, player);
        }
    }

    private async void OnStorageTake(EntityUid uid, BankATMComponent component, BankStorageTakeMessage args)
    {
        var player = args.Actor;
        var uiKey = args.UiKey;

        try
        {
            if (player is not { Valid: true } || !BankStorageEnabled)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-disabled"));
                return;
            }

            if (!_playerManager.TryGetSessionByEntity(player, out var session))
            {
                ConsolePopup(player, Loc.GetString("bank-atm-menu-no-bank"));
                return;
            }

            var userId = session.UserId.UserId;
            var cellIndex = args.CellIndex;

            if (cellIndex < 0 || cellIndex >= BankStorageCellCount)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-invalid-cell"));
                return;
            }

            var record = await _db.GetBankStorageItemAsync(userId, cellIndex);
            if (record == null)
            {
                ConsolePopup(player, Loc.GetString("bank-storage-cell-empty-error"));
                RefreshBankStorageStateAsync(uid, uiKey, player);
                return;
            }

            // Spawn first (into nullspace). Only after a successful spawn do we delete the
            // DB row; if that fails we despawn again so nothing is lost or duplicated.
            if (!TrySpawnStoredItem(record.ItemYaml, out var spawned))
            {
                _log.Error($"Failed to load bank cell {cellIndex} item for {userId} (prototype {record.PrototypeId ?? "?"}).");
                ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
                return;
            }

            var handedOut = _hands.TryPickupAnyHand(player, spawned, checkActionBlocker: false);
            if (!handedOut && !TryDropStoredItemOnGround(spawned, player))
            {
                _log.Error($"Could not hand out bank cell {cellIndex} item for {userId}; despawned it again.");
                QueueDel(spawned);
                ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
                return;
            }

            try
            {
                var deleted = await _db.DeleteBankStorageItemAsync(userId, cellIndex);
                if (!deleted)
                    throw new InvalidOperationException("Bank storage row vanished before deletion.");
            }
            catch (Exception e)
            {
                _log.Error($"Failed to delete bank cell {cellIndex} row for {userId} after spawn: {e}. Despawned the spawned copy.");
                QueueDel(spawned);
                ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
                RefreshBankStorageStateAsync(uid, uiKey, player);
                return;
            }

            _adminLogger.Add(LogType.BankStorage, LogImpact.Low,
                $"{ToPrettyString(player):actor} retrieved '{record.ItemName}' from bank cell {cellIndex} at {ToPrettyString(uid):entity}");
            ConsolePopup(player, Loc.GetString("bank-storage-take-success", ("index", cellIndex + 1)));
            RefreshBankStorageStateAsync(uid, uiKey, player);
        }
        catch (Exception e)
        {
            _log.Error($"Bank storage take failed for {player}: {e}");
            ConsolePopup(player, Loc.GetString("bank-storage-db-error"));
            RefreshBankStorageStateAsync(uid, uiKey, player);
        }
    }

    /// <summary>
    ///     Refreshes the ATM UI state including the full bank storage cell list.
    ///     Fire-and-forget: the synchronous ATM handlers keep working with legacy
    ///     (cell-less) states, the client keeps its last known cell list for those.
    /// </summary>
    private async void RefreshBankStorageStateAsync(EntityUid uid, Enum uiKey, EntityUid actor)
    {
        try
        {
            if (!Exists(uid) || actor is not { Valid: true })
                return;

            if (!TryComp<BankATMComponent>(uid, out var component))
                return;

            GetInsertedCashAmount(component, out var deposit);

            if (!TryComp<BankAccountComponent>(actor, out var bank))
            {
                _uiSystem.SetUiState(uid, uiKey, new BankATMMenuInterfaceState(0, false, deposit));
                return;
            }

            var state = new BankATMMenuInterfaceState(bank.Balance, true, deposit);

            if (BankStorageEnabled
                && _playerManager.TryGetSessionByEntity(actor, out var session))
            {
                var userId = session.UserId.UserId;
                var records = await _db.GetBankStorageItemsAsync(userId);
                var byCell = records.ToDictionary(r => r.CellIndex);

                for (var i = 0; i < BankStorageCellCount; i++)
                {
                    if (byCell.TryGetValue(i, out var record))
                        state.Cells.Add(new BankStorageCellInfo(i, true, record.ItemName));
                    else
                        state.Cells.Add(new BankStorageCellInfo(i, false, null));
                }
            }

            if (Exists(uid))
                _uiSystem.SetUiState(uid, uiKey, state);
        }
        catch (Exception e)
        {
            _log.Error($"Failed to refresh bank storage state for {actor} at {uid}: {e}");
        }
    }

    private bool TryDropStoredItemOnGround(EntityUid item, EntityUid player)
    {
        if (!TryComp<TransformComponent>(player, out var playerXform))
            return false;

        var parent = playerXform.ParentUid;
        if (!parent.IsValid())
            return false;

        _transform.SetParent(item, parent);
        _transform.SetWorldPosition(item, _transform.GetWorldPosition(player));
        return true;
    }

    #endregion

    #region Store validation

    /// <summary>
    ///     Whether the given item (including everything inside its containers) may be
    ///     stored in a bank cell. Blocks: items marked with
    ///     <see cref="BankStorageBlockedComponent"/>, prototype/reagent blacklist CVars,
    ///     living mobs (Actor/MobState), explosives, ammo containers (incl. loaded guns),
    ///     and Huge/Ginormous root items.
    /// </summary>
    public bool CanStoreItemInBankCell(EntityUid item)
    {
        if (!Exists(item))
            return false;

        if (HasComp<MapGridComponent>(item) || HasComp<Robust.Shared.Map.Components.MapComponent>(item))
            return false;

        var protoBlacklist = ParseCsvCVar(NFCCVars.BankStorageBlacklistPrototypes);
        var reagentBlacklist = ParseCsvCVar(NFCCVars.BankStorageBlacklistReagents);

        var visited = new HashSet<EntityUid>();
        var stack = new Stack<EntityUid>();
        stack.Push(item);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
                continue;

            if (IsBankStorageBlocked(current, protoBlacklist, reagentBlacklist, current == item))
                return false;

            if (TryComp<ContainerManagerComponent>(current, out var manager))
            {
                foreach (var container in _containerSystem.GetAllContainers(current, manager))
                {
                    foreach (var child in container.ContainedEntities)
                        stack.Push(child);
                }
            }
        }

        return true;
    }

    private bool IsBankStorageBlocked(EntityUid entity, HashSet<string> protoBlacklist, HashSet<string> reagentBlacklist, bool isRoot)
    {
        if (HasComp<BankStorageBlockedComponent>(entity))
            return true;

        var protoId = MetaData(entity).EntityPrototype?.ID;
        if (protoId != null && protoBlacklist.Contains(protoId))
            return true;

        // Living mobs and player-controlled entities must never round-trip through the DB.
        if (HasComp<ActorComponent>(entity) || HasComp<MobStateComponent>(entity))
            return true;

        if (HasComp<ExplosiveComponent>(entity))
            return true;

        // Ammo containers (magazines, ammo boxes), including ones carried inside a gun
        // or a backpack. An unloaded gun itself is fine.
        if (HasComp<BallisticAmmoProviderComponent>(entity) && !HasComp<GunComponent>(entity))
            return true;

        if (isRoot
            && _hugeItemSize != null
            && TryComp<ItemComponent>(entity, out var itemComp)
            && _itemSystem.GetSizePrototype(itemComp.Size) >= _hugeItemSize)
            return true;

        if (reagentBlacklist.Count > 0
            && TryComp<SolutionComponent>(entity, out var solutionComp))
        {
            foreach (var reagent in solutionComp.Solution.Contents)
            {
                if (reagentBlacklist.Contains(reagent.Reagent.Prototype))
                    return true;
            }
        }

        return false;
    }

    private HashSet<string> ParseCsvCVar(Robust.Shared.Configuration.CVarDef<string> cvar)
    {
        var raw = _cfg.GetCVar(cvar);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            result.Add(part);

        return result;
    }

    #endregion

    #region Serialization

    /// <summary>
    ///     Serializes a single item (with all container contents) to entity YAML,
    ///     suitable for <see cref="TrySpawnStoredItem"/>. External entity references
    ///     are dropped (Ignore) so a held item never drags its holder into the YAML.
    /// </summary>
    public bool TrySerializeItemForStorage(EntityUid item, out string yaml)
    {
        yaml = string.Empty;
        if (!Exists(item))
            return false;

        var saveOptions = new SerializationOptions
        {
            MissingEntityBehaviour = MissingEntityBehaviour.Ignore,
            ErrorOnOrphan = false,
            LogAutoInclude = null
        };

        try
        {
            using var writer = new StringWriter();
            if (!_mapLoader.TrySaveEntity(item, writer, saveOptions))
                return false;

            yaml = writer.ToString();
            return !string.IsNullOrWhiteSpace(yaml);
        }
        catch (Exception e)
        {
            _log.Error($"Failed to serialize item {ToPrettyString(item):entity} for bank storage: {e}");
            return false;
        }
    }

    /// <summary>
    ///     Loads a stored item from entity YAML into nullspace. The caller owns the
    ///     returned entity and must hand it out (or delete it on failure paths).
    /// </summary>
    public bool TrySpawnStoredItem(string yaml, out EntityUid uid)
    {
        uid = default;
        if (string.IsNullOrWhiteSpace(yaml))
            return false;

        try
        {
            using var reader = new StringReader(yaml);
            if (!_mapLoader.TryLoadEntity(reader, "bank-storage", out var entity) || entity == null)
                return false;

            uid = entity.Value.Owner;
            return true;
        }
        catch (Exception e)
        {
            _log.Error($"Failed to load bank storage item YAML: {e}");
            return false;
        }
    }

    #endregion
}
