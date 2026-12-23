using Robust.Shared.Configuration;

namespace Content.Shared._NF.CCVar;

/// <summary>
/// Configuration for website subscriptions ("cloddd"): the server periodically reads the donations
/// snapshot JSON written by the website and mirrors each player's active tier onto their character.
/// </summary>
[CVarDefs]
public sealed class SubscriptionCVars
{
    /// <summary>Enables subscription sync. When false the snapshot file is not read and no player gets a subscription component.</summary>
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("subscription.enabled", true, CVar.SERVERONLY);

    /// <summary>
    /// Path to the donations snapshot JSON written by the website. Relative paths are resolved against
    /// <see cref="System.AppContext.BaseDirectory"/> (the server executable directory, e.g.
    /// <c>bin/Content.Server/</c>), so the default points at <c>cloddd/data/donations.json</c> next to the
    /// game folder. Absolute paths are supported as-is.
    /// </summary>
    public static readonly CVarDef<string> SyncFile =
        CVarDef.Create("subscription.sync_file", "../../../cloddd/data/donations.json", CVar.SERVERONLY);

    /// <summary>How often (seconds) the server checks the snapshot file for changes. Clamped to 1..300 server-side.</summary>
    public static readonly CVarDef<float> SyncInterval =
        CVarDef.Create("subscription.sync_interval", 5f, CVar.SERVERONLY);
}
