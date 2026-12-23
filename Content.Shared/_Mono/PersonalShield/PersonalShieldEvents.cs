using Content.Shared.Actions;

namespace Content.Shared._Mono.PersonalShield;

public sealed partial class PersonalShieldActionEvent : InstantActionEvent;

/// <summary>
/// Frontier adaptation: raised by <see cref="SharedPersonalShieldSystem"/> every tick the shield runs.
/// The server system drains the entity's battery (our battery systems are server-only, unlike the donor's)
/// and clears <see cref="Powered"/> when there is not enough charge. No battery component means no drain.
/// </summary>
[ByRefEvent]
public record struct PersonalShieldPowerDrawEvent(float PowerDraw, float FrameTime, bool Powered = true);

[ByRefEvent]
public record struct GetPersonalShieldStatsEvent
{
    public float MaxCharge;
    public float RegenRate;
    public float SpinupTime;
    public float BreakCooldown;
    public float PowerDraw;

    public GetPersonalShieldStatsEvent(PersonalShieldSettings settings)
    {
        MaxCharge = settings.MaxCharge;
        RegenRate = settings.RegenRate;
        SpinupTime = settings.SpinupTime;
        BreakCooldown = settings.BreakCooldown;
        PowerDraw = settings.PowerDraw;
    }
}
