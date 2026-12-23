namespace Content.Server.NPC.HTN.Preconditions;

/// <summary>
///     OBSCUR Wave 10: string-equality blackboard precondition used by the ported
///     DroneCompound HTN tasks (mirrors KeyBoolEqualsPrecondition for strings).
/// </summary>
public sealed partial class KeyEqualsPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true), ViewVariables]
    public string Key = string.Empty;

    [DataField(required: true), ViewVariables(VVAccess.ReadWrite)]
    public string Value = string.Empty;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<string>(Key, out var value, _entManager))
            return false;

        return Value == value;
    }
}
