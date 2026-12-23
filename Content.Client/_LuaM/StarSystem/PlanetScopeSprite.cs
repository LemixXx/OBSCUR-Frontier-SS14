using System.Numerics;
using Content.Shared._FarHorizons.StarSystem.Helpers;
using Content.Shared._FarHorizons.StarSystem.Prototypes;
using Robust.Client.Graphics;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Client._LuaM.StarSystem;

/// <summary>
/// Procedural planet glyph for the shuttle navigation/map scopes: surface palette, shading,
/// bands or continents, polar cap, atmosphere rim and rings, scaled to the planet's radius.
/// Keeps every body visually distinct instead of one flat steel-blue disc.
/// </summary>
public sealed class PlanetScopeSprite
{
    private readonly IPrototypeManager _prototypes;
    private readonly Dictionary<string, (Color C1, Color C2, Color C3, Color C4)> _palettes = new();

    public PlanetScopeSprite(IPrototypeManager prototypes)
    {
        _prototypes = prototypes;
    }

    public void Draw(DrawingHandleScreen handle, Planet planet, Vector2 centre, float radius,
        Font font, float fontScale, UIBox2 bounds, bool drawLabel = true)
    {
        if (radius <= 0f)
            return;

        var ringExtent = 0f;
        if (planet.Rings is { } rings)
            ringExtent = rings.RadiusOuter * radius;

        var labelTop = centre.Y + MathF.Max(radius, ringExtent * 0.35f) + 3f;
        if (radius < 4f && !new UIBox2(centre - new Vector2(radius), new Vector2(radius * 2f)).Intersects(bounds))
            return;

        var (c1, c2, c3, c4) = GetPalette(planet);
        var isGiant = planet.Shader is "GasGiant" or "IceGiant";
        var tilt = 0.38f;

        // Back half of the rings first; the disc covers the middle.
        if (planet.Rings is { } ringData)
            DrawRings(handle, centre, radius, ringData, tilt, front: false);

        // Surface: base colour, lit side, rim.
        handle.DrawCircle(centre, radius, c2);
        handle.DrawCircle(centre + new Vector2(-radius * 0.24f, -radius * 0.20f), radius * 0.60f,
            c1.WithAlpha(0.55f));

        if (isGiant)
        {
            // Horizontal cloud bands, clipped to the disc chord at each height.
            var bands = planet.Shader == "GasGiant" ? 7 : 5;
            for (var i = 0; i < bands; i++)
            {
                var y = -radius * 0.62f + radius * 1.24f * i / (bands - 1f);
                var halfChord = MathF.Sqrt(Math.Max(radius * radius - y * y, 0f)) * 0.97f;
                var bandColor = (i % 3) switch { 0 => c1, 1 => c3, _ => c4 };
                handle.DrawLine(centre + new Vector2(-halfChord, y), centre + new Vector2(halfChord, y),
                    bandColor.WithAlpha(0.75f));
            }
            // Storm spot on gas giants.
            if (planet.Shader == "GasGiant" && radius > 8f)
                handle.DrawCircle(centre + new Vector2(radius * 0.28f, radius * 0.18f), radius * 0.16f,
                    c4.WithAlpha(0.8f));
        }
        else
        {
            // Rocky surface: deterministic continent blobs derived from the body's name/rotation.
            var seed = (int) HashName(planet.Name) ^ (int) (planet.Rotation * 997f);
            for (var i = 0; i < 3; i++)
            {
                var angle = NextFraction(ref seed) * MathF.Tau;
                var dist = radius * (0.18f + 0.30f * NextFraction(ref seed));
                var blobR = radius * (0.16f + 0.16f * NextFraction(ref seed));
                blobR = MathF.Min(blobR, radius * 0.92f - dist);
                if (blobR <= 0.5f)
                    continue;
                var blobPos = centre + new Vector2(MathF.Cos(angle) * dist, MathF.Sin(angle) * dist * 0.8f);
                handle.DrawCircle(blobPos, blobR, (i == 1 ? c4 : c3).WithAlpha(0.85f));
            }

            // Oceans / magma seas.
            if (planet.Liquid is { } liquid && radius > 5f)
            {
                var seaColor = planet.Liquid.Emmissive ? liquid.Color : liquid.ShallowColor;
                handle.DrawCircle(centre + new Vector2(-radius * 0.18f, radius * 0.30f), radius * 0.22f,
                    seaColor.WithAlpha(0.9f));
                handle.DrawCircle(centre + new Vector2(radius * 0.30f, radius * 0.38f), radius * 0.13f,
                    liquid.Color.WithAlpha(0.9f));
            }
        }

        // Polar cap.
        var capCoverage = planet.CustomData.Floats.TryGetValue("polarCapCoverage", out var cov) ? cov : 0.15f;
        var capR = radius * Math.Clamp(0.12f + capCoverage * 0.5f, 0.12f, 0.34f);
        if (radius > 5f)
            handle.DrawCircle(centre + new Vector2(0f, -radius * 0.78f), capR, c4.WithAlpha(0.85f));

        // Dark rim so the disc reads as a sphere on any background.
        handle.DrawCircle(centre, radius * 0.99f, Color.Black.WithAlpha(0.35f), false);

        // Atmosphere halo.
        if (planet.Atmosphere is { } atmosphere)
        {
            var glow = 1.10f + Math.Clamp(atmosphere.Thickness, 0f, 0.35f);
            handle.DrawCircle(centre, radius * glow, atmosphere.Color.WithAlpha(0.85f), false);
            handle.DrawCircle(centre, radius * (glow + 0.05f), atmosphere.Color.WithAlpha(0.30f), false);
        }

        // Front half of the rings over the disc.
        if (planet.Rings is { } frontRings)
            DrawRings(handle, centre, radius, frontRings, tilt, front: true);

        // Labels: name always once legible, type line on larger glyphs.
        // Callers that draw the label themselves (edge markers, HUD radar discs)
        // pass drawLabel: false so the name is never stamped twice.
        if (!drawLabel || radius < 5f)
            return;

        var nameSize = handle.GetDimensions(font, planet.Name, fontScale);
        handle.DrawString(font, new Vector2(centre.X - nameSize.X / 2f, labelTop),
            planet.Name, fontScale, Color.White.WithAlpha(0.9f));

        if (radius >= 10f)
        {
            var typeKey = planet.Shader switch
            {
                "GasGiant" => "star-system-planet-type-gas-giant",
                "IceGiant" => "star-system-planet-type-ice-giant",
                _ => planet.Liquid?.Emmissive == true
                    ? "star-system-planet-type-volcanic"
                    : "star-system-planet-type-rocky"
            };
            var typeText = Loc.GetString(typeKey);
            var typeSize = handle.GetDimensions(font, typeText, fontScale * 0.8f);
            handle.DrawString(font, new Vector2(centre.X - typeSize.X / 2f, labelTop + nameSize.Y),
                typeText, fontScale * 0.8f, Color.LightSteelBlue.WithAlpha(0.8f));
        }
    }

    private void DrawRings(DrawingHandleScreen handle, Vector2 centre, float radius, PlanetaryRings rings,
        float tilt, bool front)
    {
        var inner = rings.RadiusInner * radius;
        var outer = rings.RadiusOuter * radius;
        if (outer <= radius)
            return;

        var cosTilt = MathF.Cos(tilt);
        var sinTilt = MathF.Sin(tilt);
        var bands = new[] { (0.15f, rings.Color1), (0.5f, rings.Color2), (0.85f, rings.Color3) };
        const int segments = 40;

        foreach (var (fraction, color) in bands)
        {
            var ringR = inner + (outer - inner) * fraction;
            var ry = ringR * 0.32f;
            if (ringR <= 1f)
                continue;

            var prev = EllipsePoint(centre, ringR, ry, 0f, cosTilt, sinTilt);
            for (var i = 1; i <= segments; i++)
            {
                var t = MathF.Tau * i / segments;
                var point = EllipsePoint(centre, ringR, ry, t, cosTilt, sinTilt);
                // Front half is the lower arc (sin > 0 before tilt); draw it after the disc.
                var midSin = MathF.Sin(t - MathF.Tau / segments / 2f);
                if (front ? midSin > 0f : midSin <= 0f)
                    handle.DrawLine(prev, point, color.WithAlpha(0.85f));
                prev = point;
            }
        }
    }

    private static Vector2 EllipsePoint(Vector2 centre, float rx, float ry, float t, float cosTilt, float sinTilt)
    {
        var x = MathF.Cos(t) * rx;
        var y = MathF.Sin(t) * ry;
        return centre + new Vector2(x * cosTilt - y * sinTilt, x * sinTilt + y * cosTilt);
    }

    private (Color C1, Color C2, Color C3, Color C4) GetPalette(Planet planet)
    {
        var key = planet.Palette.Id;
        if (_palettes.TryGetValue(key, out var cached))
            return cached;

        (Color, Color, Color, Color) palette = planet.Shader switch
        {
            "GasGiant" => (Color.FromHex("#E8C890"), Color.FromHex("#C89858"), Color.FromHex("#9A6A38"), Color.FromHex("#FFF0D8")),
            "IceGiant" => (Color.FromHex("#8FE8FF"), Color.FromHex("#38A8D8"), Color.FromHex("#1878B8"), Color.FromHex("#E8FFFF")),
            _ => (Color.FromHex("#B8D8E8"), Color.FromHex("#5A8AB8"), Color.FromHex("#38608A"), Color.FromHex("#E8F4FF"))
        };

        if (_prototypes.TryIndex(planet.Palette, out var proto))
            palette = (proto.Color1, proto.Color2, proto.Color3, proto.Color4);

        _palettes[key] = palette;
        return palette;
    }

    private static uint HashName(string name)
    {
        var hash = 2166136261u;
        foreach (var ch in name)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return hash;
    }

    private static float NextFraction(ref int seed)
    {
        // Small deterministic LCG; visual placement only.
        seed = seed * 1103515245 + 12345;
        return ((seed >> 8) & 0xFFFF) / 65535f;
    }
}
