using System.Collections.Generic;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Robust.Client.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Log;

namespace Content.Client._NF.Voice;

/// <summary>
/// Mixes the PCM frames received by <see cref="VoiceListenClient"/> and streams the result into the
/// game audio engine (16 kHz mono 16-bit). All speakers are mixed into one stream with per-speaker
/// gain = mode gain × distance attenuation × local voice volume. Playback uses the public
/// Robust streaming helper (<see cref="StreamingAudioPlayer"/>) with small 60 ms chunks.
/// Must only be driven from the main thread.
/// </summary>
internal sealed class VoiceAudioPlayer : IDisposable
{
    private const int ChunkFrames = 3; // 60 ms per submitted chunk
    private const int ChunkSamples = VoiceAudioConstants.FrameSamples * ChunkFrames;
    private const float GainSmoothing = 0.35f; // per 20 ms frame
    private const int PrebufferFrames = 5; // ~100 ms per-speaker jitter buffer
    private const float CreateRetryDelay = 2f;

    private readonly IAudioManager _audio;
    private readonly IConfigurationManager _cfg;
    private readonly ISawmill _log;
    private readonly StreamingAudioPlayer _player;
    private readonly short[] _chunk = new short[ChunkSamples];
    private readonly float[] _mix = new float[VoiceAudioConstants.FrameSamples];
    private readonly Dictionary<int, float> _gains = new();
    private float _createRetry;

    public VoiceAudioPlayer(IAudioManager audio, IConfigurationManager cfg, ISawmill log)
    {
        _audio = audio;
        _cfg = cfg;
        _log = log;
        _player = new StreamingAudioPlayer(audio, log);
    }

    public void Update(VoiceRoomState? room, float frameTime)
    {
        if (room == null || !room.IsReady())
        {
            Stop();
            return;
        }

        _player.Cleanup();

        if (_createRetry > 0f)
        {
            _createRetry -= frameTime;
            if (_createRetry > 0f)
                return;
        }

        if (!_player.ShouldSchedule())
            return;

        for (var i = 0; i < ChunkFrames; i++)
            MixChunk(room, _chunk, i * VoiceAudioConstants.FrameSamples);

        _player.SetGain(1f);
        if (!_player.Submit(_chunk, VoiceAudioConstants.SampleRate))
            _createRetry = CreateRetryDelay;
    }

    public void Stop()
    {
        _gains.Clear();
        _createRetry = 0f;
        _player.Stop();
    }

    public void Dispose()
    {
        Stop();
    }

    private void MixChunk(VoiceRoomState room, short[] destination, int offset)
    {
        // Keep the mixer loop free of stackalloc/Span locals inside the lock: the content
        // IL verifier used by the client rejects the generated IL for that combination.
        var mix = _mix;
        Array.Clear(mix, 0, VoiceAudioConstants.FrameSamples);

        var master = Math.Clamp(_cfg.GetCVar(VoiceCVars.Volume), VoiceLimits.MinVolume, VoiceLimits.MaxVolume);
        var radioMaster = Math.Clamp(_cfg.GetCVar(VoiceCVars.RadioVolume), VoiceLimits.MinVolume, VoiceLimits.MaxVolume);

        lock (room.Sync)
        {
            if (room.Ready && room.HasSelf && (master > 0f || radioMaster > 0f))
            {
                var self = room.Self;
                foreach (var speaker in room.BySlot.Values)
                {
                    if (speaker.Slot == room.SelfSlot)
                        continue;

                    // Radio frames (top slot bit) are non-positional: full radio volume in the head,
                    // regardless of distance/zone. Proximity frames keep distance attenuation.
                    var isRadio = speaker.Frames.Count > 0 && speaker.Frames.Peek().Radio;
                    var target = isRadio ? radioMaster : ComputeGain(room, speaker, self, master);
                    _gains.TryGetValue(speaker.Slot, out var previous);
                    var next = previous + (target - previous) * GainSmoothing;
                    if (target <= 0.0005f && next < 0.001f)
                        next = 0f;

                    short[]? frame = null;
                    if (speaker.Frames.Count > 0)
                    {
                        if (!speaker.Started && speaker.Frames.Count >= PrebufferFrames)
                            speaker.Started = true;

                        if (speaker.Started)
                            frame = speaker.Frames.Dequeue().Samples;
                    }
                    else
                    {
                        speaker.Started = false;
                    }

                    if (frame != null && (previous > 0f || next > 0f))
                    {
                        var step = (next - previous) / VoiceAudioConstants.FrameSamples;
                        var gain = previous;
                        const float scale = 1f / 32768f;
                        var count = Math.Min(frame.Length, VoiceAudioConstants.FrameSamples);
                        for (var i = 0; i < count; i++)
                        {
                            mix[i] += frame[i] * scale * gain;
                            gain += step;
                        }
                    }

                    if (next > 0f)
                        _gains[speaker.Slot] = next;
                    else
                        _gains.Remove(speaker.Slot);
                }

                PruneGainsLocked(room);
            }
            else
            {
                _gains.Clear();
            }
        }

        for (var i = 0; i < VoiceAudioConstants.FrameSamples; i++)
        {
            var sample = Math.Clamp(mix[i], -1f, 1f);
            destination[offset + i] = (short) MathF.Round(sample * 32767f);
        }
    }

    private void PruneGainsLocked(VoiceRoomState room)
    {
        if (_gains.Count == 0)
            return;

        List<int>? stale = null;
        foreach (var slot in _gains.Keys)
        {
            if (!room.BySlot.ContainsKey(slot))
                (stale ??= new List<int>()).Add(slot);
        }

        if (stale == null)
            return;

        foreach (var slot in stale)
            _gains.Remove(slot);
    }

    private static float ComputeGain(VoiceRoomState room, VoiceSpeakerState speaker, VoiceSelfState self, float master)
    {
        if (!speaker.CanSpeak)
            return 0f;

        var modes = room.Modes;
        if (modes.Length == 0)
            return 0f;

        var modeIdx = Math.Clamp(speaker.Mode, 0, modes.Length - 1);
        var mode = modes[modeIdx];
        var range = speaker.Range ?? mode.Range;
        if (!(range > 0) || !double.IsFinite(range))
            return 0f;

        var dx = speaker.X - self.X;
        var dy = speaker.Y - self.Y;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(dist) || dist >= range)
            return 0f;

        var t = Math.Clamp(dist / range, 0.0, 1.0);
        var attenuation = 0.5 * (1.0 + Math.Cos(Math.PI * t));
        var gain = mode.Gain * attenuation * master;
        if (!double.IsFinite(gain) || gain <= 0)
            return 0f;

        return (float) Math.Min(gain, 4.0);
    }
}
