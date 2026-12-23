using System.Linq;
using Content.Server.CartridgeLoader;
using Content.Shared._NF.Voice;
using Content.Shared.CartridgeLoader;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.PDA;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._NF.Voice;

/// <summary>
/// Server-side voice-radio channel registry for PDA voice channels (see VOICE_SS14.md).
/// Channels are <b>in-memory only</b> (per server run / round): a channel has a stable key
/// (≤ <see cref="VoiceLimits.MaxChannelKeyLength"/> chars, sent to the voice proxy) and a display
/// name. Each player may be in at most <see cref="VoiceLimits.MaxRadioChannels"/> channels, kept in
/// two slots (A/B). The client reports slot key presses (<see cref="VoiceRadioSlotEvent"/>); this
/// system validates them (slot occupied, character alive and attached, carrying a PDA with the
/// radio program installed) and exposes the desired proxy state (<see cref="RadioDesired"/>) that
/// <see cref="VoiceServerSystem"/> pushes as <c>channels</c>/<c>txChannel</c>. Losing the PDA,
/// dying or detaching stops transmission (membership itself is kept while the session lives).
/// </summary>
public sealed class VoiceRadioServerSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly CartridgeLoaderSystem _cartridgeLoader = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    private ISawmill _log = default!;

    private const float ValidateInterval = 0.25f;
    private float _validateElapsed;

    /// <summary>Desired radio state of one player, consumed by <see cref="VoiceServerSystem"/> every tick.</summary>
    public sealed record RadioDesired(string[] Channels, string? TxChannel, string TxChannelName);

    private sealed class RadioChannel
    {
        public required string Key;
        public string Name = string.Empty;
        public readonly HashSet<NetUserId> Members = new();
    }

    private sealed class RadioPlayer
    {
        public string? SlotA;
        public string? SlotB;
        public bool HeldA;
        public bool HeldB;

        // Last PDA program UI we served (for pushing state updates), if any.
        public EntityUid? ProgramUid;
        public EntityUid? LoaderUid;
    }

    private readonly Dictionary<string, RadioChannel> _channels = new(StringComparer.Ordinal);
    private readonly Dictionary<NetUserId, RadioPlayer> _players = new();

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("voice");

        SubscribeLocalEvent<VoiceRadioCartridgeComponent, CartridgeMessageEvent>(OnUiMessage);
        SubscribeLocalEvent<VoiceRadioCartridgeComponent, CartridgeUiReadyEvent>(OnUiReady);
        SubscribeNetworkEvent<VoiceRadioSlotEvent>(OnSlotEvent);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ClearAllHeld());
        _player.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _validateElapsed += frameTime;
        if (_validateElapsed < ValidateInterval)
            return;

        _validateElapsed = 0f;

        // Stop transmissions of players who died, detached or lost their PDA. The client only sends
        // key-down once, so without this a revived character would resume transmitting on a stale hold.
        foreach (var (userId, player) in _players)
        {
            if (!player.HeldA && !player.HeldB)
                continue;

            var attached = GetSessionByUserId(userId)?.AttachedEntity;
            if (!CanTransmit(userId, player, attached, out _, out _))
            {
                player.HeldA = false;
                player.HeldB = false;
            }
        }
    }

    /// <summary>
    /// Current desired radio state for a player: their slot channels and the channel they are
    /// transmitting into right now (null = proximity voice, exactly like before the radio existed).
    /// </summary>
    public RadioDesired GetDesired(NetUserId userId, EntityUid? attached)
    {
        if (!_players.TryGetValue(userId, out var player))
            return new RadioDesired(Array.Empty<string>(), null, string.Empty);

        var channels = new List<string>(VoiceLimits.MaxRadioChannels);
        if (player.SlotA != null && _channels.ContainsKey(player.SlotA))
            channels.Add(player.SlotA);
        if (player.SlotB != null && _channels.ContainsKey(player.SlotB))
            channels.Add(player.SlotB);

        string? txKey = null;
        var txName = string.Empty;
        if (CanTransmit(userId, player, attached, out var key, out var name))
        {
            txKey = key;
            txName = name;
        }

        return new RadioDesired(channels.ToArray(), txKey, txName);
    }

    /// <summary>
    /// Whether the player is currently allowed to transmit on the radio, and on which channel.
    /// Slot B wins when both keys are held (CapsLock+A implies CapsLock is held too); if slot B is
    /// empty or invalid we fall back to slot A.
    /// </summary>
    private bool CanTransmit(NetUserId userId, RadioPlayer player, EntityUid? attached, out string? key, out string name)
    {
        key = null;
        name = string.Empty;

        string? slotKey = null;
        if (player.HeldB && player.SlotB != null && IsValidSlotChannel(userId, player.SlotB))
            slotKey = player.SlotB;
        else if (player.HeldA && player.SlotA != null && IsValidSlotChannel(userId, player.SlotA))
            slotKey = player.SlotA;

        if (slotKey == null)
            return false;

        if (attached is not { Valid: true } uid || !Exists(uid) || !_mobState.IsAlive(uid))
            return false;

        if (!HasRadioPda(uid))
            return false;

        key = slotKey;
        name = _channels.TryGetValue(slotKey, out var channel) ? channel.Name : string.Empty;
        return true;
    }

    private bool IsValidSlotChannel(NetUserId userId, string key) =>
        _channels.TryGetValue(key, out var channel) && channel.Members.Contains(userId);

    /// <summary>
    /// True when the character carries (in inventory/hands, possibly nested in a worn container) a
    /// PDA that has the voice-radio program available (preinstalled or as an inserted cartridge).
    /// </summary>
    private bool HasRadioPda(EntityUid character)
    {
        var enumerator = EntityQueryEnumerator<PdaComponent>();
        while (enumerator.MoveNext(out var pdaUid, out _))
        {
            if (!IsNestedIn(pdaUid, character))
                continue;

            if (_cartridgeLoader.TryGetProgram<VoiceRadioCartridgeComponent>(pdaUid, out _, out _, installedOnly: false))
                return true;
        }

        return false;
    }

    private bool IsNestedIn(EntityUid item, EntityUid owner)
    {
        var current = item;
        for (var i = 0; i < 8; i++)
        {
            var parent = Transform(current).ParentUid;
            if (parent == owner)
                return true;
            if (parent == EntityUid.Invalid || !Exists(parent))
                return false;
            current = parent;
        }

        return false;
    }

    private void OnSlotEvent(VoiceRadioSlotEvent ev, EntitySessionEventArgs args)
    {
        var player = GetOrCreatePlayer(args.SenderSession.UserId);
        var active = ev.Active;
        if (ev.Slot == 0)
            player.HeldA = active;
        else if (ev.Slot == 1)
            player.HeldB = active;
        // VoiceServerSystem picks the new state up on its next tick and pushes it to the proxy
        // immediately (the update bypasses the position-sync throttle when tx/ptt changes).
    }

    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        if (_players.TryGetValue(ev.Player.UserId, out var player))
        {
            player.HeldA = false;
            player.HeldB = false;
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e)
    {
        if (e.NewStatus != SessionStatus.Disconnected)
            return;

        var userId = e.Session.UserId;
        _players.Remove(userId);

        var changed = false;
        foreach (var channel in _channels.Values.ToArray())
        {
            if (!channel.Members.Remove(userId))
                continue;

            changed = true;
            if (channel.Members.Count == 0)
                _channels.Remove(channel.Key);
        }

        if (changed)
            PushAllUiStates();
    }

    private void ClearAllHeld()
    {
        foreach (var player in _players.Values)
        {
            player.HeldA = false;
            player.HeldB = false;
        }
    }

    private void OnUiReady(EntityUid uid, VoiceRadioCartridgeComponent component, CartridgeUiReadyEvent args)
    {
        var loaderUid = args.Loader;
        // The ready event carries no actor; the viewer is whoever carries this PDA.
        var session = ResolveSessionForLoader(loaderUid);
        if (session != null)
            RememberProgram(uid, loaderUid, session);

        PushUiState(uid, loaderUid, session?.UserId);
    }

    private void OnUiMessage(EntityUid uid, VoiceRadioCartridgeComponent component, CartridgeMessageEvent args)
    {
        if (args is not VoiceRadioUiMessageEvent message)
            return;

        var loaderUid = GetEntity(message.LoaderUid);
        var session = ResolveSession(message.Actor);
        if (session == null)
            return;

        RememberProgram(uid, loaderUid, session);
        var userId = session.UserId;
        var player = GetOrCreatePlayer(userId);

        var changed = message.Action switch
        {
            VoiceRadioUiAction.Create => CreateChannel(userId, player, message.ChannelName),
            VoiceRadioUiAction.Join => JoinChannel(userId, player, message.ChannelKey),
            VoiceRadioUiAction.Leave => LeaveChannel(userId, player, message.ChannelKey),
            VoiceRadioUiAction.AssignSlot => AssignSlot(userId, player, message.ChannelKey, message.Slot),
            _ => false,
        };

        if (changed)
            PushAllUiStates();
        else
            PushUiState(uid, loaderUid, session.UserId);
    }

    private void RememberProgram(EntityUid programUid, EntityUid loaderUid, ICommonSession session)
    {
        var player = GetOrCreatePlayer(session.UserId);
        player.ProgramUid = programUid;
        player.LoaderUid = loaderUid;
    }

    private ICommonSession? ResolveSession(EntityUid actor) =>
        _player.TryGetSessionByEntity(actor, out var session) ? session : null;

    /// <summary>Finds the session whose character currently carries the given PDA (loader).</summary>
    private ICommonSession? ResolveSessionForLoader(EntityUid loaderUid)
    {
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is { Valid: true } attached && IsNestedIn(loaderUid, attached))
                return session;
        }

        return null;
    }

    private bool CreateChannel(NetUserId userId, RadioPlayer player, string rawName)
    {
        var name = SanitizeChannelName(rawName);
        if (string.IsNullOrWhiteSpace(name) || _channels.Count >= VoiceLimits.MaxRadioChannelCount)
            return false;

        var key = "radio-" + Guid.NewGuid().ToString("N")[..16];
        if (key.Length > VoiceLimits.MaxChannelKeyLength)
            key = key[..VoiceLimits.MaxChannelKeyLength];

        var channel = new RadioChannel { Key = key, Name = name };
        channel.Members.Add(userId);
        _channels[key] = channel;

        AssignFreeSlot(player, key);
        _log.Debug($"Voice radio channel '{name}' ({key}) created by {userId}");
        return true;
    }

    private bool JoinChannel(NetUserId userId, RadioPlayer player, string key)
    {
        if (!_channels.TryGetValue(key, out var channel))
            return false;

        var wasMember = channel.Members.Add(userId);
        var assigned = AssignFreeSlot(player, key);
        return wasMember || assigned;
    }

    private bool LeaveChannel(NetUserId userId, RadioPlayer player, string key)
    {
        var changed = false;
        if (player.SlotA == key)
        {
            player.SlotA = null;
            player.HeldA = false;
            changed = true;
        }

        if (player.SlotB == key)
        {
            player.SlotB = null;
            player.HeldB = false;
            changed = true;
        }

        if (_channels.TryGetValue(key, out var channel) && channel.Members.Remove(userId))
        {
            changed = true;
            if (channel.Members.Count == 0)
                _channels.Remove(key);
        }

        return changed;
    }

    private bool AssignSlot(NetUserId userId, RadioPlayer player, string key, int slot)
    {
        if (slot is not (0 or 1) || !_channels.TryGetValue(key, out var channel))
            return false;

        channel.Members.Add(userId);

        if (slot == 0)
        {
            if (player.SlotA == key)
                return true;
            player.SlotA = key;
            if (player.SlotB == key)
                player.SlotB = null;
        }
        else
        {
            if (player.SlotB == key)
                return true;
            player.SlotB = key;
            if (player.SlotA == key)
                player.SlotA = null;
        }

        return true;
    }

    /// <summary>Assigns the channel to the first free slot; returns false when both slots are taken by other channels.</summary>
    private static bool AssignFreeSlot(RadioPlayer player, string key)
    {
        if (player.SlotA == key || player.SlotB == key)
            return true;
        if (player.SlotA == null)
        {
            player.SlotA = key;
            return true;
        }

        if (player.SlotB == null)
        {
            player.SlotB = key;
            return true;
        }

        return false;
    }

    private static string SanitizeChannelName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var cleaned = new string(raw.Trim().Where(c => !char.IsControl(c)).ToArray());
        return cleaned.Length <= VoiceLimits.MaxChannelNameLength
            ? cleaned
            : cleaned[..VoiceLimits.MaxChannelNameLength];
    }

    private RadioPlayer GetOrCreatePlayer(NetUserId userId)
    {
        if (!_players.TryGetValue(userId, out var player))
        {
            player = new RadioPlayer();
            _players[userId] = player;
        }

        return player;
    }

    private void PushAllUiStates()
    {
        var pushedLoaders = new HashSet<EntityUid>();
        foreach (var (userId, player) in _players.ToArray())
        {
            if (player.ProgramUid is not { Valid: true } programUid || !Exists(programUid))
                continue;
            if (player.LoaderUid is not { Valid: true } loaderUid || !Exists(loaderUid))
                continue;
            if (!pushedLoaders.Add(loaderUid))
                continue;

            PushUiState(programUid, loaderUid, userId);
        }
    }

    private void PushUiState(EntityUid programUid, EntityUid loaderUid, NetUserId? userId)
    {
        if (userId == null)
            return;

        var player = _players.TryGetValue(userId.Value, out var p) ? p : null;
        var viewerName = ResolveDisplayName(userId.Value);

        var infos = new List<VoiceRadioChannelInfo>();
        foreach (var channel in _channels.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            var members = channel.Members.Select(ResolveDisplayName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var speaking = channel.Members
                .Where(member => IsSpeakingOn(userId: member, channelKey: channel.Key))
                .Select(ResolveDisplayName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            infos.Add(new VoiceRadioChannelInfo
            {
                Key = channel.Key,
                Name = channel.Name,
                Members = members,
                SpeakingMembers = speaking,
            });
        }

        var state = new VoiceRadioUiState(
            infos,
            player?.SlotA ?? string.Empty,
            player?.SlotB ?? string.Empty,
            viewerName);
        _cartridgeLoader.UpdateCartridgeUiState(loaderUid, state);
    }

    private bool IsSpeakingOn(NetUserId userId, string channelKey)
    {
        if (!_players.TryGetValue(userId, out var player))
            return false;

        var attached = GetSessionByUserId(userId)?.AttachedEntity;
        return CanTransmit(userId, player, attached, out var key, out _) && key == channelKey;
    }

    private ICommonSession? GetSessionByUserId(NetUserId userId) =>
        _player.Sessions.FirstOrDefault(session => session.UserId == userId);

    private string ResolveDisplayName(NetUserId userId)
    {
        var session = GetSessionByUserId(userId);
        if (session?.AttachedEntity is { Valid: true } attached && Exists(attached))
        {
            var name = MetaData(attached).EntityName;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        return session?.Name ?? userId.UserId.ToString("N")[..8];
    }
}
