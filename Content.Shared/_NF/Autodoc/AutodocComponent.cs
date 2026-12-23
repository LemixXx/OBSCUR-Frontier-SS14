using Robust.Shared.GameStates;

namespace Content.Shared._NF.Autodoc;

/// <summary>
/// Automated surgery machine. The patient is buckled to the machine (it also carries an
/// <c>SurgeryTableComponent</c>, so the same <c>SurgerySystem</c> operation generation and
/// effects are reused); organs/limbs for implantation are loaded into the input slot.
/// Which operation runs, progress and timing are server-side bookkeeping in
/// <c>AutodocSystem</c> and are sent to the client through <see cref="AutodocBuiState"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AutodocComponent : Component
{
    /// <summary>
    /// Internal storage container holding organs/limbs waiting to be implanted (and receiving
    /// extracted organs/amputated parts from automated operations). Despite the historical name
    /// this is a multi-item container, not a single slot - see the prototype.
    /// </summary>
    [DataField]
    public string ItemSlotId = "autodoc_input";

    /// <summary>Maximum number of items the internal storage accepts.</summary>
    [DataField]
    public int MaxStorageItems = 6;

    /// <summary>
    /// True while a patient is buckled in and the capsule lid is closed around them
    /// (the patient sprite is hidden inside; see AutodocVisualsSystem on the client).
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool LidClosed;

    /// <summary>
    /// Action granted to the buckled patient while inside the capsule: opens this UI.
    /// Replaces the inherited bed "Sleep" action, which the autodoc suppresses.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? OpenUiAction;

    /// <summary>Machine steps take this much longer than the equivalent manual surgery step.</summary>
    [DataField]
    public float StepDelayMultiplier = 1.5f;

    /// <summary>Minimum seconds a single automated step takes, regardless of the manual delay.</summary>
    [DataField]
    public float MinStepSeconds = 2f;
}
