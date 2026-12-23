using Robust.Shared.Serialization;

namespace Content.Shared._NF.Voice;

/// <summary>
/// Server → owner client: the voice page link for the player's current character.
/// The client opens it in the system browser (the page captures the microphone and plays other players).
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceLinkEvent : EntityEventArgs
{
    public string Url { get; }

    public VoiceLinkEvent(string url)
    {
        Url = url;
    }
}

/// <summary>
/// Server → owner client: the player's voice session was closed (detached from the character, etc.).
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceClosedEvent : EntityEventArgs
{
}

/// <summary>
/// Client → server: the player's voice settings from the Options → Voice tab
/// (playback volume and hearing radius per mode). The server clamps them to <see cref="VoiceLimits"/>
/// and pushes them to the voice proxy.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceSettingsEvent : EntityEventArgs
{
    public float Volume { get; }
    public int RangeQuiet { get; }
    public int RangeNormal { get; }
    public int RangeLoud { get; }

    public VoiceSettingsEvent(float volume, int rangeQuiet, int rangeNormal, int rangeLoud)
    {
        Volume = volume;
        RangeQuiet = rangeQuiet;
        RangeNormal = rangeNormal;
        RangeLoud = rangeLoud;
    }
}

/// <summary>
/// Client → server: the player pressed or released a voice-radio slot key (slot 0 = A / CapsLock,
/// slot 1 = B / CapsLock+A). The server validates that the slot holds a channel, that the character
/// can speak and carries a PDA with the radio program, and only then puts the proxy session into
/// radio transmission (<c>ptt=true, txChannel=&lt;key&gt;</c>). The browser microphone never changes.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceRadioSlotEvent : EntityEventArgs
{
    /// <summary>Radio slot index: 0 or 1.</summary>
    public int Slot { get; }

    /// <summary>True while the slot key is held.</summary>
    public bool Active { get; }

    public VoiceRadioSlotEvent(int slot, bool active)
    {
        Slot = slot;
        Active = active;
    }
}
