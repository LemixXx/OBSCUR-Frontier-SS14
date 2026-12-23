using Content.Shared.EntityTable;
using Content.Shared.Storage;
using Robust.Shared.Prototypes;

namespace Content.Shared.Procedural.DungeonLayers;


/// <summary>
/// Spawns mobs inside of the dungeon randomly.
/// </summary>
public sealed partial class MobsDunGen : IDunGenLayer
{
    // Counts separate to config to avoid some duplication.

    [DataField]
    public int MinCount = 1;

    [DataField]
    public int MaxCount = 1;

    [DataField]
    public ProtoId<EntityTablePrototype>? Contents;

    /// <summary>OBSCUR/Monolith legacy WG POI format: direct spawn entries instead of an entity table.</summary>
    [DataField]
    public List<Content.Shared.Storage.EntitySpawnEntry> Groups = new();
}
