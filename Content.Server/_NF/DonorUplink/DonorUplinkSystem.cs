using System.Linq;
using Content.Server.Actions;
using Content.Server.Administration.Logs;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.DonorUplink;
using Content.Shared.Actions;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._NF.DonorUplink;

/// <summary>
/// Server side of the donor uplink: an intangible menu (no entity/BUI) that lists
/// <see cref="DonorUplinkListingPrototype"/>s gated by the player's donor tier
/// (from the auth session's <c>PatronTier</c>, overridable for local testing via the
/// <c>donor_uplink.override_tier</c> CVar or the <c>donor_uplink_set_tier</c> admin command).
/// Claim counters are per <see cref="NetUserId"/> and reset every round.
/// </summary>
public sealed class DonorUplinkSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IAdminLogManager _admin = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly ActionsSystem _actions = default!;
    [Dependency] private readonly ActionContainerSystem _actionContainer = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;

    // (player, listing) -> claims used this round.
    private readonly Dictionary<(NetUserId UserId, string ListingId), int> _claims = new();
    // Per-player tier overrides set by admins (donor_uplink_set_tier). Kept across rounds.
    private readonly Dictionary<NetUserId, DonorTier> _tierOverrides = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<DonorUplinkRequestEvent>(OnRequest);
        SubscribeNetworkEvent<DonorUplinkClaimEvent>(OnClaim);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        _players.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
        base.Shutdown();
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _claims.Clear();
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs ev)
    {
        if (ev.NewStatus == SessionStatus.Disconnected)
            _tierOverrides.Remove(ev.Session.UserId);
    }

    /// <summary>Sets (or, with <see cref="DonorTier.None"/>, effectively clears) a per-player tier override.</summary>
    public void SetTierOverride(NetUserId userId, DonorTier tier)
    {
        _tierOverrides[userId] = tier;
    }

    /// <summary>
    /// The effective donor tier of a session: admin per-player override first,
    /// then the <c>donor_uplink.override_tier</c> CVar (dev testing), then the real
    /// <c>PatronTier</c> from the auth session (<c>null</c>/unknown means <see cref="DonorTier.None"/>).
    /// </summary>
    public DonorTier GetPlayerTier(ICommonSession session)
    {
        if (_tierOverrides.TryGetValue(session.UserId, out var overridden))
            return overridden;

        var cvarOverride = _cfg.GetCVar(NFCCVars.DonorUplinkOverrideTier);
        if (!string.IsNullOrWhiteSpace(cvarOverride))
            return DonorTierExtensions.ParsePatronTier(cvarOverride);

        return DonorTierExtensions.ParsePatronTier(session.Channel.UserData.PatronTier);
    }

    private void OnRequest(DonorUplinkRequestEvent ev, EntitySessionEventArgs args)
    {
        SendStateTo(args.SenderSession);
    }

    private void OnClaim(DonorUplinkClaimEvent ev, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;

        if (!_proto.TryIndex<DonorUplinkListingPrototype>(ev.ListingId, out var listing))
        {
            Popup(session, Loc.GetString("donor-uplink-claim-unknown-listing"));
            return;
        }

        var tier = GetPlayerTier(session);
        if (tier < listing.RequiredTier)
        {
            Popup(session, Loc.GetString("donor-uplink-claim-tier-too-low",
                ("required", Loc.GetString(listing.RequiredTier.GetLocKey()))));
            return;
        }

        var claimsUsed = GetClaimsUsed(session.UserId, listing.ID);
        if (claimsUsed >= listing.MaxClaimsPerRound)
        {
            Popup(session, Loc.GetString("donor-uplink-claim-limit-reached"));
            return;
        }

        if (!TryGetClaimableMob(session, out var mob))
        {
            Popup(session, Loc.GetString("donor-uplink-claim-no-character"));
            SendStateTo(session);
            return;
        }

        // Validate products before consuming a claim.
        if (listing.ProductEntity != null && !_proto.TryIndex<EntityPrototype>(listing.ProductEntity.Value, out _))
        {
            Log.Error($"Donor uplink listing '{listing.ID}' references missing entity prototype '{listing.ProductEntity}'.");
            Popup(session, Loc.GetString("donor-uplink-claim-broken-listing"));
            return;
        }

        if (listing.ProductAction != null && !_proto.TryIndex<EntityPrototype>(listing.ProductAction.Value, out _))
        {
            Log.Error($"Donor uplink listing '{listing.ID}' references missing action prototype '{listing.ProductAction}'.");
            Popup(session, Loc.GetString("donor-uplink-claim-broken-listing"));
            return;
        }

        // Grant the entity product (if any): spawn at the mob and try to put it in hands.
        if (listing.ProductEntity != null)
        {
            for (var i = 0; i < Math.Max(1, listing.Amount); i++)
            {
                var product = Spawn(listing.ProductEntity.Value, Transform(mob).Coordinates);
                _hands.PickupOrDrop(mob, product);
            }
        }

        // Grant the action product (if any). Like the store, prefer the mind so the
        // action survives respawns; fall back to the mob itself.
        if (listing.ProductAction != null)
        {
            if (_mind.TryGetMind(mob, out var mindId, out _))
                _actionContainer.AddAction(mindId, listing.ProductAction.Value);
            else
                _actions.AddAction(mob, listing.ProductAction.Value);
        }

        _claims[(session.UserId, listing.ID)] = claimsUsed + 1;

        var name = ResolveNameKey(listing);
        _admin.Add(LogType.StorePurchase, LogImpact.Low,
            $"{ToPrettyString(mob):player} claimed donor uplink listing \"{Loc.GetString(name)}\" ({listing.ID})");
        _popup.PopupEntity(Loc.GetString("donor-uplink-claim-success", ("item", Loc.GetString(name))), mob, mob, PopupType.Medium);

        SendStateTo(session);
    }

    /// <summary>
    /// A claim requires a living, non-ghost character. Intelligence mobs without a
    /// <see cref="MobStateComponent"/> are accepted.
    /// </summary>
    private bool TryGetClaimableMob(ICommonSession session, out EntityUid mob)
    {
        mob = EntityUid.Invalid;
        if (session.AttachedEntity is not { Valid: true } attached || !Exists(attached))
            return false;
        if (HasComp<GhostComponent>(attached))
            return false;
        if (HasComp<MobStateComponent>(attached) && !_mobState.IsAlive(attached))
            return false;

        mob = attached;
        return true;
    }

    private int GetClaimsUsed(NetUserId userId, string listingId)
        => _claims.TryGetValue((userId, listingId), out var used) ? used : 0;

    /// <summary>Sends the current catalog state to one player (used by the admin override command).</summary>
    public void SendStateTo(ICommonSession session)
    {
        var tier = GetPlayerTier(session);
        var listings = _proto.EnumeratePrototypes<DonorUplinkListingPrototype>()
            .OrderBy(l => l.Priority)
            .ThenBy(l => l.ID)
            .Select(l => new DonorUplinkListingState(
                l.ID,
                ResolveNameKey(l),
                ResolveDescriptionKey(l),
                l.Icon,
                l.RequiredTier,
                tier >= l.RequiredTier,
                GetClaimsUsed(session.UserId, l.ID),
                Math.Max(0, l.MaxClaimsPerRound),
                l.ProductEntity,
                l.ProductAction,
                Math.Max(1, l.Amount)))
            .ToList();

        RaiseNetworkEvent(new DonorUplinkStateEvent(tier, listings), session.Channel);
    }

    private static string ResolveNameKey(DonorUplinkListingPrototype listing)
    {
        if (!string.IsNullOrWhiteSpace(listing.Name))
            return listing.Name!;
        if (listing.ProductEntity != null)
            return $"ent-{listing.ProductEntity.Value.Id}";
        if (listing.ProductAction != null)
            return $"ent-{listing.ProductAction.Value.Id}";
        return listing.ID;
    }

    private static string ResolveDescriptionKey(DonorUplinkListingPrototype listing)
    {
        if (!string.IsNullOrWhiteSpace(listing.Description))
            return listing.Description!;
        if (listing.ProductEntity != null)
            return $"ent-{listing.ProductEntity.Value.Id}-desc";
        if (listing.ProductAction != null)
            return $"ent-{listing.ProductAction.Value.Id}-desc";
        return string.Empty;
    }

    private void Popup(ICommonSession session, string message)
    {
        if (session.AttachedEntity is { Valid: true } attached && Exists(attached))
            _popup.PopupEntity(message, attached, attached, PopupType.MediumCaution);
    }
}
