using Content.Shared._LuaM.Vehicles.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Prototypes;
using Robust.Shared.Audio;

namespace Content.Shared._LuaM.Vehicles.Components;

/// <summary>OBSCUR minimal stub for the LuaM vehicle engine marker (snow track drawing checks for it).</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class VehicleEngineComponent : Component;

[Serializable, NetSerializable]
public enum VehicleWeightClass : byte
{
    Weak,
    Light,
    Medium,
    Heavy,
}

/// <summary>OBSCUR minimal stub: marks a mob seated in a LuaM vehicle.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class VehicleOccupantComponent : Component;

/// <summary>OBSCUR minimal stub: a vehicle crushable obstacle dropped by landing shuttles.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class VehicleCrushableComponent : Component
{
    [DataField] public float MinSpeed = 9f;
    [DataField] public float HullDamage = 40f;
    [DataField] public float SpeedMultiplier = 0.35f;
    [DataField] public EntProtoId? Drop;
    [DataField] public EntProtoId? RamDrop;
    [DataField] public SoundSpecifier? Sound;
}
