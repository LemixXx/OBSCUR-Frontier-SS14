using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.Events;

/// <summary>Rename the registered shuttle deed using the card inserted in the console.</summary>
[Serializable, NetSerializable]
public sealed class ShipyardConsoleRenameMessage : BoundUserInterfaceMessage
{
    public readonly string Name;

    public ShipyardConsoleRenameMessage(string name)
    {
        Name = name;
    }
}

/// <summary>Re-save the repair blueprint/snapshot for the registered shuttle.</summary>
[Serializable, NetSerializable]
public sealed class ShipyardConsoleResaveBlueprintMessage : BoundUserInterfaceMessage
{
    public ShipyardConsoleResaveBlueprintMessage()
    {
    }
}

/// <summary>Instantly restore the registered shuttle from its saved blueprint for a fee.</summary>
[Serializable, NetSerializable]
public sealed class ShipyardConsoleInstantRepairMessage : BoundUserInterfaceMessage
{
    public ShipyardConsoleInstantRepairMessage()
    {
    }
}

/// <summary>Detach/unregister the registered shuttle deed from the inserted card.</summary>
[Serializable, NetSerializable]
public sealed class ShipyardConsoleDetachDeedMessage : BoundUserInterfaceMessage
{
    public ShipyardConsoleDetachDeedMessage()
    {
    }
}
