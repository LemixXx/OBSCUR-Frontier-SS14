using Content.Server.Salvage.Expeditions;
using Content.Shared.Shuttles.Components;

namespace Content.Server._Mono.SpaceArtillery;

/// <summary>
/// Shared restrictions for ship-mounted weapons: no firing in FTL, on disabled/pacifist grids
/// or on salvage expedition maps.
/// </summary>
public static class ShipWeaponGridCheck
{
    public static bool CanFireWeapons(EntityUid grid, IEntityManager entMan)
    {
        if (entMan.Deleted(grid)
            || entMan.HasComponent<FTLComponent>(grid)
            || entMan.HasComponent<SpaceArtilleryDisabledGridComponent>(grid))
            return false;

        if (!entMan.TryGetComponent<TransformComponent>(grid, out var gridXform))
            return false;

        if (gridXform.MapUid != null && entMan.HasComponent<SalvageExpeditionComponent>(gridXform.MapUid.Value))
            return false;

        return true;
    }
}
