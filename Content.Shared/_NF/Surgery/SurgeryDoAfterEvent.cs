using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Surgery;

[Serializable, NetSerializable]
public sealed partial class SurgeryDoAfterEvent : DoAfterEvent
{
    public string OperationId = string.Empty;
    public int StepIndex;

    public SurgeryDoAfterEvent()
    {
    }

    public SurgeryDoAfterEvent(string operationId, int stepIndex)
    {
        OperationId = operationId;
        StepIndex = stepIndex;
    }

    public override DoAfterEvent Clone() => new SurgeryDoAfterEvent(OperationId, StepIndex);

    public override bool IsDuplicate(DoAfterEvent other)
    {
        return other is SurgeryDoAfterEvent surgery
               && surgery.OperationId == OperationId
               && surgery.StepIndex == StepIndex;
    }
}
