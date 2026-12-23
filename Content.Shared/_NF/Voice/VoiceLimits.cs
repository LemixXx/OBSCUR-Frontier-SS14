namespace Content.Shared._NF.Voice;

/// <summary>
/// Bounds and defaults shared by the voice settings UI, the client settings event and the server.
/// The voice proxy validates the same bounds (VoiceConfig.Modes MinRange/MaxRange).
/// </summary>
public static class VoiceLimits
{
    public const int ModeCount = 3;

    public const int QuietMin = 1;
    public const int QuietMax = 3;
    public const int QuietDefault = 3;

    public const int NormalMin = 4;
    public const int NormalMax = 10;
    public const int NormalDefault = 10;

    public const int LoudMin = 10;
    public const int LoudMax = 20;
    public const int LoudDefault = 16;

    public const float MinVolume = 0f;
    public const float MaxVolume = 1f;

    // ---- Voice radio (PDA channels) ----
    /// <summary>Maximum number of radio channels a player can be a member of at the same time (slots A and B).</summary>
    public const int MaxRadioChannels = 2;

    /// <summary>Maximum length of a radio channel key sent to the voice proxy.</summary>
    public const int MaxChannelKeyLength = 64;

    /// <summary>Maximum length of a user-visible radio channel name.</summary>
    public const int MaxChannelNameLength = 32;

    /// <summary>Maximum number of radio channels that may exist at once (in-memory registry).</summary>
    public const int MaxRadioChannelCount = 128;

    public static int ClampRange(int mode, int value) => mode switch
    {
        0 => Math.Clamp(value, QuietMin, QuietMax),
        1 => Math.Clamp(value, NormalMin, NormalMax),
        _ => Math.Clamp(value, LoudMin, LoudMax),
    };

    public static int DefaultRange(int mode) => mode switch
    {
        0 => QuietDefault,
        1 => NormalDefault,
        _ => LoudDefault,
    };
}
