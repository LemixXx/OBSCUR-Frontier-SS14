using Robust.Shared.GameStates;

namespace Content.Shared._NF.Voice;

/// <summary>
/// Networked voice state of a player character, pushed by the server:
/// current voice mode (0 — quiet, 1 — normal, 2 — loud), whether the character is transmitting
/// right now, whether voice is available and whether the browser voice page is connected.
/// The client uses it to draw the speaking icon above the character and the local voice HUD.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class VoiceStateComponent : Component
{
    [DataField, AutoNetworkedField]
    public int Mode = 1;

    /// <summary>Hearing radius of the current mode in tiles (chosen by the player in Options → Voice).</summary>
    [DataField, AutoNetworkedField]
    public int Range = VoiceLimits.NormalDefault;

    /// <summary>True while the player is transmitting (PTT held and allowed to speak).</summary>
    [DataField, AutoNetworkedField]
    public bool Speaking;

    /// <summary>
    /// Current microphone loudness reported by the voice page while transmitting, 0..1.
    /// Drives the pulsing of the speaking indicator above the character.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float VoiceLevel;

    [DataField, AutoNetworkedField]
    public bool CanSpeak = true;

    [DataField, AutoNetworkedField]
    public bool Connected;

    /// <summary>
    /// Key of the voice-radio channel the character is currently transmitting into, or empty string
    /// for proximity voice (the default). Set only while transmitting over the radio.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string TxChannel = string.Empty;

    /// <summary>Display name of <see cref="TxChannel"/>, empty for proximity voice.</summary>
    [DataField, AutoNetworkedField]
    public string TxChannelName = string.Empty;
}
