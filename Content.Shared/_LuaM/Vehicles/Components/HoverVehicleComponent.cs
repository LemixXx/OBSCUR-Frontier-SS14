using Robust.Shared.GameStates;

namespace Content.Shared._LuaM.Vehicles.Components;

/// <summary>OBSCUR minimal stub for the LuaM hover vehicle marker (water visuals checks for it).</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HoverVehicleComponent : Component
{
    [DataField] public float Thrust = 4f;
    [DataField] public float MaxSpeed = 12f;
    [DataField] public float BrakeRate = 2f;
    [DataField] public float RotationSpeedDegrees = 120f;
}
