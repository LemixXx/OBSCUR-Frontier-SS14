using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Surgery;

[NetSerializable, Serializable]
public enum SurgeryUiKey : byte
{
    Key
}

[NetSerializable, Serializable]
public sealed class SurgeryBuiState : BoundUserInterfaceState
{
    public bool HasPatient;
    public bool PatientBuckled;
    public string? PatientName;
    public List<SurgeryOperationInfo> Operations = new();

    public SurgeryBuiState()
    {
    }

    public SurgeryBuiState(bool hasPatient, bool patientBuckled, string? patientName, List<SurgeryOperationInfo> operations)
    {
        HasPatient = hasPatient;
        PatientBuckled = patientBuckled;
        PatientName = patientName;
        Operations = operations;
    }
}

[NetSerializable, Serializable]
public sealed class SurgeryOperationInfo
{
    public string Id = string.Empty;
    public string Name = string.Empty;

    /// <summary>Index of the next step to perform (0..Steps.Count). Equals Steps.Count when completed.</summary>
    public int NextStep;

    /// <summary>Operation family: "extract", "insert", "amputate" or "attach".</summary>
    public string Kind = string.Empty;

    /// <summary>Body part entity id the operation targets (string form of the server EntityUid).</summary>
    public string PartId = string.Empty;

    /// <summary>Organ or limb slot id the operation targets, when applicable.</summary>
    public string? SlotId;

    public List<SurgeryStepInfo> Steps = new();

    public SurgeryOperationInfo()
    {
    }

    public SurgeryOperationInfo(string id, string name, int nextStep, List<SurgeryStepInfo> steps,
        string kind = "", string partId = "", string? slotId = null)
    {
        Id = id;
        Name = name;
        NextStep = nextStep;
        Steps = steps;
        Kind = kind;
        PartId = partId;
        SlotId = slotId;
    }
}

[NetSerializable, Serializable]
public sealed class SurgeryStepInfo
{
    public string Name = string.Empty;
    public string ToolName = string.Empty;
    public bool Done;

    /// <summary>Manual step duration in seconds (before tool speed). Used by the Autodoc timing.</summary>
    public float Delay;

    public SurgeryStepInfo()
    {
    }

    public SurgeryStepInfo(string name, string toolName, bool done, float delay = 0f)
    {
        Name = name;
        ToolName = toolName;
        Done = done;
        Delay = delay;
    }
}

[Serializable, NetSerializable]
public sealed class SurgeryStepMessage : BoundUserInterfaceMessage
{
    public string OperationId = string.Empty;

    public SurgeryStepMessage()
    {
    }

    public SurgeryStepMessage(string operationId)
    {
        OperationId = operationId;
    }
}
