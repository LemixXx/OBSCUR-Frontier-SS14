// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Mono).
using Robust.Client.Graphics;

namespace Content.Client._Mono.BlackFlash;

public sealed partial class BlackFlashEffectSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;

    private BlackFlashOverlay _flash = default!;
    private BlackFlashImpactOverlay _impact = default!;

    public override void Initialize()
    {
        base.Initialize();
        _flash = new BlackFlashOverlay();
        _impact = new BlackFlashImpactOverlay();
        _overlay.AddOverlay(_flash);
        _overlay.AddOverlay(_impact);
    }

    public override void Shutdown()
    {
        _overlay.RemoveOverlay(_impact);
        _overlay.RemoveOverlay(_flash);
        _impact.Dispose();
        _flash.Dispose();
        base.Shutdown();
    }
}
