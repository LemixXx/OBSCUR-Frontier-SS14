using Robust.Shared.Prototypes;

namespace Content.Shared._NF.Subscriptions;

/// <summary>
/// One subscription group (donor tier) synced from the cloddd website snapshot
/// (see <c>Resources/Prototypes/_NF/Subscriptions/groups.yml</c>). Groups are ordered by
/// <see cref="Priority"/>: a higher-priority group includes all lower ones (a <c>pulsar</c>
/// subscriber also counts as <c>honk</c>).
/// </summary>
[Prototype("subscriptionGroup")]
[DataDefinition]
public sealed partial class SubscriptionGroupPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Localization key for the group display name.</summary>
    [DataField]
    public LocId Name = string.Empty;

    /// <summary>Higher includes lower. Subscription checks compare priorities.</summary>
    [DataField]
    public int Priority;
}
