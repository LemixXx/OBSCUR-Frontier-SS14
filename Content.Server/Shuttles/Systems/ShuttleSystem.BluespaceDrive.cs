using Robust.Shared.Map;

namespace Content.Server.Shuttles.Systems;

/// <summary>
/// Server-side <see cref="CanFTLTo"/>: the shared destination/disk checks
/// plus the bluespace-drive gate, so every server-validated console jump
/// (position and beacon) requires a ready drive on the grid. The client
/// keeps the shared (ungated) version for UI hints; the server refusal is
/// authoritative and surfaces its reason through <see cref="CanFTL"/>.
/// </summary>
public sealed partial class ShuttleSystem
{
    public override bool CanFTLTo(EntityUid shuttleUid, MapId targetMap, EntityUid consoleUid)
    {
        if (!base.CanFTLTo(shuttleUid, targetMap, consoleUid))
            return false;

        return _bluespaceDrive.CanJump(shuttleUid, out _);
    }
}
