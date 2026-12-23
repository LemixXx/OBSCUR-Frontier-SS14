using System.IO;
using System.Text.Json;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Subscriptions;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._NF.Subscriptions;

/// <summary>
/// Server side of website subscriptions ("cloddd"): periodically reads the donations snapshot JSON
/// written by the website (<c>subscription.sync_file</c>) and mirrors each player's active subscription
/// group onto their character as a <see cref="PlayerSubscriptionComponent"/>. The snapshot maps
/// <c>ss14_id</c> (the player's <see cref="NetUserId.UserId"/> GUID, lowercase) to
/// <c>{"tier": "...", "syncedAt": "..."}</c>; entries without a tier simply have no subscription.
/// This system is only the base layer (snapshot sync + group lookup + component); subscription perks
/// are implemented by other systems on top of it.
/// </summary>
public sealed class SubscriptionSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private const float MinSyncInterval = 1f;
    private const float MaxSyncInterval = 300f;

    private ISawmill _log = default!;

    private bool _enabled;
    private string _syncFile = string.Empty;
    private float _syncInterval = 5f;

    private float _elapsed;
    private bool _pendingInitialLoad = true;

    // userId -> active subscription group (only tiers with an existing prototype are kept).
    private readonly Dictionary<NetUserId, ProtoId<SubscriptionGroupPrototype>> _subscriptions = new();

    // Signature (mtime ticks + size) of the snapshot file content we last processed.
    private (long MtimeTicks, long Length)? _lastSignature;
    // Message keys already warned about for the current file content (no warn spam).
    private readonly HashSet<string> _warned = new();
    private bool _missingLogged;

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("subscriptions");

        _cfg.OnValueChanged(SubscriptionCVars.Enabled, OnEnabledChanged, true);
        _cfg.OnValueChanged(SubscriptionCVars.SyncFile, OnSyncFileChanged, true);
        _cfg.OnValueChanged(SubscriptionCVars.SyncInterval,
            v => _syncInterval = Math.Clamp(v, MinSyncInterval, MaxSyncInterval), true);

        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);

        _log.Info($"[subscriptions] Initialized (enabled={_enabled}, file='{_syncFile}', interval={_syncInterval}s).");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_enabled)
            return;

        // First load happens on the first tick, when prototypes are guaranteed to be indexed.
        if (_pendingInitialLoad)
        {
            _pendingInitialLoad = false;
            _elapsed = 0;
            CheckFile(force: true);
            return;
        }

        _elapsed += frameTime;
        if (_elapsed < _syncInterval)
            return;

        _elapsed = 0;
        CheckFile();
    }

    private void OnEnabledChanged(bool enabled)
    {
        _enabled = enabled;
        _lastSignature = null;
        _warned.Clear();
        _missingLogged = false;
        _elapsed = 0;

        if (!enabled)
        {
            _subscriptions.Clear();
            RemoveAllComponents();
            return;
        }

        _pendingInitialLoad = true;
    }

    private void OnSyncFileChanged(string? value)
    {
        _syncFile = value ?? string.Empty;
        _lastSignature = null;
        _warned.Clear();
        _missingLogged = false;
        _elapsed = 0;
        _pendingInitialLoad = true;
    }

    /// <summary>
    /// Forces an immediate re-read of the snapshot file and reapplies groups to online players.
    /// No-op while subscriptions are disabled.
    /// </summary>
    public void ReloadNow()
    {
        if (!_enabled)
            return;

        _elapsed = 0;
        CheckFile(force: true);
    }

    // --- Public API for future subscription perks ---

    /// <summary>Returns the active subscription group of a player, if any (from the last synced snapshot).</summary>
    public bool TryGetGroup(NetUserId userId, out ProtoId<SubscriptionGroupPrototype> group)
        => _subscriptions.TryGetValue(userId, out group);

    /// <summary>Prototype id of the player's active subscription group, or <c>null</c> when there is none.</summary>
    public string? GetGroupId(NetUserId userId)
        => _subscriptions.TryGetValue(userId, out var group) ? group.Id : null;

    /// <summary>Priority of the player's active subscription group, or 0 when there is none.</summary>
    public int GetPriority(NetUserId userId)
    {
        if (!_subscriptions.TryGetValue(userId, out var group))
            return 0;

        return _proto.TryIndex<SubscriptionGroupPrototype>(group.Id, out var proto) ? proto.Priority : 0;
    }

    /// <summary>
    /// True when the player's active group includes <paramref name="groupId"/> — i.e. its priority is
    /// greater than or equal to the required group's priority. Unknown required groups never match.
    /// </summary>
    public bool HasGroup(NetUserId userId, string groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
            return false;

        if (!_proto.TryIndex<SubscriptionGroupPrototype>(groupId, out var required))
            return false;

        if (!_subscriptions.TryGetValue(userId, out var activeId))
            return false;

        if (!_proto.TryIndex<SubscriptionGroupPrototype>(activeId.Id, out var active))
            return false;

        return active.Priority >= required.Priority;
    }

    /// <summary>Session overload of <see cref="HasGroup(NetUserId, string)"/>.</summary>
    public bool HasGroup(ICommonSession? session, string groupId)
        => session != null && HasGroup(session.UserId, groupId);

    /// <summary>
    /// Entity overload of <see cref="HasGroup(NetUserId, string)"/>: uses the entity's
    /// <see cref="PlayerSubscriptionComponent"/> when present, otherwise falls back to the session
    /// currently attached to the entity.
    /// </summary>
    public bool HasGroup(EntityUid entity, string groupId)
    {
        if (!Exists(entity) || string.IsNullOrWhiteSpace(groupId))
            return false;

        if (!_proto.TryIndex<SubscriptionGroupPrototype>(groupId, out var required))
            return false;

        if (TryComp<PlayerSubscriptionComponent>(entity, out var comp) && comp.Group != null)
            return comp.Priority >= required.Priority;

        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity == entity)
                return HasGroup(session.UserId, groupId);
        }

        return false;
    }

    // --- Attach / detach ---

    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        if (!_enabled)
            return;

        ApplyToEntity(ev.Entity, ev.Player.UserId);
    }

    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        RemoveComponent(ev.Entity);
    }

    private void ApplyAllOnline()
    {
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is { Valid: true } entity && Exists(entity))
                ApplyToEntity(entity, session.UserId);
        }
    }

    private void ApplyToEntity(EntityUid entity, NetUserId userId)
    {
        if (!_enabled
            || !_subscriptions.TryGetValue(userId, out var groupId)
            || !_proto.TryIndex<SubscriptionGroupPrototype>(groupId.Id, out var group))
        {
            RemoveComponent(entity);
            return;
        }

        var comp = EnsureComp<PlayerSubscriptionComponent>(entity);
        if (comp.Group == groupId.Id && comp.Priority == group.Priority)
            return;

        comp.Group = groupId.Id;
        comp.Priority = group.Priority;
        Dirty(entity, comp);
    }

    private void RemoveComponent(EntityUid entity)
    {
        if (Exists(entity) && HasComp<PlayerSubscriptionComponent>(entity))
            RemComp<PlayerSubscriptionComponent>(entity);
    }

    private void RemoveAllComponents()
    {
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is { Valid: true } entity)
                RemoveComponent(entity);
        }
    }

    // --- Snapshot reading ---

    private string? ResolveSyncPath()
    {
        if (string.IsNullOrWhiteSpace(_syncFile))
            return null;

        var path = _syncFile.Trim();
        if (Path.IsPathRooted(path))
            return Path.GetFullPath(path);

        // Relative paths resolve against the server executable directory (AppContext.BaseDirectory,
        // e.g. bin/Content.Server/), so the default "../../../cloddd/data/donations.json"
        // points at the website data folder.
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    /// <summary>
    /// Re-reads the snapshot file when it changed (or always, when <paramref name="force"/>).
    /// Never throws: a missing/empty/broken file keeps the previous snapshot.
    /// </summary>
    private void CheckFile(bool force = false)
    {
        var path = ResolveSyncPath();
        if (string.IsNullOrEmpty(path))
        {
            WarnOnce("empty-path", "[subscriptions] subscription.sync_file is empty; subscription sync is idle.");
            return;
        }

        FileInfo info;
        try
        {
            info = new FileInfo(path);
        }
        catch (Exception ex)
        {
            WarnOnce($"path:{ex.GetType().Name}", $"[subscriptions] Invalid sync file path '{path}': {ex.Message}");
            return;
        }

        if (!info.Exists)
        {
            if (!_missingLogged)
            {
                _missingLogged = true;
                _log.Info($"[subscriptions] Sync file '{path}' does not exist yet; no subscriptions loaded.");
            }
            return;
        }

        _missingLogged = false;

        var signature = (info.LastWriteTimeUtc.Ticks, info.Length);
        if (!force && _lastSignature == signature)
            return;

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex)
        {
            WarnOnce($"read:{signature}", $"[subscriptions] Could not read sync file '{path}': {ex.Message}");
            return;
        }

        if (!TryParseSnapshot(text, path, out var parsed))
        {
            // Keep the previous snapshot; remember the signature so we do not warn every interval.
            _lastSignature = signature;
            return;
        }

        _lastSignature = signature;
        _warned.Clear();

        if (SubscriptionsEqual(parsed))
            return;

        _subscriptions.Clear();
        foreach (var (userId, group) in parsed)
            _subscriptions[userId] = group;

        _log.Info($"[subscriptions] Loaded {_subscriptions.Count} active subscriptions from '{path}'.");
        ApplyAllOnline();
    }

    private bool SubscriptionsEqual(Dictionary<NetUserId, ProtoId<SubscriptionGroupPrototype>> other)
    {
        if (other.Count != _subscriptions.Count)
            return false;

        foreach (var (userId, group) in other)
        {
            if (!_subscriptions.TryGetValue(userId, out var existing) || existing != group)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Parses the website snapshot. Malformed entries are skipped with a (deduplicated) warning
    /// instead of failing the whole sync. Returns false only for structurally unusable files
    /// (empty / invalid JSON / no <c>users</c> object).
    /// </summary>
    private bool TryParseSnapshot(string text, string path, out Dictionary<NetUserId, ProtoId<SubscriptionGroupPrototype>> result)
    {
        result = new Dictionary<NetUserId, ProtoId<SubscriptionGroupPrototype>>();

        if (string.IsNullOrWhiteSpace(text))
        {
            WarnOnce("empty-file", $"[subscriptions] Sync file '{path}' is empty; keeping previous subscriptions.");
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            WarnOnce($"bad-json:{text.Length}", $"[subscriptions] Sync file '{path}' is not valid JSON ({ex.Message}); keeping previous subscriptions.");
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("users", out var users)
                || users.ValueKind != JsonValueKind.Object)
            {
                WarnOnce("bad-format", $"[subscriptions] Sync file '{path}' has no 'users' object; keeping previous subscriptions.");
                return false;
            }

            foreach (var entry in users.EnumerateObject())
            {
                var key = entry.Name;
                if (!Guid.TryParse(key, out var guid))
                {
                    WarnOnce($"bad-id:{key}", $"[subscriptions] Skipping entry with invalid ss14_id '{key}'.");
                    continue;
                }

                var value = entry.Value;
                if (value.ValueKind != JsonValueKind.Object
                    || !value.TryGetProperty("tier", out var tierElement)
                    || tierElement.ValueKind != JsonValueKind.String)
                {
                    WarnOnce($"bad-entry:{key}", $"[subscriptions] Skipping entry for '{key}': missing or invalid 'tier'.");
                    continue;
                }

                var tier = (tierElement.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                if (tier.Length == 0)
                {
                    WarnOnce($"empty-tier:{key}", $"[subscriptions] Skipping entry for '{key}': empty tier.");
                    continue;
                }

                if (!_proto.TryIndex<SubscriptionGroupPrototype>(tier, out _))
                {
                    WarnOnce($"unknown-tier:{tier}", $"[subscriptions] Skipping entry for '{key}': unknown subscription group '{tier}'.");
                    continue;
                }

                result[new NetUserId(guid)] = tier;
            }
        }

        return true;
    }

    private void WarnOnce(string key, string message)
    {
        if (_warned.Add(key))
            _log.Warning(message);
    }
}
