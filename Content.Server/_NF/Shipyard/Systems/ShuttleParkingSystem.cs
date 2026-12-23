using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Content.Server.Administration.Logs;
using Content.Server.Maps;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Server.StationRecords.Systems;
using Content.Server._NF.Station.Components;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Components;
using Content.Shared.Station.Components;
using Content.Shared.StationRecords;
using Content.Shared.UserInterface;
using Content.Shared._NF.Shipyard;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._NF.Shipyard.Events;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._NF.Shipyard.Systems;

/// <summary>
///     Lets a shuttle owner "park" their docked shuttle: the grid is serialized to UserData
///     (/parked_shuttles/&lt;id&gt;.yml) together with an index entry and deleted from the world,
///     and can later be retrieved (loaded back and FTL-docked) from a parking console.
///     Shuttles that own a station (most purchased vessels) have their station deleted on park
///     and re-created on retrieve via the vessel's GameMapPrototype.
/// </summary>
public sealed partial class ShuttleParkingSystem : SharedShuttleParkingSystem
{
    private const string ParkingDirectory = "/parked_shuttles";
    private static readonly ResPath ParkingDirPath = new(ParkingDirectory);
    private static readonly ResPath IndexPath = new($"{ParkingDirectory}/index.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    [Dependency] private IAdminLogManager _adminLogger = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private DockingSystem _docking = default!;
    [Dependency] private ShuttleSystem _shuttle = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedAccessSystem _accessSystem = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private ShipyardSystem _shipyard = default!;
    [Dependency] private StationRecordsSystem _records = default!;
    [Dependency] private StationRecordKeyStorageSystem _keyStorage = default!;
    [Dependency] private IEntityManager _entityManager = default!;

    // Deflated+base64 parked shuttle YAML per parked id, for the client-side preview.
    private readonly Dictionary<string, string> _previewCache = new();

    private ISawmill _sawmill = default!;
    private List<ParkedShuttleRecord>? _indexCache;
    private bool _indexBroken;

    public override void Initialize()
    {
        base.Initialize();
        _sawmill = Logger.GetSawmill("shuttle-parking");

        SubscribeLocalEvent<ShuttleParkingConsoleComponent, BoundUIOpenedEvent>(OnConsoleUIOpened);
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, ShuttleParkingConsoleParkMessage>(OnParkMessage);
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, ShuttleParkingConsoleRetrieveMessage>(OnRetrieveMessage);
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, EntInsertedIntoContainerMessage>(OnItemSlotChanged);
        SubscribeLocalEvent<ShuttleParkingConsoleComponent, EntRemovedFromContainerMessage>(OnItemSlotChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        // Only drop the in-memory cache; parked shuttle files must survive round restarts.
        _indexCache = null;
        _indexBroken = false;
    }

    private void OnConsoleUIOpened(EntityUid uid, ShuttleParkingConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (!component.Initialized)
            return;

        RefreshUi(uid, component, args.Actor);
    }

    private void OnItemSlotChanged(EntityUid uid, ShuttleParkingConsoleComponent component, ContainerModifiedMessage args)
    {
        if (!component.Initialized)
            return;

        if (args.Container.ID != component.TargetIdSlot.ID)
            return;

        RefreshUi(uid, component);
    }

    #region UI state

    private void RefreshUi(EntityUid uid, ShuttleParkingConsoleComponent component, EntityUid? preferredActor = null)
    {
        var actor = preferredActor;

        if (actor is not { Valid: true })
        {
            foreach (var candidate in _ui.GetActors(uid, ShuttleParkingConsoleUiKey.Parking))
            {
                if (candidate is { Valid: true })
                {
                    actor = candidate;
                    break;
                }
            }
        }

        _ui.SetUiState(uid, ShuttleParkingConsoleUiKey.Parking, BuildState(uid, component, actor));
    }

    private ShuttleParkingConsoleInterfaceState BuildState(EntityUid uid, ShuttleParkingConsoleComponent component, EntityUid? actor)
    {
        var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;
        var isTargetIdPresent = targetId is { Valid: true };

        TryComp<ShuttleDeedComponent>(targetId, out var deed);

        var hasActive = deed?.ShuttleUid is { } activeUid && Exists(activeUid);
        var parked = FindParkedRecord(deed, actor);

        string? shuttleName = null;
        if (hasActive && deed != null)
            shuttleName = FullName(deed.ShuttleName, deed.ShuttleNameSuffix);
        else if (parked != null)
            shuttleName = FullName(parked.ShuttleName, parked.ShuttleNameSuffix);
        else if (deed != null)
            shuttleName = FullName(deed.ShuttleName, deed.ShuttleNameSuffix);

        NetEntity? currentDock = null;

        if (hasActive && deed?.ShuttleUid is { } activeShuttleUid && Exists(activeShuttleUid))
            currentDock = FindCurrentDock(activeShuttleUid, uid);

        return new ShuttleParkingConsoleInterfaceState(
            isTargetIdPresent,
            hasActive,
            parked != null,
            shuttleName,
            BuildParkingDockStates(uid),
            currentDock,
            parked != null ? GetParkedPreviewData(parked.Id) : null);
    }

    /// <summary>
    ///     Docking ports of the console's station for the client-side station map:
    ///     free and anchored ports are Available, docked ones Occupied, loose ones Unavailable.
    /// </summary>
    private List<ShipyardDockState> BuildParkingDockStates(EntityUid consoleUid)
    {
        var states = new List<ShipyardDockState>();

        if (_station.GetOwningStation(consoleUid) is not { Valid: true } stationUid
            || !TryComp<StationDataComponent>(stationUid, out var stationData))
            return states;

        var entries = new List<(EntityUid Uid, DockingComponent Comp, string BaseLabel, EntityUid GridUid, Vector2 LocalPosition, float LocalRotationTheta, bool IsStationDock)>();

        foreach (var gridUid in stationData.Grids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
            {
                var baseLabel = dock.Comp.Name != null ? Loc.GetString(dock.Comp.Name) : Name(dock.Owner);
                var localPosition = Vector2.Zero;
                var localRotationTheta = 0f;

                if (TryComp<TransformComponent>(dock.Owner, out var dockXform))
                {
                    localPosition = dockXform.LocalPosition;
                    localRotationTheta = (float) dockXform.LocalRotation.Theta;
                }

                entries.Add((dock.Owner, dock.Comp, baseLabel, gridUid, localPosition, localRotationTheta, true));
            }
        }

        // Wave H: grids merely docked to a station grid (purchased shuttles) are
        // drawn on the parking map too, as display-only ports.
        var stationGrids = stationData.Grids;
        var displayGrids = new HashSet<EntityUid>();

        foreach (var entry in entries)
        {
            if (entry.Comp.DockedWith is not { } otherDock
                || !TryComp<TransformComponent>(otherDock, out var otherXform)
                || otherXform.GridUid is not { } otherGrid
                || stationGrids.Contains(otherGrid))
            {
                continue;
            }

            displayGrids.Add(otherGrid);
        }

        foreach (var gridUid in displayGrids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
            {
                var baseLabel = dock.Comp.Name != null ? Loc.GetString(dock.Comp.Name) : Name(dock.Owner);
                var localPosition = Vector2.Zero;
                var localRotationTheta = 0f;

                if (TryComp<TransformComponent>(dock.Owner, out var dockXform))
                {
                    localPosition = dockXform.LocalPosition;
                    localRotationTheta = (float) dockXform.LocalRotation.Theta;
                }

                entries.Add((dock.Owner, dock.Comp, baseLabel, gridUid, localPosition, localRotationTheta, false));
            }
        }

        entries.Sort((a, b) =>
        {
            var byLabel = string.Compare(a.BaseLabel, b.BaseLabel, StringComparison.OrdinalIgnoreCase);
            return byLabel != 0 ? byLabel : a.Uid.CompareTo(b.Uid);
        });

        var labelTotals = new Dictionary<string, int>();
        foreach (var entry in entries)
            labelTotals[entry.BaseLabel] = labelTotals.GetValueOrDefault(entry.BaseLabel) + 1;

        var labelSeen = new Dictionary<string, int>();

        foreach (var (dockUid, comp, baseLabel, dockGridUid, dockLocalPosition, dockLocalRotationTheta, isStationDock) in entries)
        {
            var seen = labelSeen.GetValueOrDefault(baseLabel) + 1;
            labelSeen[baseLabel] = seen;
            var label = labelTotals[baseLabel] > 1 && seen > 1 ? $"{baseLabel} #{seen}" : baseLabel;

            ShipyardDockStatus status;
            if (!isStationDock)
            {
                status = comp.DockedWith != null
                    ? ShipyardDockStatus.Occupied
                    : ShipyardDockStatus.Unavailable;
            }
            else if (TryComp<TransformComponent>(dockUid, out var dockXform) && !dockXform.Anchored)
                status = ShipyardDockStatus.Unavailable;
            else if (comp.DockedWith != null)
                status = ShipyardDockStatus.Occupied;
            else
                status = ShipyardDockStatus.Available;

            states.Add(new ShipyardDockState(
                _entityManager.GetNetEntity(dockUid),
                label,
                status,
                _entityManager.GetNetEntity(dockGridUid),
                dockLocalPosition,
                dockLocalRotationTheta,
                isDisplayOnly: !isStationDock));
        }

        return states;
    }

    /// <summary>
    ///     Finds the station dock the given shuttle is currently docked to, if it is docked
    ///     to a grid of the console's station.
    /// </summary>
    private NetEntity? FindCurrentDock(EntityUid shuttleUid, EntityUid consoleUid)
    {
        if (_station.GetOwningStation(consoleUid) is not { Valid: true } stationUid
            || !TryComp<StationDataComponent>(stationUid, out var stationData))
            return null;

        var stationDocks = new HashSet<EntityUid>();

        foreach (var gridUid in stationData.Grids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
                stationDocks.Add(dock.Owner);
        }

        foreach (var shuttleDock in _docking.GetDocks(shuttleUid))
        {
            if (shuttleDock.Comp.DockedWith is { } stationDock && stationDocks.Contains(stationDock))
                return _entityManager.GetNetEntity(stationDock);
        }

        return null;
    }

    /// <summary>
    ///     Resolves a client-selected dock to server entities, verifying it belongs to a grid
    ///     of the given station and (when <paramref name="requireFree"/>) is anchored and unoccupied.
    /// </summary>
    private bool TryResolveConcreteDock(
        NetEntity dockNet,
        EntityUid stationUid,
        out EntityUid dockUid,
        out EntityUid dockGridUid,
        bool requireFree = true)
    {
        dockUid = default;
        dockGridUid = default;

        var ent = GetEntity(dockNet);

        if (!Exists(ent)
            || !TryComp<DockingComponent>(ent, out var dockComp)
            || !TryComp<TransformComponent>(ent, out var xform)
            || !TryComp<StationDataComponent>(stationUid, out var stationData)
            || xform.GridUid is not { } gridUid)
            return false;

        var stationGrids = stationData.Grids;
        if (!stationGrids.Contains(gridUid))
            return false;

        if (!xform.Anchored)
            return false;

        if (requireFree && dockComp.DockedWith != null)
            return false;

        dockUid = ent;
        dockGridUid = gridUid;
        return true;
    }

    private bool IsShuttleDockedToDock(EntityUid shuttleUid, EntityUid stationDockUid)
    {
        foreach (var shuttleDock in _docking.GetDocks(shuttleUid))
        {
            if (shuttleDock.Comp.DockedWith == stationDockUid)
                return true;
        }

        return false;
    }

    private string? GetParkedPreviewData(string parkedId)
    {
        if (_previewCache.TryGetValue(parkedId, out var cached))
            return cached;

        try
        {
            var path = ShuttleFilePath(parkedId);
            if (!_resourceManager.UserData.Exists(path))
                return null;

            var yaml = _resourceManager.UserData.ReadAllText(path);
            var raw = Encoding.UTF8.GetBytes(yaml);
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(raw, 0, raw.Length);
            }

            var data = Convert.ToBase64String(output.ToArray());
            _previewCache[parkedId] = data;
            return data;
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Parking preview: could not pack parked shuttle {parkedId}: {e.Message}");
            return null;
        }
    }

    private static string? FullName(string? name, string? suffix)
    {
        var parts = new[] { name, suffix }.Where(it => !string.IsNullOrWhiteSpace(it)).ToArray();
        return parts.Length == 0 ? null : string.Join(' ', parts);
    }

    #endregion

    #region Park

    private void OnParkMessage(EntityUid uid, ShuttleParkingConsoleComponent component, ShuttleParkingConsoleParkMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (!TryGetCard(uid, component, player, out var targetId, out var deed))
            return;

        if (!CardOwnerMatches(targetId, player, deed.ShuttleOwner))
        {
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(player):actor} tried to park a shuttle they do not own via {ToPrettyString(uid)}");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-not-owner"));
            return;
        }

        if (!string.IsNullOrEmpty(deed.ParkedShuttleId))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-already-parked", ("name", FullName(deed.ShuttleName, deed.ShuttleNameSuffix) ?? "")));
            return;
        }

        if (deed.ShuttleUid is not { } shuttleUid || !Exists(shuttleUid))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-no-deed"));
            return;
        }

        if (!TryGetStationTarget(uid, component, player, out var stationUid, out var targetGrid))
            return;

        if (!TryComp<ShuttleComponent>(shuttleUid, out var shuttleComp) || !HasComp<MapGridComponent>(shuttleUid))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-invalid-shuttle"));
            return;
        }

        EntityUid? requestedDockUid = null;

        if (args.Dock != null)
        {
            if (!TryResolveConcreteDock(args.Dock.Value, stationUid, out var dockUid, out var dockGridUid, requireFree: false))
            {
                Deny(uid, component, player, Loc.GetString("shuttle-parking-dock-invalid"));
                return;
            }

            requestedDockUid = dockUid;
            targetGrid = dockGridUid;
        }

        if (!IsDockedToGrid(shuttleUid, targetGrid))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-not-docked"));
            return;
        }

        if (requestedDockUid != null && !IsShuttleDockedToDock(shuttleUid, requestedDockUid.Value))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-dock-invalid"));
            return;
        }

        var organicName = _shipyard.FoundOrganics(shuttleUid, GetEntityQuery<MobStateComponent>(), GetEntityQuery<TransformComponent>());
        if (organicName != null)
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-organic-aboard", ("name", organicName)));
            return;
        }

        // Most purchased vessels own a station whose only grid is the shuttle itself.
        // Those are supported: snapshot the station data, park the grid, delete the station
        // and re-create it on retrieve. A shuttle that is a member of some other (main) station is rejected.
        EntityUid? shuttleStationUid = null;
        string? vesselPrototypeId = null;
        string? shuttleStationName = null;

        if (_station.GetOwningStation(shuttleUid) is { Valid: true } owningStation)
        {
            var isOwnStation = false;
            if (TryComp<StationDataComponent>(owningStation, out var owningData))
            {
                var grids = owningData.Grids;
                isOwnStation = grids.Count == 1 && grids.Contains(shuttleUid);
            }

            if (!isOwnStation)
            {
                Deny(uid, component, player, Loc.GetString("shuttle-parking-is-station"));
                return;
            }

            shuttleStationUid = owningStation;
            shuttleStationName = Name(owningStation);

            if (TryComp<ExtraShuttleInformationComponent>(owningStation, out var vesselInfo))
                vesselPrototypeId = vesselInfo.Vessel?.Id;

            if (string.IsNullOrEmpty(vesselPrototypeId))
                _sawmill.Warning($"Parking shuttle {ToPrettyString(shuttleUid):entity} which owns station {ToPrettyString(owningStation):entity} without vessel information; it will be retrieved without a station.");
        }

        var ownerUserId = GetOwnerUserId(player);
        var index = LoadIndex();

        if (_indexBroken)
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-index-broken"));
            return;
        }

        if (ownerUserId != null && index.Any(r => r.OwnerUserId == ownerUserId))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-already-parked-other"));
            return;
        }

        var shuttleName = deed.ShuttleName;
        var shuttleSuffix = deed.ShuttleNameSuffix;
        var shuttleOwner = deed.ShuttleOwner;
        var purchasedWithVoucher = deed.PurchasedWithVoucher;
        var fullName = FullName(shuttleName, shuttleSuffix) ?? "Unknown";

        var accessTags = TryComp<AccessComponent>(targetId, out var accessComp)
            ? accessComp.Tags.Select(tag => tag.ToString()).ToList()
            : new List<string>();

        // Remember the deed that was on the grid so we can restore it if saving fails.
        var hadGridDeed = TryComp<ShuttleDeedComponent>(shuttleUid, out var gridDeed);
        var gridDeedName = gridDeed?.ShuttleName;
        var gridDeedSuffix = gridDeed?.ShuttleNameSuffix;
        var gridDeedOwner = gridDeed?.ShuttleOwner;
        var gridDeedVoucher = gridDeed?.PurchasedWithVoucher ?? false;

        void RollbackPark()
        {
            RestoreGridDeed(shuttleUid, hadGridDeed, gridDeedName, gridDeedSuffix, gridDeedOwner, gridDeedVoucher, shuttleUid);

            if (shuttleStationUid is { } ownStation)
            {
                var member = EnsureComp<StationMemberComponent>(shuttleUid);
                member.Station = ownStation;
                Dirty(shuttleUid, member);
            }

            _shuttle.TryFTLDock(shuttleUid, shuttleComp, targetGrid);
        }

        // Remove known external references before serializing: the grid deed (stale ShuttleUid),
        // the docks (to the target station) and the station membership (to the shuttle's own station).
        // The station entity itself is only deleted after the park has fully succeeded,
        // so a failure can restore the membership above.
        RemComp<ShuttleDeedComponent>(shuttleUid);
        _docking.UndockDocks(shuttleUid);
        if (shuttleStationUid != null)
            RemComp<StationMemberComponent>(shuttleUid);

        var parkedId = Guid.NewGuid().ToString("N");
        var shuttlePath = ShuttleFilePath(parkedId);

        // IncludeNullspace is required: entities inside containers (crates, backpacks, etc.) live in
        // nullspace and are referenced from ContainerManager/ItemSlots. They must be auto-included in
        // the grid file, otherwise container references become invalid and clients crash on load.
        // Remaining nullspace power/atmos network entities re-link themselves on load, just like when
        // a station map is loaded; hard references to the station, docks and deed were removed above.
        // Component serialization exceptions still fail the save.
        var saveOptions = new SerializationOptions
        {
            MissingEntityBehaviour = MissingEntityBehaviour.IncludeNullspace,
            ErrorOnOrphan = false,
            LogAutoInclude = null
        };

        bool saved;
        try
        {
            EnsureParkingDirectory();
            saved = _mapLoader.TrySaveGrid(shuttleUid, shuttlePath, saveOptions);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to save parked shuttle {fullName} ({ToPrettyString(shuttleUid):entity}): {e}");
            saved = false;
        }

        if (!saved)
        {
            RollbackPark();
            _sawmill.Error($"Parking shuttle {fullName} failed: grid serialization failed.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-save-failed"));
            RefreshUi(uid, component, player);
            return;
        }

        var record = new ParkedShuttleRecord
        {
            Id = parkedId,
            OwnerUserId = ownerUserId,
            OwnerName = shuttleOwner,
            ShuttleName = shuttleName,
            ShuttleNameSuffix = shuttleSuffix,
            PurchasedWithVoucher = purchasedWithVoucher,
            SavedAtUtc = DateTime.UtcNow.ToString("O"),
            AccessTags = accessTags,
            VesselPrototypeId = vesselPrototypeId,
            StationName = shuttleStationName
        };

        var newIndex = new List<ParkedShuttleRecord>(index) { record };
        if (!SaveIndex(newIndex))
        {
            TryDeleteFile(shuttlePath);
            RollbackPark();
            _sawmill.Error($"Parking shuttle {fullName} failed: could not write the parking index.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-save-failed"));
            RefreshUi(uid, component, player);
            return;
        }

        _indexCache = newIndex;

        if (shuttleStationUid is { } ownStation)
        {
            MoveCardRecord(targetId, stationUid, ownStation);
            _station.RemoveGridFromStation(ownStation, shuttleUid);
            _station.DeleteStation(ownStation);
        }

        QueueDel(shuttleUid);

        deed.ShuttleUid = null;
        deed.ParkedShuttleId = parkedId;
        Dirty(targetId, deed);

        _popup.PopupEntity(Loc.GetString("shuttle-parking-success", ("name", fullName)), uid, player);
        _audio.PlayEntity(component.ConfirmSound, player, uid);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(player):actor} parked shuttle {fullName} (id {parkedId}) via {ToPrettyString(uid)}");
        _sawmill.Info($"Parked shuttle {fullName} (id {parkedId}) by {ToPrettyString(player):entity}");

        RefreshUi(uid, component, player);
    }

    private void RestoreGridDeed(EntityUid shuttleUid, bool hadGridDeed, string? name, string? suffix, string? owner, bool voucher, EntityUid selfUid)
    {
        if (!hadGridDeed)
            return;

        var gridDeed = EnsureComp<ShuttleDeedComponent>(shuttleUid);
        gridDeed.ShuttleName = name;
        gridDeed.ShuttleNameSuffix = suffix;
        gridDeed.ShuttleOwner = owner;
        gridDeed.PurchasedWithVoucher = voucher;
        gridDeed.ShuttleUid = selfUid;
        gridDeed.ParkedShuttleId = null;
        Dirty(shuttleUid, gridDeed);
    }

    /// <summary>
    ///     Moves the captain's station record linked to the card into another station
    ///     (mirrors the shipyard sell/purchase handling) and re-points the card key at the copy.
    /// </summary>
    private void MoveCardRecord(EntityUid cardUid, EntityUid toStation, EntityUid? expectedOriginStation = null)
    {
        if (!TryComp<StationRecordKeyStorageComponent>(cardUid, out var keyStorage) || keyStorage.Key == null)
            return;

        if (expectedOriginStation != null && keyStorage.Key.Value.OriginStation != expectedOriginStation.Value)
        {
            _sawmill.Warning($"Station record of {ToPrettyString(cardUid):entity} does not originate from {ToPrettyString(expectedOriginStation.Value):entity}; not moving it.");
            return;
        }

        if (!_records.TryGetRecord<GeneralStationRecord>(keyStorage.Key.Value, out var record))
        {
            _sawmill.Warning($"Could not find the station record of {ToPrettyString(cardUid):entity} to move it to {ToPrettyString(toStation):entity}.");
            return;
        }

        var newKey = _records.AddRecordEntry(toStation, record);
        _keyStorage.AssignKey(cardUid, newKey, keyStorage);
        _records.Synchronize(toStation);
    }

    #endregion

    #region Retrieve

    private void OnRetrieveMessage(EntityUid uid, ShuttleParkingConsoleComponent component, ShuttleParkingConsoleRetrieveMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        // The card itself is required (slot); the deed may legitimately be missing after a wipe.
        var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;
        if (targetId is not { Valid: true } || !HasComp<IdCardComponent>(targetId.Value))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-no-idcard"));
            return;
        }

        if (TryComp<AccessReaderComponent>(uid, out var accessReader) && !_access.IsAllowed(player, uid, accessReader))
        {
            Deny(uid, component, player, Loc.GetString("comms-console-permission-denied"));
            return;
        }

        TryComp<ShuttleDeedComponent>(targetId.Value, out var deed);

        if (deed?.ShuttleUid is { } activeUid && Exists(activeUid))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-already-active"));
            return;
        }

        var index = LoadIndex();

        if (_indexBroken)
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-index-broken"));
            return;
        }

        // If the card names a parked shuttle, only that exact record may be retrieved;
        // the owner-based fallback is only for cards without an active deed (e.g. after a wipe).
        ParkedShuttleRecord? record;

        if (!string.IsNullOrEmpty(deed?.ParkedShuttleId))
        {
            record = index.FirstOrDefault(r => r.Id == deed.ParkedShuttleId);
            if (record == null)
            {
                _sawmill.Error($"Card {ToPrettyString(targetId.Value):entity} references parked shuttle {deed.ParkedShuttleId} which is not in the index.");
                Deny(uid, component, player, Loc.GetString("shuttle-parking-record-missing"));
                return;
            }
        }
        else
        {
            var ownerUserId = GetOwnerUserId(player);
            record = ownerUserId != null
                ? index.FirstOrDefault(r => r.OwnerUserId == ownerUserId)
                : null;

            if (record == null)
            {
                Deny(uid, component, player, Loc.GetString("shuttle-parking-none-parked"));
                return;
            }
        }

        if (!CardOwnerMatches(targetId.Value, player, record.OwnerName))
        {
            _adminLogger.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(player):actor} tried to retrieve parked shuttle {record.Id} they do not own via {ToPrettyString(uid)}");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-not-owner"));
            return;
        }

        var fullName = FullName(record.ShuttleName, record.ShuttleNameSuffix) ?? "Unknown";
        var shuttlePath = ShuttleFilePath(record.Id);

        if (!_resourceManager.UserData.Exists(shuttlePath))
        {
            _sawmill.Warning($"Parked shuttle {record.Id} ({fullName}) is indexed but its file is missing; removing the stale record.");
            var cleaned = index.Where(r => r.Id != record.Id).ToList();
            if (SaveIndex(cleaned))
                _indexCache = cleaned;
            else
                index.Remove(record);

            Deny(uid, component, player, Loc.GetString("shuttle-parking-file-missing"));
            RefreshUi(uid, component, player);
            return;
        }

        if (!TryGetStationTarget(uid, component, player, out var stationUid, out var targetGrid, checkAccess: false))
            return;

        _shipyard.SetupShipyardIfNeeded();
        if (_shipyard.ShipyardMap == null)
        {
            _sawmill.Error("Cannot retrieve parked shuttle: shipyard map is not available.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-retrieve-failed"));
            return;
        }

        Entity<MapGridComponent>? grid = null;
        bool loaded;
        try
        {
            loaded = _mapLoader.TryLoadGrid(_shipyard.ShipyardMap.Value, shuttlePath, out grid, offset: default);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to load parked shuttle {record.Id}: {e}");
            loaded = false;
        }

        if (!loaded || grid == null)
        {
            _sawmill.Error($"Failed to load parked shuttle {record.Id} from {shuttlePath}.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-load-failed"));
            return;
        }

        var newShuttleUid = grid.Value.Owner;

        if (!TryComp<ShuttleComponent>(newShuttleUid, out var shuttleComp))
        {
            QueueDel(newShuttleUid);
            _sawmill.Error($"Parked shuttle {record.Id} loaded without a ShuttleComponent.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-invalid-shuttle"));
            RefreshUi(uid, component, player);
            return;
        }

        bool docked;

        if (args.Dock != null)
        {
            // The player picked a specific port on the station map: dock there or not at all.
            if (!TryResolveConcreteDock(args.Dock.Value, stationUid, out var dockUid, out var dockGridUid))
            {
                QueueDel(newShuttleUid);
                Deny(uid, component, player, Loc.GetString("shuttle-parking-dock-invalid"));
                RefreshUi(uid, component, player);
                return;
            }

            docked = _shuttle.TryFTLDockToDock(newShuttleUid, shuttleComp, dockGridUid, dockUid);
        }
        else
        {
            docked = _shuttle.TryFTLDock(newShuttleUid, shuttleComp, targetGrid);
        }

        if (!docked)
        {
            // Keep the record and the file; delete the just-loaded copy to avoid duplicates.
            QueueDel(newShuttleUid);
            _sawmill.Warning($"Retrieved shuttle {fullName} ({record.Id}) could not be docked to {ToPrettyString(targetGrid):entity}.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-dock-failed"));
            RefreshUi(uid, component, player);
            return;
        }

        // Re-create the shuttle's own station if it had one when parked.
        EntityUid? newStationUid = null;

        if (!string.IsNullOrEmpty(record.VesselPrototypeId))
        {
            if (_prototypeManager.TryIndex<GameMapPrototype>(record.VesselPrototypeId, out var stationProto)
                && stationProto.Stations.TryGetValue(record.VesselPrototypeId, out var stationConfig))
            {
                var initName = !string.IsNullOrWhiteSpace(record.StationName) ? record.StationName : fullName;
                newStationUid = _station.InitializeNewStation(stationConfig, new List<EntityUid> { newShuttleUid }, initName);

                var vesselInfo = EnsureComp<ExtraShuttleInformationComponent>(newStationUid.Value);
                vesselInfo.Vessel = record.VesselPrototypeId;

                MoveCardRecord(targetId.Value, newStationUid.Value);
            }
            else
            {
                _sawmill.Warning($"Could not re-create the station for parked shuttle {record.Id}: vessel prototype {record.VesselPrototypeId} has no matching game map station config.");
            }
        }

        // Tentatively remove the record from the index and persist that first.
        // If the index cannot be written, roll everything back: the record and the file stay intact
        // and the card deed is not touched yet.
        var newIndex = index.Where(r => r.Id != record.Id).ToList();
        if (!SaveIndex(newIndex))
        {
            if (newStationUid is { } createdStation)
            {
                _station.RemoveGridFromStation(createdStation, newShuttleUid);
                _station.DeleteStation(createdStation);
            }

            QueueDel(newShuttleUid);
            _sawmill.Error($"Retrieving parked shuttle {fullName} ({record.Id}) failed: could not write the parking index. The shuttle was rolled back.");
            Deny(uid, component, player, Loc.GetString("shuttle-parking-save-failed"));
            RefreshUi(uid, component, player);
            return;
        }

        _indexCache = newIndex;

        var cardDeed = deed ?? EnsureComp<ShuttleDeedComponent>(targetId.Value);
        ApplyDeed(cardDeed, record, newShuttleUid);
        Dirty(targetId.Value, cardDeed);

        var gridDeed = EnsureComp<ShuttleDeedComponent>(newShuttleUid);
        ApplyDeed(gridDeed, record, newShuttleUid);
        Dirty(newShuttleUid, gridDeed);

        if (!string.IsNullOrWhiteSpace(fullName))
            _metaData.SetEntityName(newShuttleUid, fullName);

        RestoreAccessTags(targetId.Value, record);

        TryDeleteFile(shuttlePath);

        _popup.PopupEntity(Loc.GetString("shuttle-parking-retrieved", ("name", fullName)), uid, player);
        _audio.PlayEntity(component.ConfirmSound, player, uid);
        _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low,
            $"{ToPrettyString(player):actor} retrieved parked shuttle {fullName} (id {record.Id}) via {ToPrettyString(uid)}");
        _sawmill.Info($"Retrieved parked shuttle {fullName} (id {record.Id}) by {ToPrettyString(player):entity}");

        RefreshUi(uid, component, player);
    }

    private void ApplyDeed(ShuttleDeedComponent deed, ParkedShuttleRecord record, EntityUid newShuttleUid)
    {
        deed.ShuttleUid = newShuttleUid;
        deed.ParkedShuttleId = null;
        deed.ShuttleName = record.ShuttleName;
        deed.ShuttleNameSuffix = record.ShuttleNameSuffix;
        deed.ShuttleOwner = record.OwnerName;
        deed.PurchasedWithVoucher = record.PurchasedWithVoucher;
    }

    private void RestoreAccessTags(EntityUid cardUid, ParkedShuttleRecord record)
    {
        if (record.AccessTags == null || record.AccessTags.Count == 0)
            return;

        if (!TryComp<AccessComponent>(cardUid, out var accessComp))
            return;

        var tags = new HashSet<ProtoId<AccessLevelPrototype>>(accessComp.Tags);
        foreach (var tag in record.AccessTags)
        {
            if (string.IsNullOrWhiteSpace(tag))
                continue;

            if (_prototypeManager.TryIndex<AccessLevelPrototype>(tag, out _))
                tags.Add(new ProtoId<AccessLevelPrototype>(tag));
        }

        _accessSystem.TrySetTags(cardUid, tags, accessComp);
    }

    #endregion

    #region Helpers

    private bool CardOwnerMatches(EntityUid cardUid, EntityUid player, string? expectedOwner)
    {
        if (string.IsNullOrWhiteSpace(expectedOwner))
            return false;

        var expected = expectedOwner.Trim();

        if (TryComp<IdCardComponent>(cardUid, out var idCard))
        {
            var cardNameRaw = idCard.FullName;
            var cardName = cardNameRaw?.Trim();
            if (!string.IsNullOrEmpty(cardName)
                && string.Equals(cardName, expected, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        var playerName = Name(player).Trim();
        return string.Equals(playerName, expected, StringComparison.OrdinalIgnoreCase);
    }

    private bool TryGetCard(EntityUid uid, ShuttleParkingConsoleComponent component, EntityUid player,
        out EntityUid targetId, out ShuttleDeedComponent deed)
    {
        targetId = default;
        deed = null!;

        var contained = component.TargetIdSlot.ContainerSlot?.ContainedEntity;
        if (contained is not { Valid: true } || !HasComp<IdCardComponent>(contained.Value))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-no-idcard"));
            return false;
        }

        if (TryComp<AccessReaderComponent>(uid, out var accessReader) && !_access.IsAllowed(player, uid, accessReader))
        {
            Deny(uid, component, player, Loc.GetString("comms-console-permission-denied"));
            return false;
        }

        if (!TryComp<ShuttleDeedComponent>(contained.Value, out var deedComp))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-no-deed"));
            return false;
        }

        targetId = contained.Value;
        deed = deedComp;
        return true;
    }

    private bool TryGetStationTarget(EntityUid uid, ShuttleParkingConsoleComponent component, EntityUid player,
        out EntityUid stationUid, out EntityUid targetGrid, bool checkAccess = true)
    {
        stationUid = default;
        targetGrid = default;

        if (checkAccess && TryComp<AccessReaderComponent>(uid, out var accessReader) && !_access.IsAllowed(player, uid, accessReader))
        {
            Deny(uid, component, player, Loc.GetString("comms-console-permission-denied"));
            return false;
        }

        if (_station.GetOwningStation(uid) is not { Valid: true } station)
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-invalid-station"));
            return false;
        }

        if (!TryComp<StationDataComponent>(station, out var stationData))
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-invalid-station"));
            return false;
        }

        var largest = _station.GetLargestGrid((station, stationData));
        if (largest == null)
        {
            Deny(uid, component, player, Loc.GetString("shuttle-parking-invalid-station"));
            return false;
        }

        stationUid = station;
        targetGrid = largest.Value;
        return true;
    }

    private bool IsDockedToGrid(EntityUid shuttleUid, EntityUid targetGrid)
    {
        var gridDocks = _docking.GetDocks(targetGrid);
        var shuttleDocks = _docking.GetDocks(shuttleUid);

        foreach (var shuttleDock in shuttleDocks)
        {
            foreach (var gridDock in gridDocks)
            {
                if (shuttleDock.Comp.DockedWith == gridDock.Owner)
                    return true;
            }
        }

        return false;
    }

    private string? GetOwnerUserId(EntityUid player)
    {
        if (_mind.TryGetMind(player, out _, out var mind) && mind.UserId != null)
        {
            var userId = mind.UserId;
            return userId?.ToString();
        }

        return null;
    }

    private ParkedShuttleRecord? FindParkedRecord(ShuttleDeedComponent? deed, EntityUid? actor)
    {
        var index = LoadIndex();
        if (index.Count == 0)
            return null;

        // Strict by-id lookup when the card names a parked shuttle; owner fallback otherwise.
        if (!string.IsNullOrEmpty(deed?.ParkedShuttleId))
            return index.FirstOrDefault(r => r.Id == deed.ParkedShuttleId);

        if (actor is { Valid: true })
        {
            var ownerUserId = GetOwnerUserId(actor.Value);
            if (ownerUserId != null)
                return index.FirstOrDefault(r => r.OwnerUserId == ownerUserId);
        }

        return null;
    }

    private void Deny(EntityUid uid, ShuttleParkingConsoleComponent component, EntityUid player, string message)
    {
        _popup.PopupEntity(message, uid, player);
        PlayDenySound(component, uid);
    }

    private void PlayDenySound(ShuttleParkingConsoleComponent component, EntityUid consoleUid)
    {
        if (_timing.CurTime >= component.NextDenySoundTime)
        {
            component.NextDenySoundTime = _timing.CurTime + component.DenySoundDelay;
            _audio.PlayPvs(_audio.ResolveSound(component.ErrorSound), consoleUid);
        }
    }

    #endregion

    #region Storage

    private static ResPath ShuttleFilePath(string id) => new($"{ParkingDirectory}/{id}.yml");

    private void EnsureParkingDirectory()
    {
        try
        {
            _resourceManager.UserData.CreateDir(ParkingDirPath);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to create the parked shuttles directory: {e}");
        }
    }

    private List<ParkedShuttleRecord> LoadIndex()
    {
        if (_indexCache != null)
            return _indexCache;

        var list = new List<ParkedShuttleRecord>();

        try
        {
            EnsureParkingDirectory();

            if (_resourceManager.UserData.Exists(IndexPath))
            {
                var text = _resourceManager.UserData.ReadAllText(IndexPath);
                if (!string.IsNullOrWhiteSpace(text))
                    list = JsonSerializer.Deserialize<List<ParkedShuttleRecord>>(text, JsonOptions) ?? new List<ParkedShuttleRecord>();
                else
                    _indexBroken = true;
            }
        }
        catch (Exception e)
        {
            // A corrupt index must not be treated as empty and later overwritten:
            // flag it and refuse to park/retrieve until it is fixed (e.g. by an admin).
            _sawmill.Error($"Failed to read the parked shuttles index; parking is disabled until it is repaired: {e}");
            _indexBroken = true;
            list = new List<ParkedShuttleRecord>();
        }

        if (!_indexBroken)
            PruneMissingFiles(list);

        _indexCache = list;
        return list;
    }

    private void PruneMissingFiles(List<ParkedShuttleRecord> list)
    {
        var pruned = false;

        for (var i = list.Count - 1; i >= 0; i--)
        {
            var entry = list[i];
            if (entry == null || string.IsNullOrEmpty(entry.Id) || !_resourceManager.UserData.Exists(ShuttleFilePath(entry.Id)))
            {
                _sawmill.Warning($"Removing stale parked shuttle record '{entry?.Id}' from the index because its file is missing.");
                list.RemoveAt(i);
                pruned = true;
            }
        }

        if (pruned)
            SaveIndex(list);
    }

    private bool SaveIndex(List<ParkedShuttleRecord> index)
    {
        if (_indexBroken)
        {
            _sawmill.Error("Refusing to overwrite the parked shuttles index: it failed to load and may be corrupt.");
            return false;
        }

        try
        {
            EnsureParkingDirectory();
            var json = JsonSerializer.Serialize(index, JsonOptions);
            _resourceManager.UserData.WriteAllText(IndexPath, json);
            return true;
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to write the parked shuttles index: {e}");
            return false;
        }
    }

    private void TryDeleteFile(ResPath path)
    {
        try
        {
            _resourceManager.UserData.Delete(path);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Failed to delete {path}: {e}");
        }
    }

    private sealed class ParkedShuttleRecord
    {
        public string Id { get; set; } = string.Empty;
        public string? OwnerUserId { get; set; }
        public string? OwnerName { get; set; }
        public string? ShuttleName { get; set; }
        public string? ShuttleNameSuffix { get; set; }
        public bool PurchasedWithVoucher { get; set; }
        public string? SavedAtUtc { get; set; }
        public List<string> AccessTags { get; set; } = new();
        public string? VesselPrototypeId { get; set; }
        public string? StationName { get; set; }
    }

    #endregion
}
