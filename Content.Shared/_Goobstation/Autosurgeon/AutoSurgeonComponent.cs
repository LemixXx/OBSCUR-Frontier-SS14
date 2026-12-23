// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Goobstation/_LuaM).
// Frontier adaptation: the donor's ComponentsToUser/ComponentsToPart upgrade mode (Shitmed body
// effects) is not ported, only organ/part replacement, per-part organs and subdermal implants.
using Content.Shared.Body.Part;
using Content.Shared.DoAfter;
using Content.Shared.Tools;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.Autosurgeon;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AutoSurgeonComponent : Component
{
    /// <summary>
    /// Body part to be upgraded. Specify the parent for replacing body part or organ.
    /// </summary>
    [DataField]
    public BodyPartType TargetBodyPart = BodyPartType.Other;

    /// <summary>
    /// Symmetry of the body part to be upgraded. Specify the parent for replacing body part or organ.
    /// </summary>
    [DataField]
    public BodyPartSymmetry TargetBodyPartSymmetry = BodyPartSymmetry.None;

    /// <summary>
    /// Target organ slot name, like "Heart", "Cns", "Subdermal" or "Chip" (case-insensitive).
    /// Required when replacing an organ with <see cref="NewPartProto"/>.
    /// </summary>
    [DataField]
    public string? TargetOrgan;

    /// <summary>
    /// If not null, replaces the target organ with this prototype.
    /// </summary>
    [DataField]
    public EntProtoId? NewPartProto;

    /// <summary>
    /// If not null, installs this subdermal implant into the user instead of touching body parts or organs.
    /// </summary>
    [DataField]
    public EntProtoId? Implant;

    /// <summary>
    /// If not null, puts a new organ of this prototype into every body part of <see cref="TargetBodyPart"/> type,
    /// like a mantis blade into both arms. Parts that already have their slot taken are skipped.
    /// </summary>
    [DataField]
    public EntProtoId? OrganForEachPart;

    [DataField]
    public bool OneTimeUse = true;

    [DataField, AutoNetworkedField]
    public bool Used;

    [DataField]
    public TimeSpan DoAfterTime = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Looping machine sound while the autosurgeon works. Frontier: vanilla CC0 scan loop
    /// (the donor's Goobstation sound has no license attribution).
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Machines/scan_loop.ogg", AudioParams.Default.WithLoop(true));

    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? ActiveSound;

    [DataField]
    public ProtoId<ToolQualityPrototype> DisassembleQuality = "Screwing";

    [DataField]
    public float DisassembleTime = 5f;

    [DataField]
    public Dictionary<EntProtoId, int> DisassembleMaterials = new()
    {
        ["SheetSteel1"] = 5,
        ["SheetPlastic1"] = 5,
    };
}

[Serializable, NetSerializable]
public sealed partial class AutoSurgeonDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class AutoSurgeonDisassembleDoAfterEvent : SimpleDoAfterEvent;
