using Content.Shared.CartridgeLoader;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Voice;

/// <summary>
/// One voice-radio channel as shown in the PDA "Voice radio" program.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceRadioChannelInfo
{
    /// <summary>Stable channel key (also sent to the voice proxy as its channel id).</summary>
    public string Key = string.Empty;

    /// <summary>User-visible channel name.</summary>
    public string Name = string.Empty;

    /// <summary>Display names of the current members.</summary>
    public List<string> Members = new();

    /// <summary>Display names of members currently transmitting into this channel.</summary>
    public List<string> SpeakingMembers = new();

    public bool IsMemberOf(string? userName) => userName != null && Members.Contains(userName);
}

/// <summary>
/// State pushed to the PDA voice-radio program fragment.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceRadioUiState : BoundUserInterfaceState
{
    public List<VoiceRadioChannelInfo> Channels = new();

    /// <summary>Channel key in slot A (index 0), or empty when the slot is free.</summary>
    public string SlotA = string.Empty;

    /// <summary>Channel key in slot B (index 1), or empty when the slot is free.</summary>
    public string SlotB = string.Empty;

    /// <summary>Display name of the viewer (used to highlight their own membership).</summary>
    public string ViewerName = string.Empty;

    public VoiceRadioUiState(
        List<VoiceRadioChannelInfo> channels,
        string slotA,
        string slotB,
        string viewerName)
    {
        Channels = channels;
        SlotA = slotA;
        SlotB = slotB;
        ViewerName = viewerName;
    }
}

[Serializable, NetSerializable]
public enum VoiceRadioUiAction
{
    Refresh,
    Create,
    Join,
    Leave,
    AssignSlot,
}

/// <summary>
/// PDA program → server (wrapped in <see cref="CartridgeUiMessage"/>): create/join/leave a radio
/// channel or assign it to one of the two slots.
/// </summary>
[Serializable, NetSerializable]
public sealed class VoiceRadioUiMessageEvent : CartridgeMessageEvent
{
    public readonly VoiceRadioUiAction Action;

    /// <summary>Channel key for Join/Leave/AssignSlot.</summary>
    public readonly string ChannelKey;

    /// <summary>Requested name for Create.</summary>
    public readonly string ChannelName;

    /// <summary>Target slot (0 = A, 1 = B) for AssignSlot; ignored otherwise.</summary>
    public readonly int Slot;

    public VoiceRadioUiMessageEvent(VoiceRadioUiAction action, string channelKey, string channelName, int slot)
    {
        Action = action;
        ChannelKey = channelKey ?? string.Empty;
        ChannelName = channelName ?? string.Empty;
        Slot = slot;
    }
}
