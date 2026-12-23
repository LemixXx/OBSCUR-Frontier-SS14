using Content.Shared._NF.Voice;
using Robust.Shared.Configuration;

namespace Content.Shared._NF.CCVar;

/// <summary>
/// Configuration for the OBSCUR proximity voice chat integration (external voice proxy).
/// </summary>
[CVarDefs]
public sealed class VoiceCVars
{
    /// <summary>
    /// Enables the voice chat integration. When false the server never talks to the voice proxy.
    /// </summary>
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("voice.enabled", false, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Base URL of the voice proxy HTTP API, e.g. http://localhost:5213.
    /// </summary>
    public static readonly CVarDef<string> ApiUrl =
        CVarDef.Create("voice.api_url", "http://localhost:5213", CVar.SERVERONLY);

    /// <summary>
    /// Shared secret sent to the voice proxy in the X-Api-Key header. Must match Voice:ApiKey of the proxy.
    /// </summary>
    public static readonly CVarDef<string> ApiKey =
        CVarDef.Create("voice.api_key", "", CVar.SERVERONLY | CVar.CONFIDENTIAL);

    /// <summary>
    /// Deprecated: the voice page is no longer opened automatically (kept for config compatibility;
    /// ignored by the client).
    /// </summary>
    public static readonly CVarDef<bool> AutoOpen =
        CVarDef.Create("voice.auto_open", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How often the server pushes state (position etc.) to the voice proxy, in seconds.
    /// </summary>
    public static readonly CVarDef<float> SyncInterval =
        CVarDef.Create("voice.sync_interval", 0.2f, CVar.SERVERONLY);

    /// <summary>
    /// Server-side: enables TTS synthesis of Russian radio messages and announcements through
    /// the voice proxy (POST /api/v1/tts). Reuses <see cref="ApiUrl"/>/<see cref="ApiKey"/>.
    /// </summary>
    public static readonly CVarDef<bool> TtsEnabled =
        CVarDef.Create("voice.tts_enabled", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Client-side: playback volume of synthesized TTS clips (0..1).
    /// </summary>
    public static readonly CVarDef<float> TtsVolume =
        CVarDef.Create("voice.tts_volume", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    // ---- Client settings (Options â†’ Voice). Sent to the server and pushed to the voice proxy. ----

    /// <summary>
    /// Client-side: playback volume of other players' voice (0..1).
    /// </summary>
    public static readonly CVarDef<float> Volume =
        CVarDef.Create("voice.volume", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Client-side: hearing radius of the quiet mode in tiles (1..3).
    /// </summary>
    public static readonly CVarDef<int> RangeQuiet =
        CVarDef.Create("voice.range_quiet", VoiceLimits.QuietDefault, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Client-side: hearing radius of the normal mode in tiles (4..10).
    /// </summary>
    public static readonly CVarDef<int> RangeNormal =
        CVarDef.Create("voice.range_normal", VoiceLimits.NormalDefault, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Client-side: hearing radius of the loud mode in tiles (10..20).
    /// </summary>
    public static readonly CVarDef<int> RangeLoud =
        CVarDef.Create("voice.range_loud", VoiceLimits.LoudDefault, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Client-side: playback volume of voice-radio (PDA channel) transmissions (0..1).
    /// Radio frames are played non-positionally, in the player's head, independent of distance.
    /// </summary>
    public static readonly CVarDef<float> RadioVolume =
        CVarDef.Create("voice.radio_volume", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
