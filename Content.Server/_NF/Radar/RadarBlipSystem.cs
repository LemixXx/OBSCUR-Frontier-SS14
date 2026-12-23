using System.Numerics;
using Content.Shared._Goobstation.Vehicles;
using Content.Shared._NF.Radar;
using Content.Shared.GameTicking;
using Content.Shared.Movement.Components;
using Content.Shared.Projectiles;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Server._NF.Radar;

/// <summary>
/// A system that handles and rate-limits client-made requests for radar blips.
/// </summary>
/// <remarks>
/// Ported from Monolith's RadarBlipsSystem.
/// </remarks>
public sealed partial class RadarBlipSystem : SharedRadarBlipSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    private Dictionary<NetUserId, TimeSpan> _nextBlipRequestPerUser = new();

    // The minimum amount of time between handled blip requests.
    private static readonly TimeSpan MinRequestPeriod = TimeSpan.FromMilliseconds(200);
    // Maximum distance for blips to be considered visible
    private const float MaxBlipRenderDistance = 2048f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RequestBlipsEvent>(OnBlipsRequested);

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    /// <summary>
    /// Handles a network request for radar blips and sends the blip data to the requesting client.
    /// </summary>
    private void OnBlipsRequested(RequestBlipsEvent ev, EntitySessionEventArgs args)
    {
        if (!TryGetEntity(ev.Radar, out var radarUid))
            return;

        if (!TryComp<RadarConsoleComponent>(radarUid, out var radar))
            return;

        if (_nextBlipRequestPerUser.TryGetValue(args.SenderSession.UserId, out var requestTime) && _timing.RealTime < requestTime)
            return;

        _nextBlipRequestPerUser[args.SenderSession.UserId] = _timing.RealTime + MinRequestPeriod;

        var blips = AssembleBlipsReport((radarUid.Value, radar));

        var giveEv = new GiveBlipsEvent(blips);
        RaiseNetworkEvent(giveEv, args.SenderSession);
    }

    /// <summary>
    /// Clears blip request data between rounds.
    /// </summary>
    public void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _nextBlipRequestPerUser.Clear();
    }

    /// <summary>
    /// Assembles a list of radar blips visible to the given radar console.
    /// </summary>
    private List<(NetEntity? Grid, Vector2 Position, float Scale, Color Color, RadarBlipShape Shape)> AssembleBlipsReport(Entity<RadarConsoleComponent> ent)
    {
        var blips = new List<(NetEntity? Grid, Vector2 Position, float Scale, Color Color, RadarBlipShape Shape)>();

        if (!TryComp(ent, out TransformComponent? radarXform))
            return blips;
        var radarPosition = _xform.GetWorldPosition(ent);
        var radarGrid = radarXform.GridUid;
        var radarMapId = radarXform.MapID;
        var radarRange = MathF.Min(ent.Comp.MaxRange, MaxBlipRenderDistance);

        // Non-positive range, nothing to return.
        if (radarRange <= 0)
            return blips;

        var blipQuery = EntityQueryEnumerator<RadarBlipComponent, TransformComponent>();

        while (blipQuery.MoveNext(out var blipUid, out var blip, out var blipXform))
        {
            // Projectiles are collected separately below so that ordinary bullets/lasers/shells
            // (which have no RadarBlip component, or are parented to a grid) are always shown.
            if (HasComp<ProjectileComponent>(blipUid))
                continue;

            if (!blip.Enabled)
            {
                Log.Debug($"Blip {blipUid} skipped: not enabled.");
                continue;
            }

            if (blipXform.MapID != radarMapId)
            {
                Log.Debug($"Blip {blipUid} skipped: different map.");
                continue;
            }

            // Run cheaper grid checks before distance checks
            var blipGrid = blipXform.GridUid;
            if (blip.RequireNoGrid && blipGrid != null)
            {
                Log.Debug($"Blip {blipUid} skipped: has grid but requires none.");
                continue;
            }

            if (!blip.VisibleFromOtherGrids && blipGrid != radarGrid)
            {
                Log.Debug($"Blip {blipUid} skipped: not on same grid as radar.");
                continue;
            }

            var blipPosition = _xform.GetWorldPosition(blipUid);
            var distance = (blipPosition - radarPosition).Length();
            if (distance > radarRange)
            {
                Log.Debug($"Blip {blipUid} skipped: out of range.");
                continue;
            }

            // Convert blip position to grid coords if needed.
            NetEntity? blipNetGrid = null;
            if (blipGrid != null)
            {
                blipNetGrid = GetNetEntity(blipGrid.Value);
                blipPosition = Vector2.Transform(blipPosition, _xform.GetInvWorldMatrix(blipGrid.Value));
            }
            blips.Add((blipNetGrid, blipPosition, blip.Scale, blip.RadarColor, blip.Shape));
        }

        // Flying projectiles: bullets, lasers, ship shells, missiles and other projectiles.
        // Rendered as world-position blips so they are visible from every grid/console.
        var projectileQuery = EntityQueryEnumerator<ProjectileComponent, TransformComponent>();
        while (projectileQuery.MoveNext(out var projectileUid, out var projectile, out var projectileXform))
        {
            if (projectileXform.MapID != radarMapId
                || projectile.ProjectileSpent
                || TerminatingOrDeleted(projectileUid)
                || EntityManager.IsQueuedForDeletion(projectileUid))
                continue;

            var projectilePosition = _xform.GetWorldPosition(projectileUid);
            if ((projectilePosition - radarPosition).Length() > radarRange)
                continue;

            Color color;
            float scale;
            RadarBlipShape shape;
            if (TryComp<RadarBlipComponent>(projectileUid, out var configured) && configured.Enabled)
            {
                color = configured.RadarColor;
                scale = Math.Clamp(configured.Scale * 0.75f, 0.8f, 2.5f);
                shape = configured.Shape;
            }
            else
            {
                (color, scale, shape) = ClassifyProjectileBlip(projectileUid, projectile);
            }

            blips.Add((null, projectilePosition, scale, color, shape));
        }

        return blips;
    }

    private (Color Color, float Scale, RadarBlipShape Shape) ClassifyProjectileBlip(EntityUid projectileUid, ProjectileComponent projectile)
    {
        var protoId = MetaData(projectileUid).EntityPrototype?.ID ?? string.Empty;
        var damage = projectile.Damage.DamageDict;

        if (protoId.Contains("Missile", StringComparison.OrdinalIgnoreCase)
            || protoId.Contains("Rocket", StringComparison.OrdinalIgnoreCase)
            || protoId.Contains("Torpedo", StringComparison.OrdinalIgnoreCase))
            return (Color.FromHex("#ff8a3c"), 1.0f, RadarBlipShape.Triangle);

        if (protoId.Contains("Laser", StringComparison.OrdinalIgnoreCase)
            || protoId.Contains("Pulse", StringComparison.OrdinalIgnoreCase)
            || protoId.Contains("Energy", StringComparison.OrdinalIgnoreCase)
            || protoId.Contains("Disabler", StringComparison.OrdinalIgnoreCase)
            || damage.ContainsKey("Heat")
            || damage.ContainsKey("Shock"))
            return (Color.FromHex("#7fe8ff"), 0.75f, RadarBlipShape.Circle);

        if (damage.ContainsKey("Structural") || damage.ContainsKey("Blunt"))
            return (Color.FromHex("#ffd166"), 0.7f, RadarBlipShape.Circle);

        if (damage.ContainsKey("Piercing"))
            return (Color.FromHex("#ffb347"), 0.65f, RadarBlipShape.Circle);

        return (Color.FromHex("#ffd166"), 0.65f, RadarBlipShape.Circle);
    }

    /// <summary>
    /// Configures the radar blip for a jetpack or vehicle entity.
    /// </summary>
    private void SetupRadarBlip(EntityUid uid, Color color, float scale, bool visibleFromOtherGrids = true, bool requireNoGrid = false)
    {
        var blip = EnsureComp<RadarBlipComponent>(uid);
        blip.RadarColor = color;
        blip.Scale = scale;
        blip.VisibleFromOtherGrids = visibleFromOtherGrids;
        blip.RequireNoGrid = requireNoGrid;
    }

    /// <summary>
    /// Configures the radar blip for a vehicle entity.
    /// </summary>
    public void SetupVehicleRadarBlip(Entity<VehicleComponent> uid)
    {
        SetupRadarBlip(uid, Color.Cyan, 1f, true, true);
    }
}
