using System.Linq;
using Content.Shared._NF.Surgery;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Robust.Shared.Containers;

namespace Content.Server._NF.Surgery;

/// <summary>
/// Ensures a freshly spawned cyber arm/leg already contains its paired cyber hand/foot
/// (mirrors Starlight's WithAttachedBodyParts behaviour for basic cyberlimbs).
///
/// The child part is spawned exactly once, when the cyberlimb entity comes into existence
/// (crafted, admin-spawned, round-start, ...). If the hand/foot is later amputated separately,
/// it drops as its own item and re-attaching the arm/leg does NOT recreate it for free -
/// the surgeon must attach the hand/foot itself as well.
/// </summary>
public sealed partial class CyberlimbSystem : EntitySystem
{
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CyberlimbComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<CyberlimbComponent> ent, ref MapInitEvent args)
    {
        EnsureChildPart((ent.Owner, ent.Comp));
    }

    /// <summary>
    /// Spawns and attaches the paired child part (cyber hand for an arm, cyber foot for a leg)
    /// if the part does not already contain one. Never duplicates an existing child.
    /// </summary>
    public void EnsureChildPart(Entity<CyberlimbComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false) || ent.Comp.ChildPrototype == null)
            return;

        if (!TryComp<BodyPartComponent>(ent.Owner, out var part))
            return;

        string? childSlotId = null;
        foreach (var (slotId, slot) in part.Children)
        {
            if (slot.Type != ent.Comp.ChildType)
                continue;

            childSlotId = slotId;
            var existingContainerId = SharedBodySystem.GetPartSlotContainerId(slotId);
            if (_containers.TryGetContainer(ent.Owner, existingContainerId, out var container)
                && container.ContainedEntities.Any(x => HasComp<BodyPartComponent>(x)))
            {
                return; // child already attached inside this part
            }
        }

        childSlotId ??= GetDefaultChildSlotId(ent.Comp.ChildType, part.Symmetry);

        var childUid = Spawn(ent.Comp.ChildPrototype.Value, Transform(ent.Owner).Coordinates);
        if (!_body.TryCreatePartSlotAndAttach(ent.Owner, childSlotId, childUid, ent.Comp.ChildType, part)
            && !_body.AttachPart(ent.Owner, childSlotId, childUid, part))
        {
            QueueDel(childUid);
        }
    }

    private static string GetDefaultChildSlotId(BodyPartType childType, BodyPartSymmetry symmetry)
    {
        var childName = childType switch
        {
            BodyPartType.Hand => "hand",
            BodyPartType.Foot => "foot",
            _ => childType.ToString().ToLowerInvariant()
        };

        return symmetry switch
        {
            BodyPartSymmetry.Left => $"left {childName}",
            BodyPartSymmetry.Right => $"right {childName}",
            _ => childName
        };
    }
}
