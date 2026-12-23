using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client._LuaM.Parallax;

/// <summary>
/// Minimal client-side sky offset provider used by the sector star/planet overlays.
/// OBSCUR: the full Wolfgate zone parallax system is not ported; the sky is anchored to the viewport.
/// </summary>
public sealed partial class ZoneParallaxSystem : EntitySystem
{
    public Vector2 GetSkyOffset(in OverlayDrawArgs args) => Vector2.Zero;

    public (Vector2 Min, Vector2 Center) GetSkyView(in OverlayDrawArgs args)
    {
        var offset = GetSkyOffset(args);
        var center = args.Viewport.Eye?.Position.Position ?? args.WorldAABB.Center;
        return (args.WorldAABB.BottomLeft - offset, center - offset);
    }
}
