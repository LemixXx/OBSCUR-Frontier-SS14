using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._NF.DonorUplink;

/// <summary>
/// Client → server: the player opened the donor uplink and wants the current catalog state.
/// </summary>
[Serializable, NetSerializable]
public sealed class DonorUplinkRequestEvent : EntityEventArgs
{
}

/// <summary>
/// Client → server: the player wants to claim the listing with this prototype id.
/// </summary>
[Serializable, NetSerializable]
public sealed class DonorUplinkClaimEvent : EntityEventArgs
{
    public string ListingId { get; }

    public DonorUplinkClaimEvent(string listingId)
    {
        ListingId = listingId;
    }
}

/// <summary>
/// Server → owning client only: the player's donor tier and every catalog listing
/// with its per-round claim counters. Name/Description are localization keys
/// (the client resolves them with its own culture).
/// </summary>
[Serializable, NetSerializable]
public sealed class DonorUplinkStateEvent : EntityEventArgs
{
    public DonorTier PlayerTier { get; }
    public List<DonorUplinkListingState> Listings { get; }

    public DonorUplinkStateEvent(DonorTier playerTier, List<DonorUplinkListingState> listings)
    {
        PlayerTier = playerTier;
        Listings = listings;
    }
}

[Serializable, NetSerializable]
public sealed class DonorUplinkListingState
{
    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public SpriteSpecifier? Icon { get; }
    public DonorTier RequiredTier { get; }
    public bool Unlocked { get; }
    public int ClaimsUsed { get; }
    public int MaxClaims { get; }
    public string? ProductEntity { get; }
    public string? ProductAction { get; }
    public int Amount { get; }

    public DonorUplinkListingState(
        string id,
        string name,
        string description,
        SpriteSpecifier? icon,
        DonorTier requiredTier,
        bool unlocked,
        int claimsUsed,
        int maxClaims,
        EntProtoId? productEntity,
        EntProtoId? productAction,
        int amount)
    {
        Id = id;
        Name = name;
        Description = description;
        Icon = icon;
        RequiredTier = requiredTier;
        Unlocked = unlocked;
        ClaimsUsed = claimsUsed;
        MaxClaims = maxClaims;
        ProductEntity = productEntity?.Id;
        ProductAction = productAction?.Id;
        Amount = amount;
    }
}
