namespace Content.Server.Shuttles.Components;

/// <summary>
/// Bluespace (FTL) drive: a machine that must be anchored and powered on a
/// shuttle grid before that grid may jump. Server-only state on purpose:
/// this component is deliberately NOT a NetworkedComponent, so no client
/// NetID is consumed and nothing about the drive is predicted client-side.
/// The jump gate (<see cref="Systems.BluespaceDriveSystem.CanJump"/>) and
/// the examine readout run entirely on the server.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceDriveComponent : Component
{
    /// <summary>Seconds of powered, anchored time needed to become ready after spawning.</summary>
    [DataField]
    public float ChargeSeconds = 20f;

    /// <summary>Seconds of recharge after the grid completes a jump through this drive.</summary>
    [DataField]
    public float CooldownSeconds = 30f;

    /// <summary>Earliest game time this drive is ready (paused while unanchored/unpowered).</summary>
    public TimeSpan NextReadyTime;

    /// <summary>False until the first Update has parked the initial charge timer.</summary>
    public bool Initialized;
}

/// <summary>Derived readiness of one drive (see BluespaceDriveSystem).</summary>
public enum BluespaceDriveState : byte
{
    Missing = 0,
    Unanchored = 1,
    Unpowered = 2,
    Charging = 3,
    Ready = 4,
}
