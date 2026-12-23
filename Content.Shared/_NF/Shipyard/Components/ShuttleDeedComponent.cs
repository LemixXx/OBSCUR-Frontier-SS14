using Content.Shared._NF.Persistence;
using Content.Shared._NF.ShuttleRecords;
using Robust.Shared.GameStates;

namespace Content.Shared._NF.Shipyard.Components;

/// <summary>
/// Tied to an ID card when a ship is purchased. 1 ship per captain.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedShipyardSystem), typeof(SharedShuttleRecordsSystem), typeof(SharedShuttleParkingSystem), typeof(SharedShuttlePersistenceSystem))]
public sealed partial class ShuttleDeedComponent : Component
{
    public const int MaxNameLength = 30;
    public const int MaxSuffixLength = 3 + 1 + 4; // 3 digits, dash, up to 4 letters - should be enough

    [DataField, AutoNetworkedField]
    public EntityUid? ShuttleUid = null;

    [DataField, AutoNetworkedField]
    public string? ShuttleName = "Unknown";

    [DataField("shuttleSuffix"), AutoNetworkedField]
    public string? ShuttleNameSuffix;

    [DataField, AutoNetworkedField]
    public string? ShuttleOwner = "Unknown";

    [DataField, AutoNetworkedField]
    public bool PurchasedWithVoucher;

    /// <summary>
    /// Id of the parked shuttle file (in /parked_shuttles/) while the shuttle is parked,
    /// null while the shuttle is active.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string? ParkedShuttleId;

    /// <summary>
    ///     For tracked deed copies (see DeedCopySystem): the entity that originally held
    ///     this deed, or null for an original deed. A copy is revoked when its source
    ///     deed component is removed, so copies never outlive the original untracked.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? DeedCopySource;
}
