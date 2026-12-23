using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Shared._FarHorizons.StarSystem.Prototypes;

[Prototype]
public sealed partial class StarTypePrototype : IPrototype
{
    [IdDataField] public string ID { get; private set; } = default!;
    [DataField(required: true)] public string Name = default!;
    [DataField(required: true)] public string Shader = default!;
    [DataField(required: true)] public float SolarMass;
    [DataField(required: true)] public Color Color = default!;
    [DataField] public StarSystemAsteroidBelt? AsteroidBelt; // LuaM: decorative disk specific to this star
    [DataField] public float VisualScale = 1f; // LuaM
    [DataField] public float Rotation;
    [DataField] public ProtoId<PlanetaryRingsTypePrototype>? Rings;
    /// <summary>World position of the body on the sector map. Zero (station centre) by default;
    /// accreting black holes sit far away so the station is never inside one.</summary>
    [DataField] public Vector2 Position = Vector2.Zero;
}
