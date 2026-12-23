// Compact Kerenzikov implementation adapted for Frontier (Monolith-DS's SandevistanUser
// is not ported: no time-slow, no humanity/cyberpsychosis). Design and numbers follow
// Monolith-DS's OrganCNSKerenzikov prototype. AGPL-3.0 - see LEGAL.md (_LuaM).
using Content.Shared.Actions;
using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._LuaM.Cyberware;

/// <summary>
/// Kerenzikov reflex booster on the body. While active: faster movement, shooting allowed,
/// but the body takes overload damage every interval, tripling (plus cellular damage) after
/// <see cref="HeavyOverloadAfter"/> seconds.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class KerenzikovComponent : Component
{
    [DataField]
    public EntProtoId ActionProto = "ActionToggleKerenzikov";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionUid;

    /// <summary>
    /// Walk and sprint speed multiplier while active.
    /// </summary>
    [DataField]
    public float MovementSpeedModifier = 1.35f;

    /// <summary>
    /// How often overload damage is applied while active.
    /// </summary>
    [DataField]
    public TimeSpan OverloadInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Damage taken every <see cref="OverloadInterval"/> (before the heavy threshold).
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier OverloadDamage = new();

    /// <summary>How long the booster may run before heavy overload damage starts.</summary>
    [DataField]
    public TimeSpan HeavyOverloadAfter = TimeSpan.FromSeconds(10);

    /// <summary>Popup warning this long before heavy overload starts.</summary>
    [DataField]
    public TimeSpan HeavyWarningBefore = TimeSpan.FromSeconds(2);

    /// <summary>Damage taken every interval once heavy overload is active.</summary>
    [DataField(required: true)]
    public DamageSpecifier HeavyOverloadDamage = new();

    [DataField]
    public LocId HeavyWarningPopup = "kerenzikov-cns-burn-soon";

    /// <summary>
    /// How long the booster can not be turned on again after it turns off, for any reason.
    /// </summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    [DataField, AutoNetworkedField]
    public bool Active;

    [ViewVariables]
    public TimeSpan ActivatedAt;

    [ViewVariables]
    public TimeSpan NextDamage;

    [ViewVariables]
    public bool WarnedHeavy;
}

public sealed partial class ToggleKerenzikovEvent : InstantActionEvent;
