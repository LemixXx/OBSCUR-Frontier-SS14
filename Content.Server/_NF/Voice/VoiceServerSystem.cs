using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using System.Threading.Tasks;
using Content.Server.GameTicking;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Content.Shared.GameTicking;
using Content.Shared.Input;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Input.Binding;
using Robust.Shared.Log;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._NF.Voice;

/// <summary>
/// Keeps every spawned player in sync with the external proximity voice proxy (see voice-proxy/README.md).
/// On attach the server opens a voice session, pushes the character name, map zone and tile position
/// (1 tile ≈ 1 m) and relays the push-to-talk key and voice mode. The client only opens the returned link
/// in the system browser; the page captures and plays audio.
/// </summary>
public sealed class VoiceServerSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly MapSystem _map = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly VoiceRadioServerSystem _radio = default!;

    private const int ModeCount = VoiceLimits.ModeCount;
    private const float HeartbeatInterval = 5f;
    private const float ReissueAfter = 30f;
    private const float RetryDelay = 3f;
    // How often the game server polls the proxy for microphone loudness of all sessions.
    private const float PollInterval = 0.05f;

    private ISawmill _log = default!;

    private bool _enabled;
    private string _apiUrl = string.Empty;
    private string _apiKey = string.Empty;
    private float _syncInterval = 0.2f;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly Dictionary<NetUserId, VoicePlayer> _players = new();
    // Last settings received from each connected client (kept across respawns, dropped on disconnect).
    private readonly Dictionary<NetUserId, VoiceSettings> _settings = new();
    private readonly Channel<VoiceCommand> _commands = Channel.CreateUnbounded<VoiceCommand>();
    private readonly ConcurrentQueue<VoiceResult> _results = new();

    private Task? _worker;
    private float _elapsed;
    private float _pollElapsed;
    private bool _pollInFlight;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private enum CommandKind
    {
        Create,
        Update,
        Delete,
        Poll,
    }

    /// <summary>Per-player voice state. All fields except the HTTP result payloads are owned by the main thread.</summary>
    private sealed class VoicePlayer
    {
        public required ICommonSession Session;
        public required string SessionId;

        // Desired state, driven by the game.
        public string Name = string.Empty;
        public string Zone = "default";
        public double X;
        public double Y;
        public int Mode = 1;

        /// <summary>Effective push-to-talk sent to the proxy: proximity PTT held, or radio slot transmitting.</summary>
        public bool Ptt;

        /// <summary>Proximity PTT key held (the classic N key), independent of the radio.</summary>
        public bool ProximityPtt;
        public bool CanSpeak = true;

        // Voice-radio state (PDA channels), refreshed from VoiceRadioServerSystem every tick.
        public string[] Channels = Array.Empty<string>();
        public string? TxChannel;
        public string TxChannelName = string.Empty;

        // Player settings from Options → Voice.
        public int RangeQuiet = VoiceLimits.QuietDefault;
        public int RangeNormal = VoiceLimits.NormalDefault;
        public int RangeLoud = VoiceLimits.LoudDefault;
        public float Volume = 1f;

        /// <summary>Microphone loudness reported by the voice page while transmitting, 0..1.</summary>
        public float VoiceLevel;

        // State acknowledged by the proxy.
        public bool Created;
        public bool SentValid;
        public bool CreateInFlight;
        public bool UpdateInFlight;
        public bool Connected;
        public bool EverConnected;
        public string SentName = string.Empty;
        public string SentZone = string.Empty;
        public double SentX;
        public double SentY;
        public int SentMode = 1;
        public bool SentPtt;
        public bool SentCanSpeak = true;
        public int SentRangeQuiet = VoiceLimits.QuietDefault;
        public int SentRangeNormal = VoiceLimits.NormalDefault;
        public int SentRangeLoud = VoiceLimits.LoudDefault;
        public float SentVolume = 1f;
        public string[] SentChannels = Array.Empty<string>();
        public string? SentTxChannel;

        /// <summary>Last voice link handed to the client.</summary>
        public string Link = string.Empty;

        /// <summary>Character entity that currently carries our <see cref="VoiceStateComponent"/>, if any.</summary>
        public EntityUid? StateEntity;

        /// <summary>Server-side proxy listen socket relaying this player's voice audio frames.</summary>
        public VoiceListenSocket? Listen;

        /// <summary>Last room snapshot sent to the client (signature + ready flag).</summary>
        public string SentRoomKey = string.Empty;
        public bool SentRoomReady;

        public TimeSpan NextAttempt;
        // TimeSpan.Zero, not MinValue: these are subtracted from CurTime and MinValue would overflow.
        public TimeSpan LastCreate;
        public TimeSpan LastHeartbeat;
        public bool Failing;
    }

    /// <summary>Player voice settings from the client (Options → Voice), clamped to the allowed bounds.</summary>
    private readonly record struct VoiceSettings(float Volume, int RangeQuiet, int RangeNormal, int RangeLoud);

    /// <summary>Immutable copy of the state a request was built from.</summary>
    private sealed record Snapshot(
        string Name,
        string Zone,
        double X,
        double Y,
        int Mode,
        bool Ptt,
        bool CanSpeak,
        int RangeQuiet,
        int RangeNormal,
        int RangeLoud,
        float Volume,
        string[] Channels,
        string? TxChannel,
        bool NameChanged,
        bool ZoneChanged,
        bool PosChanged,
        bool ModeChanged,
        bool PttChanged,
        bool CanSpeakChanged,
        bool RangesChanged,
        bool VolumeChanged,
        bool ChannelsChanged,
        bool TxChanged);

    private sealed record VoiceCommand(CommandKind Kind, string SessionId, Snapshot? State, NetUserId UserId);

    private sealed record VoiceResult(
        CommandKind Kind,
        string SessionId,
        NetUserId UserId,
        bool Ok,
        int Status,
        CreateResponse? Created,
        Snapshot? State,
        SessionView? View,
        string? Error)
    {
        /// <summary>All sessions returned by a <see cref="CommandKind.Poll"/> request.</summary>
        public List<SessionView>? Sessions { get; init; }
    }

    private sealed record CreateResponse(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("slot")] int Slot,
        [property: JsonPropertyName("voiceUrl")] string VoiceUrl,
        [property: JsonPropertyName("created")] bool Created,
        [property: JsonPropertyName("connected")] bool Connected);

    private sealed record SessionView(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("zone")] string Zone,
        [property: JsonPropertyName("x")] double X,
        [property: JsonPropertyName("y")] double Y,
        [property: JsonPropertyName("mode")] int Mode,
        [property: JsonPropertyName("transmitting")] bool Transmitting,
        [property: JsonPropertyName("canSpeak")] bool CanSpeak,
        [property: JsonPropertyName("connected")] bool Connected,
        [property: JsonPropertyName("voiceLevel")] double VoiceLevel = 0,
        [property: JsonPropertyName("channels")] List<string>? Channels = null,
        [property: JsonPropertyName("txChannel")] string? TxChannel = null,
        [property: JsonPropertyName("slot")] int Slot = 0,
        [property: JsonPropertyName("ranges")] int[]? Ranges = null,
        [property: JsonPropertyName("volume")] double Volume = 1);

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("voice");

        _cfg.OnValueChanged(VoiceCVars.ApiUrl, v => _apiUrl = (v ?? string.Empty).Trim().TrimEnd('/'), true);
        _cfg.OnValueChanged(VoiceCVars.ApiKey, v => _apiKey = v ?? string.Empty, true);
        _cfg.OnValueChanged(VoiceCVars.SyncInterval, v => _syncInterval = Math.Clamp(v, 0.05f, 2f), true);
        _cfg.OnValueChanged(VoiceCVars.Enabled, OnEnabledChanged, true);

        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        SubscribeNetworkEvent<VoiceSettingsEvent>(OnVoiceSettings);
        _player.PlayerStatusChanged += OnPlayerStatusChanged;

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.VoicePushToTalk, InputCmdHandler.FromDelegate(
                session => OnPtt(session, true),
                session => OnPtt(session, false),
                handle: false))
            .Bind(ContentKeyFunctions.VoiceCycleMode, InputCmdHandler.FromDelegate(
                session => OnCycleMode(session),
                handle: false))
            .Register<VoiceServerSystem>();

        _worker = Task.Run(WorkerLoop);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
        CommandBinds.Unregister<VoiceServerSystem>();

        foreach (var player in _players.Values)
        {
            player.Listen?.Dispose();
            player.Listen = null;
        }

        // Let the worker flush queued requests (session deletions) for a moment.
        _commands.Writer.TryComplete();
        try
        {
            _worker?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // ignored: best effort on shutdown
        }

        _http.Dispose();
    }

    private void OnEnabledChanged(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            foreach (var player in _players.Values.ToArray())
                RemovePlayer(player.Session, "voice disabled");
            return;
        }

        if (string.IsNullOrEmpty(_apiUrl))
            _log.Warning("voice.enabled is true but voice.api_url is empty; voice chat stays idle");
        else if (string.IsNullOrEmpty(_apiKey))
            _log.Warning($"Voice chat enabled for '{_apiUrl}' but voice.api_key is empty; the proxy will reject requests");
        else
            _log.Info($"Proximity voice enabled: proxy '{_apiUrl}'");

        // Create sessions for everyone already on the server, including players sitting in the lobby.
        foreach (var session in _player.Sessions)
        {
            if (session.Status == SessionStatus.InGame)
                AddPlayer(session);
        }
    }

    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        if (!_enabled || ev.Player.Status == SessionStatus.Disconnected)
            return;

        AddPlayer(ev.Player);
    }

    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        if (!_players.TryGetValue(ev.Player.UserId, out var player))
            return;

        // Keep the voice session and the browser page alive on death / ghost / lobby: the page is
        // opened once when the player enters the server and must not reopen on every respawn.
        // Update() moves the player into a private lobby zone with canSpeak=false until attached again.
        player.ProximityPtt = false;
        RefreshRadioState(player, null);
        SyncState(player, null);
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e)
    {
        if (e.NewStatus == SessionStatus.Disconnected)
        {
            _settings.Remove(e.Session.UserId);
            RemovePlayer(e.Session, "disconnected");
        }
        else if (e.NewStatus == SessionStatus.InGame && _enabled)
        {
            // Joined the server / lobby: create the voice session now so the voice page opens in the lobby.
            AddPlayer(e.Session);
        }
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        // Keep sessions and pages across round restarts; players return to the lobby in their own
        // zone (canSpeak=false) until they spawn into the new round.
        foreach (var player in _players.Values)
        {
            player.ProximityPtt = false;
            RefreshRadioState(player, null);
            SyncState(player, null);
        }
    }

    /// <summary>
    /// Client → server: the player's Options → Voice settings. Clamped to <see cref="VoiceLimits"/>,
    /// remembered for respawns and applied to the proxy on the next state update.
    /// </summary>
    private void OnVoiceSettings(VoiceSettingsEvent ev, EntitySessionEventArgs args)
    {
        var settings = NormalizeSettings(ev.Volume, ev.RangeQuiet, ev.RangeNormal, ev.RangeLoud);
        _settings[args.SenderSession.UserId] = settings;
        _log.Debug($"Voice settings from {args.SenderSession.UserId}: volume={settings.Volume:0.00} ranges={settings.RangeQuiet}/{settings.RangeNormal}/{settings.RangeLoud}");
        if (_players.TryGetValue(args.SenderSession.UserId, out var player))
            ApplySettings(player, settings);
    }

    private static VoiceSettings NormalizeSettings(float volume, int quiet, int normal, int loud) => new(
        Math.Clamp(float.IsFinite(volume) ? volume : 1f, VoiceLimits.MinVolume, VoiceLimits.MaxVolume),
        VoiceLimits.ClampRange(0, quiet),
        VoiceLimits.ClampRange(1, normal),
        VoiceLimits.ClampRange(2, loud));

    private static void ApplySettings(VoicePlayer player, VoiceSettings settings)
    {
        player.RangeQuiet = settings.RangeQuiet;
        player.RangeNormal = settings.RangeNormal;
        player.RangeLoud = settings.RangeLoud;
        player.Volume = settings.Volume;
    }

    private void AddPlayer(ICommonSession session)
    {
        if (_players.TryGetValue(session.UserId, out var existing))
        {
            // Re-attached without a detach in between: keep the session, just drop the held PTT.
            existing.Session = session;
            existing.ProximityPtt = false;
            RefreshRadioState(existing, session.AttachedEntity);
            SyncState(existing, session.AttachedEntity);
            return;
        }

        var player = new VoicePlayer
        {
            Session = session,
            SessionId = session.UserId.UserId.ToString("N"),
            NextAttempt = _timing.CurTime,
        };
        if (_settings.TryGetValue(session.UserId, out var settings))
            ApplySettings(player, settings);
        _players[session.UserId] = player;
    }

    private void RemovePlayer(ICommonSession session, string reason)
    {
        if (!_players.Remove(session.UserId, out var player))
            return;

        player.ProximityPtt = false;
        RefreshRadioState(player, null);
        SyncState(player, null);
        player.Listen?.Dispose();
        player.Listen = null;
        _commands.Writer.TryWrite(new VoiceCommand(CommandKind.Delete, player.SessionId, null, session.UserId));

        if (session.Status != SessionStatus.Disconnected)
        {
            try
            {
                RaiseNetworkEvent(new VoiceClosedEvent(), session.Channel);
            }
            catch (Exception e)
            {
                _log.Debug($"Could not notify {player.SessionId} about voice close: {e.Message}");
            }
        }

        _log.Debug($"Voice session {player.SessionId} removed ({reason})");
    }

    private void OnPtt(ICommonSession? session, bool active)
    {
        if (session == null || !_enabled)
            return;
        if (!_players.TryGetValue(session.UserId, out var player))
            return;

        if (session.AttachedEntity is not { Valid: true } uid || !Exists(uid))
        {
            player.ProximityPtt = false;
            RefreshRadioState(player, null);
            SyncState(player, null);
            return;
        }

        if (active && !player.CanSpeak)
        {
            player.ProximityPtt = false;
            RefreshRadioState(player, uid);
            SyncState(player, uid);
            return;
        }

        player.ProximityPtt = active;
        RefreshRadioState(player, uid);
        // Reflect the change on the character immediately (speaking icon / HUD), without waiting for the sync tick.
        SyncState(player, uid);
    }

    private void OnCycleMode(ICommonSession? session)
    {
        if (session == null || !_enabled)
            return;
        if (!_players.TryGetValue(session.UserId, out var player))
            return;

        if (session.AttachedEntity is not { Valid: true })
            return;

        player.Mode = (player.Mode + 1) % ModeCount;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        DrainResults();

        if (!_enabled)
            return;

        _elapsed += frameTime;
        var fullSync = _elapsed >= _syncInterval;
        if (fullSync)
            _elapsed = 0f;

        var now = _timing.CurTime;

        // Poll the proxy for microphone loudness of all players (for the speaking indicator).
        _pollElapsed += frameTime;
        if (_players.Count > 0 && !_pollInFlight && _pollElapsed >= PollInterval)
        {
            _pollElapsed = 0f;
            _pollInFlight = true;
            _commands.Writer.TryWrite(new VoiceCommand(CommandKind.Poll, string.Empty, null, default));
        }

        foreach (var player in _players.Values)
        {
            if (player.Session.Status == SessionStatus.Disconnected)
            {
                SyncState(player, null);
                continue;
            }

            EntityUid? uid = null;
            if (player.Session.AttachedEntity is { Valid: true } attached && Exists(attached))
                uid = attached;

            if (uid != null)
                RefreshDesired(player, uid.Value);
            else
                RefreshLobby(player);

            RefreshRadioState(player, uid);
            SyncState(player, uid);
            DrainAudio(player);

            if (player.CreateInFlight || player.UpdateInFlight || now < player.NextAttempt)
                continue;

            // Push-to-talk / radio transitions bypass the position sync throttle so short taps are not lost.
            var radioChanged = !player.Channels.SequenceEqual(player.SentChannels)
                || player.TxChannel != player.SentTxChannel;
            if (!fullSync && player.Ptt == player.SentPtt && !radioChanged)
                continue;

            if (!player.Created)
            {
                player.CreateInFlight = true;
                player.LastCreate = now;
                _commands.Writer.TryWrite(new VoiceCommand(CommandKind.Create, player.SessionId, MakeCreateSnapshot(player), player.Session.UserId));
                continue;
            }

            if (!player.SentValid)
                continue;

            // Do not periodically re-issue the link: the proxy rotates the session token on every
            // POST /sessions while the browser page is not connected yet, so re-issuing would
            // invalidate a link the player already opened (especially when joining in the lobby
            // before the character is spawned). The link stays valid for the session lifetime and
            // is refreshed automatically only when the proxy session is lost (404 -> Create).
            var state = MakeUpdateSnapshot(player);
            var changed = state.NameChanged || state.ZoneChanged || state.PosChanged
                || state.ModeChanged || state.PttChanged || state.CanSpeakChanged
                || state.RangesChanged || state.VolumeChanged
                || state.ChannelsChanged || state.TxChanged;
            var heartbeat = now - player.LastHeartbeat >= TimeSpan.FromSeconds(HeartbeatInterval);

            if (!changed && !heartbeat)
                continue;

            player.UpdateInFlight = true;
            if (heartbeat)
                player.LastHeartbeat = now;
            _commands.Writer.TryWrite(new VoiceCommand(CommandKind.Update, player.SessionId, state, player.Session.UserId));
        }
    }

    private void RefreshDesired(VoicePlayer player, EntityUid uid)
    {
        var meta = MetaData(uid);
        var name = meta.EntityName;
        if (string.IsNullOrWhiteSpace(name))
            name = player.Session.Name;
        player.Name = name;

        var xform = Transform(uid);
        player.Zone = $"map:{_map.GetMap(xform.MapID).Id}";

        var pos = xform.WorldPosition;
        player.X = Math.Round(pos.X, 2);
        player.Y = Math.Round(pos.Y, 2);
        player.CanSpeak = true;
        if (!player.CanSpeak)
            player.ProximityPtt = false;
    }

    /// <summary>
    /// Recomputes the effective proxy PTT from the proximity key and the voice-radio state:
    /// a valid radio transmission wins (<c>ptt=true, txChannel=&lt;key&gt;</c>), otherwise the classic
    /// proximity PTT applies (<c>ptt</c> as-is, <c>txChannel=null</c>).
    /// </summary>
    private void RefreshRadioState(VoicePlayer player, EntityUid? attached)
    {
        var desired = _radio.GetDesired(player.Session.UserId, attached);
        player.Channels = desired.Channels;
        player.TxChannel = desired.TxChannel;
        player.TxChannelName = desired.TxChannelName;
        player.Ptt = desired.TxChannel != null || player.ProximityPtt;
    }

    /// <summary>
    /// State while the player is connected but has no character (lobby, dead/ghost between respawns,
    /// round restart): a private zone so nobody can hear them and they hear nobody, and no transmitting.
    /// </summary>
    private void RefreshLobby(VoicePlayer player)
    {
        if (!string.IsNullOrWhiteSpace(player.Session.Name))
            player.Name = player.Session.Name;

        player.Zone = $"lobby:{player.SessionId}";
        player.X = 0;
        player.Y = 0;
        player.CanSpeak = false;
        player.ProximityPtt = false;
    }

    /// <summary>
    /// Mirrors the player's voice state onto the attached character entity so clients can draw the
    /// speaking icon above the character and the local voice HUD. Called every tick, so the state is
    /// created/removed/updated as the character changes.
    /// </summary>
    private void SyncState(VoicePlayer player, EntityUid? attached)
    {
        if (player.StateEntity is { Valid: true } previous && attached != previous)
        {
            if (Exists(previous) && HasComp<VoiceStateComponent>(previous))
                RemComp<VoiceStateComponent>(previous);
            player.StateEntity = null;
        }

        if (attached is not { Valid: true } uid || !Exists(uid))
            return;

        var comp = EnsureComp<VoiceStateComponent>(uid);
        var speaking = player.Ptt && player.CanSpeak;
        var range = ActiveRange(player);
        // Quantize the loudness a little so small microphone fluctuations do not spam state updates;
        // the client overlay smooths it further.
        var voiceLevel = speaking
            ? MathF.Round(Math.Clamp(player.VoiceLevel, 0f, 1f) * 50f) / 50f
            : 0f;
        if (player.StateEntity == uid
            && comp.Mode == player.Mode
            && comp.Range == range
            && comp.Speaking == speaking
            && MathF.Abs(comp.VoiceLevel - voiceLevel) < 0.005f
            && comp.CanSpeak == player.CanSpeak
            && comp.Connected == player.Connected
            && comp.TxChannel == (speaking ? player.TxChannel ?? string.Empty : string.Empty)
            && comp.TxChannelName == (speaking && player.TxChannel != null ? player.TxChannelName : string.Empty))
        {
            return;
        }

        comp.Mode = player.Mode;
        comp.Range = range;
        comp.Speaking = speaking;
        comp.VoiceLevel = voiceLevel;
        comp.CanSpeak = player.CanSpeak;
        comp.Connected = player.Connected;
        comp.TxChannel = speaking ? player.TxChannel ?? string.Empty : string.Empty;
        comp.TxChannelName = speaking && player.TxChannel != null ? player.TxChannelName : string.Empty;
        player.StateEntity = uid;
        Dirty(uid, comp);
    }

    private static int ActiveRange(VoicePlayer player) => player.Mode switch
    {
        0 => player.RangeQuiet,
        1 => player.RangeNormal,
        _ => player.RangeLoud,
    };

    private static Snapshot MakeCreateSnapshot(VoicePlayer p)
    {
        // Create does not carry PTT: if the key is already held it is sent by the next state update.
        return new Snapshot(p.Name, p.Zone, p.X, p.Y, p.Mode, false, p.CanSpeak,
            p.RangeQuiet, p.RangeNormal, p.RangeLoud, p.Volume,
            p.Channels, null,
            true, true, true, false, false, true, false, false, true, false);
    }

    private static Snapshot MakeUpdateSnapshot(VoicePlayer p)
    {
        return new Snapshot(
            p.Name, p.Zone, p.X, p.Y, p.Mode, p.Ptt, p.CanSpeak,
            p.RangeQuiet, p.RangeNormal, p.RangeLoud, p.Volume,
            p.Channels, p.TxChannel,
            NameChanged: p.Name != p.SentName,
            ZoneChanged: p.Zone != p.SentZone,
            PosChanged: Math.Abs(p.X - p.SentX) > 0.0001 || Math.Abs(p.Y - p.SentY) > 0.0001,
            ModeChanged: p.Mode != p.SentMode,
            PttChanged: p.Ptt != p.SentPtt,
            CanSpeakChanged: p.CanSpeak != p.SentCanSpeak,
            RangesChanged: p.RangeQuiet != p.SentRangeQuiet || p.RangeNormal != p.SentRangeNormal || p.RangeLoud != p.SentRangeLoud,
            VolumeChanged: Math.Abs(p.Volume - p.SentVolume) > 0.0001,
            ChannelsChanged: !p.Channels.SequenceEqual(p.SentChannels),
            TxChanged: p.TxChannel != p.SentTxChannel);
    }

    private void DrainResults()
    {
        while (_results.TryDequeue(out var result))
            ApplyResult(result);
    }

    private void ApplyPollResult(VoiceResult res)
    {
        _pollInFlight = false;
        if (!res.Ok || res.Sessions == null)
            return;

        foreach (var player in _players.Values)
        {
            var level = 0f;
            foreach (var session in res.Sessions)
            {
                if (!string.Equals(session.Id, player.SessionId, StringComparison.Ordinal))
                    continue;

                level = (float)Math.Clamp(session.VoiceLevel, 0.0, 1.0);
                break;
            }

            player.VoiceLevel = player.Ptt && player.CanSpeak ? level : 0f;
        }

        SyncRooms(res.Sessions);
    }

    private void ApplyResult(VoiceResult res)
    {
        if (res.Kind == CommandKind.Poll)
        {
            ApplyPollResult(res);
            return;
        }

        if (!_players.TryGetValue(res.UserId, out var player) || player.SessionId != res.SessionId)
            return;

        var now = _timing.CurTime;

        switch (res.Kind)
        {
            case CommandKind.Create:
                player.CreateInFlight = false;
                if (res.Ok && res.Created != null && res.State != null)
                {
                    var s = res.State;
                    player.Created = true;
                    player.SentValid = true;
                    MarkSent(player, s);
                    player.LastCreate = now;
                    player.NextAttempt = TimeSpan.Zero;
                    player.Connected = res.Created.Connected;
                    if (res.Created.Connected)
                        player.EverConnected = true;
                    ReportRecovered(player);

                    if (player.Link != res.Created.VoiceUrl)
                    {
                        player.Link = res.Created.VoiceUrl;
                        try
                        {
                            RaiseNetworkEvent(new VoiceLinkEvent(res.Created.VoiceUrl), player.Session.Channel);
                        }
                        catch (Exception e)
                        {
                            _log.Warning($"Could not send voice link to {player.SessionId}: {e.Message}");
                        }
                    }

                    EnsureListen(player, res.Created.Token);
                    _log.Debug($"Voice session {player.SessionId} ready: slot={res.Created.Slot} connected={res.Created.Connected}");
                }
                else
                {
                    player.NextAttempt = now + TimeSpan.FromSeconds(RetryDelay);
                    ReportFailure(player, $"create -> HTTP {res.Status} {Trim(res.Error)}");
                }

                break;

            case CommandKind.Update:
                player.UpdateInFlight = false;
                if (res.Ok && res.State != null && res.View != null)
                {
                    var s = res.State;
                    var view = res.View;
                    MarkSent(player, s);
                    player.NextAttempt = TimeSpan.Zero;
                    player.Connected = view.Connected;
                    if (view.Connected)
                        player.EverConnected = true;
                    ReportRecovered(player);

                    // The player may switch the voice mode directly on the page (keys 1/2/3, buttons).
                    // Adopt it unless the game changed the mode again while the request was in flight.
                    if (view.Mode >= 0 && view.Mode < ModeCount && player.Mode == s.Mode && view.Mode != player.Mode)
                    {
                        player.Mode = view.Mode;
                        player.SentMode = view.Mode;
                    }
                }
                else if (res.Status == (int)HttpStatusCode.NotFound)
                {
                    // The proxy forgot this session (restart, expiry). Open a new one; the new link is sent to the client.
                    player.Created = false;
                    player.SentValid = false;
                    player.Connected = false;
                    player.NextAttempt = TimeSpan.Zero;
                    _log.Warning($"Voice session {player.SessionId} vanished on the proxy, recreating");
                }
                else
                {
                    player.NextAttempt = now + TimeSpan.FromSeconds(RetryDelay);
                    ReportFailure(player, $"state -> HTTP {res.Status} {Trim(res.Error)}");
                }

                break;

            case CommandKind.Delete:
                // Nothing to apply: the player is already removed locally. 404 simply means it was gone already.
                break;
        }
    }

    private static void MarkSent(VoicePlayer player, Snapshot s)
    {
        player.SentName = s.Name;
        player.SentZone = s.Zone;
        player.SentX = s.X;
        player.SentY = s.Y;
        player.SentMode = s.Mode;
        player.SentPtt = s.Ptt;
        player.SentCanSpeak = s.CanSpeak;
        player.SentRangeQuiet = s.RangeQuiet;
        player.SentRangeNormal = s.RangeNormal;
        player.SentRangeLoud = s.RangeLoud;
        player.SentVolume = s.Volume;
        player.SentChannels = s.Channels;
        player.SentTxChannel = s.TxChannel;
    }

    /// <summary>
    /// Ensures the server-side proxy listen socket exists for this player's session and uses the
    /// latest token for future reconnects. An established socket is kept when the proxy reissues
    /// the token because the browser page has not connected yet.
    /// </summary>
    private void EnsureListen(VoicePlayer player, string token)
    {
        if (string.IsNullOrEmpty(_apiUrl) || string.IsNullOrEmpty(token))
            return;

        var url = BuildListenUrl(token);
        if (player.Listen == null)
        {
            player.Listen = new VoiceListenSocket(_log, player.SessionId, url);
            player.Listen.Start();
        }
        else
        {
            player.Listen.UpdateUrl(url);
        }
    }

    private string BuildListenUrl(string token)
    {
        var baseUrl = _apiUrl;
        if (baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            baseUrl = "wss://" + baseUrl[8..];
        else if (baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            baseUrl = "ws://" + baseUrl[7..];
        else if (!baseUrl.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) &&
                 !baseUrl.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            baseUrl = "ws://" + baseUrl;

        return $"{baseUrl}/ws?token={Uri.EscapeDataString(token)}&role=listen";
    }

    /// <summary>Sends the queued raw proxy audio frames (length-prefixed batch) to the owner client.</summary>
    private void DrainAudio(VoicePlayer player)
    {
        var listen = player.Listen;
        if (listen == null)
            return;

        List<byte[]>? frames = null;
        while (listen.TryDequeueFrame(out var frame))
            (frames ??= new List<byte[]>()).Add(frame);

        if (frames == null)
            return;

        var total = 0;
        foreach (var frame in frames)
            total += 2 + frame.Length;

        var batch = new byte[total];
        var pos = 0;
        foreach (var frame in frames)
        {
            batch[pos] = (byte) (frame.Length & 0xFF);
            batch[pos + 1] = (byte) ((frame.Length >> 8) & 0xFF);
            pos += 2;
            Buffer.BlockCopy(frame, 0, batch, pos, frame.Length);
            pos += frame.Length;
        }

        try
        {
            RaiseNetworkEvent(new VoiceAudioEvent { Batch = batch }, player.Session.Channel);
        }
        catch (Exception e)
        {
            _log.Debug($"Could not send voice audio to {player.SessionId}: {e.Message}");
        }
    }

    /// <summary>
    /// Relays the voice room snapshot (self, mode gains and all sessions in the same zone) derived
    /// from the HTTP session poll to each client when it changes. This replaces the client's old
    /// direct WebSocket listen to the proxy, which the official engine sandbox does not allow.
    /// </summary>
    private void SyncRooms(List<SessionView> sessions)
    {
        if (_players.Count == 0)
            return;

        Dictionary<string, SessionView>? byId = null;
        foreach (var s in sessions)
        {
            if (string.IsNullOrEmpty(s.Id))
                continue;
            (byId ??= new Dictionary<string, SessionView>(sessions.Count))[s.Id] = s;
        }

        foreach (var player in _players.Values)
        {
            if (player.Session.Status == SessionStatus.Disconnected)
                continue;

            if (!player.Created || byId == null || !byId.TryGetValue(player.SessionId, out var self))
            {
                if (player.SentRoomReady)
                {
                    player.SentRoomReady = false;
                    player.SentRoomKey = string.Empty;
                    SendRoom(player, new VoiceRoomEvent { Ready = false });
                }

                continue;
            }

            var key = BuildRoomKey(sessions, self);
            if (player.SentRoomReady && key == player.SentRoomKey)
                continue;

            var players = new List<VoiceSpeakerNetState>();
            foreach (var s in sessions)
            {
                if (!string.Equals(s.Zone, self.Zone, StringComparison.Ordinal))
                    continue;

                players.Add(new VoiceSpeakerNetState
                {
                    Id = s.Id,
                    Slot = s.Slot,
                    Zone = s.Zone,
                    X = s.X,
                    Y = s.Y,
                    Mode = s.Mode,
                    Range = ActiveRange(s),
                    Transmitting = s.Transmitting,
                    CanSpeak = s.CanSpeak,
                    Connected = s.Connected,
                });
            }

            var room = new VoiceRoomEvent
            {
                Ready = true,
                HasSelf = true,
                SelfId = self.Id,
                SelfSlot = self.Slot,
                Zone = self.Zone,
                SelfX = self.X,
                SelfY = self.Y,
                SelfMode = self.Mode,
                ModeGains = new[] { 0.6, 1.0, 1.25 },
                ModeRanges = new[]
                {
                    (double) VoiceLimits.QuietDefault,
                    VoiceLimits.NormalDefault,
                    VoiceLimits.LoudDefault,
                },
                Players = players.ToArray(),
            };

            player.SentRoomReady = true;
            player.SentRoomKey = key;
            SendRoom(player, room);
        }
    }

    private static string BuildRoomKey(List<SessionView> sessions, SessionView self)
    {
        var sb = new StringBuilder(256);
        AppendRoomNumber(sb, self.Slot);
        sb.Append(self.Id).Append('|')
            .Append(self.Zone).Append('|');
        AppendRoomNumber(sb, self.X);
        AppendRoomNumber(sb, self.Y);
        AppendRoomNumber(sb, self.Mode);

        foreach (var s in sessions)
        {
            if (!string.Equals(s.Zone, self.Zone, StringComparison.Ordinal))
                continue;

            sb.Append(';').Append(s.Id);
            AppendRoomNumber(sb, s.Slot);
            AppendRoomNumber(sb, s.X);
            AppendRoomNumber(sb, s.Y);
            AppendRoomNumber(sb, s.Mode);
            AppendRoomNumber(sb, ActiveRange(s));
            AppendRoomNumber(sb, s.Transmitting ? 1 : 0);
            AppendRoomNumber(sb, s.CanSpeak ? 1 : 0);
            AppendRoomNumber(sb, s.Connected ? 1 : 0);
        }

        return sb.ToString();
    }

    private static void AppendRoomNumber(StringBuilder sb, double value)
    {
        sb.Append(',').Append(value.ToString("R", CultureInfo.InvariantCulture));
    }

    private static void AppendRoomNumber(StringBuilder sb, int value)
    {
        sb.Append(',').Append(value.ToString(CultureInfo.InvariantCulture));
    }

    private static double ActiveRange(SessionView s)
    {
        var mode = Math.Clamp(s.Mode, 0, ModeCount - 1);
        var ranges = s.Ranges;
        if (ranges != null && mode < ranges.Length && ranges[mode] > 0)
            return ranges[mode];

        return mode switch
        {
            0 => VoiceLimits.QuietDefault,
            1 => VoiceLimits.NormalDefault,
            _ => VoiceLimits.LoudDefault,
        };
    }

    private void SendRoom(VoicePlayer player, VoiceRoomEvent room)
    {
        try
        {
            RaiseNetworkEvent(room, player.Session.Channel);
        }
        catch (Exception e)
        {
            _log.Debug($"Could not send voice room to {player.SessionId}: {e.Message}");
        }
    }

    private void ReportFailure(VoicePlayer player, string details)
    {
        if (player.Failing)
            return;

        player.Failing = true;
        _log.Warning($"Voice proxy '{_apiUrl}' request failed ({details}); retrying every {RetryDelay:0} s");
    }

    private void ReportRecovered(VoicePlayer player)
    {
        if (!player.Failing)
            return;

        player.Failing = false;
        _log.Info("Voice proxy connection restored");
    }

    private static string Trim(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        return text.Length <= 160 ? text : text[..160];
    }

    private async Task WorkerLoop()
    {
        try
        {
            await foreach (var cmd in _commands.Reader.ReadAllAsync())
            {
                VoiceResult result;
                try
                {
                    result = await ExecuteAsync(cmd);
                }
                catch (Exception e)
                {
                    result = new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, 0, null, cmd.State, null, e.Message);
                }

                _results.Enqueue(result);
            }
        }
        catch (Exception e)
        {
            _log.Error($"Voice worker stopped: {e}");
        }
    }

    private async Task<VoiceResult> ExecuteAsync(VoiceCommand cmd)
    {
        if (cmd.Kind == CommandKind.Poll)
        {
            if (string.IsNullOrEmpty(_apiUrl))
                return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, 0, null, null, null, "voice.api_url is empty");

            using var pollReq = CreateRequest(HttpMethod.Get, "api/v1/voice/sessions", null);
            using var pollResp = await _http.SendAsync(pollReq).ConfigureAwait(false);
            var pollText = await pollResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!pollResp.IsSuccessStatusCode)
                return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, (int)pollResp.StatusCode, null, null, null, pollText);

            var sessions = JsonSerializer.Deserialize<List<SessionView>>(pollText, JsonOptions);
            return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, sessions != null, (int)pollResp.StatusCode, null, null, null, null)
            {
                Sessions = sessions,
            };
        }

        if (cmd.Kind == CommandKind.Delete)
        {
            if (string.IsNullOrEmpty(_apiUrl))
                return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, true, 0, null, null, null, null);

            using var req = CreateRequest(HttpMethod.Delete, $"api/v1/voice/sessions/{Uri.EscapeDataString(cmd.SessionId)}", null);
            using var resp = await _http.SendAsync(req).ConfigureAwait(false);
            var ok = resp.IsSuccessStatusCode || resp.StatusCode == HttpStatusCode.NotFound;
            return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, ok, (int)resp.StatusCode, null, null, null, null);
        }

        if (string.IsNullOrEmpty(_apiUrl))
            return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, 0, null, cmd.State, null, "voice.api_url is empty");

        if (cmd.Kind == CommandKind.Create)
        {
            var s = cmd.State!;
            var body = new Dictionary<string, object?>
            {
                ["sessionId"] = cmd.SessionId,
                ["name"] = s.Name,
                ["zone"] = s.Zone,
                ["x"] = s.X,
                ["y"] = s.Y,
                ["mode"] = s.Mode,
                ["canSpeak"] = s.CanSpeak,
                ["ranges"] = new[] { s.RangeQuiet, s.RangeNormal, s.RangeLoud },
                ["volume"] = s.Volume,
                ["channels"] = s.Channels,
                ["txChannel"] = s.TxChannel,
            };

            using var req = CreateRequest(HttpMethod.Post, "api/v1/voice/sessions", JsonSerializer.Serialize(body));
            using var resp = await _http.SendAsync(req).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, (int)resp.StatusCode, null, s, null, text);

            var created = JsonSerializer.Deserialize<CreateResponse>(text, JsonOptions);
            return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, created != null, (int)resp.StatusCode, created, s, null, null);
        }

        {
            var s = cmd.State!;
            var update = new Dictionary<string, object?>();
            if (s.NameChanged)
                update["name"] = s.Name;
            if (s.ZoneChanged)
                update["zone"] = s.Zone;
            if (s.PosChanged)
            {
                update["x"] = s.X;
                update["y"] = s.Y;
            }

            if (s.ModeChanged)
                update["mode"] = s.Mode;
            if (s.PttChanged)
                update["ptt"] = s.Ptt;
            if (s.CanSpeakChanged)
                update["canSpeak"] = s.CanSpeak;
            if (s.RangesChanged)
                update["ranges"] = new[] { s.RangeQuiet, s.RangeNormal, s.RangeLoud };
            if (s.VolumeChanged)
                update["volume"] = s.Volume;
            if (s.ChannelsChanged)
                update["channels"] = s.Channels;
            if (s.TxChanged)
                update["txChannel"] = s.TxChannel;

            using var req = CreateRequest(
                HttpMethod.Post,
                $"api/v1/voice/sessions/{Uri.EscapeDataString(cmd.SessionId)}/state",
                JsonSerializer.Serialize(update));
            using var resp = await _http.SendAsync(req).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, false, (int)resp.StatusCode, null, s, null, text);

            var view = JsonSerializer.Deserialize<SessionView>(text, JsonOptions);
            return new VoiceResult(cmd.Kind, cmd.SessionId, cmd.UserId, view != null, (int)resp.StatusCode, null, s, view, null);
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, string? json)
    {
        var req = new HttpRequestMessage(method, $"{_apiUrl}/{path}");
        req.Headers.TryAddWithoutValidation("X-Api-Key", _apiKey);
        if (json != null)
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return req;
    }
}
