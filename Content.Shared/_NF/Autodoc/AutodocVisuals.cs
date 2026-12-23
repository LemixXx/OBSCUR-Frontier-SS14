using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Autodoc;

/// <summary>Appearance data driving the autodoc capsule lid visuals.</summary>
[Serializable, NetSerializable]
public enum AutodocVisuals : byte
{
    /// <summary>True while the capsule lid is closed around the buckled patient.</summary>
    LidClosed,
}

/// <summary>
/// Instant action granted to the patient buckled into the autodoc (instead of the inherited
/// bed "Sleep" action): opens the autodoc UI from inside the closed capsule.
/// </summary>
public sealed partial class AutodocOpenActionEvent : InstantActionEvent;
