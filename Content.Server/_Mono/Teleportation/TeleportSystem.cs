using Content.Shared._Mono.Teleportation;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Physics;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server._Mono.Teleportation;

/// <summary>
///     Minimal random-teleport support ported from Monolith-DS
///     (<c>Content.Server/_Goobstation/Teleportation</c>), trimmed to the
///     <see cref="RandomTeleport(EntityUid, TeleportSpecifier)"/> entry point
///     used by <see cref="ScramActionSystem"/>.
/// </summary>
public sealed partial class TeleportSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;

    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        base.Initialize();

        _physicsQuery = GetEntityQuery<PhysicsComponent>();
    }

    public void RandomTeleport(EntityUid uid, TeleportSpecifier specifier)
    {
        RandomTeleport(uid,
                       specifier.MinRadiusFraction * specifier.TeleportRadius,
                       specifier.TeleportRadius,
                       specifier.TeleportSound,
                       specifier.TeleportAttempts,
                       specifier.AvoidSpace,
                       specifier.ForceSafe);
    }

    public void RandomTeleport(EntityUid uid, float minRadius, float radius, SoundSpecifier sound, int attempts, bool avoidSpace, bool forceSafe)
    {
        // We need stop the user from being pulled so they don't just get "attached" with whoever is pulling them.
        // This can for example happen when the user is cuffed and being pulled.
        if (TryComp<PullableComponent>(uid, out var pull) && _pullingSystem.IsPulled(uid, pull))
            _pullingSystem.TryStopPull(uid, pull);

        var xform = Transform(uid);
        var entityCoords = _xform.ToMapCoordinates(xform.Coordinates);

        var targetCoords = entityCoords;
        // Try to find a valid position to teleport to, teleport to whatever works if we can't
        // If attempts is 1 or less, degenerates to a completely random teleport
        for (var i = 0; i < attempts; i++)
        {
            var extraRadius = radius - minRadius;
            if (forceSafe && i > attempts / 2)
                extraRadius *= 2f * (1f - i / (float)attempts);

            var extraRandom = extraRadius * MathF.Sqrt(_random.NextFloat()); // to get an uniform distribution
            var atRadius = minRadius + extraRandom;

            targetCoords = entityCoords.Offset(_random.NextAngle().ToVec() * atRadius);

            // Prefer teleporting to grids
            if (!_map.TryFindGridAt(targetCoords, out var gridUid, out var grid))
            {
                if (avoidSpace)
                    continue;
                break; // just go there if we aren't avoiding space
            }

            // If attempts is specified, whatever's being teleported probably does not want to be in your walls
            var valid = true;
            foreach (var entity in _map.GetAnchoredEntities((gridUid, grid), targetCoords))
            {
                if (!_physicsQuery.TryGetComponent(entity, out var body))
                    continue;

                if (body.BodyType != BodyType.Static ||
                    !body.Hard ||
                    (body.CollisionLayer & (int) CollisionGroup.Impassable) == 0)
                    continue;

                valid = false;
                break;
            }
            if (valid)
                break;
        }

        _xform.SetWorldPosition(uid, targetCoords.Position);
        _audio.PlayPvs(sound, uid);
    }
}
