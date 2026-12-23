using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._NF.DonorUplink;

/// <summary>
/// One entry of the donor uplink catalog (see <c>Resources/Prototypes/_NF/DonorUplink/listings.yml</c>).
/// The uplink is an intangible menu, so listings are plain prototypes, not entities/BUI.
/// A listing may grant an entity (<see cref="ProductEntity"/>), an action
/// (<see cref="ProductAction"/>) or both.
/// </summary>
[Prototype("donorUplinkListing")]
[DataDefinition]
public sealed partial class DonorUplinkListingPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// Localization key for the listing name. If empty, the name falls back to
    /// <c>ent-&lt;ProductEntity&gt;</c> (or the product action's localization).
    /// </summary>
    [DataField]
    public string? Name;

    /// <summary>Localization key for the listing description. If empty, falls back like <see cref="Name"/>.</summary>
    [DataField]
    public string? Description;

    /// <summary>Icon shown in the uplink window. If null, the product entity/action icon is used.</summary>
    [DataField]
    public SpriteSpecifier? Icon;

    /// <summary>Minimum donor tier required to claim this listing.</summary>
    [DataField]
    public DonorTier RequiredTier = DonorTier.None;

    /// <summary>Entity prototype granted on claim.</summary>
    [DataField]
    public EntProtoId? ProductEntity;

    /// <summary>Action entity prototype granted on claim.</summary>
    [DataField]
    public EntProtoId? ProductAction;

    /// <summary>How many copies of <see cref="ProductEntity"/> to spawn.</summary>
    [DataField]
    public int Amount = 1;

    /// <summary>Maximum times a single player may claim this listing per round.</summary>
    [DataField]
    public int MaxClaimsPerRound = 1;

    /// <summary>Sort order in the uplink window (lower first).</summary>
    [DataField]
    public int Priority;
}
