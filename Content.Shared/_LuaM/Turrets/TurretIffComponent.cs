namespace Content.Shared._LuaM.Turrets;

/// <summary>
///     OBSCUR adaptation: the Monolith-DS <c>CompanyPrototype</c> IFF path was dropped
///     (no company system in this fork); friendliness is based on the owning ship deed only.
/// </summary>
[RegisterComponent]
[Access(typeof(SharedTurretIffSystem))]
public sealed partial class TurretIffComponent : Component
{
    [DataField]
    public EntityUid? Ship;

    [DataField]
    public float HostileDelayMultiplier = 2f;
}
