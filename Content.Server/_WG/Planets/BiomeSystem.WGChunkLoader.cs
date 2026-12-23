using System.Linq;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.Parallax;

/// <summary>
/// OBSCUR/WG: chunk-loader helpers ported from Monolith-DS ChunkLoader partial for the planet stash/unload systems.
/// </summary>
public sealed partial class BiomeSystem
{
    private readonly List<EntityUid> _chunkLoaderEntitiesToDelete = new();
    private readonly List<uint> _chunkLoaderDecalsToDelete = new();

    private void ForEachTileInChunk(Vector2i chunk, HashSet<Vector2i> modified, Action<Vector2i> action)
    {
        var endX = chunk.X + ChunkSize;
        var endY = chunk.Y + ChunkSize;

        for (var x = chunk.X; x < endX; x++)
        {
            for (var y = chunk.Y; y < endY; y++)
            {
                var indices = new Vector2i(x, y);
                if (!modified.Contains(indices))
                    action(indices);
            }
        }
    }

    private bool HasAnchoredEntity(EntityUid gridUid, MapGridComponent grid, Vector2i indices)
    {
        var anchored = _mapSystem.GetAnchoredEntities(gridUid, grid, indices);
        return anchored.Any();
    }

    private void LoadEntities(
        BiomeComponent component,
        EntityUid gridUid,
        MapGridComponent grid,
        Vector2i chunk,
        int seed,
        HashSet<Vector2i> modified)
    {
        var loadedEntities = new Dictionary<EntityUid, Vector2i>();
        component.LoadedEntities.Add(chunk, loadedEntities);
        WgOccupiedTiles(gridUid, grid, chunk);

        ForEachTileInChunk(chunk, modified, indices =>
        {
            if (HasAnchoredEntity(gridUid, grid, indices))
                return;

            if (_wgOccupied.Contains(indices))
                return;

            if (TryGetEntity(indices, component, (gridUid, grid), out var entPrototype))
            {
                if (WgLayRoll(component, gridUid, grid, indices, entPrototype, loadedEntities))
                    return;

                var ent = Spawn(entPrototype, _mapSystem.GridTileToLocal(gridUid, grid, indices));

                if (_xformQuery.TryGetComponent(ent, out var xform) && !xform.Anchored)
                {
                    _transform.AnchorEntity((ent, xform), (gridUid, grid), indices);
                }

                loadedEntities.Add(ent, indices);
            }
        });
    }

    private void FinalizeChunk(BiomeComponent component, Vector2i chunk, HashSet<Vector2i> modified)
    {
        if (modified.Count == 0)
        {
            _tilePool.Return(modified);
            component.ModifiedTiles.Remove(chunk);
        }
        else
        {
            component.ModifiedTiles[chunk] = modified;
        }
    }

    private void UnloadDecals(BiomeComponent component, EntityUid gridUid, Vector2i chunk, HashSet<Vector2i> modified)
    {
        if (!component.LoadedDecals.TryGetValue(chunk, out var loadedDecals))
            return;

        _chunkLoaderDecalsToDelete.Clear();

        foreach (var (dec, indices) in loadedDecals)
            _chunkLoaderDecalsToDelete.Add(dec);

        foreach (var dec in _chunkLoaderDecalsToDelete)
        {
            if (!_decals.RemoveDecal(gridUid, dec))
            {
                foreach (var (decalId, indices) in loadedDecals)
                {
                    if (decalId == dec)
                    {
                        modified.Add(indices);
                        break;
                    }
                }
            }
        }
        component.LoadedDecals.Remove(chunk);
    }

    private void UnloadTiles(BiomeComponent component, EntityUid gridUid, MapGridComponent grid, Vector2i chunk, int seed, HashSet<Vector2i> modified, List<(Vector2i, Tile)> tiles)
    {
        ForEachTileInChunk(chunk, modified, indices =>
        {
            if (HasAnchoredEntity(gridUid, grid, indices))
            {
                modified.Add(indices);
                return;
            }

            if (!TryGetBiomeTile(indices, component.Layers, seed, null, out var biomeTile) ||
                _mapSystem.TryGetTileRef(gridUid, grid, indices, out var tileRef) && tileRef.Tile != biomeTile.Value)
            {
                modified.Add(indices);
                return;
            }

            tiles.Add((indices, Tile.Empty));
        });

        if (tiles.Count > 0)
        {
            _mapSystem.SetTiles(gridUid, grid, tiles);
            tiles.Clear();
        }
    }
}
