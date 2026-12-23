// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Goobstation).
// Frontier adaptation: moved to Shared so the prototype component registry (FunctionalOrgan)
// deserializes on the client too; the donor's sande_start/sande_end sounds have no license
// attribution, so the defaults use vanilla sounds instead.
using Content.Shared.Actions;
using Content.Shared.Damage;
using Robust.Shared.Audio;

// Ideally speaking this should be on the heart itself... but this also works.
namespace Content.Shared._Goobstation.Sandevistan;

[RegisterComponent]
public sealed partial class SandevistanUserComponent : Component
{
    /// <summary>
    /// Marker component indicating that the Sandevistan is currently active.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public ActiveSandevistanUserComponent? Active;

    // LuaM start: the Sandevistan no longer shuts down by itself, it starts hurting the user instead
    /// <summary>
    /// Time when the safe running time of the active Sandevistan ends.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan? OverloadAt;

    /// <summary>
    /// Time of the next overload damage tick.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan NextOverloadDamage;

    /// <summary>
    /// Whether the user was already warned about the overload during this activation.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool OverloadWarned;

    /// <summary>
    /// Whether the user was already warned that the safe running time is about to end.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool PreOverloadWarned;

    /// <summary>
    /// How long before the end of the safe running time the user gets warned.
    /// </summary>
    [DataField]
    public TimeSpan OverloadWarningTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Sound played to the user together with the warnings.
    /// </summary>
    [DataField]
    public SoundSpecifier? OverloadWarningSound = new SoundPathSpecifier("/Audio/Effects/alert.ogg");

    /// <summary>
    /// Strength of the glitch screen effect during the safe running time.
    /// </summary>
    [DataField]
    public float GlitchIntensity = 0.4f;

    /// <summary>
    /// Strength of the glitch screen effect once the Sandevistan is overloaded.
    /// </summary>
    [DataField]
    public float OverloadGlitchIntensity = 1f;

    /// <summary>
    /// Damage dealt every <see cref="OverloadInterval"/> after the safe running time.
    /// </summary>
    [DataField]
    public DamageSpecifier OverloadDamage = new()
    {
        DamageDict = new() { { "Cellular", 15 } },
    };

    [DataField]
    public TimeSpan OverloadInterval = TimeSpan.FromSeconds(1);

    // LuaM-start
    /// <summary>
    /// If set, dealt instead of <see cref="OverloadDamage"/> once the implant has been running
    /// for <see cref="HeavyOverloadAfter"/>.
    /// </summary>
    [DataField]
    public DamageSpecifier? HeavyOverloadDamage;

    [DataField]
    public TimeSpan HeavyOverloadAfter = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Shown to the user <see cref="OverloadWarningTime"/> before the heavy damage starts. No warning if null.
    /// </summary>
    [DataField]
    public LocId? HeavyOverloadWarning;

    [ViewVariables]
    public bool HeavyOverloadWarned;

    /// <summary>
    /// When the implant was turned on.
    /// </summary>
    [ViewVariables]
    public TimeSpan ActivatedAt;
    // LuaM-end
    // LuaM end

    /// <summary>
    /// Time when the Sandevistan will finish recharging and become usable again.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan? RechargeAt;

    /// <summary>
    /// How long the Sandevistan can run safely after activation, after that it deals <see cref="OverloadDamage"/>.
    /// Configured by the implant's YAML prototype.
    /// </summary>
    [DataField]
    public TimeSpan SafeDuration = TimeSpan.FromSeconds(10); // LuaM: ActiveDuration 8 > SafeDuration 10

    /// <summary>
    /// How long the Sandevistan must recharge after being disabled.
    /// Configured by the implant's YAML prototype.
    /// </summary>
    [DataField]
    public TimeSpan RechargeDuration = TimeSpan.FromSeconds(40);

    [DataField]
    public string ActionProto = "ActionToggleSandevistan";

    // LuaM-start
    /// <summary>
    /// Whether guns are blocked while running. The Kerenzikov lets its user shoot.
    /// </summary>
    [DataField]
    public bool BlockGuns = true;

    /// <summary>
    /// Whether the user gets the "safe mode ends" and "overloaded" warnings.
    /// Off for implants that hurt their user the whole time they run.
    /// </summary>
    [DataField]
    public bool OverloadWarnings = true;

    /// <summary>
    /// Chance to dodge each projectile while running. The Kerenzikov has none.
    /// </summary>
    [DataField]
    public float ProjectileDodgeChance;
    // LuaM-end

    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? ActionUid;

    [DataField]
    public float MovementSpeedModifier = 2f;

    [DataField]
    public float AttackSpeedModifier = 1.25f; // LuaM

    // Frontier: donor sounds (sande_start.ogg / sande_end.ogg) carry no attribution; vanilla ones used.
    [DataField]
    public SoundSpecifier? StartSound = new SoundPathSpecifier("/Audio/Items/hypospray.ogg");

    [DataField]
    public SoundSpecifier? EndSound = new SoundPathSpecifier("/Audio/Effects/stealthoff.ogg");

    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? RunningSound;
}
