using System;
using System.Collections.Generic;
using Content.Shared._NF.Voice;

namespace Content.Client._NF.Voice;

/// <summary>
/// Shared format of the proximity voice proxy audio frames (see voice-proxy/README.md).
/// </summary>
internal static class VoiceAudioConstants
{
    public const int SampleRate = 16000;
    public const int FrameSamples = 320; // 20 ms
    public const int MaxQueuedFrames = 10; // ~200 ms per speaker: overflow trims back to the target
    public const int TargetQueuedFrames = 4; // ~80 ms jitter buffer per speaker
}

internal sealed class VoiceModeConfig
{
    public double Gain = 1.0;
    public double Range = 10;
}

internal sealed class VoiceSelfState
{
    public string Id = string.Empty;
    public int Slot;
    public double X;
    public double Y;
    public int Mode = 1;
}

/// <summary>One queued 20 ms PCM frame plus its kind: proximity (positional) or voice radio (non-positional).</summary>
internal sealed class VoiceAudioFrame
{
    public required short[] Samples;
    public bool Radio;
}

internal sealed class VoiceSpeakerState
{
    public string Id = string.Empty;
    public int Slot;
    public string Zone = string.Empty;
    public double X;
    public double Y;
    public int Mode = 1;
    public double? Range;
    public bool Transmitting;
    public bool CanSpeak = true;
    public bool Connected;

    /// <summary>Queued 20 ms PCM frames (320 samples each). Guarded by <see cref="VoiceRoomState.Sync"/>.</summary>
    public readonly Queue<VoiceAudioFrame> Frames = new();

    /// <summary>False while the jitter pre-buffer is filling (or after an underrun).</summary>
    public bool Started;
}

/// <summary>
/// Latest voice room state received from the game server (<see cref="VoiceRoomEvent"/>, relayed by
/// the server from the voice proxy) and the binary PCM frames of nearby speakers.
/// All fields and audio queues are guarded by <see cref="Sync"/>: the network handler writes,
/// the main thread (audio mixer) reads.
/// </summary>
internal sealed class VoiceRoomState
{
    public readonly object Sync = new();

    public bool Ready;
    public bool HasSelf;
    public string? SelfId;
    public int SelfSlot;
    public string Zone = string.Empty;
    public VoiceSelfState Self = new();
    public VoiceModeConfig[] Modes = VoiceListenClient.DefaultModes();
    public Dictionary<int, VoiceSpeakerState> BySlot = new();

    public bool IsReady()
    {
        lock (Sync)
            return Ready;
    }
}

/// <summary>
/// Client-side voice room receiver. The official game engine sandbox blocks WebSocket/HTTP/JSON
/// APIs in content assemblies, so the game server opens the proxy listen socket itself and relays
/// the room state (<see cref="VoiceRoomEvent"/>) and the binary 16 kHz mono Int16 PCM frames of
/// nearby speakers (<see cref="VoiceAudioEvent"/>) over the normal game network. This class only
/// keeps the room state and feeds the audio mixer; it performs no I/O.
/// </summary>
public sealed class VoiceListenClient : IDisposable
{
    internal VoiceRoomState Room { get; } = new();

    /// <summary>Applies a full room snapshot relayed by the server.</summary>
    public void ApplyRoom(VoiceRoomEvent ev)
    {
        if (ev == null)
            return;

        if (!ev.Ready)
        {
            Reset();
            return;
        }

        var modes = DefaultModes();
        ApplyModeValues(modes, ev.ModeGains, static (mode, value) => mode.Gain = value);
        ApplyModeValues(modes, ev.ModeRanges, static (mode, value) => mode.Range = value);

        lock (Room.Sync)
        {
            Room.Ready = false;
            Room.Modes = modes;
            Room.Zone = ev.Zone ?? string.Empty;
            Room.HasSelf = ev.HasSelf;
            Room.SelfId = ev.HasSelf ? ev.SelfId : null;
            Room.SelfSlot = ev.HasSelf ? ev.SelfSlot : 0;
            Room.Self = new VoiceSelfState
            {
                Id = ev.SelfId ?? string.Empty,
                Slot = ev.SelfSlot,
                X = double.IsFinite(ev.SelfX) ? ev.SelfX : 0,
                Y = double.IsFinite(ev.SelfY) ? ev.SelfY : 0,
                Mode = Math.Clamp(ev.SelfMode, 0, modes.Length - 1),
            };

            ApplyPlayersLocked(ev.Players, Room.SelfId);
            Room.Ready = true;
        }
    }

    /// <summary>Applies a batch of length-prefixed raw proxy audio frames relayed by the server.</summary>
    public void ApplyAudio(byte[]? batch)
    {
        if (batch == null || batch.Length < 2)
            return;

        var pos = 0;
        while (pos + 2 <= batch.Length)
        {
            var length = batch[pos] | (batch[pos + 1] << 8);
            pos += 2;
            if (length <= 0 || pos + length > batch.Length)
                break;

            HandleFrame(batch, pos, length);
            pos += length;
        }
    }

    /// <summary>Drops all room state and queued frames (voice closed, disconnect, disabled).</summary>
    public void Reset()
    {
        lock (Room.Sync)
            ClearRoomLocked();
    }

    public void Dispose()
    {
        Reset();
    }

    private static void ApplyModeValues(
        VoiceModeConfig[] modes,
        double[]? values,
        Action<VoiceModeConfig, double> setter)
    {
        if (values == null)
            return;

        var count = Math.Min(modes.Length, values.Length);
        for (var i = 0; i < count; i++)
        {
            var value = values[i];
            if (double.IsFinite(value) && value >= 0)
                setter(modes[i], value);
        }
    }

    private void ApplyPlayersLocked(VoiceSpeakerNetState[]? players, string? selfId)
    {
        var next = new Dictionary<int, VoiceSpeakerState>(players?.Length ?? 0);
        if (players == null)
        {
            Room.BySlot = next;
            return;
        }

        foreach (var p in players)
        {
            if (p == null || string.IsNullOrEmpty(p.Id) || p.Slot <= 0)
                continue;

            if (selfId != null && p.Id == selfId)
            {
                ApplySelfLocked(p.Id, p.Slot, p.Zone, p.X, p.Y, p.Mode);
                continue;
            }

            if (!Room.BySlot.TryGetValue(p.Slot, out var speaker))
                speaker = new VoiceSpeakerState { Slot = p.Slot };

            if (speaker.Id != p.Id)
            {
                // The slot now belongs to a different player: drop stale frames.
                speaker.Frames.Clear();
                speaker.Started = false;
            }

            speaker.Id = p.Id;
            speaker.Slot = p.Slot;
            speaker.Zone = p.Zone ?? string.Empty;
            speaker.X = double.IsFinite(p.X) ? p.X : 0;
            speaker.Y = double.IsFinite(p.Y) ? p.Y : 0;
            speaker.Mode = Math.Clamp(p.Mode, 0, Room.Modes.Length - 1);
            speaker.Range = double.IsFinite(p.Range) && p.Range > 0 ? p.Range : null;
            speaker.Transmitting = p.Transmitting;
            speaker.CanSpeak = p.CanSpeak;
            speaker.Connected = p.Connected;

            if (!p.CanSpeak)
            {
                speaker.Frames.Clear();
                speaker.Started = false;
            }

            next[p.Slot] = speaker;
        }

        Room.BySlot = next;
    }

    private void ApplySelfLocked(string id, int slot, string? zone, double x, double y, int mode)
    {
        Room.HasSelf = true;
        Room.SelfId = id;
        Room.SelfSlot = slot;
        Room.Self.Id = id;
        Room.Self.Slot = slot;
        if (double.IsFinite(x))
            Room.Self.X = x;
        if (double.IsFinite(y))
            Room.Self.Y = y;
        Room.Self.Mode = Math.Clamp(mode, 0, Room.Modes.Length - 1);
        if (!string.IsNullOrEmpty(zone))
            Room.Zone = zone;
    }

    private void HandleFrame(byte[] data, int offset, int length)
    {
        if (length < 6)
            return;

        var pcmBytes = length - 4;
        if ((pcmBytes & 1) != 0)
            return;

        var rawSlot = data[offset] | (data[offset + 1] << 8);
        // Voice-radio frames carry the top bit: raw slot 0x8000|senderSlot. The rest is proximity.
        var radio = (rawSlot & 0x8000) != 0;
        var slot = rawSlot & 0x7FFF;
        if (slot <= 0)
            return;

        var samples = pcmBytes / 2;
        if (samples <= 0)
            return;

        lock (Room.Sync)
        {
            if (!Room.Ready || slot == Room.SelfSlot)
                return;

            if (!Room.BySlot.TryGetValue(slot, out var speaker))
                return;

            if (!speaker.CanSpeak)
                return;

            var frame = new short[VoiceAudioConstants.FrameSamples];
            var count = Math.Min(samples, frame.Length);
            for (var i = 0; i < count; i++)
            {
                var sampleOffset = offset + 4 + i * 2;
                frame[i] = (short) (data[sampleOffset] | (data[sampleOffset + 1] << 8));
            }

            speaker.Frames.Enqueue(new VoiceAudioFrame { Samples = frame, Radio = radio });
            // Overflow (burst, clock drift): drop the oldest frames back to the jitter target instead of
            // letting the latency grow. The gain ramp smooths the resulting jump.
            if (speaker.Frames.Count > VoiceAudioConstants.MaxQueuedFrames)
            {
                while (speaker.Frames.Count > VoiceAudioConstants.TargetQueuedFrames)
                    speaker.Frames.Dequeue();
            }
        }
    }

    private void ClearRoomLocked()
    {
        Room.Ready = false;
        Room.HasSelf = false;
        Room.SelfId = null;
        Room.SelfSlot = 0;
        Room.Zone = string.Empty;
        Room.Self = new VoiceSelfState();
        Room.Modes = DefaultModes();
        Room.BySlot = new Dictionary<int, VoiceSpeakerState>();
    }

    internal static VoiceModeConfig[] DefaultModes() =>
    [
        new() { Gain = 0.6, Range = VoiceLimits.QuietDefault },
        new() { Gain = 1.0, Range = VoiceLimits.NormalDefault },
        new() { Gain = 1.25, Range = VoiceLimits.LoudDefault },
    ];
}
