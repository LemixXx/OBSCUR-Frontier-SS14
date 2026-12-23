using System.Numerics;
using Content.Client._FarHorizons.StarSystem;
using Content.Client._LuaM.StarSystem;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._FarHorizons.StarSystem.Helpers;
using Robust.Client.Graphics;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.Shuttles.UI;

public sealed partial class ShuttleMapControl
{
    // Wave K: sector planet sizes (single place). Bodies keep a readable
    // floor that grows with Earth-radius, a cap so max zoom cannot flood the
    // scope, and larger edge markers for off-screen bodies.
    private const float MapPlanetMinRadius = 20f;
    private const float MapPlanetMaxRadius = 76f;
    private const float MapPlanetEdgeMinRadius = 16f;
    private const float MapPlanetEdgeMaxRadius = 20f;
    private const float MapPlanetEdgeMargin = 20f;

    private StarScopeSprite? _starScopeSprite;
    private PlanetScopeSprite? _planetScopeSprite;

    // Wave J: planet bodies on the sector map are drawn through the same
    // per-planet shaders as the stellar overlay (PlanetOverlay.SetupPlanetShader,
    // framed per body like WGPlanetScopeSprites), with the procedural
    // PlanetScopeSprite as fallback when a shader/palette is unavailable.
    // Shader instances are cached per Planet and disposed on system change.
    private PlanetOverlay? _planetOverlayBuilder;
    private readonly Dictionary<Planet, ShaderInstance?> _planetShaders = new();
    private PlanetarySystem? _planetShaderSystem;

    // Planets actually drawn this frame by DrawStarSystem (true position, or the
    // clamped edge position for off-screen bodies). DrawHudObjects (Hud.cs) and
    // the legacy grid layer use this to avoid stamping their own planet icon /
    // diamond over the body; hit-testing and selection brackets still apply.
    private readonly List<(string Name, Vector2 Pos, float Radius, bool Edge, Color Color)> _drawnMapPlanets = new();

    protected override void ExitedTree()
    {
        _starScopeSprite?.Dispose();
        _starScopeSprite = null;
        DisposeMapPlanetShaders();
        base.ExitedTree();
    }

    private void DisposeMapPlanetShaders()
    {
        foreach (var shader in _planetShaders.Values)
            shader?.Dispose();
        _planetShaders.Clear();
        _planetShaderSystem = null;
        _planetOverlayBuilder = null;
    }

    private void DrawStarSystem(DrawingHandleScreen handle, EntityUid viewedMapUid, EntityUid? shuttleEntity)
    {
        // Rebuilt every frame below; cleared even on the early returns so a
        // stale entry from a previous map/frame can never suppress HUD icons.
        _drawnMapPlanets.Clear();

        if (!EntManager.TryGetComponent<StarSystemMapComponent>(viewedMapUid, out var starSystem))
            return;

        // OBSCUR planets: the client builds the planetary system from the
        // replicated System/Star ids on state change; if that event was
        // missed (component appeared without a state update), rebuild here
        // instead of drawing an empty sector forever.
        if (starSystem.StarSystem == null && starSystem.System is { } systemId)
        {
            starSystem.StarSystem = EntManager
                .System<Content.Client._FarHorizons.StarSystem.StarSystemMapSystem>()
                .BuildPlanetarySystem(systemId, starSystem.Star);
        }

        if (starSystem.StarSystem == null)
            return;

        var mapUid = shuttleEntity is { } shuttle && EntManager.TryGetComponent<TransformComponent>(shuttle, out var shuttleXform)
            ? shuttleXform.MapUid ?? viewedMapUid
            : viewedMapUid;
        var matty = Matrix3Helpers.CreateInverseTransform(Offset, Angle.Zero);

        var centre = StarScopeSprite.DisplayCentre(EntManager, mapUid, starSystem.StarSystem.Star.Position);
        var starPos = Vector2.Transform(centre, matty);
        starPos = starPos with { Y = -starPos.Y };
        starPos = ScalePosition(starPos);
        var starRadius = Star.MAP_PIXEL_SIZE * starSystem.StarSystem.Star.VisualRadius * MinimapScale;

        _starScopeSprite ??= new StarScopeSprite(IoCManager.Resolve<IPrototypeManager>());
        _starScopeSprite.Draw(handle, starSystem.StarSystem, starPos, starRadius,
            0f, new UIBox2(Vector2.Zero, PixelSize));

        // OBSCUR HUD MAP: at sector zoom the shader body shrinks to a few pixels and
        // the star/black hole stops reading as either. Below ~16 px the shared
        // vector glyph (sparkle star / black-core accretion ring) takes over so the
        // stellar body stays identifiable on the black sector backdrop.
        var starBody = starSystem.StarSystem.Star;
        var starOffScreen = starPos.X < 16f || starPos.Y < 16f
            || starPos.X > PixelSize.X - 16f || starPos.Y > PixelSize.Y - 16f;
        if (starOffScreen && !string.IsNullOrEmpty(starBody.Name))
        {
            // Edge indicator for an off-screen stellar body (same pattern as planets).
            var clampedStar = new Vector2(
                Math.Clamp(starPos.X, 16f, MathF.Max(PixelSize.X - 16f, 16f)),
                Math.Clamp(starPos.Y, 16f, MathF.Max(PixelSize.Y - 16f, 16f)));
            DrawStarBodyIcon(handle, clampedStar, 16f, starBody); // Wave K: larger edge glyph
            var starDims = handle.GetDimensions(_font, starBody.Name, UIScale);
            ShuttleHudStyle.DrawBackdropLabel(handle, _font,
                new Vector2(clampedStar.X - starDims.X / 2f, clampedStar.Y + 12f),
                starBody.Name, UIScale, ShuttleHudStyle.Text);
        }
        else if (!starOffScreen && starRadius < 16f)
        {
            DrawStarBodyIcon(handle, starPos, Math.Clamp(starRadius * 1.6f, 12f, 24f), starBody); // Wave K
        }

        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        _planetScopeSprite ??= new PlanetScopeSprite(prototypes);
        var viewBounds = new UIBox2(Vector2.Zero, PixelSize);
        foreach (var planet in starSystem.StarSystem.Planets)
        {
            var planetPos = Vector2.Transform(planet.Position, matty);
            planetPos = planetPos with { Y = -planetPos.Y };
            planetPos = ScalePosition(planetPos);

            // Wave J: bodies are scope markers, not surface views. At sector
            // zoom the true radius collapses below a pixel (planets sit
            // 6k-27k m out while the default view spans 512 m), so the drawn
            // radius gets a readable floor that still grows with the body's
            // Earth-radius, and a cap so max zoom (WorldRange 48 m) cannot
            // flood the scope with one disc.
            // Wave K: floor/cap raised (was 11 + R*1.3, clamped to 38 px).
            var trueRadius = Planet.MAP_PIXEL_SIZE * planet.Radius * MinimapScale;
            var planetRadius = Math.Clamp(
                MathF.Max(trueRadius, MapPlanetMinRadius + planet.Radius * 2.2f),
                MapPlanetMinRadius, MapPlanetMaxRadius);
            var mainColor = GetMapPlanetMainColor(planet, prototypes);

            // OBSCUR planets: sector bodies sit 6k-27k m out, far beyond the
            // default 512 m view — drawing them only at their true position
            // made them effectively invisible. Off-screen bodies get an
            // edge-clamped marker with their name so the sector is always
            // readable at MAP zoom (and the max zoom now reaches them).
            const float edgeMargin = MapPlanetEdgeMargin;
            if (planetPos.X < edgeMargin || planetPos.Y < edgeMargin
                || planetPos.X > PixelSize.X - edgeMargin || planetPos.Y > PixelSize.Y - edgeMargin)
            {
                var clamped = new Vector2(
                    Math.Clamp(planetPos.X, edgeMargin, MathF.Max(PixelSize.X - edgeMargin, edgeMargin)),
                    Math.Clamp(planetPos.Y, edgeMargin, MathF.Max(PixelSize.Y - edgeMargin, edgeMargin)));
                var edgeRadius = Math.Clamp(planetRadius, MapPlanetEdgeMinRadius, MapPlanetEdgeMaxRadius);
                _drawnMapPlanets.Add((planet.Name, clamped, edgeRadius, true, mainColor));

                // Coloured planet body at the edge (shader, else procedural
                // sprite) instead of the flat blue glyph; the name is drawn
                // once, right below it. The procedural sprite is told not to
                // label (drawLabel: false) to avoid a duplicate name.
                if (!TryDrawMapPlanetShader(handle, starSystem.StarSystem, planet, clamped, edgeRadius, prototypes, viewBounds))
                    _planetScopeSprite.Draw(handle, planet, clamped, edgeRadius, _font, UIScale, viewBounds, drawLabel: false);

                var edgeDims = handle.GetDimensions(_font, planet.Name, UIScale);
                ShuttleHudStyle.DrawBackdropLabel(handle, _font,
                    new Vector2(clamped.X - edgeDims.X / 2f, clamped.Y + edgeRadius + 3f),
                    planet.Name, UIScale, ShuttleHudStyle.Text);
                continue;
            }

            var ringExtent = planet.Rings is { } rings ? rings.RadiusOuter * planetRadius : 0f;
            // Recorded radius is the body radius (not the ring extent) so the
            // proximity match below stays tight around the disc itself.
            _drawnMapPlanets.Add((planet.Name, planetPos, planetRadius, false, mainColor));

            // OBSCUR HUD: backdrop under the body's own name label (labelTop mirrors PlanetScopeSprite).
            var labelTop = planetPos.Y + MathF.Max(planetRadius, ringExtent * 0.35f) + 3f;
            ShuttleHudStyle.DrawBackdropRect(handle, _font, new Vector2(planetPos.X, labelTop), planet.Name, UIScale);

            // Wave J: the shader body replaces the old flat icon stamp — no
            // ShuttleMapIcons glyph is drawn over the planet any more. When
            // the shader path matched, it draws its own name/type label;
            // otherwise the procedural sprite labels itself.
            if (TryDrawMapPlanetShader(handle, starSystem.StarSystem, planet, planetPos, planetRadius, prototypes, viewBounds))
                DrawMapPlanetShaderLabel(handle, planet, planetPos, planetRadius, labelTop);
            else
                _planetScopeSprite.Draw(handle, planet, planetPos, planetRadius, _font, UIScale, viewBounds);
        }
    }

    /// <summary>
    ///     Finds a planet drawn this frame by <see cref="DrawStarSystem"/> for a
    ///     HUD object: by name, by screen proximity to the drawn body, or (for
    ///     edge-clamped bodies) by the clamped screen position. Used by the HUD
    ///     layer and the legacy grid layer to skip their own planet glyph.
    /// </summary>
    private bool TryGetDrawnMapPlanet(Vector2 screenPos, string? hudName,
        out (string Name, Vector2 Pos, float Radius, bool Edge, Color Color) drawn)
    {
        drawn = (string.Empty, Vector2.Zero, 0f, false, Color.Transparent);

        if (!string.IsNullOrEmpty(hudName))
        {
            foreach (var entry in _drawnMapPlanets)
            {
                if (string.Equals(entry.Name, hudName, StringComparison.OrdinalIgnoreCase))
                {
                    drawn = entry;
                    return true;
                }
            }
        }

        foreach (var entry in _drawnMapPlanets)
        {
            var tolerance = entry.Radius + 10f;
            if ((screenPos - entry.Pos).LengthSquared() <= tolerance * tolerance)
            {
                drawn = entry;
                return true;
            }
        }

        const float edgeMargin = MapPlanetEdgeMargin;
        var clamped = new Vector2(
            Math.Clamp(screenPos.X, edgeMargin, MathF.Max(PixelSize.X - edgeMargin, edgeMargin)),
            Math.Clamp(screenPos.Y, edgeMargin, MathF.Max(PixelSize.Y - edgeMargin, edgeMargin)));
        foreach (var entry in _drawnMapPlanets)
        {
            if (entry.Edge && (clamped - entry.Pos).LengthSquared() <= 4f)
            {
                drawn = entry;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Draws one planet body through its own planet shader, framed in a
    ///     square around the centre exactly like WGPlanetScopeSprites (core of
    ///     radius 1 inside a reach square; lit from the star's world direction).
    ///     Returns false when no shader/palette prototype exists so the caller
    ///     falls back to the procedural sprite.
    /// </summary>
    private bool TryDrawMapPlanetShader(DrawingHandleScreen handle, PlanetarySystem system, Planet planet,
        Vector2 centre, float radius, IPrototypeManager prototypes, UIBox2 bounds)
    {
        if (radius <= 0f || system.Planets.Count > 12)
            return false;

        if (!ReferenceEquals(_planetShaderSystem, system))
        {
            foreach (var oldShader in _planetShaders.Values)
                oldShader?.Dispose();
            _planetShaders.Clear();
            _planetShaderSystem = system;
        }

        _planetOverlayBuilder ??= new PlanetOverlay(EntManager, prototypes);
        if (!_planetShaders.TryGetValue(planet, out var shader))
        {
            shader = _planetOverlayBuilder.SetupPlanetShader(planet, system.Star);
            _planetShaders[planet] = shader;
        }

        if (shader == null)
            return false;

        var reach = planet.Rings is { } rings ? MathF.Max(1.35f, rings.RadiusOuter + 0.15f) : 1.35f;
        var half = radius * reach;
        var box = UIBox2.FromDimensions(centre - new Vector2(half), new Vector2(half * 2f));
        if (!box.Intersects(bounds))
            return false;

        shader.SetParameter("planetaryRadiusFactor", 1f);
        shader.SetParameter("planetRadius", 1f);
        shader.SetParameter("parallaxCenter", planet.Position);
        shader.SetParameter("viewportMin", planet.Position - new Vector2(reach));
        shader.SetParameter("viewportSize", new Vector2(reach * 2f));

        var toStar = system.Star.Position - planet.Position;
        var light = toStar.LengthSquared() > 0.0001f ? Vector2.Normalize(toStar) : Vector2.UnitX;
        shader.SetParameter("starPos", planet.Position + light * 1000f);

        handle.UseShader(shader);
        handle.DrawRect(box, Color.White);
        handle.UseShader(null);
        return true;
    }

    /// <summary>
    ///     Name/type label for a shader-drawn planet, mirroring
    ///     PlanetScopeSprite (white name over the caller's backdrop, type line
    ///     on larger bodies only, so small discs stay uncluttered).
    /// </summary>
    private void DrawMapPlanetShaderLabel(DrawingHandleScreen handle, Planet planet, Vector2 centre,
        float radius, float labelTop)
    {
        if (string.IsNullOrEmpty(planet.Name))
            return;

        var nameSize = handle.GetDimensions(_font, planet.Name, UIScale);
        handle.DrawString(_font, new Vector2(centre.X - nameSize.X / 2f, labelTop),
            planet.Name, UIScale, Color.White.WithAlpha(0.9f));

        if (radius < 24f) // Wave K: type line only on the larger bodies
            return;

        var typeKey = planet.Shader switch
        {
            "GasGiant" => "star-system-planet-type-gas-giant",
            "IceGiant" => "star-system-planet-type-ice-giant",
            _ => planet.Liquid?.Emmissive == true
                ? "star-system-planet-type-volcanic"
                : "star-system-planet-type-rocky"
        };
        var typeText = Loc.GetString(typeKey);
        var typeSize = handle.GetDimensions(_font, typeText, UIScale * 0.8f);
        handle.DrawString(_font, new Vector2(centre.X - typeSize.X / 2f, labelTop + nameSize.Y),
            typeText, UIScale * 0.8f, Color.LightSteelBlue.WithAlpha(0.8f));
    }

    /// <summary>
    ///     The body's main surface colour (palette Color2, else its atmosphere)
    ///     for edge markers / records; HudBlue when neither prototype resolves.
    /// </summary>
    private static Color GetMapPlanetMainColor(Planet planet, IPrototypeManager prototypes)
    {
        if (prototypes.TryIndex(planet.Palette, out var palette) && palette.Color2.A > 0f)
            return palette.Color2;

        if (planet.Atmosphere is { } atmosphere && atmosphere.Color.A > 0f)
            return atmosphere.Color;

        return HudBlue;
    }

    /// <summary>
    ///     Small-size stellar-body glyph: sparkle star for a normal star (in the
    ///     star's own colour when set), black-core accretion ring for a black hole.
    ///     The detailed shader sprite still draws underneath at readable sizes.
    /// </summary>
    private static void DrawStarBodyIcon(DrawingHandleScreen handle, Vector2 pos, float size, Star star)
    {
        if (StarOverlay.IsBlackHole(star))
        {
            ShuttleMapIcons.Draw(handle, pos, size, ShuttleMapIconKind.BlackHole, ShuttleHudStyle.Accent);
            return;
        }

        var color = star.Color.A > 0 && star.Color != Color.Black && star.Color != Color.White
            ? star.Color
            : ShuttleHudStyle.Warning;
        ShuttleMapIcons.Draw(handle, pos, size, ShuttleMapIconKind.Star, color);
    }
}
