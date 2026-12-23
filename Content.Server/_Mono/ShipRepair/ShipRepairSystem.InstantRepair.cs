using Content.Shared._Mono.ShipRepair.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._Mono.ShipRepair;

/// <summary>
/// Safe (non-admin) instant repair from the saved snapshot: unlike the admin
/// RepairGridCmd it never deletes original entities. Entities that still exist
/// elsewhere (in containers, inventories, other grids) are left untouched and
/// are not duplicated; only missing/destroyed originals are respawned, and
/// originals displaced on the same grid are teleported back into place.
/// </summary>
public sealed partial class ShipRepairSystem
{
    /// <summary>
    /// Counts restorable damage against the snapshot: tiles that differ from the
    /// snapshot plus entities that are destroyed/missing or displaced on this grid.
    /// Returns false when the grid has no usable snapshot.
    /// </summary>
    public bool TryCountRepairDamage(EntityUid gridUid, out int missingTiles, out int missingEntities)
    {
        missingTiles = 0;
        missingEntities = 0;

        if (!TryComp<MapGridComponent>(gridUid, out var grid)
            || !TryComp<ShipRepairDataComponent>(gridUid, out var data)
            || data.Chunks.Count == 0)
            return false;

        foreach (var (chunkPos, chunk) in data.Chunks)
        {
            for (var x = 0; x < data.ChunkSize; x++)
            {
                for (var y = 0; y < data.ChunkSize; y++)
                {
                    var idx = x + y * data.ChunkSize;
                    var tileToPlace = chunk.Tiles[idx];
                    if (tileToPlace == Tile.Empty.TypeId)
                        continue;

                    var indices = chunkPos * data.ChunkSize + new Vector2i(x, y);
                    if (!_map.TryGetTileRef(gridUid, grid, indices, out var tileRef)
                        || tileRef.Tile.TypeId != tileToPlace)
                        missingTiles++;
                }
            }

            foreach (var (_, spec) in chunk.Entities)
            {
                if (spec.ProtoIndex < 0 || spec.ProtoIndex >= data.EntityPalette.Count)
                    continue;

                if (IsRestorableMissing(gridUid, spec, out _))
                    missingEntities++;
            }
        }

        return true;
    }

    /// <summary>
    /// Restores tiles and entities from the snapshot without despawning anything
    /// that still exists. Returns false when the grid has no usable snapshot.
    /// </summary>
    public bool TryInstantRepairGrid(EntityUid gridUid, out int restoredTiles, out int restoredEntities)
    {
        restoredTiles = 0;
        restoredEntities = 0;

        if (!TryComp<MapGridComponent>(gridUid, out var grid)
            || !TryComp<ShipRepairDataComponent>(gridUid, out var data)
            || data.Chunks.Count == 0)
            return false;

        var tileSet = new List<(Vector2i, Tile)>();

        foreach (var (chunkPos, chunk) in data.Chunks)
        {
            for (var x = 0; x < data.ChunkSize; x++)
            {
                for (var y = 0; y < data.ChunkSize; y++)
                {
                    var idx = x + y * data.ChunkSize;
                    var tileToPlace = chunk.Tiles[idx];
                    if (tileToPlace == Tile.Empty.TypeId)
                        continue;

                    var indices = chunkPos * data.ChunkSize + new Vector2i(x, y);
                    if (!_map.TryGetTileRef(gridUid, grid, indices, out var tileRef)
                        || tileRef.Tile.TypeId != tileToPlace)
                        tileSet.Add((indices, new Tile(tileToPlace)));
                }
            }
        }

        if (tileSet.Count > 0)
            _map.SetTiles(gridUid, grid, tileSet);

        restoredTiles = tileSet.Count;

        foreach (var (chunkPos, chunk) in data.Chunks)
        {
            foreach (var (_, spec) in chunk.Entities)
            {
                if (spec.ProtoIndex < 0 || spec.ProtoIndex >= data.EntityPalette.Count)
                    continue;

                var coords = new EntityCoordinates(gridUid, spec.LocalPosition);

                if (IsRestorableMissing(gridUid, spec, out var displacedUid))
                {
                    if (displacedUid != null)
                    {
                        // Original still exists on this grid but was moved: put it back.
                        _transform.SetCoordinates(displacedUid.Value, coords);
                        _transform.SetLocalRotation(displacedUid.Value, spec.Rotation);
                    }
                    else
                    {
                        // Original is gone: respawn a replacement (never despawn anything).
                        var protoId = data.EntityPalette[spec.ProtoIndex];
                        var spawned = Spawn(protoId, coords);
                        _transform.SetLocalRotation(spawned, spec.Rotation);
                        spec.OriginalEntity = GetNetEntity(spawned);
                    }

                    restoredEntities++;
                }
            }
        }

        Dirty(gridUid, data);
        return true;
    }

    /// <summary>
    /// True when the spec's entity can be restored: the original is
    /// terminating/deleted/nonexistent (<paramref name="displacedUid"/> null, respawn)
    /// or still exists on this grid but displaced (teleport back). Originals that
    /// exist elsewhere (parented elsewhere) are preserved and not counted.
    /// </summary>
    private bool IsRestorableMissing(EntityUid gridUid, ShipRepairEntitySpecifier spec, out EntityUid? displacedUid)
    {
        displacedUid = null;

        var coords = new EntityCoordinates(gridUid, spec.LocalPosition);
        var origUid = spec.OriginalEntity == null ? (EntityUid?)null : GetEntity(spec.OriginalEntity.Value);

        if (origUid == null || !Exists(origUid.Value) || TerminatingOrDeleted(origUid.Value))
            return true;

        var origXform = Transform(origUid.Value);

        // Exists somewhere else (container, inventory, another grid): leave it alone.
        if (origXform.ParentUid != gridUid)
            return false;

        if (origXform.Coordinates.TryDistance(EntityManager, coords, out var distance) && distance > 0.01f)
        {
            displacedUid = origUid.Value;
            return true;
        }

        return false;
    }
}
