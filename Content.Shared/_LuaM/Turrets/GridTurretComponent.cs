namespace Content.Shared._LuaM.Turrets;

/// <summary>
///     OBSCUR adaptation (Wave 10): a stationary ship turret that acquires hostile
///     grids (ships/stations) instead of mobs and engages them with its gun,
///     rotating to face the predicted target point. Friendliness uses the owning
///     ship captured on <c>SpawnedAfterInteractEvent</c>, mirroring
///     <see cref="TurretIffComponent"/>; grids docked to the owning ship are spared.
/// </summary>
[RegisterComponent]
public sealed partial class GridTurretComponent : Component
{
    /// <summary>
    ///     Owning ship grid, set when the turret is deployed by a user.
    /// </summary>
    [DataField]
    public EntityUid? Ship;

    /// <summary>
    ///     Maximum distance at which enemy grids are acquired, in meters.
    /// </summary>
    [DataField]
    public float Range = 300f;

    /// <summary>
    ///     How often (in seconds) the turret re-scans for targets.
    /// </summary>
    [DataField]
    public float ScanInterval = 0.5f;

    /// <summary>
    ///     Minimum spacer between shots, in seconds (the gun fire rate still applies).
    /// </summary>
    [DataField]
    public float ShotInterval = 0.25f;

    /// <summary>
    ///     Fraction of the target grid velocity predicted when aiming
    ///     (1 = full lead based on projectile speed).
    /// </summary>
    [DataField]
    public float LeadingAccuracy = 0.8f;

    [ViewVariables]
    public TimeSpan NextScan;

    [ViewVariables]
    public TimeSpan NextShot;

    [DataField]
    public EntityUid? CurrentTarget;
}
