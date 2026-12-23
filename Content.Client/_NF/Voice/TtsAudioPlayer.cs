using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Robust.Client.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Log;

namespace Content.Client._NF.Voice;

/// <summary>
/// Plays server-synthesized TTS clips (<see cref="TtsAudioEvent"/>) through the public Robust
/// streaming helper (<see cref="StreamingAudioPlayer"/>) as 16 kHz mono 16-bit, global,
/// non-positional audio. Clips play one after another from a small queue; the newest
/// announcement is never dropped in favour of queued radio clips. Must only be driven from the
/// main thread.
/// </summary>
internal sealed class TtsAudioPlayer : IDisposable
{
    private const int ChunkFrames = 3; // 60 ms per submitted chunk
    private const int ChunkSamples = VoiceAudioConstants.FrameSamples * ChunkFrames;
    private const int MaxQueuedClips = 6;
    private const float CreateRetryDelay = 2f;

    private readonly IAudioManager _audio;
    private readonly IConfigurationManager _cfg;
    private readonly ISawmill _log;
    private readonly StreamingAudioPlayer _player;
    private readonly Queue<short[]> _clips = new();
    private readonly short[] _chunk = new short[ChunkSamples];
    private short[]? _current;
    private int _currentOffset;
    private float _createRetry;

    public TtsAudioPlayer(IAudioManager audio, IConfigurationManager cfg, ISawmill log)
    {
        _audio = audio;
        _cfg = cfg;
        _log = log;
        _player = new StreamingAudioPlayer(audio, log);
    }

    /// <summary>Number of clips waiting (including the one currently being voiced).</summary>
    public int QueuedClips => _clips.Count + (_current != null ? 1 : 0);

    public void Enqueue(TtsAudioEvent ev)
    {
        if (ev.Pcm.Length < 2)
            return;

        var samples = Convert(ev.Pcm, ev.SampleRate);
        if (samples.Length == 0)
            return;

        if (_clips.Count >= MaxQueuedClips)
        {
            // Drop the oldest waiting clip; announcements are rare and worth keeping.
            _clips.Dequeue();
            _log.Debug("TTS playback queue full, dropped the oldest waiting clip");
        }

        _clips.Enqueue(samples);
    }

    public void Update(float frameTime)
    {
        _player.Cleanup();

        if (_clips.Count == 0 && _current == null)
            return;

        if (_createRetry > 0f)
        {
            _createRetry -= frameTime;
            if (_createRetry > 0f)
                return;
        }

        if (!_player.ShouldSchedule())
            return;

        FillChunk(_chunk);
        var volume = Math.Clamp(_cfg.GetCVar(VoiceCVars.TtsVolume), VoiceLimits.MinVolume, VoiceLimits.MaxVolume);
        _player.SetGain(volume);
        if (!_player.Submit(_chunk, VoiceAudioConstants.SampleRate))
            _createRetry = CreateRetryDelay;
    }

    public void Stop()
    {
        _clips.Clear();
        _current = null;
        _currentOffset = 0;
        _createRetry = 0f;
        _player.Stop();
    }

    public void Dispose()
    {
        Stop();
    }

    private void FillChunk(short[] destination)
    {
        destination.AsSpan().Clear();

        while (true)
        {
            if (_current == null)
            {
                if (_clips.Count == 0)
                    return;

                _current = _clips.Dequeue();
                _currentOffset = 0;
            }

            var remaining = _current.Length - _currentOffset;
            if (remaining <= 0)
            {
                _current = null;
                continue;
            }

            var count = Math.Min(remaining, destination.Length);
            Array.Copy(_current, _currentOffset, destination, 0, count);
            _currentOffset += count;
            if (_currentOffset >= _current.Length)
                _current = null;
            return;
        }
    }

    /// <summary>Converts little-endian PCM bytes to samples, resampling linearly to 16 kHz when needed.</summary>
    private static short[] Convert(byte[] pcm, int sampleRate)
    {
        var count = pcm.Length / 2;
        if (count == 0)
            return Array.Empty<short>();

        var samples = new short[count];
        for (var i = 0; i < count; i++)
            samples[i] = (short) (pcm[i * 2] | (pcm[i * 2 + 1] << 8));

        if (sampleRate == VoiceAudioConstants.SampleRate || sampleRate <= 0)
            return samples;

        var ratio = (double) sampleRate / VoiceAudioConstants.SampleRate;
        var outCount = (int) (count / ratio);
        if (outCount <= 0)
            return Array.Empty<short>();

        var result = new short[outCount];
        for (var i = 0; i < outCount; i++)
        {
            var pos = i * ratio;
            var index = (int) pos;
            var frac = (float) (pos - index);
            var a = samples[index];
            var b = index + 1 < count ? samples[index + 1] : a;
            result[i] = (short) (a + (b - a) * frac);
        }

        return result;
    }
}
