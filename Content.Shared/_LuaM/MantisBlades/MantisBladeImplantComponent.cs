// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Extend/retract sounds default to null here: the donor's Goobstation sounds are not copied.
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._LuaM.MantisBlades;

/// <summary>
/// Mantis blade organ that sits in an arm implant slot.
/// All blades of a body are extended and retracted together with one action.
/// </summary>
[RegisterComponent]
public sealed partial class MantisBladeImplantComponent : Component
{
    [DataField]
    public EntProtoId BladeProto = "MantisBlade";

    /// <summary>
    /// Action given to the body while it has at least one mantis blade implant.
    /// </summary>
    [DataField]
    public EntProtoId ActionProto = "ActionToggleMantisBlades";

    [ViewVariables]
    public EntityUid? BladeUid;

    /// <summary>
    /// The body the current blade was extended for; used to only retract a blade it still holds.
    /// </summary>
    [ViewVariables]
    public EntityUid? LastUser;

    [DataField]
    public SoundSpecifier? ExtendSound;

    [DataField]
    public SoundSpecifier? RetractSound;
}

/// <summary>
/// Added to a body with mantis blade implants. Keeps the action that toggles all of them.
/// </summary>
[RegisterComponent]
public sealed partial class MantisBladeImplantUserComponent : Component
{
    [ViewVariables]
    public EntityUid? ActionUid;
}

public sealed partial class ToggleMantisBladesEvent : InstantActionEvent;
