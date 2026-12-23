using System.Numerics;
using Content.Server._NF.Station.Components;
using Content.Server.Shuttles.Components;
using Content.Shared._Crescent.DroneControl;
using Content.Shared._Crescent.ShipShields;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._NF.Shipyard.Prototypes;
using Content.Shared.Popups;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Content.Shared.Station.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server.Shuttles.Systems;

/// <summary>
///     Tactical HUD snapshot (telemetry + sector objects) and ShuttleHudCommandMessage
///     handling for the shuttle console. All commands are validated server-side:
///     console pilot, power/anchor/access via CanUseShuttleConsole, finite vectors,
///     same map and ownership of the manipulated grid/docks.
/// </summary>
public sealed partial class ShuttleConsoleSystem
{
    [Dependency] private DockingSystem _docking = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private RadarConsoleSystem _radarConsole = default!;

    private const float HudTickInterval = 0.2f; // 5 Hz UI refresh while a console is open
    private const float HudScanIntervalSeconds = 0.75f;
    private const float HudDefaultScanRadius = 20000f;
    private const float HudMarkerMaxDistance = 20000f;
    private const int HudMaxObjects = 256;
    private const int HudMaxDockBatch = 64;

    private float _hudTickTimer;

    private void InitializeHud()
    {
        Subs.BuiEvents<ShuttleConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<ShuttleHudCommandMessage>(OnShuttleHudCommand);
        });
    }

    /// <summary>Periodic 5 Hz refresh of open shuttle consoles (telemetry/objects move).</summary>
    private void HudTick(float frameTime)
    {
        _hudTickTimer -= frameTime;
        if (_hudTickTimer > 0f)
            return;

        _hudTickTimer = HudTickInterval;

        var query = AllEntityQuery<ShuttleConsoleComponent>();
        while (query.MoveNext(out var consoleUid, out _))
        {
            if (!_ui.HasUi(consoleUid, ShuttleConsoleUiKey.Key))
                continue;

            UpdateConsoleUi(consoleUid);
        }
    }

    // --- HudState assembly ---

    private ShuttleHudState BuildHudState(EntityUid consoleUid, EntityUid? gridUid)
    {
        var hud = EnsureComp<ShuttleHudConsoleComponent>(consoleUid);
        var state = new ShuttleHudState
        {
            BssSync = hud.BssSync,
            Marker = hud.Marker,
            MarkerVisible = hud.MarkerVisible,
        };

        // Drop a stale selected target (deleted entity) and clear the radar marker with it.
        if (hud.SelectedTarget is { } selected)
        {
            if (Exists(selected))
            {
                state.SelectedTarget = GetNetEntity(selected);
            }
            else
            {
                hud.SelectedTarget = null;
                if (TryComp<RadarConsoleComponent>(consoleUid, out var radar) && radar.TargetEntity == selected)
                {
                    _radarConsole.ClearTarget((consoleUid, radar));
                    _radarConsole.SetHideTarget((consoleUid, radar), true);
                }
            }
        }

        if (gridUid is not { } grid || !Exists(grid))
            return state;

        var gridXform = Transform(grid);
        var ownPos = _transform.GetWorldPosition(grid);
        if (!IsFinite(ownPos))
            ownPos = Vector2.Zero;

        state.Telemetry = BuildHudTelemetry(grid, gridXform, ownPos);
        state.HasIffConsole = HudTryFindIffConsole(grid, out _);
        if (TryComp<IFFComponent>(grid, out var gridIff))
            state.IffActive = (gridIff.Flags & IFFFlags.HideLabel) == IFFFlags.None;
        state.Objects = BuildHudObjects(consoleUid, grid, hud, ownPos, gridXform);
        state.MarkerDistance = hud.Marker is { } marker && IsFinite(marker)
            ? (float)Vector2.Distance(ownPos, marker)
            : 0f;

        var apComp = CompOrNull<AutopilotComponent>(grid);
        state.HasAutopilotTarget = apComp?.HasTarget ?? false;
        state.AutopilotFollowTarget = apComp is { HasTarget: true, TargetGrid: not null };
        state.AutopilotActive = apComp != null && apComp.Status == AutopilotStatus.Active;
        state.AutopilotCanEngage = _autopilot.CanEngage(grid, out var canEngageReason);
        state.AutopilotDistance = apComp?.DistanceToTarget ?? 0f;
        state.AutopilotThreat = apComp?.ThreatLevel ?? 0f;

        if (apComp != null && apComp.Status == AutopilotStatus.Failed && !string.IsNullOrEmpty(apComp.FailReason))
        {
            state.AutopilotReason = Loc.TryGetString($"shuttle-hud-autopilot-fail-{apComp.FailReason}", out var failText)
                ? failText
                : Loc.GetString("shuttle-hud-autopilot-failed-generic");
        }
        else if (!string.IsNullOrEmpty(hud.LastAutopilotDenial))
        {
            state.AutopilotReason = hud.LastAutopilotDenial;
        }
        else if (!state.AutopilotCanEngage && !string.IsNullOrEmpty(canEngageReason)
                 && Loc.TryGetString($"shuttle-hud-autopilot-denied-{canEngageReason}", out var deniedText))
        {
            // The ship cannot engage right now (no thrust, docked, in FTL...):
            // say why instead of leaving the toggle looking dead.
            state.AutopilotReason = deniedText;
        }

        return state;
    }

    private ShuttleHudTelemetry BuildHudTelemetry(EntityUid gridUid, TransformComponent gridXform, Vector2 ownPos)
    {
        var telemetry = new ShuttleHudTelemetry
        {
            Position = ownPos,
            TimeSeconds = (float)_timing.CurTime.TotalSeconds,
        };

        if (!float.IsFinite(telemetry.TimeSeconds))
            telemetry.TimeSeconds = 0f;

        if (TryComp<PhysicsComponent>(gridUid, out var physics))
        {
            telemetry.LinearVelocity = FiniteVector(physics.LinearVelocity);
            telemetry.LinearSpeed = float.IsFinite(telemetry.LinearVelocity.Length())
                ? telemetry.LinearVelocity.Length()
                : 0f;
            telemetry.AngularVelocity = float.IsFinite(physics.AngularVelocity) ? physics.AngularVelocity : 0f;
        }

        var heading = (float)_transform.GetWorldRotation(gridUid).Degrees % 360f;
        if (heading < 0f)
            heading += 360f;
        telemetry.HeadingDegrees = float.IsFinite(heading) ? heading : 0f;

        telemetry.ShipName = HudGetShipName(gridUid);
        telemetry.ClassId = HudGetVesselId(gridUid) ?? string.Empty;
        telemetry.SectorName = HudGetSectorName(gridUid, gridXform);

        var shield = GetShieldState(gridUid);
        telemetry.HasShield = shield.HasShield;
        telemetry.ShieldOnline = shield.Online;
        telemetry.ShieldPercent = float.IsFinite(shield.Percent) ? Math.Clamp(shield.Percent, 0f, 1f) : 0f;

        return telemetry;
    }

    private string HudGetShipName(EntityUid gridUid)
    {
        if (TryComp<ShuttleDeedComponent>(gridUid, out var deed))
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(deed.ShuttleName) && deed.ShuttleName != "Unknown")
                parts.Add(deed.ShuttleName);
            if (!string.IsNullOrWhiteSpace(deed.ShuttleNameSuffix))
                parts.Add(deed.ShuttleNameSuffix);
            if (parts.Count > 0)
                return string.Join(' ', parts);
        }

        var name = MetaData(gridUid).EntityName;
        if (!string.IsNullOrWhiteSpace(name))
            return name;

        var station = HudGetStation(gridUid);
        return station != null ? MetaData(station.Value).EntityName : string.Empty;
    }

    private string HudGetSectorName(EntityUid gridUid, TransformComponent gridXform)
    {
        var station = HudGetStation(gridUid);
        if (station != null)
        {
            var stationName = MetaData(station.Value).EntityName;
            if (!string.IsNullOrWhiteSpace(stationName))
                return stationName;
        }

        if (gridXform.MapUid is { } mapUid && Exists(mapUid))
        {
            var mapName = MetaData(mapUid).EntityName;
            if (!string.IsNullOrWhiteSpace(mapName))
                return mapName;
        }

        var stationInMap = _station.GetStationInMap(gridXform.MapID);
        return stationInMap != null ? MetaData(stationInMap.Value).EntityName : string.Empty;
    }

    // --- sector objects ---

    private float HudGetScanRadius(EntityUid consoleUid)
    {
        if (TryComp<RadarConsoleComponent>(consoleUid, out var radar)
            && radar.MaxIffRange is { } maxRange
            && float.IsFinite(maxRange)
            && maxRange > 0f)
        {
            return maxRange;
        }

        return HudDefaultScanRadius;
    }

    private List<ShuttleHudObject> BuildHudObjects(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudConsoleComponent hud,
        Vector2 ownPos,
        TransformComponent gridXform)
    {
        if (gridXform.MapUid is not { } mapUid || !Exists(mapUid))
            return new List<ShuttleHudObject>();

        var now = _timing.CurTime;
        var stale = hud.CachedGridUid != gridUid
            || hud.CachedMapId != gridXform.MapID
            || hud.NextScanTime <= now;

        if (stale)
        {
            hud.CachedObjects = ScanHudObjects(consoleUid, gridUid, ownPos, gridXform, mapUid);
            hud.NextScanTime = now + TimeSpan.FromSeconds(HudScanIntervalSeconds);
            hud.CachedGridUid = gridUid;
            hud.CachedMapId = gridXform.MapID;
        }

        var selectedNet = hud.SelectedTarget != null && Exists(hud.SelectedTarget.Value)
            ? GetNetEntity(hud.SelectedTarget.Value)
            : (NetEntity?)null;
        var mapNet = GetNetEntity(mapUid);
        var result = new List<ShuttleHudObject>(Math.Min(hud.CachedObjects.Count, HudMaxObjects));

        foreach (var obj in hud.CachedObjects)
        {
            if (!HudResolveNetEntity(obj.Entity, out var entityUid))
                continue;

            var pos = _transform.GetWorldPosition(entityUid);
            if (!IsFinite(pos))
                continue;

            // Live-update dynamic fields from the cached classification snapshot.
            obj.Coordinates = new NetCoordinates(mapNet, pos);
            obj.Distance = (float)Vector2.Distance(ownPos, pos);
            obj.Velocity = TryComp<PhysicsComponent>(entityUid, out var physics)
                ? FiniteVector(physics.LinearVelocity)
                : Vector2.Zero;
            obj.Selected = selectedNet != null && obj.Entity == selectedNet.Value;

            result.Add(obj);
        }

        result.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        if (result.Count > HudMaxObjects)
            result.RemoveRange(HudMaxObjects, result.Count - HudMaxObjects);

        return result;
    }

    private List<ShuttleHudObject> ScanHudObjects(
        EntityUid consoleUid,
        EntityUid ownGridUid,
        Vector2 ownPos,
        TransformComponent ownXform,
        EntityUid mapUid)
    {
        var radius = HudGetScanRadius(consoleUid);
        var results = new List<ShuttleHudObject>();
        var ownStation = HudGetStation(ownGridUid);
        var ownDeedOwner = HudGetDeedOwner(ownGridUid);

        var grids = new List<Entity<MapGridComponent>>();
        var box = new Box2(ownPos - new Vector2(radius), ownPos + new Vector2(radius));
        _mapSystem.FindGridsIntersecting(ownXform.MapID, box, ref grids, approx: true, includeMap: false);

        foreach (var grid in grids)
        {
            var otherUid = grid.Owner;
            if (TerminatingOrDeleted(otherUid))
                continue;

            var isSelf = otherUid == ownGridUid;

            // Never leak hidden IFF grids (Hide/HideLabel) of other ships to the client.
            IFFComponent? iff = null;
            if (!isSelf && TryComp<IFFComponent>(otherUid, out var otherIff))
            {
                iff = otherIff;
                if ((iff.Flags & (IFFFlags.Hide | IFFFlags.HideLabel)) != IFFFlags.None)
                    continue;
            }

            var pos = _transform.GetWorldPosition(otherUid);
            if (!IsFinite(pos))
                continue;

            var distance = (float)Vector2.Distance(ownPos, pos);
            if (!isSelf && distance > radius)
                continue;

            var station = HudGetStation(otherUid);
            var deedOwner = HudGetDeedOwner(otherUid);
            var vesselId = HudGetVesselId(otherUid);
            var label = _shuttle.GetIFFLabel(otherUid, self: isSelf) ?? string.Empty;
            var relation = HudGetRelation(otherUid, isSelf, station, ownStation, deedOwner, ownDeedOwner, vesselId);

            var obj = new ShuttleHudObject
            {
                Entity = GetNetEntity(otherUid),
                Name = label,
                Detail = !string.IsNullOrWhiteSpace(deedOwner) && deedOwner != "Unknown"
                    ? deedOwner
                    : HudGetVesselName(vesselId),
                ClassId = vesselId ?? string.Empty,
                Kind = HudClassifyGrid(otherUid, isSelf, station),
                Relation = relation,
                Color = isSelf
                    ? IFFComponent.SelfColor
                    : iff != null
                        ? iff.Color
                        : HudColorForRelation(relation),
                Coordinates = new NetCoordinates(GetNetEntity(mapUid), pos),
                Velocity = TryComp<PhysicsComponent>(otherUid, out var physics)
                    ? FiniteVector(physics.LinearVelocity)
                    : Vector2.Zero,
                Distance = distance,
                Targetable = !isSelf,
            };

            if (station != null && station.Value != otherUid)
            {
                obj.Group = GetNetEntity(station.Value);
                obj.GroupName = MetaData(station.Value).EntityName;
            }
            else
            {
                obj.Group = GetNetEntity(otherUid);
                obj.GroupName = label;
            }

            results.Add(obj);
        }

        // FTL beacons are plain entities, not grids: surface them as navigable objects too.
        var beaconQuery = AllEntityQuery<FTLBeaconComponent, TransformComponent>();
        while (beaconQuery.MoveNext(out var beaconUid, out _, out var beaconXform))
        {
            if (beaconXform.MapID != ownXform.MapID || TerminatingOrDeleted(beaconUid))
                continue;

            var beaconPos = _transform.GetWorldPosition(beaconXform);
            if (!IsFinite(beaconPos))
                continue;

            var beaconDistance = (float)Vector2.Distance(ownPos, beaconPos);
            if (beaconDistance > radius)
                continue;

            var beaconGrid = beaconXform.GridUid;
            results.Add(new ShuttleHudObject
            {
                Entity = GetNetEntity(beaconUid),
                Name = MetaData(beaconUid).EntityName,
                Kind = ShuttleHudObjectKind.Beacon,
                Relation = beaconGrid == ownGridUid ? ShuttleHudRelation.Self : ShuttleHudRelation.Neutral,
                Color = IFFComponent.IFFColor,
                Coordinates = new NetCoordinates(GetNetEntity(mapUid), beaconPos),
                Distance = beaconDistance,
                Targetable = true,
                Group = beaconGrid != null ? GetNetEntity(beaconGrid.Value) : null,
                GroupName = beaconGrid != null ? MetaData(beaconGrid.Value).EntityName : string.Empty,
            });
        }

        results.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        if (results.Count > HudMaxObjects)
            results.RemoveRange(HudMaxObjects, results.Count - HudMaxObjects);

        return results;
    }

    private ShuttleHudObjectKind HudClassifyGrid(
        EntityUid gridUid,
        bool isSelf,
        EntityUid? stationUid)
    {
        var meta = MetaData(gridUid);
        var haystack = $"{meta.EntityName} {meta.EntityPrototype?.ID ?? string.Empty}".ToLowerInvariant();

        if (haystack.Contains("planet"))
            return ShuttleHudObjectKind.Planet;
        if (haystack.Contains("asteroid"))
            return ShuttleHudObjectKind.Asteroid;
        if (stationUid != null && HudIsStationGrid(gridUid, stationUid.Value))
            return ShuttleHudObjectKind.Station;
        if (haystack.Contains("fuel"))
            return ShuttleHudObjectKind.Fuel;
        if (HasComp<DroneControlComponent>(gridUid))
            return ShuttleHudObjectKind.Drone;
        if (stationUid != null)
            return ShuttleHudObjectKind.Outpost;
        if (!HasComp<ShuttleComponent>(gridUid))
            return ShuttleHudObjectKind.Debris;

        return ShuttleHudObjectKind.Ship;
    }

    private bool HudIsStationGrid(EntityUid gridUid, EntityUid stationUid)
    {
        if (!TryComp<StationDataComponent>(stationUid, out var data) || data.Grids.Count == 0)
            return false;

        if (data.Grids.Count == 1)
        {
            var grids = data.Grids;
            return grids.Contains(gridUid);
        }

        EntityUid? largest = null;
        var largestSize = -1f;
        foreach (var member in data.Grids)
        {
            if (!TryComp<MapGridComponent>(member, out var memberGrid))
                continue;

            var size = memberGrid.LocalAABB.Size.LengthSquared();
            if (size > largestSize)
            {
                largestSize = size;
                largest = member;
            }
        }

        return largest == gridUid;
    }

    private ShuttleHudRelation HudGetRelation(
        EntityUid gridUid,
        bool isSelf,
        EntityUid? stationUid,
        EntityUid? ownStationUid,
        string? deedOwner,
        string? ownDeedOwner,
        string? vesselId)
    {
        if (isSelf)
            return ShuttleHudRelation.Self;

        if (stationUid != null && ownStationUid != null && stationUid.Value == ownStationUid.Value)
            return ShuttleHudRelation.Ally;

        if (!string.IsNullOrEmpty(vesselId)
            && _proto.TryIndex<VesselPrototype>(vesselId, out var vessel)
            && vessel != null
            && (vessel.Classes.Contains(VesselClass.Syndicate) || vessel.Classes.Contains(VesselClass.Pirate)))
        {
            return ShuttleHudRelation.Hostile;
        }

        if (!string.IsNullOrEmpty(deedOwner) && !string.IsNullOrEmpty(ownDeedOwner) && deedOwner == ownDeedOwner)
            return ShuttleHudRelation.Ally;

        if (TryComp<IFFComponent>(gridUid, out var iff) && iff.ServiceFlags != ServiceFlags.None)
            return ShuttleHudRelation.Neutral;

        if (stationUid != null)
            return ShuttleHudRelation.Neutral;

        return ShuttleHudRelation.Unaffiliated;
    }

    private static Color HudColorForRelation(ShuttleHudRelation relation)
    {
        return relation switch
        {
            ShuttleHudRelation.Self => IFFComponent.SelfColor,
            ShuttleHudRelation.Ally => Color.Cyan,
            ShuttleHudRelation.Hostile => Color.Red,
            ShuttleHudRelation.Neutral => Color.Gold,
            _ => Color.LightGray,
        };
    }

    // --- shared helpers ---

    private EntityUid? HudGetStation(EntityUid gridUid)
    {
        if (!Exists(gridUid) || !HasComp<TransformComponent>(gridUid))
            return null;

        var station = _station.GetOwningStation(gridUid);
        return station is { Valid: true } ? station : null;
    }

    private string? HudGetDeedOwner(EntityUid gridUid)
    {
        return TryComp<ShuttleDeedComponent>(gridUid, out var deed)
            && !string.IsNullOrWhiteSpace(deed.ShuttleOwner)
            ? deed.ShuttleOwner
            : null;
    }

    private string? HudGetVesselId(EntityUid gridUid)
    {
        if (TryComp<ExtraShuttleInformationComponent>(gridUid, out var extra) && extra.Vessel is { } vessel)
            return vessel.Id;

        var station = HudGetStation(gridUid);
        if (station != null
            && TryComp<ExtraShuttleInformationComponent>(station.Value, out var stationExtra)
            && stationExtra.Vessel is { } stationVessel)
        {
            return stationVessel.Id;
        }

        return null;
    }

    private string HudGetVesselName(string? vesselId)
    {
        if (string.IsNullOrEmpty(vesselId))
            return string.Empty;

        return _proto.TryIndex<VesselPrototype>(vesselId, out var vessel) && vessel != null
            && !string.IsNullOrEmpty(vessel.Name)
            ? vessel.Name
            : vesselId;
    }

    private bool HudResolveNetEntity(NetEntity? netEntity, out EntityUid uid)
    {
        uid = EntityUid.Invalid;
        if (netEntity == null || netEntity.Value == NetEntity.Invalid)
            return false;

        if (!TryGetEntity(netEntity.Value, out var resolved) || resolved is not { } entityUid)
            return false;

        if (!Exists(entityUid))
            return false;

        uid = entityUid;
        return true;
    }

    private EntityUid HudResolveTargetGrid(EntityUid targetUid)
    {
        if (HasComp<MapGridComponent>(targetUid))
            return targetUid;

        return Transform(targetUid).GridUid ?? targetUid;
    }

    private static bool IsFinite(Vector2 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y);
    }

    private static Vector2 FiniteVector(Vector2 value)
    {
        return IsFinite(value) ? value : Vector2.Zero;
    }

    private void HudPopup(EntityUid consoleUid, EntityUid actor, string locKey)
    {
        if (actor == EntityUid.Invalid || !Exists(actor))
            return;

        _popup.PopupEntity(Loc.GetString(locKey), consoleUid, actor, PopupType.Small);
    }

    // --- command handling ---

    private bool TryValidateHudCommand(
        EntityUid consoleUid,
        EntityUid actor,
        out ShuttleHudConsoleComponent hud,
        out EntityUid gridUid)
    {
        hud = null!;
        gridUid = EntityUid.Invalid;

        if (actor == EntityUid.Invalid || !Exists(actor))
            return false;

        if (!IsConsolePilot(consoleUid, actor) || !CanUseShuttleConsole(actor, consoleUid))
        {
            HudPopup(consoleUid, actor, "shuttle-hud-denied");
            return false;
        }

        if (Transform(consoleUid).GridUid is not { } grid)
        {
            HudPopup(consoleUid, actor, "shuttle-hud-denied");
            return false;
        }

        hud = EnsureComp<ShuttleHudConsoleComponent>(consoleUid);
        gridUid = grid;
        return true;
    }

    private void OnShuttleHudCommand(EntityUid uid, ShuttleConsoleComponent component, ShuttleHudCommandMessage args)
    {
        if (!TryValidateHudCommand(uid, args.Actor, out var hud, out var gridUid))
            return;

        switch (args.Command)
        {
            case ShuttleHudCommand.Refresh:
                hud.NextScanTime = TimeSpan.Zero;
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.SelectTarget:
                if (HudResolveNetEntity(args.Entity ?? args.TargetEntity, out var targetUid)
                    && HudSetSelectedTarget(uid, gridUid, hud, targetUid, args.Actor))
                {
                    UpdateConsoleUi(uid);
                }
                else
                {
                    HudPopup(uid, args.Actor, "shuttle-hud-invalid-target");
                }
                break;

            case ShuttleHudCommand.ClearTarget:
                HudClearSelectedTarget(uid, hud);
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.SetMarker:
                HudSetMarker(uid, gridUid, hud, args, args.Actor);
                break;

            case ShuttleHudCommand.ClearMarker:
                HudClearMarker(uid, hud);
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.ToggleMarkerVisible:
                hud.MarkerVisible = args.BoolValue ?? !hud.MarkerVisible;
                if (hud.SelectedTarget == null && TryComp<RadarConsoleComponent>(uid, out var toggleRadar))
                    _radarConsole.SetHideTarget((uid, toggleRadar), !hud.MarkerVisible);
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.SetBssSync:
                hud.BssSync = args.BoolValue ?? true;
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.ToggleIff:
                HudToggleIff(uid, gridUid, args, args.Actor);
                break;

            case ShuttleHudCommand.AutopilotFollowTarget:
            case ShuttleHudCommand.AutopilotToObject:
                HudAutopilotToTarget(uid, gridUid, hud, args, args.Actor, followTarget: args.Command == ShuttleHudCommand.AutopilotFollowTarget);
                break;

            case ShuttleHudCommand.AutopilotEngage:
                HudAutopilotEngageCommand(uid, gridUid, hud, args, args.Actor);
                break;

            case ShuttleHudCommand.AutopilotStop:
                if (TryComp<AutopilotComponent>(gridUid, out var apComp))
                    _autopilot.Disengage(gridUid, apComp, AutopilotStatus.Idle);
                hud.LastAutopilotDenial = string.Empty;
                UpdateConsoleUi(uid);
                break;

            case ShuttleHudCommand.Dock:
                HudDock(uid, gridUid, args, args.Actor);
                break;

            case ShuttleHudCommand.Undock:
                HudUndock(uid, gridUid, args, args.Actor);
                break;

            case ShuttleHudCommand.UndockAll:
                HudUndockAll(uid, gridUid, args, args.Actor);
                break;
        }
    }

    private bool HudSetSelectedTarget(
        EntityUid consoleUid,
        EntityUid ownGridUid,
        ShuttleHudConsoleComponent hud,
        EntityUid targetUid,
        EntityUid actor)
    {
        var targetXform = Transform(targetUid);
        var ownXform = Transform(ownGridUid);
        if (targetXform.MapID != ownXform.MapID)
            return false;

        var targetGridUid = HudResolveTargetGrid(targetUid);

        // Do not let the radar/HUD selection leak a hidden grid's position.
        if (targetGridUid != ownGridUid
            && TryComp<IFFComponent>(targetGridUid, out var targetIff)
            && (targetIff.Flags & (IFFFlags.Hide | IFFFlags.HideLabel)) != IFFFlags.None)
        {
            return false;
        }

        hud.SelectedTarget = targetUid;

        if (TryComp<RadarConsoleComponent>(consoleUid, out var radar))
        {
            var targetPos = _transform.GetWorldPosition(targetUid);
            _radarConsole.SetTarget((consoleUid, radar), GetNetEntity(targetUid), targetPos);
            _radarConsole.SetHideTarget((consoleUid, radar), false);
        }

        return true;
    }

    private void HudClearSelectedTarget(EntityUid consoleUid, ShuttleHudConsoleComponent hud)
    {
        hud.SelectedTarget = null;

        if (TryComp<RadarConsoleComponent>(consoleUid, out var radar))
        {
            _radarConsole.ClearTarget((consoleUid, radar));
            _radarConsole.SetHideTarget((consoleUid, radar), true);
        }
    }

    private void HudSetMarker(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudConsoleComponent hud,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        var marker = args.Marker ?? args.Position;
        if (marker == null || !IsFinite(marker.Value))
        {
            HudPopup(consoleUid, actor, "shuttle-hud-invalid-target");
            return;
        }

        var ownPos = _transform.GetWorldPosition(gridUid);
        if (!IsFinite(ownPos) || Vector2.Distance(ownPos, marker.Value) > HudMarkerMaxDistance)
        {
            HudPopup(consoleUid, actor, "shuttle-hud-marker-too-far");
            return;
        }

        hud.Marker = marker.Value;
        hud.MarkerVisible = true;

        if (TryComp<RadarConsoleComponent>(consoleUid, out var radar))
        {
            _radarConsole.SetTarget((consoleUid, radar), NetEntity.Invalid, marker.Value);
            _radarConsole.SetHideTarget((consoleUid, radar), false);
        }

        UpdateConsoleUi(consoleUid);
    }

    private void HudClearMarker(EntityUid consoleUid, ShuttleHudConsoleComponent hud)
    {
        hud.Marker = null;

        if (hud.SelectedTarget == null && TryComp<RadarConsoleComponent>(consoleUid, out var radar))
        {
            _radarConsole.ClearTarget((consoleUid, radar));
            _radarConsole.SetHideTarget((consoleUid, radar), true);
        }
    }

    /// <summary>Finds an IFF console anchored on this grid that may toggle HideLabel (same rule as OnIFFShow).</summary>
    private bool HudTryFindIffConsole(EntityUid gridUid, out EntityUid consoleUid)
    {
        consoleUid = EntityUid.Invalid;
        var query = AllEntityQuery<IFFConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.GridUid != gridUid)
                continue;

            if ((comp.AllowedFlags & IFFFlags.HideLabel) == IFFFlags.None)
                continue;

            consoleUid = uid;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Transponder/IFF toggle from the NAV card. Only works when this shuttle
    ///     has an IFF console; switches IFFFlags.HideLabel exactly like the
    ///     standalone IFF console (IFFShowIFFMessage / OnIFFShow). BoolValue is
    ///     the desired broadcasting state (true = show); null toggles.
    /// </summary>
    private void HudToggleIff(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        if (!HudTryFindIffConsole(gridUid, out _))
        {
            HudPopup(consoleUid, actor, "shuttle-hud-iff-no-console");
            UpdateConsoleUi(consoleUid);
            return;
        }

        IFFComponent? iff = null;
        var hasIff = TryComp<IFFComponent>(gridUid, out iff);
        var active = !hasIff || (iff!.Flags & IFFFlags.HideLabel) == IFFFlags.None;
        var show = args.BoolValue ?? !active;

        if (show)
            _shuttle.RemoveIFFFlag(gridUid, IFFFlags.HideLabel);
        else
            _shuttle.AddIFFFlag(gridUid, IFFFlags.HideLabel);

        UpdateConsoleUi(consoleUid);
    }

    private bool HudResolveAutopilotTarget(
        EntityUid gridUid,
        ShuttleHudCommandMessage args,
        out Vector2 targetPos,
        out EntityUid? targetGrid,
        out EntityUid? targetEntity)
    {
        targetPos = Vector2.Zero;
        targetGrid = null;
        targetEntity = null;

        var entityNet = args.Entity ?? args.TargetEntity;
        if (HudResolveNetEntity(entityNet, out var entityUid))
        {
            var entityXform = Transform(entityUid);
            if (entityXform.MapID != Transform(gridUid).MapID)
                return false;

            targetPos = _transform.GetWorldPosition(entityUid);
            if (!IsFinite(targetPos))
                return false;

            var resolvedGrid = HudResolveTargetGrid(entityUid);
            if (resolvedGrid == gridUid || entityUid == gridUid)
                return false; // never target the own grid

            // Wave K: an entity that IS a grid keeps whole-grid follow/arrival;
            // an entity sitting ON a grid (beacon, device) targets the entity
            // point itself, so arrival is not measured to the station's edge.
            if (entityUid == resolvedGrid && HasComp<MapGridComponent>(resolvedGrid))
            {
                targetGrid = resolvedGrid;
                targetEntity = null;
            }
            else
            {
                targetGrid = null;
                targetEntity = entityUid;
            }

            return true;
        }

        var point = args.Position ?? args.Marker;
        if (point != null && IsFinite(point.Value))
        {
            targetPos = point.Value;
            return true;
        }

        return false;
    }

    private void HudAutopilotToTarget(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudConsoleComponent hud,
        ShuttleHudCommandMessage args,
        EntityUid actor,
        bool followTarget)
    {
        if (!HudResolveAutopilotTarget(gridUid, args, out var targetPos, out var targetGrid, out var targetEntity))
        {
            HudAutopilotDenied(consoleUid, hud, actor, "shuttle-hud-autopilot-no-target");
            return;
        }

        if (followTarget && targetEntity != null)
        {
            // Following an object also selects it on the HUD/radar (validated there).
            if (!HudSetSelectedTarget(consoleUid, gridUid, hud, targetEntity.Value, actor))
            {
                HudAutopilotDenied(consoleUid, hud, actor, "shuttle-hud-autopilot-no-target");
                return;
            }
        }

        HudEngageAutopilot(consoleUid, gridUid, hud, actor, targetPos, targetGrid, targetEntity);
    }

    private void HudAutopilotEngageCommand(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudConsoleComponent hud,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        // Wave K priority: the entity/point carried BY THIS COMMAND wins over
        // every remembered selection. The old order consulted the saved
        // autopilot target first, so NavScreen engages flew to a stale target
        // (or towards a zeroed desired velocity) while the user picked a new
        // object. Fallback chain: command > HUD selection > marker > radar >
        // saved autopilot target (last resort only).
        if (HudResolveAutopilotTarget(gridUid, args, out var cmdPos, out var cmdGrid, out var cmdEntity))
        {
            HudEngageAutopilot(consoleUid, gridUid, hud, actor, cmdPos, cmdGrid, cmdEntity);
            return;
        }

        if (hud.SelectedTarget != null && Exists(hud.SelectedTarget.Value))
        {
            var targetUid = hud.SelectedTarget.Value;
            var targetPos = _transform.GetWorldPosition(targetUid);
            var resolvedGrid = HudResolveTargetGrid(targetUid);
            EntityUid? targetGrid = null;
            EntityUid? targetEntity = null;
            if (targetUid == resolvedGrid && HasComp<MapGridComponent>(resolvedGrid))
                targetGrid = resolvedGrid;
            else if (targetUid != gridUid)
                targetEntity = targetUid;
            if (IsFinite(targetPos) && (targetGrid == null || targetGrid.Value != gridUid))
            {
                HudEngageAutopilot(consoleUid, gridUid, hud, actor, targetPos, targetGrid, targetEntity);
                return;
            }
        }

        if (hud.Marker != null && IsFinite(hud.Marker.Value))
        {
            HudEngageAutopilot(consoleUid, gridUid, hud, actor, hud.Marker.Value, null);
            return;
        }

        if (TryComp<RadarConsoleComponent>(consoleUid, out var radar)
            && radar.Target != null
            && IsFinite(radar.Target.Value))
        {
            EntityUid? radarGrid = null;
            EntityUid? radarEntityTarget = null;
            if (radar.TargetEntity is { } radarEntity && Exists(radarEntity) && radarEntity != gridUid)
            {
                if (HasComp<MapGridComponent>(radarEntity))
                    radarGrid = radarEntity;
                else
                    radarEntityTarget = radarEntity;
            }

            HudEngageAutopilot(consoleUid, gridUid, hud, actor, radar.Target.Value, radarGrid, radarEntityTarget);
            return;
        }

        var comp = CompOrNull<AutopilotComponent>(gridUid);
        if (comp != null && comp.HasTarget && IsFinite(comp.TargetPosition))
        {
            HudEngageAutopilot(consoleUid, gridUid, hud, actor, comp.TargetPosition, comp.TargetGrid, comp.TargetEntity);
            return;
        }

        HudAutopilotDenied(consoleUid, hud, actor, "shuttle-hud-autopilot-no-target");
    }

    private void HudAutopilotDenied(
        EntityUid consoleUid,
        ShuttleHudConsoleComponent hud,
        EntityUid actor,
        string locKey)
    {
        hud.LastAutopilotDenial = Loc.GetString(locKey);
        HudPopup(consoleUid, actor, locKey);
        UpdateConsoleUi(consoleUid);
    }

    /// <summary>Shared engage path mirroring OnAutopilotSetEnabled flight-plan parameters.</summary>
    private bool HudEngageAutopilot(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudConsoleComponent hud,
        EntityUid actor,
        Vector2 targetPos,
        EntityUid? targetGrid,
        EntityUid? targetEntity = null)
    {
        // Point targets are only required to be finite (entity targets are
        // additionally same-map checked in HudResolveAutopilotTarget), matching
        // the existing radar autopilot acceptance rules.
        if (!IsFinite(targetPos))
        {
            HudAutopilotDenied(consoleUid, hud, actor, "shuttle-hud-autopilot-no-target");
            return false;
        }

        // Wave K: validate BEFORE mutating the stored target. The old order
        // overwrote comp.Target* first and only then checked CanEngage, so a
        // denied engage silently retargeted a running autopilot (or left a
        // enabled-looking state that never flies).
        if (!_autopilot.CanEngage(gridUid, out var engageReason))
        {
            Log.Info($"Autopilot engage denied console={ToPrettyString(consoleUid)} grid={ToPrettyString(gridUid)} actor={ToPrettyString(actor)} reason={engageReason} targetPos={targetPos} targetGrid={targetGrid} targetEntity={targetEntity}");
            if (!string.IsNullOrEmpty(engageReason)
                && Loc.TryGetString($"shuttle-hud-autopilot-denied-{engageReason}", out _))
            {
                HudAutopilotDenied(consoleUid, hud, actor, $"shuttle-hud-autopilot-denied-{engageReason}");
            }
            else
            {
                HudAutopilotDenied(consoleUid, hud, actor, "shuttle-hud-autopilot-denied");
            }

            return false;
        }

        var comp = EnsureComp<AutopilotComponent>(gridUid);
        comp.HasTarget = true;
        comp.TargetPosition = targetPos;
        comp.TargetGrid = targetGrid;
        comp.TargetEntity = targetEntity;

        if (comp.Status == AutopilotStatus.Active)
        {
            comp.BestDistance = float.MaxValue;
            comp.LastProgressTime = _timing.CurTime;
            comp.PathAccumulator = 0f;
            comp.TurnAccumulator = 0f;
        }

        Log.Info($"Autopilot engage console={ToPrettyString(consoleUid)} grid={ToPrettyString(gridUid)} actor={ToPrettyString(actor)} targetPos={targetPos} targetGrid={targetGrid} targetEntity={targetEntity}");

        _autopilot.SetFlightPlan(
            gridUid, comp,
            comp.TargetPosition, comp.TargetGrid,
            maxSpeed: 0f, // 0 = use the shuttle velocity cap
            arriveMargin: comp.TargetGrid != null || comp.TargetEntity != null ? 4f : 3f,
            sensorRange: 45f,
            avoidMargin: 6f,
            brakeAccel: 0f, // 0 = estimate from thrust/mass in AutopilotSystem
            directAccel: 12f,
            desiredHeading: null,
            maxAngularSpeed: 1.5f,
            targetEntity: comp.TargetEntity);

        hud.LastAutopilotDenial = string.Empty;
        RefreshShuttleConsoles(gridUid);
        return true;
    }

    // --- docking ---

    private void HudDockFail(EntityUid consoleUid, EntityUid actor)
    {
        HudPopup(consoleUid, actor, "shuttle-hud-dock-failed");
    }

    private void HudDock(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        var ourNet = args.Entity;
        var targetNet = args.TargetEntity;
        if (targetNet == null && args.Entities is { Count: >= 2 } entities)
        {
            ourNet ??= entities[0];
            targetNet = entities[1];
        }

        if (!HudResolveNetEntity(ourNet, out var ourUid)
            || !HudResolveNetEntity(targetNet, out var targetUid)
            || !TryComp<DockingComponent>(ourUid, out var ourComp)
            || !TryComp<DockingComponent>(targetUid, out var targetComp))
        {
            HudDockFail(consoleUid, actor);
            return;
        }

        // Only ports mounted on this console's own grid may initiate docking.
        if (ourComp.ReceiveOnly || Transform(ourUid).GridUid != gridUid)
        {
            HudDockFail(consoleUid, actor);
            return;
        }

        var targetGridUid = Transform(targetUid).GridUid;
        if (targetGridUid == null
            || targetGridUid.Value == gridUid
            || !_docking.CanDock((ourUid, ourComp), (targetUid, targetComp)))
        {
            HudDockFail(consoleUid, actor);
            return;
        }

        _docking.Dock((ourUid, ourComp), (targetUid, targetComp));
    }

    private bool HudTryUndockOne(EntityUid gridUid, NetEntity? dockNet, out bool undocked)
    {
        undocked = false;
        if (!HudResolveNetEntity(dockNet, out var dockUid)
            || !TryComp<DockingComponent>(dockUid, out var dockComp))
        {
            return false;
        }

        if (Transform(dockUid).GridUid != gridUid)
            return false;

        if (!_docking.CanUndock((dockUid, dockComp)))
            return false;

        _docking.Undock((dockUid, dockComp));
        undocked = true;
        return true;
    }

    private void HudUndock(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        var dockNet = args.Entity ?? args.TargetEntity;
        if (dockNet == null && args.Entities is { Count: > 0 } entities)
            dockNet = entities[0];

        if (!HudTryUndockOne(gridUid, dockNet, out var undocked) || !undocked)
            HudPopup(consoleUid, actor, "shuttle-hud-undock-failed");
    }

    private void HudUndockAll(
        EntityUid consoleUid,
        EntityUid gridUid,
        ShuttleHudCommandMessage args,
        EntityUid actor)
    {
        var entities = args.Entities;
        if ((entities == null || entities.Count == 0) && args.Entity != null)
            entities = new List<NetEntity> { args.Entity.Value };

        if (entities == null || entities.Count == 0 || entities.Count > HudMaxDockBatch)
        {
            HudPopup(consoleUid, actor, "shuttle-hud-undock-failed");
            return;
        }

        var undockedAny = false;
        foreach (var dockNet in entities)
        {
            if (HudTryUndockOne(gridUid, dockNet, out var undocked) && undocked)
                undockedAny = true;
        }

        if (!undockedAny)
            HudPopup(consoleUid, actor, "shuttle-hud-undock-failed");
    }
}
