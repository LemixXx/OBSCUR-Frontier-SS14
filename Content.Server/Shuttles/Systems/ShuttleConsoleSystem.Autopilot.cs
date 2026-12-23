using System.Numerics;
using Content.Server.Shuttles.Components;
using Content.Shared.Popups;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Robust.Shared.Map;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleConsoleSystem
{
    [Dependency] private AutopilotSystem _autopilot = default!;

    private void OnAutopilotSetTarget(EntityUid uid, ShuttleConsoleComponent component, ShuttleAutopilotSetTargetMessage args)
    {
        if (!IsConsolePilot(uid, args.Actor))
            return;

        if (!float.IsFinite(args.Target.X) || !float.IsFinite(args.Target.Y))
            return;

        if (Transform(uid).GridUid is not { } gridUid)
            return;

        var comp = EnsureComp<AutopilotComponent>(gridUid);
        comp.HasTarget = true;
        comp.TargetPosition = args.Target;
        comp.TargetGrid = ResolveTargetGrid(args.TargetEntity);
        // Wave K: remember the specific entity too (when it is not the grid
        // itself) so arrival is measured to the entity, not its parent grid.
        var targetEntityUid = ResolveTargetEntity(args.TargetEntity);
        comp.TargetEntity = targetEntityUid != null && targetEntityUid.Value != comp.TargetGrid
            ? targetEntityUid
            : null;

        // Retargeting while engaged resets progress tracking.
        if (comp.Status == AutopilotStatus.Active)
        {
            comp.BestDistance = float.MaxValue;
            comp.LastProgressTime = _timing.CurTime;
            comp.AutoHeading = null;
            comp.AvoidSide = 0;
            comp.AvoidSideTimer = 0f;
            comp.LastVirtualRotation = 0f;
        }

        RefreshShuttleConsoles(gridUid);
    }

    private void OnAutopilotSetEnabled(EntityUid uid, ShuttleConsoleComponent component, ShuttleAutopilotSetEnabledMessage args)
    {
        if (!IsConsolePilot(uid, args.Actor))
            return;

        if (Transform(uid).GridUid is not { } gridUid)
            return;

        if (!args.Enabled)
        {
            if (TryComp<AutopilotComponent>(gridUid, out var existing))
                _autopilot.Disengage(gridUid, existing, AutopilotStatus.Idle);
            return;
        }

        var comp = EnsureComp<AutopilotComponent>(gridUid);

        // Fall back to the radar target if no autopilot target was set explicitly.
        if (!comp.HasTarget && TryComp<RadarConsoleComponent>(uid, out var radar))
        {
            if (radar.Target is { } radarTarget
                && float.IsFinite(radarTarget.X) && float.IsFinite(radarTarget.Y))
            {
                comp.HasTarget = true;
                comp.TargetPosition = radarTarget;
                comp.TargetGrid = radar.TargetEntity is { } radarEnt ? ResolveGrid(radarEnt) : null;
                comp.TargetEntity = radar.TargetEntity is { } radarEnt2 && radarEnt2 != comp.TargetGrid
                    ? radarEnt2
                    : null;
            }
        }

        string? engageReason = null;
        if (!comp.HasTarget || !_autopilot.CanEngage(gridUid, out engageReason))
        {
            // Wave K: surface the actual denial reason instead of a generic popup.
            var locKey = !string.IsNullOrEmpty(engageReason)
                && Loc.TryGetString($"shuttle-hud-autopilot-denied-{engageReason}", out _)
                ? $"shuttle-hud-autopilot-denied-{engageReason}"
                : "shuttle-autopilot-invalid";
            Log.Info($"Autopilot engage denied console={ToPrettyString(uid)} grid={ToPrettyString(gridUid)} actor={ToPrettyString(args.Actor)} reason={(string.IsNullOrEmpty(engageReason) ? "no-target" : engageReason)} hasTarget={comp.HasTarget}");
            _popup.PopupEntity(Loc.GetString(locKey), uid, args.Actor, PopupType.Small);
            return;
        }

        Log.Info($"Autopilot engage console={ToPrettyString(uid)} grid={ToPrettyString(gridUid)} actor={ToPrettyString(args.Actor)} targetPos={comp.TargetPosition} targetGrid={comp.TargetGrid} targetEntity={comp.TargetEntity}");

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

        RefreshShuttleConsoles(gridUid);
    }

    private bool IsConsolePilot(EntityUid consoleUid, EntityUid actor)
    {
        return TryComp<PilotComponent>(actor, out var pilot) && pilot.Console == consoleUid;
    }

    private EntityUid? ResolveTargetEntity(NetEntity? targetEntity)
    {
        if (targetEntity == null || targetEntity.Value == NetEntity.Invalid)
            return null;
        if (!EntityManager.TryGetEntity(targetEntity.Value, out var targetUid) || targetUid is not { } uid)
            return null;
        return uid;
    }

    private EntityUid? ResolveTargetGrid(NetEntity? targetEntity)
    {
        var uid = ResolveTargetEntity(targetEntity);
        return uid == null ? null : ResolveGrid(uid.Value);
    }

    private EntityUid? ResolveGrid(EntityUid entityUid)
    {
        var xform = Transform(entityUid);
        return xform.GridUid ?? entityUid;
    }
}
