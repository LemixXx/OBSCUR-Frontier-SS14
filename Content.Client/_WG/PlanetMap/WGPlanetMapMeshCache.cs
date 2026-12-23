using System.Numerics;
using Content.Shared._WG.PlanetMap;
using Robust.Shared.Map;

namespace Content.Client._WG.PlanetMap;

/// <summary>
/// Cached world-space meshes for one <see cref="WGPlanetMapComponent"/>: terrain
/// patches, the base disc, the dashed landing ring and the road/trail/tunnel
/// strips. Each mesh is rebuilt only when the data it derives from actually
/// changes (terrain object, lines list, widths or centre/radius), so the
/// scopes and the world overlay can redraw every frame without re-marching
/// squares. All triangles are plain managed arrays — nothing GPU-side to leak.
/// </summary>
public sealed class WGPlanetMapMeshCache
{
    /// <summary>One cached line strip: world triangles, their box for culling, and draw order.</summary>
    public readonly record struct LineMesh(WGPlanetMapLineKind Kind, bool Shoulder, Vector2[] Triangles, Box2 Bounds);

    private WGPlanetMapTerrain? _terrain;
    private List<WGPlanetMapMesh.Patch> _patches = new();

    private Vector2 _discCentre;
    private float _discRadius = -1f;
    private Vector2[] _disc = Array.Empty<Vector2>();

    private Vector2 _ringCentre;
    private float _ringRadius = -1f;
    private List<Vector2> _landingRing = new();

    private List<WGPlanetMapLine>? _linesRef;
    private float _roadWidth = -1f;
    private float _shoulderWidth = -1f;
    private readonly List<LineMesh> _lineMeshes = new();

    /// <summary>Terrain patches in world coordinates (base ground excluded, as in the mesh).</summary>
    public IReadOnlyList<WGPlanetMapMesh.Patch> Patches => _patches;

    /// <summary>The world's disc as a triangle fan in world coordinates; empty when unbounded.</summary>
    public Vector2[] Disc => _disc;

    /// <summary>Dashed landing-zone ring triangles in world coordinates; empty when there is none.</summary>
    public List<Vector2> LandingRing => _landingRing;

    /// <summary>Road/trail/tunnel strips in world coordinates, shoulders first per road.</summary>
    public IReadOnlyList<LineMesh> LineMeshes => _lineMeshes;

    /// <summary>Rebuilds whichever meshes the component's current data invalidates.</summary>
    public void Ensure(WGPlanetMapComponent comp)
    {
        var terrain = comp.Terrain;
        if (!ReferenceEquals(_terrain, terrain))
        {
            _terrain = terrain;
            _patches = terrain == null
                ? new List<WGPlanetMapMesh.Patch>()
                : WGPlanetMapMesh.Terrain(terrain);
        }

        if (_discRadius != comp.Radius || _discCentre != comp.Centre)
        {
            _discCentre = comp.Centre;
            _discRadius = comp.Radius;
            _disc = comp.Radius > 0f
                ? WGPlanetMapMesh.Disc(comp.Centre, comp.Radius, 72)
                : Array.Empty<Vector2>();
        }

        if (_ringRadius != comp.LandingRadius || _ringCentre != comp.Centre)
        {
            _ringCentre = comp.Centre;
            _ringRadius = comp.LandingRadius;
            _landingRing = BuildLandingRing(comp.Centre, comp.LandingRadius);
        }

        if (!ReferenceEquals(_linesRef, comp.Lines)
            || _roadWidth != comp.RoadWidth
            || _shoulderWidth != comp.ShoulderWidth)
        {
            _linesRef = comp.Lines;
            _roadWidth = comp.RoadWidth;
            _shoulderWidth = comp.ShoulderWidth;
            BuildLines(comp);
        }
    }

    private static List<Vector2> BuildLandingRing(Vector2 centre, float radius)
    {
        var ring = new List<Vector2>();
        if (radius <= 0f)
            return ring;

        var points = new List<Vector2>(65);
        for (var i = 0; i <= 64; i++)
        {
            var angle = MathF.Tau * i / 64f;
            points.Add(centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius);
        }

        var dash = MathF.Max(3f, radius * 0.15f);
        WGPlanetMapMesh.Dashes(ring, points, MathF.Max(1.5f, radius * 0.04f), dash, dash * 0.7f);
        return ring;
    }

    private void BuildLines(WGPlanetMapComponent comp)
    {
        _lineMeshes.Clear();

        foreach (var line in comp.Lines)
        {
            if (line.Points.Length < 2)
                continue;

            var points = new Vector2[line.Points.Length];
            for (var i = 0; i < line.Points.Length; i++)
                points[i] = (Vector2) line.Points[i];

            switch (line.Kind)
            {
                case WGPlanetMapLineKind.Road:
                {
                    if (comp.ShoulderWidth > 0f)
                    {
                        var shoulder = new List<Vector2>();
                        WGPlanetMapMesh.Strip(shoulder, points, comp.RoadWidth + comp.ShoulderWidth * 2f);
                        if (shoulder.Count > 0)
                            _lineMeshes.Add(new LineMesh(line.Kind, true, shoulder.ToArray(), WGPlanetMapMesh.Bounds(shoulder)));
                    }

                    var road = new List<Vector2>();
                    WGPlanetMapMesh.Strip(road, points, MathF.Max(comp.RoadWidth, 1f));
                    if (road.Count > 0)
                        _lineMeshes.Add(new LineMesh(line.Kind, false, road.ToArray(), WGPlanetMapMesh.Bounds(road)));
                    break;
                }
                case WGPlanetMapLineKind.Trail:
                {
                    var trail = new List<Vector2>();
                    WGPlanetMapMesh.Dashes(trail, points, MathF.Max(1f, comp.RoadWidth * 0.4f), 4f, 3f);
                    if (trail.Count > 0)
                        _lineMeshes.Add(new LineMesh(line.Kind, false, trail.ToArray(), WGPlanetMapMesh.Bounds(trail)));
                    break;
                }
                case WGPlanetMapLineKind.Tunnel:
                {
                    var tunnel = new List<Vector2>();
                    WGPlanetMapMesh.Strip(tunnel, points, MathF.Max(comp.RoadWidth * 0.8f, 1f));
                    if (tunnel.Count > 0)
                        _lineMeshes.Add(new LineMesh(line.Kind, false, tunnel.ToArray(), WGPlanetMapMesh.Bounds(tunnel)));
                    break;
                }
            }
        }
    }
}
