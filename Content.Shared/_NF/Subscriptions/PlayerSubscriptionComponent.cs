using Robust.Shared.GameStates;

namespace Content.Shared._NF.Subscriptions;

/// <summary>
/// Networked active subscription of a player character, synced from the cloddd website snapshot
/// by the server's <c>SubscriptionSystem</c>. <see cref="Group"/> is null when the player has no
/// subscription (in practice the server removes the whole component in that case).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PlayerSubscriptionComponent : Component
{
    /// <summary>Prototype id of the active subscription group (e.g. <c>honk</c>), or null for no subscription.</summary>
    [DataField, AutoNetworkedField]
    public string? Group;

    /// <summary>Priority of the active group (higher includes lower). 0 = no subscription.</summary>
    [DataField, AutoNetworkedField]
    public int Priority;
}
