namespace Content.Server._NF.Voice;

/// <summary>
/// Marks the PDA "Voice radio" program cartridge. All channel state lives in
/// <see cref="VoiceRadioServerSystem"/> (in-memory, per round/server); this component only
/// identifies the program entity so cartridge UI messages can be routed to it.
/// </summary>
[RegisterComponent]
public sealed partial class VoiceRadioCartridgeComponent : Component
{
}
