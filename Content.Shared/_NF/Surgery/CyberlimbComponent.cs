using Content.Shared.Body.Part;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._NF.Surgery;

/// <summary>
/// Marks a body part entity as a cyberlimb (prosthetic).
/// The surgery system uses this to apply the cyber visual layer when the part is attached
/// and to spawn/attach the paired child part (hand for an arm, foot for a leg) when needed.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CyberlimbComponent : Component
{
    /// <summary>
    /// Humanoid base sprite layer to show on the patient while this part is attached.
    /// </summary>
    [DataField]
    public ProtoId<HumanoidSpeciesSpriteLayer>? VisualLayer;

    /// <summary>
    /// Paired child part prototype (e.g. the cyber hand for a cyber arm).
    /// Null for hands/feet themselves.
    /// </summary>
    [DataField]
    public EntProtoId? ChildPrototype;

    /// <summary>
    /// Body part type of the paired child part (Hand for arms, Foot for legs).
    /// </summary>
    [DataField]
    public BodyPartType ChildType = BodyPartType.Other;
}
