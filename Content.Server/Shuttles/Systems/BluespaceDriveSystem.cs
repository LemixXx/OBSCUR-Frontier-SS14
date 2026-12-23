using System.Numerics;
using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Examine;
using Content.Shared.Maps;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using DroneConsoleComponentAlias = Content.Server.Shuttles.DroneConsoleComponent;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// Bluespace drive upkeep + the FTL jump gate. A piloted shuttle grid may
/// only jump (console FTL, see <see cref="ShuttleSystem.CanFTL"/> and the
/// <c>CanFTLTo</c> override in ShuttleSystem.BluespaceDrive) when an
/// anchored, powered, charged <see cref="BluespaceDriveComponent"/> sits on
/// the grid. Internal/system jumps that never go through a player console
/// (emergency shuttle, arrivals, NPC/drone grids, stations) are exempt:
/// see <see cref="IsExemptGrid"/>.
/// </summary>
public sealed partial class BluespaceDriveSystem : EntitySystem
{
    public const string BluespaceDrivePrototype = "BluespaceDrive";

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;

    private readonly HashSet<Entity<BluespaceDriveComponent>> _drives = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BluespaceDriveComponent, MapInitEvent>(OnDriveMapInit);
        SubscribeLocalEvent<BluespaceDriveComponent, ExaminedEvent>(OnDriveExamine);
        SubscribeLocalEvent<FTLCompletedEvent>(OnFTLCompleted);
    }

    private void OnDriveMapInit(EntityUid uid, BluespaceDriveComponent component, ref MapInitEvent args)
    {
        component.NextReadyTime = _timing.CurTime + TimeSpan.FromSeconds(component.ChargeSeconds);
        component.Initialized = true;
    }

    private void OnFTLCompleted(ref FTLCompletedEvent args)
    {
        // The jump consumed the charge: every drive on the grid recharges.
        foreach (var drive in GetDrivesOnGrid(args.Entity))
            drive.Comp.NextReadyTime = _timing.CurTime + TimeSpan.FromSeconds(drive.Comp.CooldownSeconds);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Pause the charge timer while the drive cannot charge, so an
        // unpowered/unanchored drive does not "charge" in the dark. A drive
        // that is already ready keeps its ready time (power loss only shows
        // as the Unpowered state, it does not drain the charge).
        var query = EntityQueryEnumerator<BluespaceDriveComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.Initialized || _timing.CurTime >= comp.NextReadyTime)
                continue;

            if (GetState(uid, comp) is BluespaceDriveState.Unanchored or BluespaceDriveState.Unpowered)
                comp.NextReadyTime += TimeSpan.FromSeconds(frameTime);
        }
    }

    private void OnDriveExamine(EntityUid uid, BluespaceDriveComponent component, ref ExaminedEvent args)
    {
        var text = GetState(uid, component) switch
        {
            BluespaceDriveState.Ready => Loc.GetString("bluespace-drive-examine-ready"),
            BluespaceDriveState.Charging => Loc.GetString("bluespace-drive-examine-charging",
                ("seconds", (int) Math.Ceiling((_timing.CurTime < component.NextReadyTime
                    ? (component.NextReadyTime - _timing.CurTime)
                    : TimeSpan.Zero).TotalSeconds))),
            BluespaceDriveState.Unpowered => Loc.GetString("bluespace-drive-examine-unpowered"),
            BluespaceDriveState.Unanchored => Loc.GetString("bluespace-drive-examine-unanchored"),
            _ => Loc.GetString("bluespace-drive-examine-missing"),
        };

        using (args.PushGroup(nameof(BluespaceDriveComponent)))
        {
            args.PushMarkup(text);
        }
    }

    /// <summary>Derived readiness of a single drive entity.</summary>
    public BluespaceDriveState GetState(EntityUid uid, BluespaceDriveComponent component)
    {
        if (!Transform(uid).Anchored)
            return BluespaceDriveState.Unanchored;

        if (!this.IsPowered(uid, EntityManager))
            return BluespaceDriveState.Unpowered;

        return _timing.CurTime >= component.NextReadyTime
            ? BluespaceDriveState.Ready
            : BluespaceDriveState.Charging;
    }

    /// <summary>Best (most-ready) drive state among the drives sitting on a grid.</summary>
    public BluespaceDriveState GetGridState(EntityUid gridUid, out EntityUid? driveUid)
    {
        driveUid = null;
        var best = BluespaceDriveState.Missing;

        foreach (var drive in GetDrivesOnGrid(gridUid))
        {
            var state = GetState(drive.Owner, drive.Comp);
            if (state > best)
            {
                best = state;
                driveUid = drive.Owner;
            }

            if (best == BluespaceDriveState.Ready)
                break;
        }

        return best;
    }

    /// <summary>
    /// The jump gate. Returns true when the grid may jump right now; on
    /// false, <paramref name="reason"/> is a localized, player-facing cause
    /// (missing / unanchored / unpowered / charging), matching the style of
    /// the other <see cref="ShuttleSystem.CanFTL"/> refusal reasons.
    /// </summary>
    public bool CanJump(EntityUid gridUid, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? reason)
    {
        if (IsExemptGrid(gridUid))
        {
            reason = null;
            return true;
        }

        switch (GetGridState(gridUid, out _))
        {
            case BluespaceDriveState.Ready:
                reason = null;
                return true;
            case BluespaceDriveState.Charging:
                reason = Loc.GetString("shuttle-console-bss-charging");
                return false;
            case BluespaceDriveState.Unpowered:
                reason = Loc.GetString("shuttle-console-bss-unpowered");
                return false;
            case BluespaceDriveState.Unanchored:
                reason = Loc.GetString("shuttle-console-bss-unanchored");
                return false;
            default:
                reason = Loc.GetString("shuttle-console-bss-missing");
                return false;
        }
    }

    /// <summary>
    /// Grids that never jump through a player console keep jumping:
    /// stations/map grids, the emergency shuttle, grids already blocked by
    /// PreventPilot/PreventFTL (their own refusal reason must win), and any
    /// grid without a player helm console (NPC/drone/system grids).
    /// </summary>
    public bool IsExemptGrid(EntityUid gridUid)
    {
        if (HasComp<MapComponent>(gridUid))
            return true;

        if (HasComp<EmergencyShuttleComponent>(gridUid))
            return true;

        if (HasComp<PreventPilotComponent>(gridUid) || HasComp<PreventFTLComponent>(gridUid))
            return true;

        return !HasPlayerConsole(gridUid);
    }

    private bool HasPlayerConsole(EntityUid gridUid)
    {
        var consoles = AllEntityQuery<ShuttleConsoleComponent>();
        while (consoles.MoveNext(out var consoleUid, out _))
        {
            if (Transform(consoleUid).GridUid == gridUid)
                return true;
        }

        var droneConsoles = AllEntityQuery<DroneConsoleComponentAlias>();
        while (droneConsoles.MoveNext(out var consoleUid, out _))
        {
            if (Transform(consoleUid).GridUid == gridUid)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Installs a drive on a grid that does not have one yet (used by the
    /// shipyard delivery path). Idempotent: returns true when the grid
    /// already carries a drive (anchoring a loose one in place). Picks the
    /// free, non-space tile closest to the grid centre; never overwrites
    /// occupied tiles. Returns false when no free tile exists.
    /// </summary>
    public bool EnsureDriveOnGrid(EntityUid gridUid)
    {
        if (!Exists(gridUid) || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        foreach (var drive in GetDrivesOnGrid(gridUid))
        {
            var xform = Transform(drive.Owner);
            if (!xform.Anchored)
            {
                xform.Anchored = true;
                xform.LocalRotation = Angle.Zero;
            }

            return true;
        }

        var centre = grid.LocalAABB.Center;
        var candidates = new List<Vector2i>();
        var tiles = _map.GetAllTilesEnumerator(gridUid, grid);
        while (tiles.MoveNext(out var tile))
        {
            var indices = tile.Value.GridIndices;
            if (_turf.IsSpace(_map.GetTileRef(gridUid, grid, indices)))
                continue;

            candidates.Add(indices);
        }

        candidates.Sort((a, b) =>
        {
            var distA = (new Vector2(a.X + 0.5f, a.Y + 0.5f) - centre).LengthSquared();
            var distB = (new Vector2(b.X + 0.5f, b.Y + 0.5f) - centre).LengthSquared();
            return distA.CompareTo(distB);
        });

        foreach (var indices in candidates)
        {
            var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, indices);
            if (anchored.MoveNext(out _))
                continue;

            var coords = new EntityCoordinates(gridUid, new Vector2(indices.X + 0.5f, indices.Y + 0.5f));
            var driveUid = SpawnAtPosition(BluespaceDrivePrototype, coords);
            var xform = Transform(driveUid);
            xform.Anchored = true;
            xform.LocalRotation = Angle.Zero;
            Log.Info($"Placed bluespace drive {ToPrettyString(driveUid)} on {ToPrettyString(gridUid)} at {indices}.");
            return Exists(driveUid);
        }

        Log.Warning($"No free tile for a bluespace drive on {ToPrettyString(gridUid)}.");
        return false;
    }

    private HashSet<Entity<BluespaceDriveComponent>> GetDrivesOnGrid(EntityUid gridUid)
    {
        _drives.Clear();
        if (Exists(gridUid))
            _lookup.GetChildEntities(gridUid, _drives);
        return _drives;
    }
}
