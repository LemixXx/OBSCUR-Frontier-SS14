namespace Content.Shared._NF.DonorUplink;

/// <summary>
/// Donor (Patron) status of a player, mapped from the Frontier auth
/// <c>NetUserData.PatronTier</c> string. Higher tiers include everything
/// available to lower tiers (compare with <c>&gt;=</c> on the byte value).
/// </summary>
public enum DonorTier : byte
{
    None = 0,
    Revolutionary = 1,
    SyndicateAgent = 2,
    NuclearOperative = 3,
}

public static class DonorTierExtensions
{
    /// <summary>
    /// Parses a patron tier string coming from the auth server
    /// (<c>session.Channel.UserData.PatronTier</c>) or from the
    /// <c>donor_uplink.override_tier</c> CVar / admin command.
    /// Case, whitespace, <c>_</c> and <c>-</c> are ignored, so
    /// <c>"Nuclear Operative"</c>, <c>nuclear_operative</c> and
    /// <c>NUCLEAROPERATIVE</c> all map to <see cref="DonorTier.NuclearOperative"/>.
    /// <c>null</c>, <c>free</c> and unknown values map to <see cref="DonorTier.None"/>.
    /// </summary>
    public static DonorTier ParsePatronTier(string? patronTier)
    {
        if (string.IsNullOrWhiteSpace(patronTier))
            return DonorTier.None;

        var normalized = Normalize(patronTier);
        return normalized switch
        {
            "revolutionary" => DonorTier.Revolutionary,
            "syndicateagent" => DonorTier.SyndicateAgent,
            "nuclearoperative" => DonorTier.NuclearOperative,
            _ => DonorTier.None,
        };
    }

    /// <summary>
    /// Tries to parse a tier string. Returns <c>false</c> for unknown values
    /// (unlike <see cref="ParsePatronTier"/>, which collapses them to <see cref="DonorTier.None"/>).
    /// An empty/whitespace string and <c>none</c>/<c>free</c> parse successfully to <see cref="DonorTier.None"/>.
    /// </summary>
    public static bool TryParseTier(string? value, out DonorTier tier)
    {
        tier = DonorTier.None;
        if (string.IsNullOrWhiteSpace(value))
            return true;

        switch (Normalize(value))
        {
            case "none":
            case "free":
                tier = DonorTier.None;
                return true;
            case "revolutionary":
                tier = DonorTier.Revolutionary;
                return true;
            case "syndicateagent":
                tier = DonorTier.SyndicateAgent;
                return true;
            case "nuclearoperative":
                tier = DonorTier.NuclearOperative;
                return true;
            default:
                return false;
        }
    }

    private static string Normalize(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is ' ' or '_' or '-' or '\t')
                continue;
            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>Localization key for the display name of this tier.</summary>
    public static string GetLocKey(this DonorTier tier) => tier switch
    {
        DonorTier.Revolutionary => "donor-uplink-tier-revolutionary",
        DonorTier.SyndicateAgent => "donor-uplink-tier-syndicate-agent",
        DonorTier.NuclearOperative => "donor-uplink-tier-nuclear-operative",
        _ => "donor-uplink-tier-none",
    };
}
