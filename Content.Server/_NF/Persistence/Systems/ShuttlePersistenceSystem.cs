using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.Server._NF.Persistence.Components;
using Content.Server._NF.RoundNotifications.Events;
using Content.Server._NF.SectorServices;
using Content.Server._NF.Station.Components;
using Content.Server.Database;
using Content.Server.Maps;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Robust.Shared.GameObjects;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Persistence;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.GameTicking;
using Content.Shared.Station.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._NF.Persistence.Systems;

/// <summary>
///     Persists player-owned shuttles (grids with <see cref="ShuttleComponent"/> and a
///     <see cref="ShuttleDeedComponent"/>) to the server database between rounds.
///     The grid is serialized with <see cref="MapLoaderSystem.TrySaveGrid(EntityUid, TextWriter, SerializationOptions)"/>
///     using IncludeNullspace (same as shuttle parking), so entities and container contents
///     (crates, lockers, backpacks...) are preserved. Saving strips the deed, docks and station
///     membership momentarily and restores them immediately afterwards (mirrors parking rollback),
///     so autosaves do not disturb the live shuttle. Restoring loads the YAML back onto the main
///     station's map at the saved relative offset (or nearby if none was saved), re-applies the
///     deed and re-creates the shuttle's own station when a vessel prototype is known.
/// </summary>
public sealed class ShuttlePersistenceSystem : SharedShuttlePersistenceSystem
{
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private ShuttleSystem _shuttle = default!;
    [Dependency] private DockingSystem _docking = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private ISawmill _sawmill = default!;
    private bool _enabled = true;
    private float _intervalSeconds = 300f;
    private float _autosaveTimer;
    private bool _restoredThisRound;
    private readonly HashSet<string> _restoredKeys = new();

    public override void Initialize()
    {
        base.Initialize();
        _sawmill = Logger.GetSawmill("shuttle-persistence");

        Subs.CVar(_cfg, NFCCVars.PersistenceShuttlesEnabled, v => _enabled = v, true);
        Subs.CVar(_cfg, NFCCVars.PersistenceShuttlesIntervalSeconds, v => _intervalSeconds = Math.Max(0f, v), true);

        SubscribeLocalEvent<RoundStartedEvent>(OnRoundStarted);
        SubscribeLocalEvent<RoundEndMessageEvent>(OnRoundEndMessage);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    public override void Shutdown()
    {
        // Best effort: autosaves mirror this state every interval, so a racing shutdown
        // save is a bonus, not the only copy.
        try
        {
            if (_enabled)
                _ = SaveAllPersistedShuttlesAsync();
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to save persisted shuttles on shutdown: {e}");
        }

        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_enabled || _intervalSeconds <= 0f)
            return;

        _autosaveTimer += frameTime;
        if (_autosaveTimer < _intervalSeconds)
            return;

        _autosaveTimer = 0f;
        _ = SaveAllPersistedShuttlesSafeAsync();
    }

    private async Task SaveAllPersistedShuttlesSafeAsync()
    {
        try
        {
            await SaveAllPersistedShuttlesAsync();
        }
        catch (Exception e)
        {
            _sawmill.Error($"Autosave of persisted shuttles failed: {e}");
        }
    }

    #region Round hooks

    private async void OnRoundStarted(RoundStartedEvent ev)
    {
        if (!_enabled || _restoredThisRound)
            return;

        _restoredThisRound = true;

        try
        {
            var restored = await RestorePersistedShuttlesAsync();
            if (restored > 0)
                _sawmill.Info($"Restored {restored} persisted shuttle(s) for round {ev.RoundId}.");
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to restore persisted shuttles at round start: {e}");
        }
    }

    private async void OnRoundEndMessage(RoundEndMessageEvent ev)
    {
        if (!_enabled)
            return;

        try
        {
            var saved = await SaveAllPersistedShuttlesAsync();
            _sawmill.Info($"Persisted {saved} shuttle(s) at round end.");
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to persist shuttles at round end: {e}");
        }
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _restoredThisRound = false;
        _restoredKeys.Clear();
        _autosaveTimer = 0f;
    }

    #endregion

    #region Save

    /// <summary>
    ///     Serializes every player-owned shuttle grid and upserts it into the database.
    ///     Returns the number of shuttles saved.
    /// </summary>
    public async Task<int> SaveAllPersistedShuttlesAsync()
    {
        if (!_enabled)
            return 0;

        var maxCount = Math.Max(0, _cfg.GetCVar(NFCCVars.PersistenceShuttlesMaxCount));
        var maxBytes = Math.Max(0, _cfg.GetCVar(NFCCVars.PersistenceShuttlesMaxSizeMb)) * 1024 * 1024;

        // Serialize everything first (synchronously, restoring each shuttle right after its
        // snapshot), then write to the DB. This keeps the strip/restore window within one tick.
        var records = new List<PersistedShuttleRecord>();

        // Collect candidates first: serializing strips/re-adds the deed component,
        // which must not happen while the deed query is enumerating.
        var candidates = new List<(EntityUid Uid, string OwnerName, string FullName)>();
        var deedQuery = EntityQueryEnumerator<ShuttleDeedComponent>();
        while (deedQuery.MoveNext(out var shuttleUid, out var deed))
        {
            if (candidates.Count >= maxCount)
            {
                _sawmill.Warning($"Persisted shuttles save stopped: max count ({maxCount}) reached.");
                break;
            }

            if (!HasComp<ShuttleComponent>(shuttleUid) || !HasComp<MapGridComponent>(shuttleUid))
                continue;

            if (!string.IsNullOrEmpty(deed.ParkedShuttleId))
                continue;

            var ownerName = deed.ShuttleOwner?.Trim();
            if (string.IsNullOrWhiteSpace(ownerName) || ownerName.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                continue;

            var normalized = NormalizeShuttleName(deed.ShuttleName, deed.ShuttleNameSuffix);
            var fullName = normalized.FullName;
            if (string.IsNullOrWhiteSpace(fullName))
                fullName = Name(shuttleUid);
            if (string.IsNullOrWhiteSpace(fullName))
                continue;

            candidates.Add((shuttleUid, ownerName, fullName));
        }

        foreach (var (candidateUid, ownerName, fullName) in candidates)
        {
            if (!Exists(candidateUid))
                continue;

            var record = TrySerializeShuttle(candidateUid, ownerName, fullName, maxBytes);
            if (record != null)
                records.Add(record);
        }

        var saved = 0;
        foreach (var record in records)
        {
            try
            {
                await _db.UpsertPersistedShuttleAsync(record);
                saved++;
            }
            catch (Exception e)
            {
                _sawmill.Error($"Failed to upsert persisted shuttle '{record.ShuttleName}' for '{record.OwnerName}': {e}");
            }
        }

        if (saved > 0)
            _sawmill.Info($"Saved {saved} persisted shuttle(s) to the database.");

        return saved;
    }

    private PersistedShuttleRecord? TrySerializeShuttle(EntityUid shuttleUid,
        string ownerName, string fullName, int maxBytes)
    {
        if (!TryComp<ShuttleDeedComponent>(shuttleUid, out var deed))
        {
            _sawmill.Warning($"Persisted shuttle '{fullName}' ({ToPrettyString(shuttleUid):entity}) lost its deed before serialization; skipped.");
            return null;
        }
        // Vessel / own-station info (mirrors parking).
        string? vesselPrototypeId = null;
        string? stationName = null;
        EntityUid? owningStation = _station.GetOwningStation(shuttleUid);
        var isOwnStation = false;

        if (owningStation is { Valid: true } station
            && TryComp<StationDataComponent>(station, out var stationData))
        {
            var stationGrids = stationData.Grids;
            isOwnStation = stationGrids.Count == 1 && stationGrids.Contains(shuttleUid);
            if (isOwnStation)
            {
                stationName = Name(station);
                if (TryComp<ExtraShuttleInformationComponent>(station, out var vesselInfo))
                    vesselPrototypeId = vesselInfo.Vessel?.Id;
            }
        }

        // Capture state that must be stripped for serialization and restored afterwards.
        var deedName = deed.ShuttleName;
        var deedSuffix = deed.ShuttleNameSuffix;
        var deedOwner = deed.ShuttleOwner;
        var deedVoucher = deed.PurchasedWithVoucher;
        EntityUid? memberStation = TryComp<StationMemberComponent>(shuttleUid, out var member) ? member.Station : null;
        EntityUid? dockedGrid = null;
        string? dockName = null;
        string? dockEntityName = null;

        foreach (var dock in _docking.GetDocks(shuttleUid))
        {
            if (dock.Comp.DockedWith is { } dockedWith && Exists(dockedWith)
                && TryComp<DockingComponent>(dockedWith, out var otherDock)
                && TryComp<TransformComponent>(dockedWith, out var dockXform)
                && dockXform.GridUid is { } gridUid
                && gridUid != shuttleUid)
            {
                dockedGrid = gridUid;
                dockName = otherDock.Name;
                dockEntityName = Name(dockedWith);
                break;
            }
        }

        var wasDocked = dockedGrid != null;
        var anchorGrid = dockedGrid ?? FindNearestStationGrid(shuttleUid);
        var offset = Vector2.Zero;
        var relativeRotation = Angle.Zero;

        if (anchorGrid is { } anchorUid
            && TryComp<TransformComponent>(shuttleUid, out var shuttleAnchorXform)
            && TryComp<TransformComponent>(anchorUid, out var anchorXform)
            && shuttleAnchorXform.MapID == anchorXform.MapID)
        {
            offset = _transform.GetWorldPosition(shuttleUid) - _transform.GetWorldPosition(anchorUid);
            relativeRotation = _transform.GetWorldRotation(shuttleUid) - _transform.GetWorldRotation(anchorUid);
        }

        string? yaml = null;

        // IncludeNullspace is required so entities inside containers (crates, backpacks, ...)
        // are included in the grid file (same reasoning as in ShuttleParkingSystem).
        var saveOptions = new SerializationOptions
        {
            MissingEntityBehaviour = MissingEntityBehaviour.IncludeNullspace,
            ErrorOnOrphan = false,
            LogAutoInclude = null
        };

        try
        {
            var anchor = EnsureComp<PersistedShuttleAnchorComponent>(shuttleUid);
            anchor.TargetGridName = anchorGrid is { } targetAnchorGrid ? Name(targetAnchorGrid) : null;
            anchor.DockName = dockName;
            anchor.DockEntityName = dockEntityName;
            anchor.WasDocked = wasDocked;
            anchor.OffsetX = offset.X;
            anchor.OffsetY = offset.Y;
            anchor.RelativeRotation = relativeRotation;

            RemComp<ShuttleDeedComponent>(shuttleUid);
            _docking.UndockDocks(shuttleUid);
            if (memberStation != null)
                RemComp<StationMemberComponent>(shuttleUid);

            using var writer = new StringWriter();
            var saved = _mapLoader.TrySaveGrid(shuttleUid, writer, saveOptions);
            if (saved)
                yaml = writer.ToString();
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to serialize persisted shuttle '{fullName}' ({ToPrettyString(shuttleUid):entity}): {e}");
        }
        finally
        {
            RemComp<PersistedShuttleAnchorComponent>(shuttleUid);

            // Restore the live shuttle exactly as parking does on rollback.
            var gridDeed = EnsureComp<ShuttleDeedComponent>(shuttleUid);
            gridDeed.ShuttleName = deedName;
            gridDeed.ShuttleNameSuffix = deedSuffix;
            gridDeed.ShuttleOwner = deedOwner;
            gridDeed.PurchasedWithVoucher = deedVoucher;
            gridDeed.ShuttleUid = shuttleUid;
            gridDeed.ParkedShuttleId = null;
            Dirty(shuttleUid, gridDeed);

            if (memberStation is { } stationUid)
            {
                var restoredMember = EnsureComp<StationMemberComponent>(shuttleUid);
                restoredMember.Station = stationUid;
                Dirty(shuttleUid, restoredMember);
            }

            if (dockedGrid is { } targetGrid && Exists(targetGrid)
                && TryComp<ShuttleComponent>(shuttleUid, out var shuttleComp))
            {
                _shuttle.TryFTLDock(shuttleUid, shuttleComp, targetGrid);
            }
        }

        if (yaml == null)
        {
            _sawmill.Warning($"Persisted shuttle '{fullName}' for '{ownerName}' was not saved: grid serialization failed.");
            return null;
        }

        var sizeBytes = Encoding.UTF8.GetByteCount(yaml);
        if (maxBytes > 0 && sizeBytes > maxBytes)
        {
            _sawmill.Warning($"Persisted shuttle '{fullName}' for '{ownerName}' skipped: {sizeBytes} bytes exceeds the limit of {maxBytes} bytes.");
            return null;
        }

        return new PersistedShuttleRecord(
            0,
            ownerName,
            ResolveOwnerUserId(ownerName),
            fullName,
            deedSuffix,
            vesselPrototypeId,
            stationName,
            yaml,
            offset.X,
            offset.Y,
            DateTimeOffset.UtcNow,
            sizeBytes);
    }

    private Guid? ResolveOwnerUserId(string ownerName)
    {
        foreach (var session in _playerManager.Sessions)
        {
            var attached = session.AttachedEntity;
            if (attached != null && Name(attached.Value).Trim().Equals(ownerName, StringComparison.OrdinalIgnoreCase))
                return session.UserId.UserId;
        }

        return null;
    }

    #endregion

    #region Restore

    /// <summary>
    ///     Loads all persisted shuttles onto the main station's map. Idempotent within a round:
    ///     shuttles already restored (or already present as a deed grid) are skipped.
    ///     Returns the number of shuttles restored.
    /// </summary>
    public async Task<int> RestorePersistedShuttlesAsync()
    {
        if (!_enabled)
            return 0;

        var records = await _db.GetAllPersistedShuttlesAsync();
        if (records.Count == 0)
            return 0;

        if (!TryFindMainStation(out var mainGrid, out var mainMapId))
        {
            _sawmill.Warning("Cannot restore persisted shuttles: no station grid found in this round yet.");
            return 0;
        }

        var mainPosition = _transform.GetWorldPosition(mainGrid);
        var existingKeys = CollectExistingShuttleKeys();
        var restored = 0;
        var fallbackIndex = 0;

        // Legacy rows could contain a compounded full name and duplicates from repeated restores.
        // Normalize to (base name, suffix), keep only the newest row per owner+full name.
        var uniqueRecords = records
            .Select(record =>
            {
                var normalized = NormalizeShuttleName(record.ShuttleName, record.ShuttleNameSuffix);
                return (Record: record, normalized.BaseName, Suffix: normalized.Suffix, normalized.FullName);
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.FullName))
            .GroupBy(item => ShuttleKey(item.Record.OwnerName, item.FullName))
            .Select(group => group.OrderByDescending(item => item.Record.SavedAt).First())
            .OrderBy(item => item.Record.SavedAt)
            .ToList();

        foreach (var item in uniqueRecords)
        {
            var record = item.Record;
            var baseName = item.BaseName;
            var suffix = item.Suffix;
            var fullName = item.FullName;
            var key = ShuttleKey(record.OwnerName, fullName);
            if (_restoredKeys.Contains(key) || existingKeys.Contains(key))
            {
                _sawmill.Debug($"Skipping persisted shuttle '{fullName}' for '{record.OwnerName}': already present this round.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(record.GridYaml))
            {
                _sawmill.Warning($"Skipping persisted shuttle '{fullName}' for '{record.OwnerName}': empty grid data.");
                continue;
            }

            var savedOffset = new Vector2((float)record.RelativeOffsetX, (float)record.RelativeOffsetY);
            var desiredPosition = savedOffset.LengthSquared() > 1f
                ? mainPosition + savedOffset
                : mainPosition + new Vector2(250f + fallbackIndex++ * 120f, 0f);

            Entity<MapGridComponent>? grid = null;
            bool loaded;
            try
            {
                using var reader = new StringReader(record.GridYaml);
                loaded = _mapLoader.TryLoadGrid(mainMapId, reader, $"persisted-shuttle:{record.OwnerName}/{fullName}",
                    out grid, offset: desiredPosition);
            }
            catch (Exception e)
            {
                _sawmill.Error($"Failed to load persisted shuttle '{fullName}' for '{record.OwnerName}': {e}");
                continue;
            }

            if (!loaded || grid == null)
            {
                _sawmill.Error($"Failed to restore persisted shuttle '{fullName}' for '{record.OwnerName}': grid load failed.");
                continue;
            }

            var shuttleUid = grid.Value.Owner;

            if (!TryComp<ShuttleComponent>(shuttleUid, out var shuttleComp))
            {
                shuttleComp = EnsureComp<ShuttleComponent>(shuttleUid);
                _sawmill.Warning($"Restored shuttle '{fullName}' had no ShuttleComponent; added one.");
            }

            string? targetGridName = null;
            string? dockName = null;
            string? dockEntityName = null;
            var wasDocked = false;
            var anchorOffset = new Vector2((float)record.RelativeOffsetX, (float)record.RelativeOffsetY);
            var anchorRotation = Angle.Zero;
            var hasAnchor = false;

            if (TryComp<PersistedShuttleAnchorComponent>(shuttleUid, out var savedAnchor))
            {
                hasAnchor = true;
                targetGridName = savedAnchor.TargetGridName;
                dockName = savedAnchor.DockName;
                dockEntityName = savedAnchor.DockEntityName;
                wasDocked = savedAnchor.WasDocked;
                anchorOffset = new Vector2(savedAnchor.OffsetX, savedAnchor.OffsetY);
                anchorRotation = savedAnchor.RelativeRotation;
                RemComp<PersistedShuttleAnchorComponent>(shuttleUid);
            }

            var docked = false;
            if (hasAnchor)
            {
                var targetGrid = FindRestoreTargetGrid(mainMapId, shuttleUid, targetGridName, wasDocked, dockName, dockEntityName);
                if (targetGrid is { } restoreGrid)
                {
                    if (wasDocked)
                    {
                        var exactDock = FindRestoreDock(restoreGrid, dockName, dockEntityName);
                        if (exactDock is { } dockUid)
                            docked = _shuttle.TryFTLDockToDock(shuttleUid, shuttleComp, restoreGrid, dockUid);
                        if (!docked)
                            docked = _shuttle.TryFTLDock(shuttleUid, shuttleComp, restoreGrid);
                    }

                    if (!docked)
                    {
                        var targetRotation = _transform.GetWorldRotation(restoreGrid);
                        var restoreCoords = new EntityCoordinates(restoreGrid, anchorOffset);
                        if (TryComp<TransformComponent>(shuttleUid, out var shuttleRestoreXform))
                            _transform.SetCoordinates(shuttleUid, shuttleRestoreXform, restoreCoords, rotation: targetRotation + anchorRotation);
                        else
                            _transform.SetCoordinates(shuttleUid, restoreCoords);
                    }
                }
                else
                {
                    // Target grid no longer exists this round: legacy fallback to the main station.
                    docked = _shuttle.TryFTLDock(shuttleUid, shuttleComp, mainGrid);
                }
            }
            else
            {
                // Legacy row without anchor metadata: preserve old behaviour (dock to main station).
                docked = _shuttle.TryFTLDock(shuttleUid, shuttleComp, mainGrid);
            }

            // Re-create the shuttle's own station when it had a vessel prototype.
            if (!string.IsNullOrEmpty(record.VesselPrototypeId)
                && _prototypeManager.TryIndex<GameMapPrototype>(record.VesselPrototypeId, out var stationProto)
                && stationProto.Stations.TryGetValue(record.VesselPrototypeId, out var stationConfig))
            {
                var initName = !string.IsNullOrWhiteSpace(record.StationName) ? record.StationName : fullName;
                var newStationUid = _station.InitializeNewStation(stationConfig, new List<EntityUid> { shuttleUid }, initName);
                var vesselInfo = EnsureComp<ExtraShuttleInformationComponent>(newStationUid);
                vesselInfo.Vessel = record.VesselPrototypeId;
            }
            else if (!string.IsNullOrEmpty(record.VesselPrototypeId))
            {
                _sawmill.Warning($"Could not re-create the station for persisted shuttle '{fullName}': vessel prototype {record.VesselPrototypeId} has no matching game map station config.");
            }

            var gridDeed = EnsureComp<ShuttleDeedComponent>(shuttleUid);
            gridDeed.ShuttleUid = shuttleUid;
            gridDeed.ParkedShuttleId = null;
            gridDeed.ShuttleName = baseName;
            gridDeed.ShuttleNameSuffix = suffix;
            gridDeed.ShuttleOwner = record.OwnerName;
            Dirty(shuttleUid, gridDeed);

            if (!string.IsNullOrWhiteSpace(fullName))
                _metaData.SetEntityName(shuttleUid, fullName);

            _restoredKeys.Add(key);
            restored++;
            var anchorLog = hasAnchor && !string.IsNullOrWhiteSpace(targetGridName)
                ? $"anchor: {targetGridName}{(wasDocked && !string.IsNullOrWhiteSpace(dockName) ? $"/{dockName}" : "")}"
                : "legacy fallback";
            _sawmill.Info($"Restored persisted shuttle '{fullName}' for '{record.OwnerName}' (docked: {docked}, {anchorLog}).");
        }

        return restored;
    }

    private HashSet<string> CollectExistingShuttleKeys()
    {
        var keys = new HashSet<string>();
        var query = EntityQueryEnumerator<ShuttleDeedComponent>();
        while (query.MoveNext(out var uid, out var deed))
        {
            if (!HasComp<ShuttleComponent>(uid) || !HasComp<MapGridComponent>(uid))
                continue;

            var owner = deed.ShuttleOwner?.Trim();
            var fullName = NormalizeShuttleName(deed.ShuttleName, deed.ShuttleNameSuffix).FullName;
            if (!string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(fullName))
                keys.Add(ShuttleKey(owner, fullName));
        }

        return keys;
    }

    #endregion

    #region Helpers

    private bool TryFindMainStation(out EntityUid mainGrid, out MapId mapId)
    {
        mainGrid = default;
        mapId = default;

        EntityUid? bestMainGrid = null;
        var bestMainArea = -1f;
        EntityUid? bestFallbackGrid = null;
        var bestFallbackArea = -1f;

        foreach (var stationUid in _station.GetStations())
        {
            if (!TryComp<StationDataComponent>(stationUid, out var stationData))
                continue;

            // The round's main station (Frontier Outpost) hosts the sector services; POIs
            // (Trade Mall etc.) also have jobs/spawning but must not be picked as main.
            var isPlayerStation = HasComp<StationSectorServiceHostComponent>(stationUid);

            foreach (var gridUid in stationData.Grids)
            {
                if (!TryComp<MapGridComponent>(gridUid, out var grid))
                    continue;

                var area = grid.LocalAABB.Width * grid.LocalAABB.Height;
                if (area > bestFallbackArea)
                {
                    bestFallbackArea = area;
                    bestFallbackGrid = gridUid;
                }

                if (isPlayerStation && area > bestMainArea)
                {
                    bestMainArea = area;
                    bestMainGrid = gridUid;
                }
            }
        }

        var bestGrid = bestMainGrid ?? bestFallbackGrid;
        if (bestGrid == null || !TryComp<TransformComponent>(bestGrid.Value, out var xform))
            return false;

        mainGrid = bestGrid.Value;
        mapId = xform.MapID;
        return true;
    }

    /// <summary>Nearest grid belonging to any station, used as position anchor for an undocked shuttle.</summary>
    private EntityUid? FindNearestStationGrid(EntityUid shuttleUid)
    {
        if (!TryComp<TransformComponent>(shuttleUid, out var shuttleXform))
            return null;

        var shuttlePos = _transform.GetWorldPosition(shuttleXform);
        EntityUid? bestGrid = null;
        var bestDistance = float.MaxValue;

        foreach (var stationUid in _station.GetStations())
        {
            if (!TryComp<StationDataComponent>(stationUid, out var stationData))
                continue;

            foreach (var gridUid in stationData.Grids)
            {
                if (gridUid == shuttleUid || !Exists(gridUid) || !HasComp<MapGridComponent>(gridUid))
                    continue;

                if (!TryComp<TransformComponent>(gridUid, out var gridXform) || gridXform.MapID != shuttleXform.MapID)
                    continue;

                var distance = (_transform.GetWorldPosition(gridXform) - shuttlePos).LengthSquared();
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestGrid = gridUid;
                }
            }
        }

        return bestGrid;
    }

    private EntityUid? FindRestoreTargetGrid(
        MapId mapId,
        EntityUid shuttleUid,
        string? gridName,
        bool wasDocked,
        string? dockName,
        string? dockEntityName)
    {
        if (string.IsNullOrWhiteSpace(gridName))
            return null;

        EntityUid? firstMatch = null;
        foreach (var grid in _mapSystem.GetAllGrids(mapId))
        {
            if (grid.Owner == shuttleUid)
                continue;

            if (!string.Equals(Name(grid.Owner), gridName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (wasDocked && FindRestoreDock(grid.Owner, dockName, dockEntityName) != null)
                return grid.Owner;

            firstMatch ??= grid.Owner;
        }

        return firstMatch;
    }

    private EntityUid? FindRestoreDock(EntityUid gridUid, string? dockName, string? dockEntityName)
    {
        if (string.IsNullOrWhiteSpace(dockName) && string.IsNullOrWhiteSpace(dockEntityName))
            return null;

        foreach (var dock in _docking.GetDocks(gridUid))
        {
            if (!string.IsNullOrWhiteSpace(dockName)
                && string.Equals(dock.Comp.Name, dockName, StringComparison.OrdinalIgnoreCase))
            {
                return dock.Owner;
            }

            if (string.IsNullOrWhiteSpace(dockName)
                && !string.IsNullOrWhiteSpace(dockEntityName)
                && string.Equals(Name(dock.Owner), dockEntityName, StringComparison.OrdinalIgnoreCase))
            {
                return dock.Owner;
            }
        }

        return null;
    }

    private EntityUid? FindReferenceGrid(EntityUid shuttleUid, EntityUid? owningStation, bool isOwnStation)
    {
        // Docked to a bigger station: reference that station's largest grid.
        if (owningStation is { Valid: true } station && !isOwnStation
            && TryComp<StationDataComponent>(station, out var stationData)
            && _station.GetLargestGrid((station, stationData)) is { } largest
            && largest != shuttleUid)
        {
            return largest;
        }

        // Own station (or no station): reference the main station so the shuttle can be
        // placed back near it next round.
        EntityUid? bestGrid = null;
        var bestArea = -1f;

        foreach (var candidateStation in _station.GetStations())
        {
            if (owningStation != null && candidateStation == owningStation.Value)
                continue;

            if (!TryComp<StationDataComponent>(candidateStation, out var candidateData))
                continue;

            var candidateLargest = _station.GetLargestGrid((candidateStation, candidateData));
            if (candidateLargest == null || candidateLargest.Value == shuttleUid)
                continue;

            if (!TryComp<MapGridComponent>(candidateLargest.Value, out var grid))
                continue;

            var area = grid.LocalAABB.Width * grid.LocalAABB.Height;
            if (area > bestArea)
            {
                bestArea = area;
                bestGrid = candidateLargest.Value;
            }
        }

        return bestGrid;
    }

    private static string ShuttleKey(string ownerName, string shuttleName)
        => $"{ownerName.Trim().ToLowerInvariant()}|{shuttleName.Trim().ToLowerInvariant()}";

    private static string? FullName(string? name, string? suffix)
    {
        var parts = new[] { name, suffix }.Where(it => !string.IsNullOrWhiteSpace(it)).ToArray();
        return parts.Length == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>
    ///     Splits a persisted display name into the deed's base name and suffix. Older builds
    ///     saved the combined name and then wrote it back into ShuttleName on restore, so every
    ///     round appended another suffix ("Harbormaster EV-239 EV-239"). Strip any number of
    ///     trailing suffix copies so such legacy rows normalize to one canonical name.
    /// </summary>
    private static (string BaseName, string? Suffix, string FullName) NormalizeShuttleName(string? shuttleName, string? suffix)
    {
        var rawName = (shuttleName ?? string.Empty).Trim();
        var trimmedSuffix = string.IsNullOrWhiteSpace(suffix) ? null : suffix.Trim();
        if (trimmedSuffix == null)
            return (rawName, null, rawName);

        var parts = rawName.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (parts.Count > 0 && parts[^1].Equals(trimmedSuffix, StringComparison.OrdinalIgnoreCase))
            parts.RemoveAt(parts.Count - 1);

        var baseName = parts.Count > 0 ? string.Join(' ', parts) : rawName;
        var fullName = FullName(baseName, trimmedSuffix) ?? rawName;
        return (baseName, trimmedSuffix, fullName);
    }

    #endregion
}
