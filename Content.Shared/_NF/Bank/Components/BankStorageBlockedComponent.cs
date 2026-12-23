namespace Content.Shared._NF.Bank.Components;

/// <summary>
///     Marker component: entities with this component (or containing such an entity in a
///     container) can never be stored in a bank storage cell. Bank storage is persistent
///     across rounds, so items that must not survive a round-trip opt out here.
/// </summary>
[RegisterComponent]
public sealed partial class BankStorageBlockedComponent : Component
{
}
