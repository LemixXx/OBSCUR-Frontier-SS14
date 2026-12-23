using System;
using System.Collections.Generic;
using Robust.Client.Audio;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Log;

namespace Content.Client._NF.Voice;

/// <summary>
/// Streams consecutive 16-bit mono PCM chunks using only the public Robust client audio API
/// (<see cref="IAudioManager.LoadAudioRaw"/> + <see cref="IAudioManager.CreateAudioSource"/>).
/// The next chunk is scheduled slightly before the current OpenAL source ends and is prefixed
/// with just enough silence to line up with the end of the previous source, so live voice and
/// TTS stay continuous without depending on engine-side buffered source internals.
/// Must only be driven from the main thread.
/// </summary>
internal sealed class StreamingAudioPlayer : IDisposable
{
    /// <summary>How early the next chunk is submitted so frame timing jitter doesn't leave a gap.</summary>
    private const float ScheduleLead = 0.04f;

    /// <summary>Hard cap for the alignment silence (guards against bogus PlaybackPosition values).</summary>
    private const float MaxPadSeconds = 0.5f;

    private readonly IAudioManager _audio;
    private readonly ISawmill _log;
    private readonly List<Entry> _entries = new();
    private Entry? _current;
    private bool _createWarned;

    public StreamingAudioPlayer(IAudioManager audio, ISawmill log)
    {
        _audio = audio;
        _log = log;
    }

    private sealed class Entry
    {
        public IAudioSource Source = default!;
        public AudioStream Stream = default!;
    }

    public float Gain { get; private set; } = 1f;

    /// <summary>True while a submitted source still exists (playing or still in its queue).</summary>
    public bool HasSource => _current != null;

    public void SetGain(float gain)
    {
        Gain = gain;
        foreach (var entry in _entries)
        {
            try
            {
                entry.Source.Gain = gain;
            }
            catch (Exception)
            {
                // Disposed concurrently or engine error; cleanup handles it.
            }
        }
    }

    /// <summary>
    /// Returns true when a new chunk should be submitted: no active source, the current one
    /// finished/underrun, or it is within <see cref="ScheduleLead"/> of its end.
    /// </summary>
    public bool ShouldSchedule()
    {
        var current = _current;
        if (current == null)
            return true;

        try
        {
            if (!current.Source.Playing)
                return true;

            var remaining = (float) current.Stream.Length.TotalSeconds - current.Source.PlaybackPosition;
            return remaining <= ScheduleLead;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Submits the next PCM chunk. When a source is currently playing, the chunk is prefixed
    /// with silence equal to that source's remaining playback time so the two line up seamlessly.
    /// </summary>
    public bool Submit(ReadOnlySpan<short> samples, int sampleRate)
    {
        if (samples.Length == 0)
            return true;

        var pad = ComputePadSamples(sampleRate);
        var buffer = new short[pad + samples.Length];
        samples.CopyTo(buffer.AsSpan(pad));

        AudioStream stream;
        try
        {
            stream = _audio.LoadAudioRaw(buffer, 1, sampleRate, "voice-stream");
        }
        catch (Exception e)
        {
            WarnOnce("could not create a raw audio stream", e);
            return false;
        }

        IAudioSource? source;
        try
        {
            source = _audio.CreateAudioSource(stream);
        }
        catch (Exception e)
        {
            stream.Dispose();
            WarnOnce("could not create an audio source", e);
            return false;
        }

        if (source == null)
        {
            stream.Dispose();
            WarnOnce("could not create an audio source (null)", null);
            return false;
        }

        try
        {
            source.Global = true;
            source.Gain = Gain;
            source.StartPlaying();
        }
        catch (Exception e)
        {
            try
            {
                source.Dispose();
            }
            catch (Exception)
            {
                // Ignore.
            }

            stream.Dispose();
            WarnOnce("could not start an audio source", e);
            return false;
        }

        _createWarned = false;
        _entries.Add(new Entry { Source = source, Stream = stream });
        _current = _entries[^1];
        Cleanup();
        return true;
    }

    /// <summary>Disposes sources that have finished playing (including the current one).</summary>
    public void Cleanup()
    {
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            bool playing;
            try
            {
                playing = entry.Source.Playing;
            }
            catch (Exception)
            {
                playing = false;
            }

            if (playing)
                continue;

            if (ReferenceEquals(entry, _current))
                _current = null;

            _entries.RemoveAt(i);
            DisposeEntry(entry);
        }
    }

    public void Stop()
    {
        var entries = new List<Entry>(_entries);
        _entries.Clear();
        _current = null;
        foreach (var entry in entries)
            DisposeEntry(entry);
    }

    public void Dispose()
    {
        Stop();
    }

    private int ComputePadSamples(int sampleRate)
    {
        var current = _current;
        if (current == null)
            return 0;

        try
        {
            if (!current.Source.Playing)
                return 0;

            var remaining = (float) current.Stream.Length.TotalSeconds - current.Source.PlaybackPosition;
            if (remaining <= 0f || sampleRate <= 0)
                return 0;

            if (remaining > MaxPadSeconds)
                remaining = MaxPadSeconds;

            return (int) MathF.Round(remaining * sampleRate);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private void WarnOnce(string message, Exception? exception)
    {
        if (_createWarned)
            return;

        _createWarned = true;
        if (exception == null)
            _log.Warning($"Voice audio: {message}; will retry");
        else
            _log.Warning($"Voice audio: {message} ({exception.Message}); will retry");
    }

    private void DisposeEntry(Entry entry)
    {
        try
        {
            entry.Source.Dispose();
        }
        catch (Exception)
        {
            // Ignore.
        }

        try
        {
            entry.Stream.Dispose();
        }
        catch (Exception)
        {
            // Ignore.
        }
    }
}
