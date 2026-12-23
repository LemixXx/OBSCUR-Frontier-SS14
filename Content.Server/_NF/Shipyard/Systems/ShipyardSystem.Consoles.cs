using Content.Server.Access.Systems;
using Content.Server.Popups;
using Content.Server.Radio.EntitySystems;
using Content.Server._NF.Bank;
using Content.Server._NF.Shipyard.Components;
using Content.Server._NF.ShuttleRecords;
using Content.Shared._NF.Bank.Components;
using Content.Shared._NF.Shipyard;
using Content.Shared._NF.Shipyard.Events;
using Content.Shared._NF.Shipyard.BUI;
using Content.Shared._NF.Shipyard.Prototypes;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Ghost;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Content.Shared.Radio;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using Content.Server.Administration.Logs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Server.Maps;
using Content.Shared.StationRecords;
using Content.Server.Chat.Systems;
using Content.Server.Mind;
using Content.Server.Preferences.Managers;
using Content.Server.StationRecords;
using Content.Server.StationRecords.Systems;
using Content.Shared.Database;
using Content.Shared.Preferences;
using Content.Server.Shuttles.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Content.Server._NF.Station.Components;
using System.Text.RegularExpressions;
using Content.Shared.UserInterface;
using Robust.Shared.Audio.Systems;
using Content.Shared.Access;
using Content.Shared._NF.Bank.BUI;
using Content.Shared._NF.ShuttleRecords;
using Content.Server.StationEvents.Components;
using Content.Shared._NF.CCVar;
using Content.Shared.Forensics.Components;
using Robust.Server.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared._NF.Whitelist.Components;
using System.Numerics;

namespace Content.Server._NF.Shipyard.Systems;

public sealed partial class ShipyardSystem : SharedShipyardSystem
{
    [Dependency] private IAdminLogManager _adminLogger = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IServerPreferencesManager _prefManager = default!;
    [Dependency] private AccessSystem _accessSystem = default!;
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private RadioSystem _radio = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private BankSystem _bank = default!;
    [Dependency] private IdCardSystem _idSystem = default!;
    [Dependency] private StationRecordsSystem _records = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private ShuttleRecordsSystem _shuttleRecordsSystem = default!;
    [Dependency] private IEntityManager _entityManager = default!;

    private static readonly Regex DeedRegex = new(@"\s*\([^()]*\)");

    // Vessel currently selected in each console's list, used to report dock fit in the UI state.
    private readonly Dictionary<EntityUid, ProtoId<VesselPrototype>> _selectedVessels = new();

    // Client content packs exclude Maps/, so the server sends the selected vessel's map YAML
    // (deflated + base64) in the console state and the client loads the preview from it.
    private readonly Dictionary<ResPath, string> _previewMapCache = new();

    // Cached base dock fit per console: which station docks the selected vessel can use,
    // ignoring live occupancy/anchored state (those are applied on top in BuildDockStates).
    private sealed class DockFitCache
    {
        public required ProtoId<VesselPrototype> Vessel;
        public required Dictionary<EntityUid, ShipyardDockStatus> BaseStatuses;
        // Wave H: best fitting docking pose per station dock (for the ghost outline).
        public Dictionary<EntityUid, CandidateFit> Candidates = new();
        public List<Vector2> CandidateOutline = new();
        public Vector2 CandidateAabbCenter;
        public Vector2 CandidateAabbSize;
    }

    private sealed class CandidateFit
    {
        public required Vector2 Position;
        public required float AngleTheta;
        public List<Vector2> DockPositions = new();
    }

    private readonly Dictionary<EntityUid, DockFitCache> _dockFitCache = new();
    private readonly Dictionary<EntityUid, TimeSpan> _lastDockFitCompute = new();

    public void InitializeConsole()
    {

    }

    private void RefundPurchase(EntityUid player, VesselPrototype vessel, bool voucherUsed, ShipyardVoucherComponent? voucher)
    {
        if (voucherUsed)
            voucher!.RedemptionsLeft++;
        else
            _bank.TryBankDeposit(player, vessel.Price);
    }

    private void OnPurchaseMessage(EntityUid shipyardConsoleUid, ShipyardConsoleComponent component, ShipyardConsolePurchaseMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (component.TargetIdSlot.ContainerSlot?.ContainedEntity is not { Valid: true } targetId)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-idcard"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        TryComp<IdCardComponent>(targetId, out var idCard);
        TryComp<ShipyardVoucherComponent>(targetId, out var voucher);
        if (idCard is null && voucher is null)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-idcard"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (TryComp<NFIDChipComponent>(targetId, out var _))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-borg-chip"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (HasComp<ShuttleDeedComponent>(targetId))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-already-deeded"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (TryComp<AccessReaderComponent>(shipyardConsoleUid, out var accessReaderComponent) && !_access.IsAllowed(player, shipyardConsoleUid, accessReaderComponent))
        {
            ConsolePopup(player, Loc.GetString("comms-console-permission-denied"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (!_prototypeManager.TryIndex(args.Vessel, out var vessel))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-invalid-vessel", ("vessel", args.Vessel)));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        ShuttleAtmospherePrototype? atmosphere = null;
        if (args.Atmosphere != null && !_prototypeManager.TryIndex(args.Atmosphere, out atmosphere))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-invalid-atmosphere", ("atmosphere", args.Atmosphere)));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (!GetAvailableShuttles(shipyardConsoleUid, targetId: targetId).available.Contains(vessel.ID))
        {
            PlayDenySound(player, shipyardConsoleUid, component);
            _adminLogger.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(player):player} tried to purchase a vessel that was never available.");
            return;
        }

        // Shared faction/tier pool limit (VesselTierLimits): refuse before any
        // money or voucher redemption moves.
        if (_vesselTier.TryGetTierLimit(args.Vessel, out var tierLimit))
        {
            RefreshTierUsageCache();
            var usedInPool = _tierUsage.GetValueOrDefault(TierPoolKey(tierLimit));
            if (usedInPool >= tierLimit.Limit)
            {
                ConsolePopup(player, Loc.GetString("shipyard-console-tier-limited"));
                PlayDenySound(player, shipyardConsoleUid, component);
                _adminLogger.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(player):player} tried to purchase {vessel.ID} over the shared tier limit ({usedInPool}/{tierLimit.Limit}).");
                return;
            }
        }

        var name = vessel.Name;
        if (vessel.Price <= 0)
            return;

        if (_station.GetOwningStation(shipyardConsoleUid) is not { Valid: true } station)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-invalid-station"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        if (!TryComp<BankAccountComponent>(player, out var bank))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-bank"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        // The vessel being bought must match the one selected for this console
        // (the client selects first, then confirms; dock fit is computed for the selection).
        if (!_selectedVessels.TryGetValue(shipyardConsoleUid, out var selectedVesselForPurchase)
            || selectedVesselForPurchase.Id != vessel.ID)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-dock-required"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        // The chosen docking port must belong to a grid of this station, checked before any money moves.
        EntityUid? requiredDockUid = null;

        if (args.Dock != null)
        {
            var dockEntity = GetEntity(args.Dock.Value);

            if (TryComp<DockingComponent>(dockEntity, out _)
                && TryComp<StationDataComponent>(station, out var dockStationData))
            {
                var stationGrids = dockStationData.Grids;
                var dockGridUid = Transform(dockEntity).GridUid;

                if (dockGridUid != null && stationGrids.Contains(dockGridUid.Value))
                    requiredDockUid = dockEntity;
            }
        }

        if (requiredDockUid == null)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-dock-required"));
            PlayDenySound(player, shipyardConsoleUid, component);
            return;
        }

        // Wave H: authoritative pre-check BEFORE any money/voucher moves. The fit is
        // recomputed for the exact chosen dock against a fresh temporary copy of the
        // vessel (not the cached UI fit), so a stale/bypassed client still gets a
        // concrete rejection popup and nothing is charged.
        if (!TryValidatePurchaseDock(station, vessel.ShuttlePath, requiredDockUid, out var dockErrorKey))
        {
            ConsolePopup(player, Loc.GetString(dockErrorKey));
            PlayDenySound(player, shipyardConsoleUid, component);
            _adminLogger.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(player):player} tried to purchase {vessel.ID} at a dock that cannot be used ({dockErrorKey}).");
            // Drop the possibly-stale fit cache and recompute so the refreshed map
            // shows the real state of this port instead of the old Available marker.
            ComputeDockFitCache(shipyardConsoleUid, args.Vessel);
            RefreshState(shipyardConsoleUid, bank.Balance, true, null, 0, targetId, (ShipyardConsoleUiKey)args.UiKey, false, player);
            return;
        }

        // Keep track of whether or not a voucher was used.
        // TODO: voucher purchase should be done in a separate function.
        bool voucherUsed = false;
        if (voucher is not null)
        {
            if (voucher!.RedemptionsLeft <= 0)
            {
                ConsolePopup(player, Loc.GetString("shipyard-console-no-voucher-redemptions"));
                PlayDenySound(player, shipyardConsoleUid, component);
                if (voucher!.DestroyOnEmpty)
                {
                    QueueDel(targetId);
                }
                return;
            }
            else if (voucher!.ConsoleType != (ShipyardConsoleUiKey)args.UiKey)
            {
                ConsolePopup(player, Loc.GetString("shipyard-console-invalid-voucher-type"));
                PlayDenySound(player, shipyardConsoleUid, component);
                return;
            }
            voucher.RedemptionsLeft--;
            voucherUsed = true;
        }
        else
        {
            if (!_bank.TryBankWithdraw(player, vessel.Price))
            {
                ConsolePopup(player, Loc.GetString("cargo-console-insufficient-funds", ("cost", vessel.Price)));
                PlayDenySound(player, shipyardConsoleUid, component);
                return;
            }
        }

        if (!TryPurchaseShuttle(station, vessel.ShuttlePath, out var shuttleUidOut, atmosphere, requiredDockUid.Value))
        {
            // The purchase failed after payment (e.g. the shuttle does not fit the chosen dock):
            // refund the money / voucher redemption instead of keeping it.
            RefundPurchase(player, vessel, voucherUsed, voucher);

            ConsolePopup(player, Loc.GetString("shipyard-console-dock-unavailable"));
            PlayDenySound(player, shipyardConsoleUid, component);
            RefreshState(shipyardConsoleUid, bank.Balance, true, null, 0, targetId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
            return;
        }

        var shuttleUid = shuttleUidOut.Value;
        EntityUid? shuttleStation = null;
        ShuttleDeedComponent? deedShuttle = null;
        var sellValue = 0;

        // Everything after payment is wrapped: on any failure the shuttle (and its station,
        // if one was created) is deleted and the payment is refunded via RefundPurchase.
        try
        {
        if (!TryComp<ShuttleComponent>(shuttleUid, out var shuttle))
        {
            QueueDel(shuttleUid);
            RefundPurchase(player, vessel, voucherUsed, voucher);
            ConsolePopup(player, Loc.GetString("shipyard-console-purchase-failed"));
            PlayDenySound(player, shipyardConsoleUid, component);
            RefreshState(shipyardConsoleUid, bank.Balance, true, null, 0, targetId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
            return;
        }
        // setting up any stations if we have a matching game map prototype to allow late joins directly onto the vessel
        if (_prototypeManager.TryIndex<GameMapPrototype>(vessel.ID, out var stationProto)
            && stationProto.Stations.TryGetValue(vessel.ID, out var stationConfig))
        {
            List<EntityUid> gridUids = new()
            {
                shuttleUid
            };
            shuttleStation = _station.InitializeNewStation(stationConfig, gridUids);
            name = Name(shuttleStation.Value);

            var vesselInfo = EnsureComp<ExtraShuttleInformationComponent>(shuttleStation.Value);
            vesselInfo.Vessel = vessel.ID;
        }

        if (TryComp<AccessComponent>(targetId, out var newCap))
        {
            var newAccess = newCap.Tags.ToList();
            newAccess.AddRange(component.NewAccessLevels);
            _accessSystem.TrySetTags(targetId, newAccess, newCap);
        }

        var deedID = EnsureComp<ShuttleDeedComponent>(targetId);

        var shuttleOwner = Name(player).Trim();
        AssignShuttleDeedProperties((targetId, deedID), shuttleUid, name, shuttleOwner, voucherUsed);

        deedShuttle = EnsureComp<ShuttleDeedComponent>(shuttleUid);
        AssignShuttleDeedProperties((shuttleUid, deedShuttle), shuttleUid, name, shuttleOwner, voucherUsed);

        if (!voucherUsed && component.NewJobTitle != null && !HasComp<PreventShipyardTitleOverwriteComponent>(args.Actor))
        {
            _idSystem.TryChangeJobTitle(targetId, Loc.GetString(component.NewJobTitle), idCard, player);
        }

        // The following block of code is entirely to do with trying to sanely handle moving records from station to station.
        // it is ass.
        // This probably shouldnt be messed with further until station records themselves become more robust
        // and not entirely dependent upon linking ID card entity to station records key lookups
        // its just bad

        var stationList = EntityQueryEnumerator<StationRecordsComponent>();

        if (TryComp<StationRecordKeyStorageComponent>(targetId, out var keyStorage)
            && shuttleStation != null
            && keyStorage.Key != null)
        {
            bool recSuccess = false;
            while (stationList.MoveNext(out var stationUid, out var stationRecComp))
            {
                if (!_records.TryGetRecord<GeneralStationRecord>(keyStorage.Key.Value, out var record))
                    continue;

                //_records.RemoveRecord(keyStorage.Key.Value);
                _records.AddRecordEntry(shuttleStation.Value, record);
                recSuccess = true;
                break;
            }

            if (!recSuccess
                && _mind.TryGetMind(player, out var mindUid, out var mindComp)
                && mindComp.UserId != null
                && _prefManager.GetPreferences(mindComp.UserId.Value).SelectedCharacter is HumanoidCharacterProfile profile)
            {
                TryComp<FingerprintComponent>(player, out var fingerprintComponent);
                TryComp<DnaComponent>(player, out var dnaComponent);
                TryComp<StationRecordsComponent>(shuttleStation, out var stationRec);
                _records.CreateGeneralRecord(shuttleStation.Value, targetId, profile.Name, profile.Age, profile.Species, profile.Gender, $"Captain", fingerprintComponent!.Fingerprint, dnaComponent!.DNA, profile, stationRec!);
            }
        }
        if (shuttleStation != null)
            _records.Synchronize(shuttleStation.Value);
        _records.Synchronize(station);

        EntityManager.AddComponents(shuttleUid, vessel.AddComponents);

        // Ensure cleanup on ship sale
        EnsureComp<LinkedLifecycleGridParentComponent>(shuttleUid);

        sellValue = 0;
        if (!voucherUsed)
        {
            // Get the price of the ship
            if (TryComp<ShuttleDeedComponent>(targetId, out var deed))
                sellValue = (int)_pricing.AppraiseGrid((EntityUid)(deed?.ShuttleUid!), LacksPreserveOnSaleComp);

            // Adjust for taxes
            sellValue = CalculateShipResaleValue((shipyardConsoleUid, component), sellValue);
        }

        SendPurchaseMessage(shipyardConsoleUid, player, name, component.ShipyardChannel, secret: false);
        if (component.SecretShipyardChannel is { } secretChannel)
            SendPurchaseMessage(shipyardConsoleUid, player, name, secretChannel, secret: true);

        PlayConfirmSound(player, shipyardConsoleUid, component);
        var atmosphereLog = atmosphere != null ? $" with atmosphere {atmosphere.ID}" : "";
        if (voucherUsed)
            _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low, $"{ToPrettyString(player):actor} used {ToPrettyString(targetId)} to purchase shuttle {ToPrettyString(shuttleUid)}{atmosphereLog} with a voucher via {ToPrettyString(shipyardConsoleUid)}");
        else
            _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low, $"{ToPrettyString(player):actor} used {ToPrettyString(targetId)} to purchase shuttle {ToPrettyString(shuttleUid)}{atmosphereLog} for {vessel.Price} credits via {ToPrettyString(shipyardConsoleUid)}");

        // Adding the record to the shuttle records system makes them eligible to be copied.
        // Can be set on the component of the shipyard.
        if (component.CanTransferDeed)
        {
            _shuttleRecordsSystem.AddRecord(
                new ShuttleRecord(
                    name: deedShuttle!.ShuttleName ?? "",
                    suffix: deedShuttle.ShuttleNameSuffix ?? "",
                    ownerName: shuttleOwner,
                    entityUid: EntityManager.GetNetEntity(shuttleUid),
                    purchasedWithVoucher: voucherUsed,
                    purchasePrice: (uint)vessel.Price,
                    vesselPrototypeId: vessel.ID
                )
            );
        }
        }
        catch (Exception e)
        {
            _sawmill.Error($"Shipyard purchase post-processing failed for {ToPrettyString(player):entity}: {e}");
            _adminLogger.Add(LogType.Action, LogImpact.High,
                $"{ToPrettyString(player):actor}'s purchase of {vessel.ID} failed after payment and was refunded.");

            if (shuttleStation != null)
                _station.DeleteStation(shuttleStation.Value);

            QueueDel(shuttleUid);
            RemComp<ShuttleDeedComponent>(targetId);
            RefundPurchase(player, vessel, voucherUsed, voucher);

            ConsolePopup(player, Loc.GetString("shipyard-console-purchase-failed"));
            PlayDenySound(player, shipyardConsoleUid, component);
            RefreshState(shipyardConsoleUid, bank.Balance, true, null, 0, targetId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
            return;
        }

        RefreshState(shipyardConsoleUid, bank.Balance, true, name, sellValue, targetId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
    }

    private void TryParseShuttleName(ShuttleDeedComponent deed, string name)
    {
        // The logic behind this is: if a name part fits the requirements, it is the required part. Otherwise it's the name.
        // This may cause problems but ONLY when renaming a ship. It will still display properly regardless of this.
        var nameParts = name.Split(' ');

        var hasSuffix = nameParts.Length > 1 && nameParts.Last().Length < ShuttleDeedComponent.MaxSuffixLength && nameParts.Last().Contains('-');
        deed.ShuttleNameSuffix = hasSuffix ? nameParts.Last() : null;
        deed.ShuttleName = String.Join(" ", nameParts.SkipLast(hasSuffix ? 1 : 0));
    }

    public void OnSellMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleSellMessage args)
    {

        if (args.Actor is not { Valid: true } player)
            return;

        if (component.TargetIdSlot.ContainerSlot?.ContainedEntity is not { Valid: true } targetId)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-idcard"));
            PlayDenySound(player, uid, component);
            return;
        }

        TryComp<IdCardComponent>(targetId, out var idCard);
        TryComp<ShipyardVoucherComponent>(targetId, out var voucher);
        if (idCard is null && voucher is null)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-idcard"));
            PlayDenySound(player, uid, component);
            return;
        }

        if (TryComp<AccessReaderComponent>(uid, out var sellAccessReader) && !_access.IsAllowed(player, uid, sellAccessReader))
        {
            ConsolePopup(player, Loc.GetString("comms-console-permission-denied"));
            PlayDenySound(player, uid, component);
            return;
        }

        if (!TryComp<ShuttleDeedComponent>(targetId, out var deed) || deed.ShuttleUid is not { Valid: true } shuttleUid)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-deed"));
            PlayDenySound(player, uid, component);
            return;
        }

        bool voucherUsed = deed.PurchasedWithVoucher;

        if (!TryComp<BankAccountComponent>(player, out var bank))
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-no-bank"));
            PlayDenySound(player, uid, component);
            return;
        }

        if (_station.GetOwningStation(uid) is not { Valid: true } stationUid)
        {
            ConsolePopup(player, Loc.GetString("shipyard-console-invalid-station"));
            PlayDenySound(player, uid, component);
            return;
        }

        if (_station.GetOwningStation(shuttleUid) is { Valid: true } shuttleStation
            && TryComp<StationRecordKeyStorageComponent>(targetId, out var keyStorage)
            && keyStorage.Key != null
            && keyStorage.Key.Value.OriginStation == shuttleStation
            && _records.TryGetRecord<GeneralStationRecord>(keyStorage.Key.Value, out var record))
        {
            //_records.RemoveRecord(keyStorage.Key.Value);
            _records.AddRecordEntry(stationUid, record);
            _records.Synchronize(stationUid);
        }

        var shuttleName = ToPrettyString(shuttleUid); // Grab the name before it gets 1984'd
        var shuttleNetEntity = _entityManager.GetNetEntity(shuttleUid); // same with the netEntity for shuttle records

        // Check for shipyard blacklisting components
        var disableSaleQuery = GetEntityQuery<ShipyardSellConditionComponent>();
        var xformQuery = GetEntityQuery<TransformComponent>();
        var disableSaleMsg = FindDisableShipyardSaleObjects(shuttleUid, (ShipyardConsoleUiKey)args.UiKey, disableSaleQuery, xformQuery);
        if (disableSaleMsg != null)
        {
            ConsolePopup(player, Loc.GetString(disableSaleMsg));
            PlayDenySound(player, uid, component);
            return;
        }

        var saleResult = TrySellShuttle(stationUid, shuttleUid, uid, out var bill);
        if (saleResult.Error != ShipyardSaleError.Success)
        {
            switch (saleResult.Error)
            {
                case ShipyardSaleError.Undocked:
                    ConsolePopup(player, Loc.GetString("shipyard-console-sale-not-docked"));
                    break;
                case ShipyardSaleError.OrganicsAboard:
                    ConsolePopup(player, Loc.GetString("shipyard-console-sale-organic-aboard", ("name", saleResult.OrganicName ?? "Somebody")));
                    break;
                case ShipyardSaleError.InvalidShip:
                    ConsolePopup(player, Loc.GetString("shipyard-console-sale-invalid-ship"));
                    break;
                default:
                    ConsolePopup(player, Loc.GetString("shipyard-console-sale-unknown-reason", ("reason", saleResult.Error.ToString())));
                    break;
            }
            PlayDenySound(player, uid, component);
            return;
        }

        // Update shuttle records
        _shuttleRecordsSystem.TrySetSaleTime(shuttleNetEntity);

        RemComp<ShuttleDeedComponent>(targetId);

        if (!voucherUsed)
        {
            if (!component.IgnoreBaseSaleRate)
                bill = (int)(bill * _baseSaleRate);

            int originalBill = bill;
            foreach (var (account, taxCoeff) in component.TaxAccounts)
            {
                var tax = CalculateSalesTax(originalBill, taxCoeff);
                _bank.TrySectorDeposit(account, tax, LedgerEntryType.BlackMarketShipyardTax);
                bill -= tax;
            }
            bill = int.Max(0, bill);

            _bank.TryBankDeposit(player, bill);
            PlayConfirmSound(player, uid, component);
        }

        var name = GetFullName(deed);
        SendSellMessage(uid, deed.ShuttleOwner!, name, component.ShipyardChannel, player, secret: false);
        if (component.SecretShipyardChannel is { } secretChannel)
            SendSellMessage(uid, deed.ShuttleOwner!, name, secretChannel, player, secret: true);

        EntityUid? refreshId = targetId;

        if (voucherUsed)
            _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low, $"{ToPrettyString(player):actor} used {ToPrettyString(targetId)} to sell {shuttleName} (purchased with voucher) via {ToPrettyString(uid)}");
        else
            _adminLogger.Add(LogType.ShipYardUsage, LogImpact.Low, $"{ToPrettyString(player):actor} used {ToPrettyString(targetId)} to sell {shuttleName} for {bill} credits via {ToPrettyString(uid)}");

        // No uses on the voucher left, destroy it.
        if (voucher != null
            && voucher!.RedemptionsLeft <= 0
            && voucher!.DestroyOnEmpty)
        {
            QueueDel(targetId);
            refreshId = null;
        }

        RefreshState(uid, bank.Balance, true, null, 0, refreshId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
    }

    private void OnConsoleUIOpened(EntityUid uid, ShipyardConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (!component.Initialized)
            return;

        // kind of cursed. We need to update the UI when an Id is entered, but the UI needs to know the player characters bank account.
        if (!TryComp<ActivatableUIComponent>(uid, out var uiComp) || uiComp.Key == null)
            return;

        if (args.Actor is not { Valid: true } player)
            return;

        //      mayhaps re-enable this later for HoS/SA
        //        var station = _station.GetOwningStation(uid);

        if (!TryComp<BankAccountComponent>(player, out var bank))
            return;

        var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;

        if (TryComp<ShuttleDeedComponent>(targetId, out var deed))
        {
            // A parked deed has ShuttleUid == null but ParkedShuttleId set; it must not be cleaned up.
            if (string.IsNullOrEmpty(deed!.ParkedShuttleId) && deed.ShuttleUid != null && Deleted(deed.ShuttleUid))
            {
                RemComp<ShuttleDeedComponent>(targetId!.Value);
                return;
            }
        }

        var voucherUsed = HasComp<ShipyardVoucherComponent>(targetId);

        int sellValue = 0;
        if (deed?.ShuttleUid != null)
        {
            sellValue = (int)_pricing.AppraiseGrid((EntityUid)(deed?.ShuttleUid!), LacksPreserveOnSaleComp);
            sellValue = CalculateShipResaleValue((uid, component), sellValue);
        }

        var fullName = deed != null ? GetFullName(deed) : null;
        RefreshState(uid, bank.Balance, true, fullName, sellValue, targetId, (ShipyardConsoleUiKey)args.UiKey, voucherUsed, player);
    }

    private void ConsolePopup(EntityUid uid, string text)
    {
        _popup.PopupEntity(text, uid);
    }

    private void SendPurchaseMessage(EntityUid uid, EntityUid player, string name, string shipyardChannel, bool secret)
    {
        var channel = _prototypeManager.Index<RadioChannelPrototype>(shipyardChannel);

        if (secret)
        {
            _radio.SendRadioMessage(uid, Loc.GetString("shipyard-console-docking-secret"), channel, uid);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("shipyard-console-docking-secret"), InGameICChatType.Speak, true);
        }
        else
        {
            _radio.SendRadioMessage(uid, Loc.GetString("shipyard-console-docking", ("owner", player), ("vessel", name)), channel, uid);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("shipyard-console-docking", ("owner", player!), ("vessel", name)), InGameICChatType.Speak, true);
        }
    }

    private void SendSellMessage(EntityUid uid, string? player, string name, string shipyardChannel, EntityUid seller, bool secret)
    {
        var channel = _prototypeManager.Index<RadioChannelPrototype>(shipyardChannel);

        if (secret)
        {
            _radio.SendRadioMessage(uid, Loc.GetString("shipyard-console-leaving-secret"), channel, uid);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("shipyard-console-leaving-secret"), InGameICChatType.Speak, true);
        }
        else
        {
            _radio.SendRadioMessage(uid, Loc.GetString("shipyard-console-leaving", ("owner", player!), ("vessel", name!), ("player", seller)), channel, uid);
            _chat.TrySendInGameICMessage(uid, Loc.GetString("shipyard-console-leaving", ("owner", player!), ("vessel", name!), ("player", seller)), InGameICChatType.Speak, true);
        }
    }

    private void PlayDenySound(EntityUid playerUid, EntityUid consoleUid, ShipyardConsoleComponent component)
    {
        if (_timing.CurTime >= component.NextDenySoundTime)
        {
            component.NextDenySoundTime = _timing.CurTime + component.DenySoundDelay;
            _audio.PlayPvs(_audio.ResolveSound(component.ErrorSound), consoleUid);
        }
    }

    private void PlayConfirmSound(EntityUid playerUid, EntityUid consoleUid, ShipyardConsoleComponent component)
    {
        _audio.PlayEntity(component.ConfirmSound, playerUid, consoleUid);
    }

    private void OnItemSlotChanged(EntityUid uid, ShipyardConsoleComponent component, ContainerModifiedMessage args)
    {
        if (!component.Initialized)
            return;

        if (args.Container.ID != component.TargetIdSlot.ID)
            return;

        // Dock fit was computed for the previous card's available vessels; drop the selection.
        _selectedVessels.Remove(uid);
        _dockFitCache.Remove(uid);
        _lastDockFitCompute.Remove(uid);

        // kind of cursed. We need to update the UI when an Id is entered, but the UI needs to know the player characters bank account.
        if (!TryComp<ActivatableUIComponent>(uid, out var uiComp) || uiComp.Key == null)
            return;

        var uiUsers = _ui.GetActors(uid, uiComp.Key);

        foreach (var user in uiUsers)
        {
            if (user is not { Valid: true } player)
                continue;

            if (!TryComp<BankAccountComponent>(player, out var bank))
                continue;

            var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;

            if (TryComp<ShuttleDeedComponent>(targetId, out var deed))
            {
                // A parked deed has ShuttleUid == null but ParkedShuttleId set; it must not be cleaned up.
                if (string.IsNullOrEmpty(deed!.ParkedShuttleId) && deed.ShuttleUid != null && Deleted(deed.ShuttleUid))
                {
                    RemComp<ShuttleDeedComponent>(targetId!.Value);
                    continue;
                }
            }

            var voucherUsed = HasComp<ShipyardVoucherComponent>(targetId);

            int sellValue = 0;
            if (deed?.ShuttleUid != null)
            {
                sellValue = (int)_pricing.AppraiseGrid(deed.ShuttleUid.Value, LacksPreserveOnSaleComp);
                sellValue = CalculateShipResaleValue((uid, component), sellValue);
            }

            var fullName = deed != null ? GetFullName(deed) : null;
            RefreshState(uid,
                bank.Balance,
                true,
                fullName,
                sellValue,
                targetId,
                (ShipyardConsoleUiKey)uiComp.Key,
                voucherUsed,
                player);

        }
    }

    /// <summary>
    /// Looks for a living, sapient being aboard a particular entity.
    /// </summary>
    /// <param name="uid">The entity to search (e.g. a shuttle, a station)</param>
    /// <param name="mobQuery">A query to get the MobState from an entity</param>
    /// <param name="xformQuery">A query to get the transform component of an entity</param>
    /// <returns>The name of the sapient being if one was found, null otherwise.</returns>
    public string? FoundOrganics(EntityUid uid, EntityQuery<MobStateComponent> mobQuery, EntityQuery<TransformComponent> xformQuery)
    {
        var xform = xformQuery.GetComponent(uid);
        var childEnumerator = xform.ChildEnumerator;

        while (childEnumerator.MoveNext(out var child))
        {
            // Ghosts don't stop a ship sale.
            if (HasComp<GhostComponent>(child))
                continue;

            // Check if we have a player entity that's either still around or alive and may come back
            if (_mind.TryGetMind(child, out _, out var mindComp)
                && (mindComp.UserId != null && _player.ValidSessionId(mindComp.UserId.Value)
                || !_mind.IsCharacterDeadPhysically(mindComp)))
            {
                return Name(child);
            }
            else
            {
                var charName = FoundOrganics(child, mobQuery, xformQuery);
                if (charName != null)
                    return charName;
            }
        }

        return null;
    }

    /// <summary>
    /// Looks for any entities marked as preventing sale on a shuttle
    /// </summary>
    /// <param name="shuttle">The entity to search (e.g. a shuttle, a station)</param>
    /// <param name="key">The UI key of the current shipyard console. Used to see if the shipyard should ignore this check</param>
    /// <param name="disableSaleQuery">A query to get any marked objects from an entity</param>
    /// <param name="xformQuery">A query to get the transform component of an entity</param>
    /// <returns>The reason that a shuttle should be blocked from sale, null otherwise.</returns>
    public string? FindDisableShipyardSaleObjects(EntityUid shuttle, ShipyardConsoleUiKey key, EntityQuery<ShipyardSellConditionComponent> disableSaleQuery, EntityQuery<TransformComponent> xformQuery)
    {
        var xform = xformQuery.GetComponent(shuttle);
        var childEnumerator = xform.ChildEnumerator;

        while (childEnumerator.MoveNext(out var child))
        {
            if (disableSaleQuery.TryGetComponent(child, out var disableSale)
                && disableSale.BlockSale is true
                && !disableSale.AllowedShipyardTypes.Contains(key))
            {
                return disableSale.Reason ?? "shipyard-console-fallback-prevent-sale";
            }
        }

        return null;
    }

    private struct IDShipAccesses
    {
        public IReadOnlyCollection<ProtoId<AccessLevelPrototype>> Tags;
        public IReadOnlyCollection<ProtoId<AccessGroupPrototype>> Groups;
    }

    /// <summary>
    ///   Returns all shuttle prototype IDs the given shipyard console can offer.
    /// </summary>
    public (List<string> available, List<string> unavailable) GetAvailableShuttles(EntityUid uid, ShipyardConsoleUiKey? key = null,
        ShipyardListingComponent? listing = null, EntityUid? targetId = null)
    {
        var available = new List<string>();
        var unavailable = new List<string>();

        if (key == null && TryComp<UserInterfaceComponent>(uid, out var ui))
        {
            // Try to find a ui key that is an instance of the shipyard console ui key
            foreach (var (k, v) in ui.Actors)
            {
                if (k is ShipyardConsoleUiKey shipyardKey)
                {
                    key = shipyardKey;
                    break;
                }
            }
        }

        // No listing provided, try to get the current one from the console being used as a default.
        if (listing is null)
            TryComp(uid, out listing);

        // Construct access set from input type (voucher or ID card)
        IDShipAccesses accesses;
        bool initialHasAccess = true;
        if (TryComp<ShipyardVoucherComponent>(targetId, out var voucher))
        {
            if (voucher.ConsoleType == key)
            {
                accesses.Tags = voucher.Access;
                accesses.Groups = voucher.AccessGroups;
            }
            else
            {
                accesses.Tags = new HashSet<ProtoId<AccessLevelPrototype>>();
                accesses.Groups = new HashSet<ProtoId<AccessGroupPrototype>>();
                initialHasAccess = false;
            }
        }
        else if (TryComp<AccessComponent>(targetId, out var accessComponent))
        {
            accesses.Tags = accessComponent.Tags;
            accesses.Groups = accessComponent.Groups;
        }
        else
        {
            accesses.Tags = new HashSet<ProtoId<AccessLevelPrototype>>();
            accesses.Groups = new HashSet<ProtoId<AccessGroupPrototype>>();
        }

        foreach (var vessel in _prototypeManager.EnumeratePrototypes<VesselPrototype>())
        {
            bool hasAccess = initialHasAccess;
            // If the vessel needs access to be bought, check the user's access.
            if (!string.IsNullOrEmpty(vessel.Access))
            {
                hasAccess = false;
                // Check tags
                if (accesses.Tags.Contains(vessel.Access))
                    hasAccess = true;

                // Check each group if we haven't found access already.
                if (!hasAccess)
                {
                    foreach (var groupId in accesses.Groups)
                    {
                        var groupProto = _prototypeManager.Index(groupId);
                        if (groupProto?.Tags.Contains(vessel.Access) ?? false)
                        {
                            hasAccess = true;
                            break;
                        }
                    }
                }
            }

            // Check that the listing contains the shuttle or that the shuttle is in the group that the console is looking for
            if (listing?.Shuttles.Contains(vessel.ID) ?? false ||
                key != null && key != ShipyardConsoleUiKey.Custom &&
                vessel.Group == key)
            {
                if (hasAccess)
                    available.Add(vessel.ID);
                else
                    unavailable.Add(vessel.ID);
            }
        }

        return (available, unavailable);
    }

    private List<ProtoId<ShuttleAtmospherePrototype>>? GetAvailableAtmospheres()
    {
        if (!_configManager.GetCVar(NFCCVars.ShipyardCustomAtmos))
            return null;
        return _prototypeManager.EnumeratePrototypes<ShuttleAtmospherePrototype>()
            .Select(proto => new ProtoId<ShuttleAtmospherePrototype>(proto.ID))
            .ToList();
    }

    private void OnShipyardConsoleShutdown(EntityUid uid, ShipyardConsoleComponent component, ComponentShutdown args)
    {
        _selectedVessels.Remove(uid);
        _dockFitCache.Remove(uid);
        _lastDockFitCompute.Remove(uid);
    }

    private void OnSelectVesselMessage(EntityUid uid, ShipyardConsoleComponent component, ShipyardConsoleSelectVesselMessage args)
    {
        if (args.Actor is not { Valid: true } player)
            return;

        if (TryComp<AccessReaderComponent>(uid, out var selectAccessReader) && !_access.IsAllowed(player, uid, selectAccessReader))
        {
            ConsolePopup(player, Loc.GetString("comms-console-permission-denied"));
            PlayDenySound(player, uid, component);
            _sawmill.Warning($"{ToPrettyString(player):entity} tried to select a vessel without console access at {ToPrettyString(uid):entity}.");
            return;
        }

        var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;

        if (!GetAvailableShuttles(uid, (ShipyardConsoleUiKey)args.UiKey, targetId: targetId).available.Contains(args.Vessel.Id))
        {
            _sawmill.Warning($"{ToPrettyString(player):entity} tried to select unavailable vessel {args.Vessel} at {ToPrettyString(uid):entity}.");
            return;
        }

        var vessel = args.Vessel;
        var alreadySelected = _selectedVessels.TryGetValue(uid, out var currentSelection) && currentSelection.Id == vessel.Id;
        _selectedVessels[uid] = vessel;

        var cacheValid = _dockFitCache.TryGetValue(uid, out var fitCache) && fitCache.Vessel.Id == vessel.Id;

        // The temporary-grid fit computation is the expensive part: only run it when the
        // selection changed or no valid cache exists, throttled to once per 0.3s per console.
        if (!alreadySelected || !cacheValid)
        {
            var now = _timing.CurTime;
            var throttled = cacheValid
                            && _lastDockFitCompute.TryGetValue(uid, out var lastCompute)
                            && now - lastCompute < TimeSpan.FromSeconds(0.3);

            if (!throttled)
            {
                _lastDockFitCompute[uid] = now;
                ComputeDockFitCache(uid, vessel);
            }
        }

        RefreshUiForActor(uid, component, player, (ShipyardConsoleUiKey)args.UiKey);
    }

    /// <summary>
    /// Computes (once per selection) the base fit status of every station dock for the given vessel:
    /// Available / TooLarge / TypeMismatch / Unavailable, ignoring live occupancy and anchored state.
    /// The temporary shuttle copy lives on its own map, deleted in finally.
    /// </summary>
    private void ComputeDockFitCache(EntityUid consoleUid, ProtoId<VesselPrototype> vessel)
    {
        var baseStatuses = new Dictionary<EntityUid, ShipyardDockStatus>();
        var candidates = new Dictionary<EntityUid, CandidateFit>();
        var candidateOutline = new List<Vector2>();
        var candidateAabbCenter = Vector2.Zero;
        var candidateAabbSize = Vector2.Zero;

        void Store()
        {
            _dockFitCache[consoleUid] = new DockFitCache
            {
                Vessel = vessel,
                BaseStatuses = baseStatuses,
                Candidates = candidates,
                CandidateOutline = candidateOutline,
                CandidateAabbCenter = candidateAabbCenter,
                CandidateAabbSize = candidateAabbSize,
            };
        }

        if (_station.GetOwningStation(consoleUid) is not { Valid: true } stationUid
            || !TryComp<StationDataComponent>(stationUid, out var stationData))
        {
            Store();
            return;
        }

        var stationGrids = stationData.Grids;
        var gridUids = stationGrids.ToList();

        var stationDocks = new List<Entity<DockingComponent>>();
        var dockGrids = new Dictionary<EntityUid, EntityUid>();

        foreach (var gridUid in gridUids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
            {
                stationDocks.Add(dock);
                dockGrids[dock.Owner] = gridUid;
            }
        }

        if (stationDocks.Count == 0)
        {
            Store();
            return;
        }

        if (!_prototypeManager.TryIndex(vessel, out var vesselProto))
        {
            _sawmill.Warning($"Dock fit check: vessel prototype {vessel} not found for console {ToPrettyString(consoleUid):entity}.");

            foreach (var dock in stationDocks)
                baseStatuses[dock.Owner] = ShipyardDockStatus.Unavailable;

            Store();
            return;
        }

        MapId tempMap = default;
        EntityUid? tempGrid = null;
        var computed = false;

        try
        {
            if (TryLoadTemporaryShuttle(vesselProto.ShuttlePath, out tempMap, out tempGrid))
            {
                var shuttleDocks = _docking.GetDocks(tempGrid.Value);
                var fittingDocks = new HashSet<EntityUid>();

                foreach (var gridUid in gridUids)
                {
                    foreach (var config in _docking.GetAllDockingConfigs(tempGrid.Value, gridUid))
                    {
                        foreach (var pair in config.Docks)
                            fittingDocks.Add(pair.DockBUid);
                    }
                }

                // Wave H: best pose per fitting station dock (ghost on the shipyard map).
                // GetDockingConfigForDock picks the same best config the real purchase
                // docking (TryFTLDockToDock) would use for that exact dock.
                foreach (var dock in stationDocks)
                {
                    if (!fittingDocks.Contains(dock.Owner)
                        || !dockGrids.TryGetValue(dock.Owner, out var dockGrid))
                    {
                        continue;
                    }

                    var config = _docking.GetDockingConfigForDock(tempGrid.Value, dockGrid, dock.Owner);

                    if (config == null)
                        continue;

                    var fit = new CandidateFit
                    {
                        Position = config.Coordinates.Position,
                        AngleTheta = (float) config.Angle.Theta,
                    };

                    foreach (var shuttleDock in shuttleDocks)
                    {
                        if (!TryComp<TransformComponent>(shuttleDock.Owner, out var sdXform))
                            continue;

                        // Candidate-local dock position -> dock-grid local pose.
                        fit.DockPositions.Add(config.Angle.RotateVec(sdXform.LocalPosition) + config.Coordinates.Position);
                    }

                    candidates[dock.Owner] = fit;
                }

                // Wave H: candidate silhouette (boundary edges in candidate-local
                // coordinates) + AABB fallback, computed once from the temp grid.
                if (TryComp<MapGridComponent>(tempGrid.Value, out var tempGridComp))
                {
                    candidateAabbCenter = tempGridComp.LocalAABB.Center;
                    candidateAabbSize = new Vector2(tempGridComp.LocalAABB.Width, tempGridComp.LocalAABB.Height);
                    candidateOutline = ComputeLocalOutline(tempGrid.Value, tempGridComp);
                }

                foreach (var dock in stationDocks)
                {
                    if (fittingDocks.Contains(dock.Owner))
                        baseStatuses[dock.Owner] = ShipyardDockStatus.Available;
                    else if (shuttleDocks.Count == 0)
                        baseStatuses[dock.Owner] = ShipyardDockStatus.Unavailable;
                    else if (!shuttleDocks.Any(sd => (sd.Comp.DockType & dock.Comp.DockType) != DockType.None))
                        baseStatuses[dock.Owner] = ShipyardDockStatus.TypeMismatch;
                    else
                        baseStatuses[dock.Owner] = ShipyardDockStatus.TooLarge;
                }

                computed = true;
            }
        }
        catch (Exception e)
        {
            _sawmill.Error($"Dock fit check for vessel {vessel} failed: {e}");
        }
        finally
        {
            if (tempGrid != null)
                _map.DeleteMap(tempMap);
        }

        if (!computed)
        {
            foreach (var dock in stationDocks)
                baseStatuses[dock.Owner] = ShipyardDockStatus.Unavailable;
        }

        Store();
    }

    /// <summary>
    ///     Wave H: boundary outline edges (endpoint pairs) of a grid in its own local
    ///     coordinates -- the same decomposition the client mass-scanner map uses.
    /// </summary>
    private List<Vector2> ComputeLocalOutline(EntityUid gridUid, MapGridComponent gridComp)
    {
        var edges = new List<Vector2>();
        var indices = new HashSet<Vector2i>();
        var list = new List<Vector2i>();

        var enumerator = _map.GetAllTilesEnumerator(gridUid, gridComp);

        while (enumerator.MoveNext(out var tileRef))
        {
            var index = tileRef.Value.GridIndices;
            indices.Add(index);
            list.Add(index);
        }

        var ts = gridComp.TileSize;

        void AddEdge(Vector2 a, Vector2 b)
        {
            edges.Add(a);
            edges.Add(b);
        }

        foreach (var index in list)
        {
            var bl = new Vector2(index.X * ts, index.Y * ts);
            var br = bl + new Vector2(ts, 0f);
            var tr = bl + new Vector2(ts, ts);
            var tl = bl + new Vector2(0f, ts);

            if (!indices.Contains(index + new Vector2i(0, -1)))
                AddEdge(bl, br);
            if (!indices.Contains(index + new Vector2i(1, 0)))
                AddEdge(br, tr);
            if (!indices.Contains(index + new Vector2i(0, 1)))
                AddEdge(tr, tl);
            if (!indices.Contains(index + new Vector2i(-1, 0)))
                AddEdge(tl, bl);
        }

        return edges;
    }

    private void RefreshUiForActor(EntityUid uid, ShipyardConsoleComponent component, EntityUid player, ShipyardConsoleUiKey uiKey)
    {
        var targetId = component.TargetIdSlot.ContainerSlot?.ContainedEntity;

        ShuttleDeedComponent? deed = null;

        if (TryComp<ShuttleDeedComponent>(targetId, out var deedComp))
        {
            deed = deedComp;

            // Same parked-deed guard as in OnConsoleUIOpened.
            if (string.IsNullOrEmpty(deed.ParkedShuttleId) && deed.ShuttleUid != null && Deleted(deed.ShuttleUid))
            {
                RemComp<ShuttleDeedComponent>(targetId!.Value);
                deed = null;
            }
        }

        var balance = TryComp<BankAccountComponent>(player, out var bank) ? bank.Balance : 0;
        var voucherUsed = HasComp<ShipyardVoucherComponent>(targetId);

        var sellValue = 0;
        if (deed?.ShuttleUid is { } deedShuttleUid && Exists(deedShuttleUid))
        {
            sellValue = (int)_pricing.AppraiseGrid(deedShuttleUid, LacksPreserveOnSaleComp);
            sellValue = CalculateShipResaleValue((uid, component), sellValue);
        }

        RefreshState(uid, balance, true, deed != null ? GetFullName(deed) : null, sellValue, targetId, uiKey, voucherUsed, player);
    }

    /// <summary>
    /// Builds the list of station docking ports shown in the console, with a fit status
    /// for the currently selected vessel (if any).
    /// </summary>
    public List<ShipyardDockState> BuildDockStates(EntityUid consoleUid, ProtoId<VesselPrototype>? selectedVessel)
    {
        var states = new List<ShipyardDockState>();

        if (_station.GetOwningStation(consoleUid) is not { Valid: true } stationUid)
            return states;

        if (!TryComp<StationDataComponent>(stationUid, out var stationData))
            return states;

        var stationGrids = stationData.Grids;
        var gridUids = stationGrids.ToList();

        var entries = new List<(EntityUid Uid, DockingComponent Comp, string BaseLabel, EntityUid GridUid, Vector2 LocalPosition, float LocalRotationTheta, bool IsStationDock)>();

        foreach (var gridUid in gridUids)
        {
            foreach (var dock in _docking.GetDocks(gridUid))
            {
                var comp = dock.Comp;
                var baseLabel = comp.Name != null ? Loc.GetString(comp.Name) : Name(dock.Owner);
                var localPosition = Vector2.Zero;
                var localRotationTheta = 0f;

                if (TryComp<TransformComponent>(dock.Owner, out var dockXform))
                {
                    localPosition = dockXform.LocalPosition;
                    localRotationTheta = (float) dockXform.LocalRotation.Theta;
                }

                entries.Add((dock.Owner, comp, baseLabel, gridUid, localPosition, localRotationTheta, true));
            }
        }

        // Wave H: grids merely docked to a station grid (e.g. a freshly purchased
        // shuttle, which never enters StationData.Grids) are shown on the map with
        // their ports as display-only context, so bought shuttles are visible.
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
                var comp = dock.Comp;
                var baseLabel = comp.Name != null ? Loc.GetString(comp.Name) : Name(dock.Owner);
                var localPosition = Vector2.Zero;
                var localRotationTheta = 0f;

                if (TryComp<TransformComponent>(dock.Owner, out var dockXform))
                {
                    localPosition = dockXform.LocalPosition;
                    localRotationTheta = (float) dockXform.LocalRotation.Theta;
                }

                entries.Add((dock.Owner, comp, baseLabel, gridUid, localPosition, localRotationTheta, false));
            }
        }

        entries.Sort((a, b) =>
        {
            var byLabel = string.Compare(a.BaseLabel, b.BaseLabel, StringComparison.OrdinalIgnoreCase);
            return byLabel != 0 ? byLabel : a.Uid.CompareTo(b.Uid);
        });

        // Base fit statuses come from the cache computed on vessel selection (no grid loads here);
        // live anchored/occupied state is overlaid per dock below.
        DockFitCache? fitCache = null;

        if (selectedVessel != null
            && _dockFitCache.TryGetValue(consoleUid, out var cachedFit)
            && cachedFit.Vessel.Id == selectedVessel.Value.Id)
            fitCache = cachedFit;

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
                // Display-only port of a docked (purchased) grid: never purchasable.
                status = comp.DockedWith != null
                    ? ShipyardDockStatus.Occupied
                    : ShipyardDockStatus.Unavailable;
            }
            else if (TryComp<TransformComponent>(dockUid, out var dockXform) && !dockXform.Anchored)
                status = ShipyardDockStatus.Unavailable;
            else if (comp.DockedWith != null)
                status = ShipyardDockStatus.Occupied;
            else if (selectedVessel == null)
                status = ShipyardDockStatus.Available;
            else if (fitCache == null)
                status = ShipyardDockStatus.Unavailable;
            else if (fitCache.BaseStatuses.TryGetValue(dockUid, out var baseStatus))
                status = baseStatus;
            else
                status = ShipyardDockStatus.TooLarge;

            // Wave H: ghost candidate pose for this station dock (selected vessel).
            CandidateFit? candidate = null;

            if (isStationDock
                && fitCache != null
                && fitCache.Candidates.TryGetValue(dockUid, out var foundCandidate))
            {
                candidate = foundCandidate;
            }

            states.Add(new ShipyardDockState(
                _entityManager.GetNetEntity(dockUid),
                label,
                status,
                _entityManager.GetNetEntity(dockGridUid),
                dockLocalPosition,
                dockLocalRotationTheta,
                isDisplayOnly: !isStationDock,
                hasCandidateFit: candidate != null,
                candidatePosition: candidate?.Position ?? Vector2.Zero,
                candidateAngleTheta: candidate?.AngleTheta ?? 0f,
                candidateAabbCenter: fitCache?.CandidateAabbCenter ?? Vector2.Zero,
                candidateAabbSize: fitCache?.CandidateAabbSize ?? Vector2.Zero,
                candidateOutline: candidate != null ? fitCache!.CandidateOutline : null,
                candidateDockPositions: candidate?.DockPositions));
        }

        return states;
    }

    private string? GetPreviewMapData(ProtoId<VesselPrototype>? vesselId)
    {
        if (vesselId is not { } id || !_prototypeManager.TryIndex(id, out var vessel))
            return null;

        var path = vessel.ShuttlePath;
        if (_previewMapCache.TryGetValue(path, out var cached))
            return cached;

        try
        {
            if (!_resourceManager.TryContentFileRead(path, out var stream))
            {
                _sawmill.Warning($"Shipyard preview: could not read map {path}.");
                return null;
            }

            using (stream)
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var yaml = reader.ReadToEnd();
                var raw = Encoding.UTF8.GetBytes(yaml);
                using var output = new MemoryStream();
                using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
                {
                    deflate.Write(raw, 0, raw.Length);
                }

                var data = Convert.ToBase64String(output.ToArray());
                _previewMapCache[path] = data;
                return data;
            }
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Shipyard preview: could not pack map {path}: {e.Message}");
            return null;
        }
    }

    private void RefreshState(EntityUid uid, int balance, bool access, string? shipDeed, int shipSellValue, EntityUid? targetId, ShipyardConsoleUiKey uiKey, bool freeListings, EntityUid? actor = null)
    {
        ProtoId<VesselPrototype>? selectedVesselOrNull = _selectedVessels.TryGetValue(uid, out var selectedVessel)
            ? selectedVessel
            : (ProtoId<VesselPrototype>?)null;

        var prototypes = GetAvailableShuttles(uid, uiKey, targetId: targetId);

        var newState = new ShipyardConsoleInterfaceState(
            balance,
            access,
            shipDeed,
            shipSellValue,
            targetId.HasValue,
            ((byte)uiKey),
            prototypes,
            uiKey.ToString(),
            freeListings,
            CalculateSellRate(uid),
            GetAvailableAtmospheres(),
            BuildDockStates(uid, selectedVesselOrNull),
            selectedVesselOrNull,
            GetPreviewMapData(selectedVesselOrNull),
            BuildHudCatalog(targetId, prototypes),
            BuildOwnedShuttleState(uid, uiKey, targetId, actor, balance));

        _ui.SetUiState(uid, uiKey, newState);
    }

    #region Deed Assignment
    void AssignShuttleDeedProperties(Entity<ShuttleDeedComponent> deed, EntityUid? shuttleUid, string? shuttleName, string? shuttleOwner, bool purchasedWithVoucher)
    {
        deed.Comp.ShuttleUid = shuttleUid;
        TryParseShuttleName(deed.Comp, shuttleName!);
        deed.Comp.ShuttleOwner = shuttleOwner;
        deed.Comp.PurchasedWithVoucher = purchasedWithVoucher;
        deed.Comp.ParkedShuttleId = null;
        Dirty(deed);
    }

    private void OnInitDeedSpawner(EntityUid uid, StationDeedSpawnerComponent component, MapInitEvent args)
    {
        if (!HasComp<IdCardComponent>(uid)) // Test if the deed on an ID
            return;

        var xform = Transform(uid); // Get the grid the card is on
        if (xform.GridUid == null)
            return;

        if (!TryComp<ShuttleDeedComponent>(xform.GridUid.Value, out var shuttleDeed) || !TryComp<ShuttleComponent>(xform.GridUid.Value, out var shuttle) || !HasComp<TransformComponent>(xform.GridUid.Value) || shuttle == null || ShipyardMap == null)
            return;

        var output = DeedRegex.Replace($"{shuttleDeed.ShuttleOwner}", ""); // Removes content inside parentheses along with parentheses and a preceding space
        _idSystem.TryChangeFullName(uid, output); // Update the card with owner name

        var deedID = EnsureComp<ShuttleDeedComponent>(uid);
        AssignShuttleDeedProperties((uid, deedID), shuttleDeed.ShuttleUid, shuttleDeed.ShuttleName, shuttleDeed.ShuttleOwner, shuttleDeed.PurchasedWithVoucher);
    }
    #endregion

    #region Ship Pricing
    // Calculates the sell rate of a given shipyard console
    private float CalculateSellRate(Entity<ShipyardConsoleComponent?> console)
    {
        if (!Resolve(console, ref console.Comp))
            return 0.0f;

        var taxRate = 0.0f;
        foreach (var taxAccount in console.Comp.TaxAccounts)
        {
            taxRate += taxAccount.Value;
        }
        taxRate = 1.0f - taxRate;  // Return the value minus the taxes

        if (console.Comp.IgnoreBaseSaleRate)
            return taxRate;
        else
            return _baseSaleRate * taxRate;
    }

    private int CalculateShipResaleValue(Entity<ShipyardConsoleComponent?> console, int baseAppraisal)
    {
        if (!Resolve(console, ref console.Comp))
            return 0;

        int resaleValue = baseAppraisal;
        if (!console.Comp.IgnoreBaseSaleRate)
            resaleValue = (int)(_baseSaleRate * resaleValue);

        resaleValue -= CalculateTotalSalesTax(console.Comp, resaleValue);
        return resaleValue;
    }

    // Calculates total sales tax over all accounts.
    private int CalculateTotalSalesTax(ShipyardConsoleComponent component, int sellValue)
    {
        int salesTax = 0;
        foreach (var (account, taxCoeff) in component.TaxAccounts)
            salesTax += CalculateSalesTax(sellValue, taxCoeff);
        return salesTax;
    }

    // Calculates sales tax for a particular account.
    private int CalculateSalesTax(int sellValue, float taxRate)
    {
        if (float.IsFinite(taxRate) && taxRate > 0f)
            return (int)(sellValue * taxRate);
        return 0;
    }
    #endregion Ship Pricing
}
