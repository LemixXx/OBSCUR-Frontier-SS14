using System.Numerics;
using Content.Client._FarHorizons.StarSystem;
using Content.Client._LuaM.StarSystem;
using Content.Shared._FarHorizons.StarSystem;
using Content.Shared._FarHorizons.StarSystem.Helpers;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client.Shuttles.UI;

/// <summary>
///     Wave L: sector celestial layer on the local radar / mass scanner.
///     Drawn under the grids and contacts (same slot as the Wave K planet
///     terrain layer, whose map guard is the mirror image of this one: the
///     sector layer only runs on maps with a <see cref="StarSystemMapComponent"/>).
///     Fix4 is honoured by construction — true NAV radii are never used raw:
///     the star core is capped at 20 px, planets at the HUD radar band
///     (12–18 px), and bodies outside the scope become edge-clamped markers
///     with name + distance instead of giant translucent discs. The star is
///     always drawn; planets are limited to the nearest 12 bodies so a full
///     system cannot flood a small scope with labels.
/// </summary>
public partial class ShuttleNavControl
{
    // Wave L caps (single place, mirroring the Wave K HUD radar planet band).
    private const float NavStarMinRadius = 11f;
    private const float NavStarMaxRadius = 20f;
    private const float NavStarEdgeGlyphSize = 17f;
    private const float NavPlanetEdgeMargin = 18f;
    private const float NavPlanetEdgeMinRadius = 11f;
    private const float NavPlanetEdgeMaxRadius = 14f;
    private const int NavMaxPlanets = 12;

    private StarScopeSprite? _starScopeSprite;
    private PlanetScopeSprite? _planetScopeSprite;
    private PlanetarySystem? _navCelestialSystem;

    /// <summary>Planets actually drawn this frame by the sector layer (true or edge-clamped
    /// position), so the HUD layer and the legacy grid layer can skip their own planet
    /// glyph/label on top of the body — same pattern as the MAP `_drawnMapPlanets`.</summary>
    private readonly List<(string Name, Vector2 Pos, float Radius, bool Edge, Color Color, Vector2 WorldPos)> _drawnNavPlanets = new();

    private readonly List<NavPlanetCandidate> _navCandidates = new();

    private sealed class NavPlanetCandidate
    {
        public NavPlanetCandidate(Planet planet, float distance)
        {
            Planet = planet;
            Distance = distance;
        }

        public Planet Planet { get; }
        public float Distance { get; }
    }

    protected override void ExitedTree()
    {
        _starScopeSprite?.Dispose();
        _starScopeSprite = null;
        _navCelestialSystem = null;
        base.ExitedTree();
    }

    /// <summary>Drops the cached star shader when the drawn system changes or the map
    /// stops being a sector map, so a new round/system never reuses stale instances.</summary>
    private void ClearNavCelestialShader()
    {
        _starScopeSprite?.Dispose();
        _starScopeSprite = null;
        _navCelestialSystem = null;
    }

    private void DrawStarSystem(DrawingHandleScreen handle, Matrix3x2 worldToView, Vector2 ownMapPos, MapId ownMapId)
    {
        // Rebuilt every frame; cleared even on the early returns so a stale
        // entry from a previous map/frame can never suppress HUD icons.
        _drawnNavPlanets.Clear();

        if (PixelSize.X <= 0f || PixelSize.Y <= 0f || ownMapId == MapId.Nullspace)
            return;

        var mapUid = _maps.GetMapOrInvalid(ownMapId);
        if (mapUid == EntityUid.Invalid
            || !EntManager.TryGetComponent<StarSystemMapComponent>(mapUid, out var starSystem))
        {
            // Left the sector (orbit/planet map, round change): release the
            // cached star shader instead of holding it until the tree exits.
            if (_navCelestialSystem != null)
                ClearNavCelestialShader();
            return;
        }

        // Lazily rebuild the planetary system from the replicated ids if the
        // state-change build was missed (same fix as the MAP control), instead
        // of an empty radar forever.
        if (starSystem.StarSystem == null && starSystem.System is { } systemId)
        {
            starSystem.StarSystem = EntManager
                .System<Content.Client._FarHorizons.StarSystem.StarSystemMapSystem>()
                .BuildPlanetarySystem(systemId, starSystem.Star);
        }

        if (starSystem.StarSystem is not { } system || system.Star == null)
            return;

        if (!ReferenceEquals(_navCelestialSystem, system))
        {
            // StarScopeSprite caches one shader per Star; dispose the previous
            // system's instances instead of leaking them across rounds.
            ClearNavCelestialShader();
            _navCelestialSystem = system;
        }

        var viewScale = MathF.Sqrt(worldToView.M11 * worldToView.M11 + worldToView.M12 * worldToView.M12);
        if (viewScale <= 0f)
            return;

        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        var bounds = new UIBox2(Vector2.Zero, PixelSize);
        var turn = MathF.Atan2(worldToView.M12, worldToView.M11);

        DrawNavStar(handle, system, mapUid, worldToView, viewScale, turn, bounds, ownMapPos);
        DrawNavPlanets(handle, system, worldToView, viewScale, bounds, prototypes, ownMapPos);
    }

    /// <summary>
    ///     The sector star (or black hole / supernova) always draws: capped
    ///     sprite disc on scope, edge glyph with name + distance off scope.
    /// </summary>
    private void DrawNavStar(DrawingHandleScreen handle, PlanetarySystem system, EntityUid mapUid,
        Matrix3x2 worldToView, float viewScale, float turn, UIBox2 bounds, Vector2 ownMapPos)
    {
        var star = system.Star;
        var centre = StarScopeSprite.DisplayCentre(EntManager, mapUid, star.Position);
        var starPos = Vector2.Transform(centre, worldToView);
        var distance = Vector2.Distance(centre, ownMapPos);

        // Fix4 guard: the raw NAV radius (500 * VisualRadius * viewScale) is
        // hundreds of pixels at local ranges; the drawn core is hard-capped.
        var trueRadius = Star.NAV_PIXEL_SIZE * star.VisualRadius * viewScale;
        var starRadius = Math.Clamp(trueRadius, NavStarMinRadius, NavStarMaxRadius);

        var offScreen = starPos.X < starRadius || starPos.Y < starRadius
                        || starPos.X > PixelSize.X - starRadius || starPos.Y > PixelSize.Y - starRadius;
        if (offScreen)
        {
            var clamped = new Vector2(
                Math.Clamp(starPos.X, NavStarEdgeGlyphSize, MathF.Max(PixelSize.X - NavStarEdgeGlyphSize, NavStarEdgeGlyphSize)),
                Math.Clamp(starPos.Y, NavStarEdgeGlyphSize, MathF.Max(PixelSize.Y - NavStarEdgeGlyphSize, NavStarEdgeGlyphSize)));
            DrawNavStarIcon(handle, clamped, NavStarEdgeGlyphSize, star);
            DrawNavCelestialLabel(handle, clamped, NavStarEdgeGlyphSize, star.Name, distance, GetNavStarColor(star));
            return;
        }

        _starScopeSprite ??= new StarScopeSprite(IoCManager.Resolve<IPrototypeManager>());
        _starScopeSprite.Draw(handle, system, starPos, starRadius, turn, bounds);

        // At capped radar sizes the shader core of a black hole / supernova
        // shrinks to a few pixels inside its reach square (MAP Wave K does
        // the same below 16 px): keep the body identifiable with the glyph.
        var isBlackHole = StarOverlay.IsBlackHole(star);
        if (starRadius < 16f || isBlackHole || star.Shader == "SupernovaStar")
            DrawNavStarIcon(handle, starPos, Math.Clamp(starRadius * 1.5f, 12f, NavStarMaxRadius), star);

        DrawNavCelestialLabel(handle, starPos, starRadius, star.Name, distance, GetNavStarColor(star));
    }

    /// <summary>
    ///     Sector planets nearest-first (star excluded, always drawn): coloured
    ///     palette discs on scope, edge-clamped markers with name + distance
    ///     off scope. Bodies beyond the nearest <see cref="NavMaxPlanets"/> are
    ///     culled so edge labels stay readable on the mass scanner's rim.
    /// </summary>
    private void DrawNavPlanets(DrawingHandleScreen handle, PlanetarySystem system, Matrix3x2 worldToView,
        float viewScale, UIBox2 bounds, IPrototypeManager prototypes, Vector2 ownMapPos)
    {
        _navCandidates.Clear();
        foreach (var planet in system.Planets)
            _navCandidates.Add(new NavPlanetCandidate(planet, Vector2.Distance(planet.Position, ownMapPos)));

        _navCandidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        _planetScopeSprite ??= new PlanetScopeSprite(prototypes);
        var drawn = Math.Min(_navCandidates.Count, NavMaxPlanets);

        // Farthest of the drawn set first, so nearer bodies paint on top.
        for (var i = drawn - 1; i >= 0; i--)
        {
            var candidate = _navCandidates[i];
            var planet = candidate.Planet;
            var distance = candidate.Distance;
            var planetPos = Vector2.Transform(planet.Position, worldToView);
            var mainColor = GetNavPlanetMainColor(planet, prototypes);

            // Wave K radar band: readable floor growing with Earth-radius,
            // hard cap so a close range can never flood the scope (Fix4).
            var trueRadius = Planet.NAV_PIXEL_SIZE * planet.Radius * viewScale;
            var floor = HudRadarPlanetMinRadius - 1f + planet.Radius * 0.7f;
            var planetRadius = Math.Clamp(MathF.Max(trueRadius, floor), HudRadarPlanetMinRadius, HudRadarPlanetMaxRadius);

            var offScreen = planetPos.X < NavPlanetEdgeMargin || planetPos.Y < NavPlanetEdgeMargin
                            || planetPos.X > PixelSize.X - NavPlanetEdgeMargin
                            || planetPos.Y > PixelSize.Y - NavPlanetEdgeMargin;
            if (offScreen)
            {
                var clamped = new Vector2(
                    Math.Clamp(planetPos.X, NavPlanetEdgeMargin, MathF.Max(PixelSize.X - NavPlanetEdgeMargin, NavPlanetEdgeMargin)),
                    Math.Clamp(planetPos.Y, NavPlanetEdgeMargin, MathF.Max(PixelSize.Y - NavPlanetEdgeMargin, NavPlanetEdgeMargin)));
                var edgeRadius = Math.Clamp(planetRadius, NavPlanetEdgeMinRadius, NavPlanetEdgeMaxRadius);
                _drawnNavPlanets.Add((planet.Name ?? string.Empty, clamped, edgeRadius, true, mainColor, planet.Position));

                _planetScopeSprite.Draw(handle, planet, clamped, edgeRadius, HudFont, UIScale, bounds, drawLabel: false);
                // Palette-coloured rim so the edge marker reads as this body,
                // not as a generic contact.
                handle.DrawCircle(clamped, edgeRadius + 2f, mainColor.WithAlpha(0.9f), false);
                DrawNavCelestialLabel(handle, clamped, edgeRadius, planet.Name, distance, ShuttleHudStyle.Text);
                continue;
            }

            _drawnNavPlanets.Add((planet.Name ?? string.Empty, planetPos, planetRadius, false, mainColor, planet.Position));

            // The sprite's own name label is replaced by the radar-style
            // "Name · distance" label below (same text the HUD layer draws
            // for planet contacts), so deduping the HUD label loses nothing.
            _planetScopeSprite.Draw(handle, planet, planetPos, planetRadius, HudFont, UIScale, bounds, drawLabel: false);

            var ringExtent = planet.Rings is { } rings ? rings.RadiusOuter * planetRadius * 0.35f : 0f;
            var labelOffset = MathF.Max(planetRadius, ringExtent);
            DrawNavCelestialLabel(handle, planetPos, labelOffset, planet.Name, distance, ShuttleHudStyle.Text);
        }
    }

    /// <summary>
    ///     Radar-style "Name · distance" label under a celestial disc/marker,
    ///     clamped inside the scope and flipped above the marker at the bottom
    ///     rim. Empty when both HUD name/distance toggles are off.
    /// </summary>
    private void DrawNavCelestialLabel(DrawingHandleScreen handle, Vector2 centrePx, float radius,
        string? name, float distance, Color color)
    {
        var text = string.Empty;
        if (ShowHudNames && !string.IsNullOrWhiteSpace(name))
            text = name;

        if (ShowHudDistances)
        {
            var distText = FormatHudDistance(distance);
            text = text.Length == 0 ? distText : text + " · " + distText;
        }

        if (text.Length == 0)
            return;

        var dims = handle.GetDimensions(HudFont, text, UIScale);
        var x = Math.Clamp(centrePx.X - dims.X / 2f, 4f, MathF.Max(PixelSize.X - dims.X - 4f, 4f));
        var y = centrePx.Y + radius + 3f;
        if (y + dims.Y > PixelSize.Y - 2f)
            y = Math.Max(centrePx.Y - radius - dims.Y - 3f, 2f);

        ShuttleHudStyle.DrawBackdropLabel(handle, HudFont, new Vector2(x, y), text, UIScale, color);
    }

    /// <summary>
    ///     Finds a planet drawn this frame by the sector layer for a HUD object
    ///     or legacy planet grid: by name, by world proximity to the body, by
    ///     screen proximity to the drawn disc, or (for edge-clamped bodies) by
    ///     the clamped screen position. Mirrors the MAP lookup.
    /// </summary>
    private bool TryGetDrawnNavPlanet(Vector2 screenPos, string? name, Vector2 worldPos,
        out (string Name, Vector2 Pos, float Radius, bool Edge, Color Color, Vector2 WorldPos) drawn)
    {
        drawn = (string.Empty, Vector2.Zero, 0f, false, Color.Transparent, Vector2.Zero);

        if (!string.IsNullOrEmpty(name))
        {
            foreach (var entry in _drawnNavPlanets)
            {
                if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    drawn = entry;
                    return true;
                }
            }
        }

        foreach (var entry in _drawnNavPlanets)
        {
            var tolerance = entry.Radius + 10f;
            if ((screenPos - entry.Pos).LengthSquared() <= tolerance * tolerance)
            {
                drawn = entry;
                return true;
            }
        }

        foreach (var entry in _drawnNavPlanets)
        {
            // Planet grids sit on their body; sector planets are thousands of
            // metres apart, so a 50 m world match cannot hit a neighbour.
            if ((worldPos - entry.WorldPos).LengthSquared() <= 2500f)
            {
                drawn = entry;
                return true;
            }
        }

        var clamped = new Vector2(
            Math.Clamp(screenPos.X, NavPlanetEdgeMargin, MathF.Max(PixelSize.X - NavPlanetEdgeMargin, NavPlanetEdgeMargin)),
            Math.Clamp(screenPos.Y, NavPlanetEdgeMargin, MathF.Max(PixelSize.Y - NavPlanetEdgeMargin, NavPlanetEdgeMargin)));
        foreach (var entry in _drawnNavPlanets)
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
    ///     True when a legacy grid is a planet grid whose body the sector layer
    ///     already drew this frame (name/prototype contains "planet", same
    ///     classification the MAP layer and the server HUD use), so the grid
    ///     loop can skip its IFF label and (on scope) its grid outline.
    /// </summary>
    private bool TryGetDrawnNavPlanetGrid(EntityUid gridUid, Vector2 gridMapPos, Vector2 screenPos, out bool edge)
    {
        edge = false;
        if (_drawnNavPlanets.Count == 0)
            return false;

        if (!EntManager.TryGetComponent<MetaDataComponent>(gridUid, out var meta))
            return false;

        var haystack = (meta.EntityName + " " + (meta.EntityPrototype?.ID ?? string.Empty)).ToLowerInvariant();
        if (!haystack.Contains("planet"))
            return false;

        if (!TryGetDrawnNavPlanet(screenPos, meta.EntityName, gridMapPos, out var drawn))
            return false;

        edge = drawn.Edge;
        return true;
    }

    /// <summary>Small-size stellar-body glyph (MAP Wave K): sparkle star in the
    /// star's own colour, black-core accretion ring for a black hole.</summary>
    private static void DrawNavStarIcon(DrawingHandleScreen handle, Vector2 pos, float size, Star star)
    {
        if (StarOverlay.IsBlackHole(star))
        {
            ShuttleMapIcons.Draw(handle, pos, size, ShuttleMapIconKind.BlackHole, ShuttleHudStyle.Accent);
            return;
        }

        ShuttleMapIcons.Draw(handle, pos, size, ShuttleMapIconKind.Star, GetNavStarColor(star));
    }

    private static Color GetNavStarColor(Star star)
    {
        return star.Color.A > 0f && star.Color != Color.Black && star.Color != Color.White
            ? star.Color
            : ShuttleHudStyle.Warning;
    }

    /// <summary>
    ///     The body's main surface colour (palette Color2, else atmosphere,
    ///     else the procedural sprite's shader fallback) for edge-marker rims
    ///     and dedup records; never a single shared blue for every planet.
    /// </summary>
    private static Color GetNavPlanetMainColor(Planet planet, IPrototypeManager prototypes)
    {
        if (prototypes.TryIndex(planet.Palette, out var palette) && palette.Color2.A > 0f)
            return palette.Color2;

        if (planet.Atmosphere is { } atmosphere && atmosphere.Color.A > 0f)
            return atmosphere.Color;

        return planet.Shader switch
        {
            "GasGiant" => Color.FromHex("#C89858"),
            "IceGiant" => Color.FromHex("#38A8D8"),
            _ => Color.FromHex("#5A8AB8"),
        };
    }
}
