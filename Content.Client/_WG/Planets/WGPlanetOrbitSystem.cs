using Robust.Client.Graphics;
using Robust.Client.Player;

namespace Content.Client._WG.Planets;

/// <summary>Owns the orbit-layer planet overlay; everything it needs rides the orbit map as WGPlanetMapComponent.</summary>
public sealed partial class WGPlanetOrbitSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new WGPlanetOrbitOverlay(EntityManager, _player));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<WGPlanetOrbitOverlay>();
    }
}
