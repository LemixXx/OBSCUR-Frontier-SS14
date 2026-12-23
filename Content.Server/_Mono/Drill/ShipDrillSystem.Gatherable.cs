using Content.Server.Gatherable.Components;

namespace Content.Server._Mono.Drill;

public sealed partial class ShipDrillSystem
{
    [Dependency] private EntityQuery<GatherableComponent> _gatherQuery = default!;

    public void DrillGatherable(EntityUid drilled, EntityUid drill)
    {
        if (_gatherQuery.TryComp(drilled, out var gather))
        {
            // OBSCUR adaptation: upstream Gather() has no ignore-tags flag; passing a null
            // gatherer makes all loot tables spawn (monolith passes its own flag for the same).
            _gather.Gather(drilled, null, gather);
        }
    }
}
