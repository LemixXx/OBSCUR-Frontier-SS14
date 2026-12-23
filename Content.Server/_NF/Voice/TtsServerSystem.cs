using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Threading.Tasks;
using Content.Server.Radio;
using Content.Server.Radio.Components;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Player;

namespace Content.Server._NF.Voice;

/// <summary>
/// Voices Russian radio headset messages and station/global announcements through the voice
/// proxy TTS endpoint (POST /api/v1/tts, raw PCM 16 kHz mono). Synthesis runs on a background
/// worker (never on the game tick) with a result cache; the produced <see cref="TtsAudioEvent"/>
/// is then sent to everyone who hears the message. English or overlong text is skipped
/// (see <see cref="TtsText"/>). Reuses the voice proxy URL/key CVar's; gated by voice.tts_enabled.
/// </summary>
public sealed class TtsServerSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private const int SampleRate = 16000;
    private const int MaxPendingJobs = 64;
    private const int MaxPendingRadioJobs = 24;
    private const int CacheCapacity = 128;
    // ~30 s of 16 kHz 16-bit mono audio; longer clips are truncated.
    private const int MaxPcmBytes = 32000 * 30;

    private ISawmill _log = default!;
    private bool _enabled;
    private string _apiUrl = string.Empty;
    private string _apiKey = string.Empty;
    private bool _failWarned;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly Channel<TtsJob> _jobs = Channel.CreateUnbounded<TtsJob>();
    private readonly ConcurrentQueue<TtsResult> _results = new();
    private readonly Dictionary<string, TtsJob> _pending = new();
    private readonly Dictionary<string, (byte[] Pcm, int Rate)> _cache = new();
    private readonly Queue<string> _cacheOrder = new();
    private readonly object _gate = new();
    private int _pendingCount;
    private Task? _worker;

    private enum TtsKind
    {
        Radio,
        Announcement,
    }

    /// <summary>A synthesis request. Mutable recipient lists are guarded by <see cref="_gate"/>.</summary>
    private sealed class TtsJob
    {
        public required string Text;
        public required TtsKind Kind;
        public readonly List<ICommonSession> Sessions = new();
        public Filter? BroadcastFilter;
    }

    private sealed record TtsResult(TtsJob Job, ICommonSession[] Sessions, byte[] Pcm, int Rate);

    private sealed record TtsRequest(
        [property: System.Text.Json.Serialization.JsonPropertyName("text")] string Text,
        [property: System.Text.Json.Serialization.JsonPropertyName("voice")] string Voice,
        [property: System.Text.Json.Serialization.JsonPropertyName("format")] string Format,
        [property: System.Text.Json.Serialization.JsonPropertyName("sampleRate")] int SampleRate);

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("voice-tts");

        _cfg.OnValueChanged(VoiceCVars.ApiUrl, v => _apiUrl = (v ?? string.Empty).Trim().TrimEnd('/'), true);
        _cfg.OnValueChanged(VoiceCVars.ApiKey, v => _apiKey = v ?? string.Empty, true);
        _cfg.OnValueChanged(VoiceCVars.TtsEnabled, v => _enabled = v, true);

        // Robust allows a single directed handler per (component, event) pair; RadioSystem owns
        // IntrinsicRadioReceiverComponent + RadioReceiveEvent, so TTS hooks the active radios only.
        SubscribeLocalEvent<ActiveRadioComponent, RadioReceiveEvent>(OnRadioReceive);
        SubscribeLocalEvent<TtsAnnouncementLocalEvent>(OnAnnouncement);

        _worker = Task.Run(WorkerLoop);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _jobs.Writer.TryComplete();
        try
        {
            _worker?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // ignored: best effort
        }

        _http.Dispose();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        while (_results.TryDequeue(out var result))
        {
            CachePut(result.Job.Text, result.Pcm, result.Rate);
            Deliver(result.Job, result.Sessions, result.Pcm, result.Rate);
        }
    }

    private bool Ready => _enabled && !string.IsNullOrEmpty(_apiUrl) && !string.IsNullOrEmpty(_apiKey);

    // ---- Radio ---------------------------------------------------------------------------

    private void OnRadioReceive(EntityUid receiver, ActiveRadioComponent component, ref RadioReceiveEvent args)
        => QueueRadio(receiver, args);

    private void QueueRadio(EntityUid receiver, RadioReceiveEvent args)
    {
        if (!Ready)
            return;

        var session = ResolvePlayerSession(receiver);
        if (session == null)
            return;

        // Never voice a message back to its own speaker's client.
        if (TryComp<ActorComponent>(args.MessageSource, out var speakerActor)
            && speakerActor.PlayerSession.UserId == session.UserId)
            return;

        QueueText(args.Message, TtsKind.Radio, session, null);
    }

    /// <summary>
    /// Finds the player owning a radio receiver: the receiver itself (intrinsic radios) or the
    /// character holding/carrying it (walk up the transform parent chain a few levels).
    /// </summary>
    private ICommonSession? ResolvePlayerSession(EntityUid receiver)
    {
        var current = receiver;
        for (var depth = 0; depth < 6 && current.IsValid(); depth++)
        {
            if (TryComp<ActorComponent>(current, out var actor))
                return actor.PlayerSession;

            current = Transform(current).ParentUid;
        }

        return null;
    }

    // ---- Announcements -------------------------------------------------------------------

    private void OnAnnouncement(TtsAnnouncementLocalEvent ev)
    {
        if (!Ready)
            return;

        QueueText(ev.Message, TtsKind.Announcement, null, ev.Filter);
    }

    // ---- Queueing ------------------------------------------------------------------------

    private void QueueText(string? raw, TtsKind kind, ICommonSession? session, Filter? filter)
    {
        var text = TtsText.Prepare(raw);
        if (text == null)
            return;

        lock (_gate)
        {
            if (_cache.TryGetValue(text, out var cached))
            {
                DeliverLocked(text, kind, session, filter, cached.Pcm, cached.Rate);
                return;
            }

            if (_pending.TryGetValue(text, out var existing)
                && existing.Kind == kind
                && FilterEquals(existing.BroadcastFilter, filter))
            {
                if (session != null && !existing.Sessions.Contains(session))
                    existing.Sessions.Add(session);
                return;
            }

            if (_pendingCount >= MaxPendingJobs
                || (kind == TtsKind.Radio && _pendingCount >= MaxPendingRadioJobs))
            {
                _log.Debug($"TTS queue full, dropping {(kind == TtsKind.Radio ? "radio" : "announcement")} job");
                return;
            }

            var job = new TtsJob { Text = text, Kind = kind, BroadcastFilter = filter };
            if (session != null)
                job.Sessions.Add(session);

            _pending[text] = job;
            _pendingCount++;
            _jobs.Writer.TryWrite(job);
        }
    }

    private static bool FilterEquals(Filter? a, Filter? b)
    {
        if (a == null || b == null)
            return a == b;
        return a.Equals(b);
    }

    /// <summary>Cache-hit delivery; caller must hold <see cref="_gate"/> (called from QueueText).</summary>
    private void DeliverLocked(string text, TtsKind kind, ICommonSession? session, Filter? filter, byte[] pcm, int rate)
    {
        var ev = new TtsAudioEvent(pcm, rate, kind == TtsKind.Announcement);
        if (kind == TtsKind.Announcement)
        {
            if (filter != null)
                RaiseNetworkEvent(ev, filter);
            else
                RaiseNetworkEvent(ev);
        }
        else if (session != null)
        {
            RaiseNetworkEvent(ev, session.Channel);
        }
    }

    private void CachePut(string text, byte[] pcm, int rate)
    {
        if (_cache.ContainsKey(text))
            return;

        _cache[text] = (pcm, rate);
        _cacheOrder.Enqueue(text);
        while (_cache.Count > CacheCapacity && _cacheOrder.TryDequeue(out var oldest))
            _cache.Remove(oldest);
    }

    private void Deliver(TtsJob job, ICommonSession[] sessions, byte[] pcm, int rate)
    {
        var ev = new TtsAudioEvent(pcm, rate, job.Kind == TtsKind.Announcement);
        if (job.Kind == TtsKind.Announcement)
        {
            if (job.BroadcastFilter != null)
                RaiseNetworkEvent(ev, job.BroadcastFilter);
            else
                RaiseNetworkEvent(ev);
            return;
        }

        foreach (var session in sessions)
            RaiseNetworkEvent(ev, session.Channel);
    }

    // ---- Background synthesis ------------------------------------------------------------

    private async Task WorkerLoop()
    {
        try
        {
            await foreach (var job in _jobs.Reader.ReadAllAsync())
            {
                ICommonSession[] sessions;
                lock (_gate)
                {
                    sessions = job.Sessions.ToArray();
                    if (_pending.TryGetValue(job.Text, out var current) && ReferenceEquals(current, job))
                        _pending.Remove(job.Text);
                    _pendingCount = Math.Max(0, _pendingCount - 1);
                }

                var (pcm, rate) = await SynthesizeAsync(job.Text);
                if (pcm == null)
                    continue;

                _results.Enqueue(new TtsResult(job, sessions, pcm, rate));
            }
        }
        catch (Exception e)
        {
            _log.Warning($"TTS worker stopped: {e.Message}");
        }
    }

    private async Task<(byte[]? Pcm, int Rate)> SynthesizeAsync(string text)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{_apiUrl}/api/v1/tts");
            if (!string.IsNullOrEmpty(_apiKey))
                request.Headers.Add("X-Api-Key", _apiKey);

            var payload = JsonSerializer.Serialize(new TtsRequest(text, "ru", "pcm", SampleRate));
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                if (!_failWarned)
                {
                    _failWarned = true;
                    _log.Warning($"TTS synth failed: HTTP {(int) response.StatusCode} from {_apiUrl} (further failures at debug level)");
                }
                else
                {
                    _log.Debug($"TTS synth failed: HTTP {(int) response.StatusCode}");
                }

                return (null, SampleRate);
            }

            var rate = SampleRate;
            if (response.Headers.TryGetValues("X-Tts-Sample-Rate", out var rates)
                && int.TryParse(rates.FirstOrDefault(), out var parsedRate)
                && parsedRate is >= 8000 and <= 48000)
            {
                rate = parsedRate;
            }

            var pcm = await response.Content.ReadAsByteArrayAsync();
            if (pcm.Length == 0)
                return (null, rate);
            if (pcm.Length % 2 != 0)
                pcm = pcm[..^1];
            if (pcm.Length > MaxPcmBytes)
                pcm = pcm[..MaxPcmBytes];

            _failWarned = false;
            return (pcm, rate);
        }
        catch (Exception e)
        {
            _log.Debug($"TTS synth request failed: {e.Message}");
            return (null, SampleRate);
        }
    }
}
