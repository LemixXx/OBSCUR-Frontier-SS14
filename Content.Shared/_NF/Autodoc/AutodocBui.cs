using Content.Shared._NF.Surgery;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Autodoc;

[NetSerializable, Serializable]
public enum AutodocUiKey : byte
{
    Key
}

[NetSerializable, Serializable]
public sealed class AutodocBuiState : BoundUserInterfaceState
{
    public bool HasPatient;
    public bool Powered;
    public string? PatientName;

    /// <summary>NetEntity of the buckled patient, used by the client to render a character preview.</summary>
    public NetEntity? PatientEntity;

    /// <summary>True while an operation program is running on this machine.</summary>
    public bool Active;

    /// <summary>Operation id currently being performed, if any.</summary>
    public string? ActiveOperationId;

    /// <summary>Localized operation name currently being performed, if any.</summary>
    public string? ActiveOperationName;

    /// <summary>Progress 0..1 of the current step (for the progress bar).</summary>
    public float StepProgress;

    /// <summary>Current step index (0-based) of the active operation, -1 when idle.</summary>
    public int ActiveNextStep = -1;

    public int ActiveStepCount;

    /// <summary>Last status localization key + formatted text shown in the window.</summary>
    public string? StatusText;

    /// <summary>Names of items currently loaded into the input slot.</summary>
    public List<string> InputItems = new();

    public List<SurgeryOperationInfo> Operations = new();

    /// <summary>Body-scheme parts (present parts plus missing limb slots that can be reattached).</summary>
    public List<AutodocBodyPartInfo> BodyParts = new();

    /// <summary>Organ slots of the patient, grouped by region ("torso"/"head"/part slot id).</summary>
    public List<AutodocOrganSlotInfo> Organs = new();

    /// <summary>Items currently inside the autodoc internal storage (input slot).</summary>
    public List<AutodocStorageItemInfo> StorageItems = new();

    /// <summary>Localized "species · sex · age" line for the patient card, or null when unknown.</summary>
    public string? PatientMeta;

    /// <summary>True while the patient is sleeping (sedated by an operation or otherwise).</summary>
    public bool PatientSleeping;

    /// <summary>Capacity of the internal storage (MaxStorageItems); client counts StorageItems itself.</summary>
    public int StorageCapacity;

    /// <summary>Recent machine actions (start/done/store/eject/...), oldest first, already localized.</summary>
    public List<string> LogLines = new();

    /// <summary>Number of operations completed on this machine since it was spawned.</summary>
    public int OperationsDone;

    public AutodocBuiState()
    {
    }

    public AutodocBuiState(
        bool hasPatient,
        bool powered,
        string? patientName,
        NetEntity? patientEntity,
        bool active,
        string? activeOperationId,
        string? activeOperationName,
        float stepProgress,
        int activeNextStep,
        int activeStepCount,
        string? statusText,
        List<string> inputItems,
        List<SurgeryOperationInfo> operations)
    {
        HasPatient = hasPatient;
        Powered = powered;
        PatientName = patientName;
        PatientEntity = patientEntity;
        Active = active;
        ActiveOperationId = activeOperationId;
        ActiveOperationName = activeOperationName;
        StepProgress = stepProgress;
        ActiveNextStep = activeNextStep;
        ActiveStepCount = activeStepCount;
        StatusText = statusText;
        InputItems = inputItems;
        Operations = operations;
    }
}

/// <summary>
/// One cell of the autodoc body scheme. <see cref="SlotId"/> is the (body-prototype) slot id,
/// normalized nowhere - species use both "left arm" and "left_arm"; the client matches on it
/// case-insensitively after stripping separators.
/// </summary>
[NetSerializable, Serializable]
public sealed class AutodocBodyPartInfo
{
    public string SlotId = string.Empty;

    /// <summary>Localized display name (e.g. "left arm"), prepared server-side.</summary>
    public string Name = string.Empty;

    /// <summary>BodyPartType name ("Arm", "Hand", "Leg", "Foot", "Head", "Torso", ...).</summary>
    public string PartType = string.Empty;

    /// <summary>"Left", "Right" or "None".</summary>
    public string Symmetry = string.Empty;

    public bool Present;

    /// <summary>Operation id to amputate this part (present limbs only), or null.</summary>
    public string? AmputateOperationId;

    /// <summary>Operation id to attach a replacement from storage (missing limbs only), or null.</summary>
    public string? AttachOperationId;

    public AutodocBodyPartInfo()
    {
    }

    public AutodocBodyPartInfo(string slotId, string name, string partType, string symmetry, bool present,
        string? amputateOperationId, string? attachOperationId)
    {
        SlotId = slotId;
        Name = name;
        PartType = partType;
        Symmetry = symmetry;
        Present = present;
        AmputateOperationId = amputateOperationId;
        AttachOperationId = attachOperationId;
    }
}

/// <summary>One organ slot of the patient as shown in the torso/head organ panels.</summary>
[NetSerializable, Serializable]
public sealed class AutodocOrganSlotInfo
{
    /// <summary>Body-prototype slot ("heart", "lungs", "brain", ...) on the owning part.</summary>
    public string SlotId = string.Empty;

    /// <summary>Localized display name of the installed organ, or of the expected organ when empty.</summary>
    public string Name = string.Empty;

    /// <summary>
    /// UI region this organ belongs to: "torso", "head", or the owning part's prototype slot id
    /// for organs on other parts (e.g. arm implants).
    /// </summary>
    public string Region = string.Empty;

    public bool Present;

    /// <summary>NetEntity of the installed organ (for renaming/highlighting), null when empty.</summary>
    public NetEntity? OrganEntity;

    /// <summary>Operation id to extract this organ into the autodoc storage, or null when empty.</summary>
    public string? ExtractOperationId;

    /// <summary>Operation id to implant an organ from storage into this empty slot, or null when occupied.</summary>
    public string? InsertOperationId;

    /// <summary>
    /// Installed organ health 0..100 derived from its damage (100 - total damage, clamped),
    /// or -1 when the organ has no damageable component / the slot is empty.
    /// </summary>
    public float HealthPercent = -1f;

    public AutodocOrganSlotInfo()
    {
    }

    public AutodocOrganSlotInfo(string slotId, string name, string region, bool present, NetEntity? organEntity,
        string? extractOperationId, string? insertOperationId, float healthPercent = -1f)
    {
        SlotId = slotId;
        Name = name;
        Region = region;
        Present = present;
        OrganEntity = organEntity;
        ExtractOperationId = extractOperationId;
        InsertOperationId = insertOperationId;
        HealthPercent = healthPercent;
    }
}

/// <summary>One item inside the autodoc internal storage (its input slot container).</summary>
[NetSerializable, Serializable]
public sealed class AutodocStorageItemInfo
{
    public NetEntity? Entity;
    public string Name = string.Empty;

    /// <summary>"organ", "part:&lt;PartType&gt;:&lt;Symmetry&gt;" for body parts, or "item" for anything else.</summary>
    public string Kind = string.Empty;

    /// <summary>Item health 0..100 from its damage, or -1 when it has no damageable component.</summary>
    public float HealthPercent = -1f;

    /// <summary>
    /// Insert/attach operation ids this exact item can currently be used for on the
    /// buckled patient (computed server-side). The client only offers these targets,
    /// instead of guessing by organ display name.
    /// </summary>
    public List<string> CompatibleOperationIds = new();

    public AutodocStorageItemInfo()
    {
    }

    public AutodocStorageItemInfo(NetEntity? entity, string name, string kind, float healthPercent = -1f,
        List<string>? compatibleOperationIds = null)
    {
        Entity = entity;
        Name = name;
        Kind = kind;
        HealthPercent = healthPercent;
        CompatibleOperationIds = compatibleOperationIds ?? new List<string>();
    }
}

[Serializable, NetSerializable]
public sealed class AutodocStartMessage : BoundUserInterfaceMessage
{
    public string OperationId = string.Empty;

    /// <summary>
    /// Optional preferred storage item (NetEntity) for insert/attach operations: the autodoc
    /// implants this exact organ/limb when it is compatible with the target slot. Null = first
    /// compatible item in storage.
    /// </summary>
    public NetEntity? ItemEntity;

    public AutodocStartMessage()
    {
    }

    public AutodocStartMessage(string operationId)
    {
        OperationId = operationId;
    }

    public AutodocStartMessage(string operationId, NetEntity? itemEntity)
    {
        OperationId = operationId;
        ItemEntity = itemEntity;
    }
}

/// <summary>Removes one item from the autodoc storage and drops it next to the machine.</summary>
[Serializable, NetSerializable]
public sealed class AutodocEjectItemMessage : BoundUserInterfaceMessage
{
    public NetEntity? ItemEntity;

    public AutodocEjectItemMessage()
    {
    }

    public AutodocEjectItemMessage(NetEntity? itemEntity)
    {
        ItemEntity = itemEntity;
    }
}

/// <summary>
/// Moves the item held in the actor's active hand into the autodoc internal storage.
/// The server resolves the held item itself; only organs/body parts (never brains) are accepted.
/// </summary>
[Serializable, NetSerializable]
public sealed class AutodocStoreHeldMessage : BoundUserInterfaceMessage
{
    public AutodocStoreHeldMessage()
    {
    }
}

[Serializable, NetSerializable]
public sealed class AutodocStopMessage : BoundUserInterfaceMessage
{
    public AutodocStopMessage()
    {
    }
}
