using System;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Voice;

/// <summary>
/// One speaker as seen by the voice proxy, relayed by the game server to the owning client
/// (the client can no longer talk to the proxy itself because the official engine sandbox
/// blocks WebSocket/HTTP APIs in content assemblies).
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceSpeakerNetState
{
    public string Id = string.Empty;
    public int Slot;
    public string Zone = string.Empty;
    public double X;
    public double Y;
    public int Mode = 1;
    public double Range;
    public bool Transmitting;
    public bool CanSpeak = true;
    public bool Connected;
}

/// <summary>
/// Server → owner client: full voice room snapshot (the player's own voice state, the proxy mode
/// gains and all sessions in the same zone). Sent when it changes.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceRoomEvent : EntityEventArgs
{
    public bool Ready;
    public bool HasSelf;
    public string SelfId = string.Empty;
    public int SelfSlot;
    public string Zone = string.Empty;
    public double SelfX;
    public double SelfY;
    public int SelfMode = 1;

    /// <summary>Base loudness per mode (quiet, normal, loud) from the proxy config.</summary>
    public double[] ModeGains = Array.Empty<double>();

    /// <summary>Default hearing radius per mode in tiles (fallback when a speaker has no range).</summary>
    public double[] ModeRanges = Array.Empty<double>();

    public VoiceSpeakerNetState[] Players = Array.Empty<VoiceSpeakerNetState>();
}

/// <summary>
/// Server → owner client: one or more raw proxy audio frames, each prefixed with a little-endian
/// u16 length. The frame body is the unchanged proxy binary message
/// ([slot: u16 LE][seq: u16 LE][PCM: 16 kHz mono Int16 LE]).
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceAudioEvent : EntityEventArgs
{
    public byte[] Batch = Array.Empty<byte>();
}
