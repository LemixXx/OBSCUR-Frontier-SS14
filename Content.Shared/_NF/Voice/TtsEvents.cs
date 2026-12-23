using Robust.Shared.Serialization;

namespace Content.Shared._NF.Voice;

/// <summary>
/// Server → client: one synthesized TTS clip (raw 16-bit mono PCM, little-endian).
/// The server synthesizes Russian speech through the voice proxy (POST /api/v1/tts,
/// format "pcm", 16 kHz) once per message and sends the audio to everyone who hears
/// the radio message / announcement. The client plays clips one after another.
/// </summary>
[Serializable, NetSerializable]
public sealed class TtsAudioEvent : EntityEventArgs
{
    /// <summary>Raw PCM samples (16-bit signed, mono, little-endian), length is even.</summary>
    public byte[] Pcm { get; }

    /// <summary>Sample rate of <see cref="Pcm"/> in Hz (16 000 from the proxy).</summary>
    public int SampleRate { get; }

    /// <summary>True for station/global announcements, false for radio headset messages.</summary>
    public bool Announcement { get; }

    public TtsAudioEvent(byte[] pcm, int sampleRate, bool announcement)
    {
        Pcm = pcm;
        SampleRate = sampleRate;
        Announcement = announcement;
    }
}
