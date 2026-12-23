using System.Linq;
using Content.Shared._Goobstation.Sandevistan;
using Content.Shared._LuaM.Cyberware;
using Content.Shared._LuaM.MantisBlades;
using Content.Shared._Mono.BlackFlash;
using Content.Shared.Ninja.Components;
using Content.Shared._NF.Surgery;
using Content.Shared._NF.Autodoc;
using Content.Server.Body.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Prototypes;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._NF.Surgery;

/// <summary>
/// Server-side surgery system: operating table UI, dynamic operations generated from the patient's
/// body parts/organs, tool-gated DoAfter steps and their effects (extract/insert organ, amputation).
/// </summary>
public sealed partial class SurgerySystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedHumanoidAppearanceSystem _humanoidAppearance = default!;

    private enum SurgeryOperationKind : byte
    {
        ExtractOrgan,
        InsertOrgan,
        Amputate,
        AttachPart
    }

    private sealed class StepDef
    {
        public required string NameKey;
        public required SurgeryToolKind Tool;
        public SurgeryToolKind? AltTool;
        public required float Delay;

        /// <summary>True when completing this step performs the operation's main effect.</summary>
        public bool IsMainEffect;
    }

    private sealed class OperationDef
    {
        public required string Id;
        public required string Name;
        public required SurgeryOperationKind Kind;
        public required EntityUid PartUid;
        public string? SlotId;
        public string? OrganProtoId;
        public BodyPartType? ExpectedPartType;
        public BodyPartSymmetry? ExpectedSymmetry;
        public required List<StepDef> Steps;
    }

    private readonly Dictionary<(EntityUid Patient, string OperationId), int> _progress = new();

    /// <summary>
    /// Operations whose main effect (extract/insert/amputate) already succeeded and which are only
    /// waiting for their final cauterize step. Entries here may ONLY ever perform that last
    /// Cautery step - never another extract/insert/amputate effect.
    /// </summary>
    private readonly Dictionary<(EntityUid Patient, string OperationId), OperationDef> _pendingCautery = new();
    private readonly Dictionary<EntityUid, string> _uiSignatures = new();
    private float _updateTimer;

    private const float UiRefreshInterval = 0.5f;

    // Step templates (shared instances are fine: they are never mutated).
    private static readonly StepDef IncisionStep = new() { NameKey = "surgery-step-incision", Tool = SurgeryToolKind.Scalpel, Delay = 2f };
    private static readonly StepDef RetractStep = new() { NameKey = "surgery-step-retract", Tool = SurgeryToolKind.Retractor, Delay = 1.5f };
    private static readonly StepDef ExtractStep = new() { NameKey = "surgery-step-extract-organ", Tool = SurgeryToolKind.Hemostat, Delay = 3f, IsMainEffect = true };
    private static readonly StepDef InsertStep = new() { NameKey = "surgery-step-insert-organ", Tool = SurgeryToolKind.Hemostat, Delay = 3f, IsMainEffect = true };
    private static readonly StepDef SawStep = new() { NameKey = "surgery-step-saw", Tool = SurgeryToolKind.Saw, AltTool = SurgeryToolKind.Drill, Delay = 3f, IsMainEffect = true };
    private static readonly StepDef AttachStep = new() { NameKey = "surgery-step-attach-limb", Tool = SurgeryToolKind.Hemostat, Delay = 3f, IsMainEffect = true };
    private static readonly StepDef CauterizeStep = new() { NameKey = "surgery-step-cauterize", Tool = SurgeryToolKind.Cautery, Delay = 1f };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SurgeryToolComponent, AfterInteractEvent>(OnToolInteract);
        SubscribeLocalEvent<SurgeryTableComponent, GetVerbsEvent<InteractionVerb>>(OnTableVerb);
        SubscribeLocalEvent<SurgeryTableComponent, SurgeryDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);

        Subs.BuiEvents<SurgeryTableComponent>(SurgeryUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<BoundUIClosedEvent>(OnUiClosed);
            subs.Event<SurgeryStepMessage>(OnStepMessage);
        });
    }

    public override void Update(float frameTime)
    {
        _updateTimer += frameTime;
        if (_updateTimer < UiRefreshInterval)
            return;
        _updateTimer = 0f;

        var query = EntityQueryEnumerator<SurgeryTableComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!_ui.GetActors(uid, SurgeryUiKey.Key).Any())
                continue;

            RefreshUi(uid);
        }

        // Drop pending-cautery entries whose patient was unbuckled or deleted in the meantime.
        PrunePendingCautery();

        // Drop cached UI signatures for tables that no longer exist.
        if (_uiSignatures.Count > 0)
        {
            List<EntityUid>? staleTables = null;
            foreach (var tableUid in _uiSignatures.Keys)
            {
                if (Deleted(tableUid))
                    (staleTables ??= new List<EntityUid>()).Add(tableUid);
            }

            if (staleTables != null)
            {
                foreach (var tableUid in staleTables)
                    _uiSignatures.Remove(tableUid);
            }
        }
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _progress.Clear();
        _pendingCautery.Clear();
        _uiSignatures.Clear();
    }

    #region Opening the UI

    private void OnToolInteract(Entity<SurgeryToolComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target == null)
            return;

        var target = args.Target.Value;
        EntityUid? tableUid = null;
        EntityUid? patientUid = null;

        if (HasComp<SurgeryTableComponent>(target))
        {
            tableUid = target;
            patientUid = GetPatient(target);
        }
        else if (HasComp<BodyComponent>(target))
        {
            patientUid = target;
            if (TryComp<BuckleComponent>(target, out var buckle)
                && buckle.BuckledTo is { } strap
                && HasComp<SurgeryTableComponent>(strap))
            {
                tableUid = strap;
            }
            else
            {
                _popup.PopupEntity(Loc.GetString("surgery-popup-not-buckled"), args.User, args.User, PopupType.Medium);
                args.Handled = true;
                return;
            }
        }
        else
        {
            return;
        }

        // Autodoc machines also carry a SurgeryTable, but their working UI is the autodoc one:
        // surgical tools used on them open the autodoc window instead of the (empty) surgery UI,
        // and self-operation through the autodoc is allowed (see AutodocSystem).
        if (tableUid is { } autodocTable && HasComp<AutodocComponent>(autodocTable))
        {
            _ui.OpenUi(autodocTable, AutodocUiKey.Key, args.User);
            args.Handled = true;
            return;
        }

        if (patientUid is { } patient && patient == args.User)
        {
            _popup.PopupEntity(Loc.GetString("surgery-popup-self"), args.User, args.User, PopupType.Medium);
            args.Handled = true;
            return;
        }

        if (tableUid is not { } table)
        {
            _popup.PopupEntity(Loc.GetString("surgery-popup-table-required"), args.User, args.User, PopupType.Medium);
            args.Handled = true;
            return;
        }

        _ui.OpenUi(table, SurgeryUiKey.Key, args.User);
        args.Handled = true;
        // No manual refresh here: OpenUi raises BoundUIOpenedEvent, which refreshes the UI.
    }

    private void OnTableVerb(Entity<SurgeryTableComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        // The autodoc has its own interaction verb/UI; the plain "Surgery" verb on it led to an
        // empty window, so it is suppressed there.
        if (HasComp<AutodocComponent>(ent.Owner))
            return;

        var user = args.User;
        var tableUid = ent.Owner;
        var patient = GetPatient(ent.Owner);
        if (patient is { } p && p == user)
        {
            var verb = new InteractionVerb
            {
                Text = Loc.GetString("surgery-verb-open"),
                Act = () => _popup.PopupEntity(Loc.GetString("surgery-popup-self"), user, user, PopupType.Medium)
            };
            args.Verbs.Add(verb);
            return;
        }

        var verb2 = new InteractionVerb
        {
            Text = Loc.GetString("surgery-verb-open"),
            Act = () =>
            {
                // OpenUi raises BoundUIOpenedEvent, which refreshes the UI.
                _ui.OpenUi(tableUid, SurgeryUiKey.Key, user);
            }
        };
        args.Verbs.Add(verb2);
    }

    private void OnUiOpened(Entity<SurgeryTableComponent> ent, ref BoundUIOpenedEvent args)
    {
        RefreshUi(ent.Owner, force: true);
    }

    private void OnUiClosed(Entity<SurgeryTableComponent> ent, ref BoundUIClosedEvent args)
    {
        // Forget the last sent state so the dictionary does not grow for the whole round
        // and a reopened UI always gets a fresh state push.
        _uiSignatures.Remove(ent.Owner);
    }

    #endregion

    #region Patient lookup

    /// <summary>
    /// Returns the first entity buckled to this table that has a body, or null.
    /// </summary>
    private EntityUid? GetPatient(EntityUid tableUid)
    {
        if (!TryComp<StrapComponent>(tableUid, out var strap))
            return null;

        foreach (var candidate in strap.BuckledEntities.ToArray())
        {
            if (Deleted(candidate) || !HasComp<BodyComponent>(candidate))
                continue;

            if (TryComp<BuckleComponent>(candidate, out var buckle) && buckle.BuckledTo == tableUid)
                return candidate;

            // Strap lists it but buckle disagrees (stale state) - trust the buckle component.
        }

        return null;
    }

    private bool IsBuckledTo(EntityUid patient, EntityUid tableUid)
    {
        return TryComp<BuckleComponent>(patient, out var buckle) && buckle.BuckledTo == tableUid;
    }

    #endregion

    #region Operation generation

    private List<OperationDef> BuildOperationDefs(EntityUid patient, BodyComponent body)
    {
        var defs = new List<OperationDef>();
        var parts = _body.GetBodyChildren(patient, body).ToArray();
        var protoSlotByPart = MapPrototypeSlots(patient, body);

        BodyPrototype? bodyProto = null;
        if (body.Prototype is { } protoId
            && _prototypeManager.TryIndex<BodyPrototype>(protoId.ToString(), out var indexed))
        {
            bodyProto = indexed;
        }

        foreach (var (partUid, part) in parts)
        {
            // Extract: every occupied organ slot on this part.
            foreach (var slotId in part.Organs.Keys)
            {
                var containerId = SharedBodySystem.GetOrganContainerId(slotId);
                if (!_containers.TryGetContainer(partUid, containerId, out var container))
                    continue;

                foreach (var contained in container.ContainedEntities)
                {
                    if (!HasComp<OrganComponent>(contained))
                        continue;

                    var organName = GetDisplayName(contained);
                    defs.Add(new OperationDef
                    {
                        Id = $"extract:{partUid}:{slotId}",
                        Name = Loc.GetString("surgery-op-extract-organ", ("organ", organName)),
                        Kind = SurgeryOperationKind.ExtractOrgan,
                        PartUid = partUid,
                        SlotId = slotId,
                        OrganProtoId = GetEntityPrototypeId(contained),
                        Steps = new List<StepDef> { IncisionStep, RetractStep, ExtractStep, CauterizeStep }
                    });
                    break; // one organ per slot
                }
            }

            // Insert: every organ slot expected by the body prototype that is currently empty.
            Dictionary<string, string> expectedOrgans = new();
            if (bodyProto != null
                && protoSlotByPart.TryGetValue(partUid, out var protoSlotId)
                && bodyProto.Slots.TryGetValue(protoSlotId, out var protoSlot))
            {
                expectedOrgans = protoSlot.Organs;
            }

            foreach (var (slotId, expectedProto) in expectedOrgans)
            {
                var containerId = SharedBodySystem.GetOrganContainerId(slotId);
                var occupied = _containers.TryGetContainer(partUid, containerId, out var container)
                               && container.ContainedEntities.Any(x => HasComp<OrganComponent>(x));
                if (occupied)
                    continue;

                var organName = GetPrototypeDisplayName(expectedProto);
                defs.Add(new OperationDef
                {
                    Id = $"insert:{partUid}:{slotId}",
                    Name = Loc.GetString("surgery-op-insert-organ", ("organ", organName)),
                    Kind = SurgeryOperationKind.InsertOrgan,
                    PartUid = partUid,
                    SlotId = slotId,
                    OrganProtoId = expectedProto,
                    Steps = new List<StepDef> { IncisionStep, RetractStep, InsertStep, CauterizeStep }
                });
            }

            // Insert into cyberware slots that exist on the part but are not part of the
            // body prototype (subdermal/cns on the torso, armimplant on arms, chip on the head -
            // created at body MapInit). No expected prototype: compatibility is by marker component.
            foreach (var slotId in part.Organs.Keys)
            {
                if (expectedOrgans.ContainsKey(slotId))
                    continue;

                // Only the known cyberware slots have compatibility rules; anything else
                // outside the body prototype would produce an impossible operation.
                if (slotId is not ("subdermal" or "cns" or "armimplant" or "chip"))
                    continue;

                var containerId = SharedBodySystem.GetOrganContainerId(slotId);
                var occupied = _containers.TryGetContainer(partUid, containerId, out var container)
                               && container.ContainedEntities.Any(x => HasComp<OrganComponent>(x));
                if (occupied)
                    continue;

                var organName = GetSlotDisplayName(slotId);
                defs.Add(new OperationDef
                {
                    Id = $"insert:{partUid}:{slotId}",
                    Name = Loc.GetString("surgery-op-insert-organ", ("organ", organName)),
                    Kind = SurgeryOperationKind.InsertOrgan,
                    PartUid = partUid,
                    SlotId = slotId,
                    OrganProtoId = null,
                    Steps = new List<StepDef> { IncisionStep, RetractStep, InsertStep, CauterizeStep }
                });
            }

            // Amputate: limbs/tails attached to a parent part (never the root, never head/torso).
            if (part.PartType is BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot or BodyPartType.Tail
                && _body.GetParentPartAndSlotOrNull(partUid) != null)
            {
                var partName = GetDisplayName(partUid);
                defs.Add(new OperationDef
                {
                    Id = $"amputate:{partUid}",
                    Name = Loc.GetString("surgery-op-amputate", ("part", partName)),
                    Kind = SurgeryOperationKind.Amputate,
                    PartUid = partUid,
                    Steps = new List<StepDef> { IncisionStep, SawStep, CauterizeStep }
                });
            }

            // Attach: empty limb slots on this part (slot record stays after amputation,
            // only its container is empty). Slot names vary per species - never hardcode them.
            foreach (var (slotId, slot) in part.Children)
            {
                if (slot.Type is not (BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot))
                    continue;

                var containerId = SharedBodySystem.GetPartSlotContainerId(slotId);
                var occupied = _containers.TryGetContainer(partUid, containerId, out var container)
                               && container.ContainedEntities.Any(x => HasComp<BodyPartComponent>(x));
                if (occupied)
                    continue;

                var partName = GetLimbSlotDisplayName(slot.Type, slotId);
                defs.Add(new OperationDef
                {
                    Id = $"attach:{partUid}:{slotId}",
                    Name = Loc.GetString("surgery-op-attach-limb", ("part", partName)),
                    Kind = SurgeryOperationKind.AttachPart,
                    PartUid = partUid,
                    SlotId = slotId,
                    ExpectedPartType = slot.Type,
                    ExpectedSymmetry = GetSlotSide(slotId),
                    Steps = new List<StepDef> { IncisionStep, AttachStep, CauterizeStep }
                });
            }
        }

        return defs;
    }

    /// <summary>
    /// Maps each body part entity to the slot id of the body prototype it was spawned from,
    /// by walking the same graph used at MapInit. Species-agnostic.
    /// </summary>
    private Dictionary<EntityUid, string> MapPrototypeSlots(EntityUid patient, BodyComponent body)
    {
        var map = new Dictionary<EntityUid, string>();
        var root = _body.GetRootPartOrNull(patient, body);
        if (root == null || body.Prototype == null)
            return map;

        var visited = new HashSet<EntityUid> { root.Value.Entity };
        map[root.Value.Entity] = GetBodyPrototypeRoot(body);
        var queue = new Queue<EntityUid>();
        queue.Enqueue(root.Value.Entity);

        while (queue.TryDequeue(out var partUid))
        {
            if (!TryComp<BodyPartComponent>(partUid, out var part))
                continue;

            foreach (var slotId in part.Children.Keys)
            {
                var containerId = SharedBodySystem.GetPartSlotContainerId(slotId);
                if (!_containers.TryGetContainer(partUid, containerId, out var container))
                    continue;

                foreach (var child in container.ContainedEntities)
                {
                    if (!HasComp<BodyPartComponent>(child) || !visited.Add(child))
                        continue;

                    map[child] = slotId;
                    queue.Enqueue(child);
                }
            }
        }

        return map;
    }

    private string GetBodyPrototypeRoot(BodyComponent body)
    {
        if (body.Prototype is { } protoId
            && _prototypeManager.TryIndex<BodyPrototype>(protoId.ToString(), out var proto))
        {
            return proto.Root;
        }

        return string.Empty;
    }

    #endregion

    #region State building / UI refresh

    private SurgeryBuiState BuildState(EntityUid tableUid)
    {
        PrunePendingCautery();

        var patient = GetPatient(tableUid);
        if (patient == null)
        {
            PruneProgressForDeletedPatients();
            return new SurgeryBuiState(false, false, null, new List<SurgeryOperationInfo>());
        }

        var buckled = IsBuckledTo(patient.Value, tableUid);
        var infos = new List<SurgeryOperationInfo>();

        if (buckled && TryComp<BodyComponent>(patient.Value, out var body))
        {
            var defs = BuildOperationDefs(patient.Value, body);
            var defIds = new HashSet<string>(defs.Select(d => d.Id));

            // Prune progress for operations that no longer exist for this patient
            // (e.g. the part was amputated or the organ was extracted/inserted by someone else).
            List<(EntityUid, string)>? stale = null;
            foreach (var key in _progress.Keys)
            {
                if (key.Patient == patient.Value && !defIds.Contains(key.OperationId))
                    (stale ??= new List<(EntityUid, string)>()).Add(key);
            }
            if (stale != null)
            {
                foreach (var key in stale)
                    _progress.Remove(key);
            }

            foreach (var def in defs)
            {
                var nextStep = GetProgress(patient.Value, def.Id) ?? 0;
                if (nextStep >= def.Steps.Count)
                {
                    // Stale progress (step count changed): reset instead of showing a phantom completion.
                    _progress.Remove((patient.Value, def.Id));
                    nextStep = 0;
                }
                infos.Add(ToInfo(def, nextStep));

                // A fresh generated operation supersedes any pending-cautery entry for the same id
                // (e.g. the organ was re-extracted/re-inserted by someone else in the meantime).
                _pendingCautery.Remove((patient.Value, def.Id));
            }

            // Pending cauterize: the main effect already happened, so this operation is no longer
            // generated from the body. Show it with all but the final Cautery step done.
            foreach (var ((pendingPatient, pendingOpId), pendingDef) in _pendingCautery.ToArray())
            {
                if (pendingPatient != patient.Value || defIds.Contains(pendingOpId))
                    continue;

                infos.Add(ToInfo(pendingDef, pendingDef.Steps.Count - 1));
            }
        }

        infos.Sort((a, b) =>
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            return byName != 0 ? byName : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });

        var patientName = GetDisplayName(patient.Value);
        return new SurgeryBuiState(true, buckled, patientName, infos);
    }

    private SurgeryOperationInfo ToInfo(OperationDef def, int nextStep)
    {
        var steps = new List<SurgeryStepInfo>(def.Steps.Count);
        for (var i = 0; i < def.Steps.Count; i++)
        {
            var step = def.Steps[i];
            steps.Add(new SurgeryStepInfo(
                Loc.GetString(step.NameKey),
                GetToolDisplayName(step),
                i < nextStep,
                step.Delay));
        }

        var kind = def.Kind switch
        {
            SurgeryOperationKind.ExtractOrgan => "extract",
            SurgeryOperationKind.InsertOrgan => "insert",
            SurgeryOperationKind.Amputate => "amputate",
            SurgeryOperationKind.AttachPart => "attach",
            _ => string.Empty,
        };

        return new SurgeryOperationInfo(def.Id, def.Name, nextStep, steps, kind, def.PartUid.ToString(), def.SlotId);
    }

    private void RefreshUi(EntityUid tableUid, bool force = false)
    {
        if (!_ui.HasUi(tableUid, SurgeryUiKey.Key))
            return;

        var state = BuildState(tableUid);
        var signature = BuildSignature(state);
        if (!force && _uiSignatures.TryGetValue(tableUid, out var existing) && existing == signature)
            return;

        _uiSignatures[tableUid] = signature;
        _ui.SetUiState(tableUid, SurgeryUiKey.Key, state);
    }

    private static string BuildSignature(SurgeryBuiState state)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(state.HasPatient).Append('|');
        sb.Append(state.PatientBuckled).Append('|');
        sb.Append(state.PatientName).Append('|');
        foreach (var op in state.Operations)
        {
            sb.Append(op.Id).Append(':').Append(op.NextStep).Append(':');
            foreach (var step in op.Steps)
                sb.Append(step.Done ? '1' : '0');
            sb.Append(';');
        }

        return sb.ToString();
    }

    #endregion

    #region Step handling

    private void OnStepMessage(Entity<SurgeryTableComponent> ent, ref SurgeryStepMessage args)
    {
        var tableUid = ent.Owner;
        var surgeon = args.Actor;

        if (!Exists(surgeon) || !_mobState.IsAlive(surgeon))
            return;

        var patient = GetPatient(tableUid);
        if (patient == null)
        {
            Popup(surgeon, "surgery-popup-not-buckled");
            return;
        }

        if (surgeon == patient.Value)
        {
            Popup(surgeon, "surgery-popup-self");
            return;
        }

        var def = FindOperation(patient.Value, tableUid, args.OperationId, out var isPendingCautery);
        if (def == null)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return;
        }

        // A pending-cautery operation only ever performs its final Cautery step.
        var stepIndex = isPendingCautery
            ? def.Steps.Count - 1
            : GetProgress(patient.Value, def.Id) ?? 0;
        if (stepIndex >= def.Steps.Count)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return;
        }

        var step = def.Steps[stepIndex];

        if (!_hands.TryGetActiveItem(surgeon, out var toolUid)
            || !TryComp<SurgeryToolComponent>(toolUid.Value, out var tool)
            || !ToolMatches(step, tool.Kind))
        {
            _popup.PopupEntity(
                Loc.GetString("surgery-popup-tool-required", ("tool", GetToolDisplayName(step))),
                surgeon, surgeon, PopupType.Medium);
            return;
        }

        var delay = Math.Max(0.5f, step.Delay / Math.Max(0.1f, tool.Speed));
        var started = _doAfter.TryStartDoAfter(new DoAfterArgs(
            EntityManager,
            surgeon,
            TimeSpan.FromSeconds(delay),
            new SurgeryDoAfterEvent(def.Id, stepIndex),
            tableUid,
            patient.Value,
            toolUid.Value)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
            BlockDuplicate = true,
            RequireCanInteract = true
        });

        if (!started)
            Popup(surgeon, "surgery-popup-cancelled");
    }

    private void OnDoAfter(Entity<SurgeryTableComponent> ent, ref SurgeryDoAfterEvent args)
    {
        args.Handled = true;
        var tableUid = ent.Owner;
        var surgeon = args.User;

        if (args.Cancelled)
        {
            if (Exists(surgeon))
                Popup(surgeon, "surgery-popup-cancelled");
            return;
        }

        if (args.Target is not { } patient || Deleted(patient))
            return;

        if (surgeon == patient)
        {
            Popup(surgeon, "surgery-popup-self");
            return;
        }

        if (!IsBuckledTo(patient, tableUid))
        {
            Popup(surgeon, "surgery-popup-not-buckled");
            ClearProgress(patient, args.OperationId);
            _pendingCautery.Remove((patient, args.OperationId));
            RefreshUi(tableUid, force: true);
            return;
        }

        var def = FindOperation(patient, tableUid, args.OperationId, out var isPendingCautery);
        if (def == null)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            ClearProgress(patient, args.OperationId);
            _pendingCautery.Remove((patient, args.OperationId));
            RefreshUi(tableUid, force: true);
            return;
        }

        // A pending-cautery operation only ever performs its final Cautery step.
        var expectedStep = isPendingCautery
            ? def.Steps.Count - 1
            : GetProgress(patient, def.Id) ?? 0;
        if (args.StepIndex != expectedStep || args.StepIndex >= def.Steps.Count)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            RefreshUi(tableUid, force: true);
            return;
        }

        var step = def.Steps[args.StepIndex];

        // Tool must still match (either the DoAfter's used entity or what is now in hand).
        var toolOk = args.Used is { } usedUid
                     && TryComp<SurgeryToolComponent>(usedUid, out var usedTool)
                     && ToolMatches(step, usedTool.Kind);
        if (!toolOk)
        {
            _popup.PopupEntity(
                Loc.GetString("surgery-popup-tool-required", ("tool", GetToolDisplayName(step))),
                surgeon, surgeon, PopupType.Medium);
            return;
        }

        var isFinalStep = args.StepIndex == def.Steps.Count - 1;
        var success = PerformStep(def, args.StepIndex, surgeon, patient, tableUid, itemSource: null, preferredItem: null);

        if (!success)
        {
            // Do not advance or reset progress: the step can simply be retried.
            // (If the operation itself vanished, BuildState prunes its progress entry.)
            RefreshUi(tableUid, force: true);
            return;
        }

        if (isFinalStep)
        {
            ClearProgress(patient, def.Id);
            _pendingCautery.Remove((patient, def.Id));
            Popup(surgeon, "surgery-popup-operation-done");
        }
        else
        {
            _progress[(patient, def.Id)] = args.StepIndex + 1;

            // The main effect just succeeded: the operation will no longer be generated from
            // the body, so park it as pending-cautery. It stays visible in the UI with only
            // the final Cautery step left, and can never re-run a main effect.
            if (IsMainEffectStep(def, args.StepIndex)
                && def.Steps.Count > 0
                && def.Steps[^1].Tool == SurgeryToolKind.Cautery)
            {
                _pendingCautery[(patient, def.Id)] = def;
            }
        }

        RefreshUi(tableUid, force: true);
    }

    private static bool IsMainEffectStep(OperationDef def, int stepIndex)
    {
        return stepIndex >= 0
               && stepIndex < def.Steps.Count
               && def.Steps[stepIndex].IsMainEffect;
    }

    private bool PerformStep(OperationDef def, int stepIndex, EntityUid surgeon, EntityUid patient, EntityUid tableUid, EntityUid? itemSource = null, EntityUid? preferredItem = null)
    {
        if (!IsMainEffectStep(def, stepIndex))
        {
            PlayStepSound(def, stepIndex, patient);
            return true;
        }

        return def.Kind switch
        {
            SurgeryOperationKind.ExtractOrgan => PerformExtract(def, surgeon, patient, tableUid, itemSource),
            SurgeryOperationKind.InsertOrgan => PerformInsert(def, surgeon, patient, tableUid, itemSource, preferredItem),
            SurgeryOperationKind.Amputate => PerformAmputate(def, surgeon, patient, tableUid, itemSource),
            SurgeryOperationKind.AttachPart => PerformAttach(def, surgeon, patient, tableUid, itemSource, preferredItem),
            _ => false
        };
    }

    /// <summary>
    /// Operation list for a table (or an Autodoc carrying a SurgeryTable) as shown in the UI.
    /// Builds the same state the manual surgery UI would show, including surgery progress.
    /// </summary>
    public List<SurgeryOperationInfo> GetOperationInfos(EntityUid tableUid)
    {
        return BuildState(tableUid).Operations;
    }

    /// <summary>
    /// Performs the next step of an operation without a surgeon: no tool/hand checks, no DoAfter.
    /// Used by the Autodoc, which supplies <paramref name="itemSource"/> (its input slot container
    /// owner) for organs/limbs to implant and as the destination for extracted organs/amputated
    /// parts (brains are dropped next to the machine instead - see <c>PerformExtract</c>).
    /// <paramref name="preferredItem"/> optionally pins the exact storage organ/limb to implant.
    /// Progress and the pending-cautery bookkeeping behave exactly like the manual DoAfter path.
    /// Returns false when the step could not be performed (operation gone, patient not buckled,
    /// missing implant item, ...); <paramref name="completed"/> is true when the final step finished.
    /// </summary>
    public bool TryAutomatedStep(EntityUid tableUid, EntityUid patient, string operationId, EntityUid itemSource, out bool completed, EntityUid? preferredItem = null)
    {
        completed = false;

        if (Deleted(patient) || !IsBuckledTo(patient, tableUid))
            return false;

        var def = FindOperation(patient, tableUid, operationId, out var isPendingCautery);
        if (def == null)
            return false;

        var stepIndex = isPendingCautery
            ? def.Steps.Count - 1
            : GetProgress(patient, def.Id) ?? 0;
        if (stepIndex >= def.Steps.Count)
            return false;

        var success = PerformStep(def, stepIndex, tableUid, patient, tableUid, itemSource, preferredItem);
        if (!success)
            return false;

        var isFinalStep = stepIndex == def.Steps.Count - 1;
        if (isFinalStep)
        {
            ClearProgress(patient, def.Id);
            _pendingCautery.Remove((patient, def.Id));
            completed = true;
        }
        else
        {
            _progress[(patient, def.Id)] = stepIndex + 1;

            if (IsMainEffectStep(def, stepIndex)
                && def.Steps.Count > 0
                && def.Steps[^1].Tool == SurgeryToolKind.Cautery)
            {
                _pendingCautery[(patient, def.Id)] = def;
            }
        }

        RefreshUi(tableUid, force: true);
        return true;
    }

    private void PlayStepSound(OperationDef def, int stepIndex, EntityUid patient)
    {
        // Best-effort flavour sounds using existing game audio.
        SoundSpecifier? sound = def.Steps[stepIndex].Tool switch
        {
            SurgeryToolKind.Scalpel => new SoundPathSpecifier("/Audio/Weapons/bladeslice.ogg"),
            SurgeryToolKind.Saw => new SoundPathSpecifier("/Audio/Items/drill_hit.ogg"),
            SurgeryToolKind.Drill => new SoundPathSpecifier("/Audio/Items/drill_hit.ogg"),
            SurgeryToolKind.Cautery => new SoundPathSpecifier("/Audio/Effects/lightburn.ogg"),
            _ => null
        };

        if (sound != null)
            _audio.PlayPvs(sound, patient);
    }

    private bool PerformExtract(OperationDef def, EntityUid surgeon, EntityUid patient, EntityUid tableUid, EntityUid? itemSource = null)
    {
        if (def.SlotId == null || Deleted(def.PartUid) || !IsPartInPatientBody(patient, def.PartUid))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        var containerId = SharedBodySystem.GetOrganContainerId(def.SlotId);
        if (!_containers.TryGetContainer(def.PartUid, containerId, out var container))
        {
            Popup(surgeon, "surgery-popup-no-organ-container");
            return false;
        }

        EntityUid? organUid = null;
        foreach (var contained in container.ContainedEntities)
        {
            if (HasComp<OrganComponent>(contained))
            {
                organUid = contained;
                break;
            }
        }

        if (organUid == null)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        var organName = GetDisplayName(organUid.Value);

        if (!_body.RemoveOrgan(organUid.Value))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        // Automated mode (Autodoc): extracted organs go into the machine's internal storage so
        // they can be re-implanted from there. Brains are the exception: they are dropped next
        // to the machine instead, because the patient's mind follows the brain (BrainSystem) and
        // the player must be able to pick it up, put it into an MMI, or implant it into a new body.
        var stored = false;
        if (itemSource is { } storageOwner && !HasComp<BrainComponent>(organUid.Value))
        {
            stored = TryStoreInAutodocStorage(organUid.Value, storageOwner);
        }

        if (!stored && !_hands.TryPickupAnyHand(surgeon, organUid.Value))
        {
            DropNearTable(organUid.Value, tableUid);
        }

        if (HasComp<BrainComponent>(organUid.Value))
        {
            // The mind now sits in the brain item; tell the (former) patient what happened.
            _popup.PopupEntity(Loc.GetString("surgery-popup-brain-extracted"), patient, patient, PopupType.Medium);
        }

        _popup.PopupEntity(
            Loc.GetString("surgery-popup-organ-removed", ("organ", organName)),
            surgeon, surgeon, PopupType.Medium);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/bladeslice.ogg"), patient);
        return true;
    }

    private bool PerformInsert(OperationDef def, EntityUid surgeon, EntityUid patient, EntityUid tableUid, EntityUid? itemSource = null, EntityUid? preferredItem = null)
    {
        if (def.SlotId == null || Deleted(def.PartUid) || !IsPartInPatientBody(patient, def.PartUid))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        // Expected display name: the expected prototype's name, or the slot's own name
        // for cyberware slots without a body-prototype expectation (subdermal/cns/armimplant).
        var expectedName = def.OrganProtoId != null
            ? GetPrototypeDisplayName(def.OrganProtoId)
            : GetSlotDisplayName(def.SlotId);

        var containerId = SharedBodySystem.GetOrganContainerId(def.SlotId);
        if (_containers.TryGetContainer(def.PartUid, containerId, out var slotContainer)
            && slotContainer.ContainedEntities.Any(HasComp<OrganComponent>))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        // Make sure the organ slot exists on the part (it normally does from body MapInit)
        // and that insertion into it is possible, before touching the organ in hand.
        if (!_body.CanInsertOrgan(def.PartUid, def.SlotId)
            && !_body.TryCreateOrganSlot(def.PartUid, def.SlotId, out _))
        {
            Popup(surgeon, "surgery-popup-no-organ-container");
            return false;
        }

        // The hemostat is in the active hand, so the organ is expected in another hand.
        // Compatible = exact expected prototype, or same organ type as the slot (e.g. synthetic/donor heart).
        // Automated mode (Autodoc): the machine has no hands - look in its input containers instead.
        // A preferred item from the autodoc UI (the exact storage organ the operator picked)
        // wins over the first-compatible search when it is available and compatible.
        var organUid = (preferredItem is { } preferred
                        && IsPreferredItemAvailable(preferred, surgeon, itemSource)
                        && HasComp<OrganComponent>(preferred)
                        && IsSlotCompatible(def.SlotId, def.OrganProtoId, preferred)
                        ? preferred
                        : (EntityUid?) null)
                       ?? FindOrganInHands(surgeon, def.SlotId, def.OrganProtoId)
                       ?? (itemSource is { } source ? FindOrganInContainers(source, def.SlotId, def.OrganProtoId) : null);
        if (organUid == null || Deleted(organUid.Value) || !HasComp<OrganComponent>(organUid.Value))
        {
            _popup.PopupEntity(
                Loc.GetString("surgery-popup-organ-invalid", ("organ", expectedName)),
                surgeon, surgeon, PopupType.Medium);
            return false;
        }

        // Take the organ out of the surgeon's hand container (or the Autodoc input slot)
        // so it can be inserted into the body. If this fails the organ stays put - nothing is lost.
        if (!(_containers.TryGetContainingContainer(surgeon, organUid.Value, out var handContainer)
              || (itemSource is { } src && _containers.TryGetContainingContainer(src, organUid.Value, out handContainer)))
            || !_containers.Remove(organUid.Value, handContainer))
        {
            Popup(surgeon, "surgery-popup-organ-invalid", ("organ", expectedName));
            return false;
        }

        if (!_body.InsertOrgan(def.PartUid, organUid.Value, def.SlotId))
        {
            // Put the organ back if possible, otherwise drop it next to the table (never destroy it).
            if (!_hands.TryPickupAnyHand(surgeon, organUid.Value))
                DropNearTable(organUid.Value, tableUid);

            Popup(surgeon, "surgery-popup-organ-invalid", ("organ", expectedName));
            return false;
        }

        var organName = GetDisplayName(organUid.Value);
        _popup.PopupEntity(
            Loc.GetString("surgery-popup-organ-inserted", ("organ", organName)),
            surgeon, surgeon, PopupType.Medium);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/lightburn.ogg"), patient);
        return true;
    }

    private bool PerformAmputate(OperationDef def, EntityUid surgeon, EntityUid patient, EntityUid tableUid, EntityUid? itemSource = null)
    {
        var parentInfo = _body.GetParentPartAndSlotOrNull(def.PartUid);
        if (Deleted(def.PartUid) || parentInfo == null || !IsPartInPatientBody(patient, def.PartUid))
        {
            Popup(surgeon, "surgery-popup-cannot-amputate");
            return false;
        }

        var (parentUid, slotId) = parentInfo.Value;
        if (!IsPartInPatientBody(patient, parentUid))
        {
            Popup(surgeon, "surgery-popup-cannot-amputate");
            return false;
        }

        var partName = GetDisplayName(def.PartUid);

        // Collect (but do not remove yet) the hands nested inside the part being amputated,
        // e.g. the hand inside an arm. HandsSystem only reacts when the removed part itself
        // is a Hand, so nested hands would otherwise stay as phantom hands on the patient.
        var nestedHandContainerIds = CollectNestedHandContainerIds(def.PartUid);

        var containerId = SharedBodySystem.GetPartSlotContainerId(slotId);
        if (!_containers.TryGetContainer(parentUid, containerId, out var container)
            || !_containers.Remove(def.PartUid, container))
        {
            // Nothing changed: the part is still attached and the patient's hands are intact.
            Popup(surgeon, "surgery-popup-cannot-amputate");
            return false;
        }

        // The part is detached now. If it (or anything nested inside it) was cybernetic,
        // put the patient's species base layer back so a future organic part does not
        // inherit the cyber sprite.
        RestoreDetachedPartVisual(patient, def.PartUid);

        // Remove the nested hands from the patient
        // (RemoveHand also drops whatever they were holding). A directly amputated Hand
        // has already been handled by HandsSystem's BodyPartRemovedEvent handler.
        if (TryComp<HandsComponent>(patient, out var handsComp))
        {
            foreach (var handContainerId in nestedHandContainerIds)
            {
                _hands.RemoveHand((patient, handsComp), handContainerId);
            }
        }

        // Automated mode (Autodoc): the amputated part goes into the machine's internal storage
        // (it can be reattached or taken out later); manual surgery drops it next to the table.
        var stored = itemSource is { } storageOwner && TryStoreInAutodocStorage(def.PartUid, storageOwner);
        if (!stored)
            DropNearTable(def.PartUid, tableUid);

        _popup.PopupEntity(
            Loc.GetString("surgery-popup-part-amputated", ("part", partName)),
            surgeon, surgeon, PopupType.Medium);
        _popup.PopupEntity(
            Loc.GetString("surgery-popup-part-amputated", ("part", partName)),
            patient, patient, PopupType.Medium);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Items/drill_hit.ogg"), patient);
        return true;
    }

    private bool PerformAttach(OperationDef def, EntityUid surgeon, EntityUid patient, EntityUid tableUid, EntityUid? itemSource = null, EntityUid? preferredItem = null)
    {
        if (def.SlotId == null
            || Deleted(def.PartUid)
            || !IsPartInPatientBody(patient, def.PartUid)
            || !TryComp<BodyPartComponent>(def.PartUid, out var parentPart))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        BodyPartSlot? slot = null;
        foreach (var (childSlotId, childSlot) in parentPart.Children)
        {
            if (childSlotId == def.SlotId)
            {
                slot = childSlot;
                break;
            }
        }

        if (slot == null)
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        var expectedName = GetLimbSlotDisplayName(slot.Value.Type, def.SlotId);
        var expectedSide = GetSlotSide(def.SlotId);

        var containerId = SharedBodySystem.GetPartSlotContainerId(def.SlotId);
        if (_containers.TryGetContainer(def.PartUid, containerId, out var slotContainer)
            && slotContainer.ContainedEntities.Any(x => HasComp<BodyPartComponent>(x)))
        {
            Popup(surgeon, "surgery-popup-limb-slot-occupied");
            return false;
        }

        // The hemostat is in the active hand; the limb to attach must be in another hand.
        // Both organic limbs (e.g. a previously amputated arm) and cyberlimbs are accepted.
        // Automated mode (Autodoc): look in the machine's input containers instead of hands.
        // A preferred storage part picked in the autodoc UI wins when available and matching.
        var partUid = (preferredItem is { } preferred
                       && IsPreferredItemAvailable(preferred, surgeon, itemSource)
                       && TryComp<BodyPartComponent>(preferred, out var preferredPart)
                       && preferredPart.PartType == slot.Value.Type
                       && preferredPart.Symmetry == expectedSide
                       ? preferred
                       : (EntityUid?) null)
                      ?? FindBodyPartInHands(surgeon, slot.Value.Type, expectedSide)
                      ?? (itemSource is { } source ? FindBodyPartInContainers(source, slot.Value.Type, expectedSide) : null);
        if (partUid == null)
        {
            _popup.PopupEntity(
                Loc.GetString(
                    HasAnyBodyPartInHands(surgeon) ? "surgery-popup-limb-wrong" : "surgery-popup-no-limb-in-hand",
                    ("part", expectedName)),
                surgeon, surgeon, PopupType.Medium);
            return false;
        }

        if (Deleted(partUid.Value) || !HasComp<BodyPartComponent>(partUid.Value))
        {
            Popup(surgeon, "surgery-popup-operation-unavailable");
            return false;
        }

        // Take the limb out of the surgeon's hand container (or the Autodoc input slot) first;
        // if that fails nothing is lost.
        if (!(_containers.TryGetContainingContainer(surgeon, partUid.Value, out var handContainer)
              || (itemSource is { } src && _containers.TryGetContainingContainer(src, partUid.Value, out handContainer)))
            || !_containers.Remove(partUid.Value, handContainer))
        {
            Popup(surgeon, "surgery-popup-limb-attach-failed");
            return false;
        }

        if (!_body.AttachPart(def.PartUid, def.SlotId, partUid.Value))
        {
            // Put the limb back if possible, otherwise drop it next to the table (never destroy it).
            if (!_hands.TryPickupAnyHand(surgeon, partUid.Value))
                DropNearTable(partUid.Value, tableUid);

            Popup(surgeon, "surgery-popup-limb-attach-failed");
            return false;
        }

        // Note: cyber arms/legs already contain their paired cyber hand/foot since they were
        // spawned (see CyberlimbSystem MapInit handling) - attaching must never recreate a
        // child that was amputated separately.
        AddHandsForAttachedPart(patient, partUid.Value);
        ApplyAttachedPartVisual(patient, partUid.Value);

        var partName = GetDisplayName(partUid.Value);
        _popup.PopupEntity(
            Loc.GetString("surgery-popup-limb-attached", ("part", partName)),
            surgeon, surgeon, PopupType.Medium);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/lightburn.ogg"), patient);
        return true;
    }

    /// <summary>
    /// Finds a body part in ANY of the surgeon's hands matching the expected type and symmetry.
    /// All hands are searched (not just the non-active one): the surgeon may have switched the
    /// active hand during the DoAfter, and the hemostat in the other hand is filtered out by
    /// the BodyPartComponent/type checks anyway.
    /// Symmetry must match exactly: a left/right slot requires that side, and a slot without a
    /// determinable side only accepts parts with Symmetry.None.
    /// </summary>
    private EntityUid? FindBodyPartInHands(EntityUid surgeon, BodyPartType expectedType, BodyPartSymmetry expectedSide)
    {
        if (!TryComp<HandsComponent>(surgeon, out var handsComp))
            return null;

        foreach (var handId in _hands.EnumerateHands((surgeon, handsComp)).ToArray())
        {
            if (!_hands.TryGetHeldItem((surgeon, handsComp), handId, out var held))
                continue;

            if (!TryComp<BodyPartComponent>(held.Value, out var part))
                continue;

            if (part.PartType != expectedType)
                continue;

            if (part.Symmetry != expectedSide)
                continue;

            return held.Value;
        }

        return null;
    }

    private bool HasAnyBodyPartInHands(EntityUid surgeon)
    {
        if (!TryComp<HandsComponent>(surgeon, out var handsComp))
            return false;

        foreach (var handId in _hands.EnumerateHands((surgeon, handsComp)).ToArray())
        {
            if (_hands.TryGetHeldItem((surgeon, handsComp), handId, out var held)
                && HasComp<BodyPartComponent>(held.Value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Registers hands for all Hand parts inside an attached part subtree that do not have one
    /// yet (e.g. the hand inside a just-attached arm, including a freshly spawned cyber hand).
    /// HandsSystem only auto-adds a hand for a directly inserted Hand part, and only if the
    /// hand container does not already exist - so this never duplicates.
    /// </summary>
    private void AddHandsForAttachedPart(EntityUid patient, EntityUid attachedPartUid)
    {
        if (!TryComp<HandsComponent>(patient, out var handsComp)
            || !TryComp<BodyPartComponent>(attachedPartUid, out var rootPart))
        {
            return;
        }

        foreach (var (partUid, part) in _body.GetBodyPartChildren(attachedPartUid, rootPart))
        {
            if (part.PartType != BodyPartType.Hand)
                continue;

            if (_body.GetParentPartAndSlotOrNull(partUid)?.Slot is not { } handSlot)
                continue;

            var handContainerId = SharedBodySystem.GetPartSlotContainerId(handSlot);
            if (_containers.TryGetContainer(patient, handContainerId, out _))
                continue; // already registered (by HandsSystem's event or a previous attach)

            var location = part.Symmetry switch
            {
                BodyPartSymmetry.Left => HandLocation.Left,
                BodyPartSymmetry.Right => HandLocation.Right,
                _ => HandLocation.Middle
            };

            _hands.AddHand((patient, handsComp), handContainerId, location);
        }
    }

    #region Limb visuals

    /// <summary>
    /// Applies the correct base layer for every part in the attached subtree: cyber parts get
    /// their cyber layer, organic parts get the species base layer restored. Layer visibility
    /// is then set from what is actually present in the subtree: an arm attached without a
    /// hand must not draw a phantom hand (vanilla BodySystem shows Arm sublayers blindly),
    /// and vice versa an attached hand/foot layer is shown.
    /// No-op for patients without a HumanoidAppearanceComponent.
    /// </summary>
    private void ApplyAttachedPartVisual(EntityUid patient, EntityUid attachedPartUid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(patient, out var humanoid)
            || !TryComp<BodyPartComponent>(attachedPartUid, out var rootPart))
        {
            return;
        }

        var presentLayers = new HashSet<HumanoidVisualLayers>();

        foreach (var (partUid, part) in _body.GetBodyPartChildren(attachedPartUid, rootPart))
        {
            var layer = part.ToHumanoidLayers();
            if (layer == null)
                continue;

            presentLayers.Add(layer.Value);

            if (TryComp<CyberlimbComponent>(partUid, out var cyber) && cyber.VisualLayer is { } visualLayer)
            {
                var layerId = visualLayer.ToString();
                _humanoidAppearance.SetBaseLayerId(patient, layer.Value, layerId, true, humanoid);
                _humanoidAppearance.SetBaseLayerColor(patient, layer.Value, GetLayerColor(layerId, humanoid), true, humanoid);
            }
            else
            {
                RestoreSpeciesBaseLayer(patient, humanoid, layer.Value);
            }
        }

        // Show exactly the layers of parts that are present; hide expected child layers
        // (hand of an arm, foot of a leg) whose part is missing from the subtree.
        var hiddenLayers = new HashSet<HumanoidVisualLayers>();
        foreach (var layer in presentLayers)
        {
            foreach (var sublayer in HumanoidVisualLayersExtension.Sublayers(layer))
            {
                if (sublayer != layer && !presentLayers.Contains(sublayer))
                    hiddenLayers.Add(sublayer);
            }
        }

        if (presentLayers.Count > 0)
            _humanoidAppearance.SetLayersVisibility((patient, humanoid), presentLayers, true);

        if (hiddenLayers.Count > 0)
            _humanoidAppearance.SetLayersVisibility((patient, humanoid), hiddenLayers, false);
    }

    /// <summary>
    /// Restores the species base layer for every cyber part in a just-detached subtree,
    /// so an organic part attached later does not inherit the cyber sprite. Also explicitly
    /// hides the detached parts' own layers (and their sublayers): vanilla BodySystem only
    /// hides Arm/Leg sublayers on removal, so a directly amputated Hand/Foot would otherwise
    /// keep drawing a phantom (cyber) layer on the stump.
    /// </summary>
    private void RestoreDetachedPartVisual(EntityUid patient, EntityUid detachedPartUid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(patient, out var humanoid)
            || !TryComp<BodyPartComponent>(detachedPartUid, out var rootPart))
        {
            return;
        }

        var detachedLayers = new HashSet<HumanoidVisualLayers>();

        foreach (var (partUid, part) in _body.GetBodyPartChildren(detachedPartUid, rootPart))
        {
            var layer = part.ToHumanoidLayers();
            if (layer == null)
                continue;

            detachedLayers.Add(layer.Value);
            foreach (var sublayer in HumanoidVisualLayersExtension.Sublayers(layer.Value))
                detachedLayers.Add(sublayer);

            if (HasComp<CyberlimbComponent>(partUid))
                RestoreSpeciesBaseLayer(patient, humanoid, layer.Value);
        }

        if (detachedLayers.Count > 0)
            _humanoidAppearance.SetLayersVisibility((patient, humanoid), detachedLayers, false);
    }

    private void RestoreSpeciesBaseLayer(EntityUid patient, HumanoidAppearanceComponent humanoid, HumanoidVisualLayers layer)
    {
        var baseLayerId = GetSpeciesBaseLayerId(humanoid, layer);
        if (baseLayerId == null)
        {
            // The species has no base sprite for this layer: clear any custom (e.g. cyber)
            // layer left in CustomBaseLayers so it cannot leak onto a later organic part.
            _humanoidAppearance.SetBaseLayerId(patient, layer, null, true, humanoid);
            _humanoidAppearance.SetBaseLayerColor(patient, layer, null, true, humanoid);
            return;
        }

        _humanoidAppearance.SetBaseLayerId(patient, layer, baseLayerId, true, humanoid);
        _humanoidAppearance.SetBaseLayerColor(patient, layer, GetLayerColor(baseLayerId, humanoid), true, humanoid);
    }

    private string? GetSpeciesBaseLayerId(HumanoidAppearanceComponent humanoid, HumanoidVisualLayers layer)
    {
        if (!_prototypeManager.TryIndex<SpeciesPrototype>(humanoid.Species.ToString(), out var species))
            return null;

        if (!_prototypeManager.TryIndex<HumanoidSpeciesBaseSpritesPrototype>(species.SpriteSet.ToString(), out var spriteSet))
            return null;

        return spriteSet.Sprites.TryGetValue(layer, out var id) ? id : null;
    }

    private Color GetLayerColor(string layerId, HumanoidAppearanceComponent humanoid)
    {
        return _prototypeManager.TryIndex<HumanoidSpeciesSpriteLayer>(layerId, out var layerProto) && layerProto.MatchSkin
            ? humanoid.SkinColor
            : Color.White;
    }

    #endregion

    private static BodyPartSymmetry GetSlotSide(string slotId)
    {
        var normalized = slotId.ToLowerInvariant();
        if (normalized.Contains("left"))
            return BodyPartSymmetry.Left;
        if (normalized.Contains("right"))
            return BodyPartSymmetry.Right;
        return BodyPartSymmetry.None;
    }

    private string GetLimbSlotDisplayName(BodyPartType type, string slotId)
    {
        var typeKey = type switch
        {
            BodyPartType.Arm => "arm",
            BodyPartType.Hand => "hand",
            BodyPartType.Leg => "leg",
            BodyPartType.Foot => "foot",
            _ => "limb"
        };

        var key = GetSlotSide(slotId) switch
        {
            BodyPartSymmetry.Left => $"surgery-part-left-{typeKey}",
            BodyPartSymmetry.Right => $"surgery-part-right-{typeKey}",
            _ => $"surgery-part-{typeKey}"
        };

        return Loc.GetString(key);
    }

    /// <summary>
    /// Returns the full hand container ids (e.g. "body_part_slot_right hand") of all Hand parts
    /// nested inside the given part. Hands are registered in HandsComponent under this full
    /// container id (the same value BodyPartRemovedEvent.Slot carries), not the bare slot id.
    /// </summary>
    private List<string> CollectNestedHandContainerIds(EntityUid amputatedPartUid)
    {
        var handContainerIds = new List<string>();

        if (!TryComp<BodyPartComponent>(amputatedPartUid, out var partComp))
            return handContainerIds;

        foreach (var (descendantUid, descendantPart) in _body.GetBodyPartChildren(amputatedPartUid, partComp))
        {
            if (descendantUid == amputatedPartUid)
                continue; // a directly amputated hand is handled by HandsSystem's BodyPartRemovedEvent

            if (descendantPart.PartType != BodyPartType.Hand)
                continue;

            if (_body.GetParentPartAndSlotOrNull(descendantUid)?.Slot is { } handSlot)
            {
                handContainerIds.Add(SharedBodySystem.GetPartSlotContainerId(handSlot));
            }
        }

        return handContainerIds;
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Finds an operation for the given patient on the given table.
    /// Normal steps come only from operations currently generated from the patient's body
    /// (so effects can never be applied to parts/organs already removed from the patient).
    /// A pending-cautery entry is returned only when it is not generated anymore, its last
    /// step is Cautery, and the patient is still buckled to this table; such an operation
    /// may only ever perform that final Cautery step (completion), never a main effect again.
    /// </summary>
    private OperationDef? FindOperation(EntityUid patient, EntityUid tableUid, string operationId, out bool isPendingCautery)
    {
        isPendingCautery = false;

        if (TryComp<BodyComponent>(patient, out var body))
        {
            foreach (var def in BuildOperationDefs(patient, body))
            {
                if (def.Id == operationId)
                    return def;
            }
        }

        if (_pendingCautery.TryGetValue((patient, operationId), out var pendingDef)
            && pendingDef.Steps.Count > 0
            && pendingDef.Steps[^1].Tool == SurgeryToolKind.Cautery
            && IsBuckledTo(patient, tableUid))
        {
            isPendingCautery = true;
            return pendingDef;
        }

        return null;
    }

    private void PrunePendingCautery()
    {
        if (_pendingCautery.Count == 0)
            return;

        List<(EntityUid Patient, string OperationId)>? stale = null;
        foreach (var key in _pendingCautery.Keys)
        {
            var patient = key.Patient;
            var stillValid = !Deleted(patient)
                             && TryComp<BuckleComponent>(patient, out var buckle)
                             && buckle.BuckledTo is { } tableUid
                             && Exists(tableUid)
                             && HasComp<SurgeryTableComponent>(tableUid);

            if (!stillValid)
                (stale ??= new List<(EntityUid, string)>()).Add(key);
        }

        if (stale == null)
            return;

        foreach (var key in stale)
        {
            _pendingCautery.Remove(key);
            _progress.Remove(key);
        }
    }

    private int? GetProgress(EntityUid patient, string operationId)
    {
        return _progress.TryGetValue((patient, operationId), out var step) ? step : null;
    }

    private bool IsPartInPatientBody(EntityUid patient, EntityUid partUid)
    {
        if (Deleted(partUid) || !TryComp<BodyComponent>(patient, out var body))
            return false;

        return _body.GetBodyChildren(patient, body).Any(part => part.Id == partUid);
    }

    private static bool ToolMatches(StepDef step, SurgeryToolKind kind)
    {
        return kind == step.Tool || (step.AltTool is { } alt && kind == alt);
    }

    private string GetToolDisplayName(StepDef step)
    {
        var name = Loc.GetString(GetToolLocKey(step.Tool));
        return step.AltTool is { } alt
            ? $"{name} / {Loc.GetString(GetToolLocKey(alt))}"
            : name;
    }

    private void ClearProgress(EntityUid patient, string operationId)
    {
        _progress.Remove((patient, operationId));
    }

    private void PruneProgressForDeletedPatients()
    {
        List<(EntityUid Patient, string OperationId)>? stale = null;
        foreach (var key in _progress.Keys)
        {
            if (Deleted(key.Patient))
                (stale ??= new List<(EntityUid, string)>()).Add(key);
        }

        if (stale == null)
            return;

        foreach (var key in stale)
            _progress.Remove(key);
    }

    private EntityUid? FindOrganInHands(EntityUid surgeon, string? slotId, string? expectedProtoId)
    {
        if (!TryComp<HandsComponent>(surgeon, out var handsComp))
            return null;

        foreach (var handId in _hands.EnumerateHands((surgeon, handsComp)).ToArray())
        {
            if (!_hands.TryGetHeldItem((surgeon, handsComp), handId, out var held))
                continue;

            if (!HasComp<OrganComponent>(held.Value))
                continue;

            if (IsSlotCompatible(slotId, expectedProtoId, held.Value))
                return held.Value;
        }

        return null;
    }

    /// <summary>
    /// Automated-mode counterpart of <see cref="FindOrganInHands"/>: searches every container of
    /// the source entity (the Autodoc input slot) for a compatible organ.
    /// </summary>
    private EntityUid? FindOrganInContainers(EntityUid source, string? slotId, string? expectedProtoId)
    {
        foreach (var container in _containers.GetAllContainers(source))
        {
            foreach (var contained in container.ContainedEntities)
            {
                if (HasComp<OrganComponent>(contained) && IsSlotCompatible(slotId, expectedProtoId, contained))
                    return contained;
            }
        }

        return null;
    }

    /// <summary>
    /// Automated-mode counterpart of <see cref="FindBodyPartInHands"/>: searches every container
    /// of the source entity (the Autodoc input slot) for a body part matching type and symmetry.
    /// </summary>
    private EntityUid? FindBodyPartInContainers(EntityUid source, BodyPartType expectedType, BodyPartSymmetry expectedSide)
    {
        foreach (var container in _containers.GetAllContainers(source))
        {
            foreach (var contained in container.ContainedEntities)
            {
                if (!TryComp<BodyPartComponent>(contained, out var part))
                    continue;

                if (part.PartType == expectedType && part.Symmetry == expectedSide)
                    return contained;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the candidate organ may go into this slot: exact/token prototype match against
    /// the body-prototype expectation, or - for cyberware slots without a prototype expectation
    /// (subdermal/cns/armimplant/chip) - the marker component that defines the slot's organ type.
    /// </summary>
    private bool IsSlotCompatible(string? slotId, string? expectedProtoId, EntityUid candidate)
    {
        if (slotId == null)
            return false;

        var candidateProtoId = GetEntityPrototypeId(candidate);
        if (expectedProtoId != null && IsCompatibleOrgan(slotId, expectedProtoId, candidateProtoId))
            return true;

        // Frontier: the IAS organ prototype name does not contain "lung", so match by component.
        if (slotId == "lungs" && HasComp<LungComponent>(candidate))
            return true;

        return slotId switch
        {
            "subdermal" => HasComp<SubdermalArmorComponent>(candidate),
            "cns" => HasComp<KerenzikovComponent>(candidate) || FunctionalOrganGrantsType<KerenzikovComponent>(candidate)
                     || HasComp<SandevistanUserComponent>(candidate) || FunctionalOrganGrantsType<SandevistanUserComponent>(candidate)
                     || HasComp<DashAbilityComponent>(candidate) || FunctionalOrganGrantsType<DashAbilityComponent>(candidate)
                     || HasComp<BlackFlashComponent>(candidate) || FunctionalOrganGrantsType<BlackFlashComponent>(candidate),
            "armimplant" => HasComp<MantisBladeImplantComponent>(candidate),
            "chip" => HasComp<HumanityChipComponent>(candidate),
            _ => false
        };
    }

    private bool FunctionalOrganGrantsType<T>(EntityUid organUid) where T : IComponent
    {
        if (!TryComp<FunctionalOrganComponent>(organUid, out var functional) || functional.Components == null)
            return false;

        foreach (var entry in functional.Components.Values)
        {
            if (entry.Component.GetType() == typeof(T))
                return true;
        }

        return false;
    }

    private string GetSlotDisplayName(string slotId)
    {
        var locKey = $"surgery-slot-{slotId}";
        var localized = Loc.GetString(locKey);
        return localized != locKey ? localized : slotId;
    }

    // Organ slot token -> accepted if the candidate organ prototype id contains this token.
    // e.g. slot "heart" accepts OrganHumanHeart and OrganSyntheticHeart, but not lungs.
    private static readonly string[] KnownOrganTokens =
    {
        "heart", "lung", "liver", "kidney", "stomach", "brain", "eye", "tongue"
    };

    private static bool IsCompatibleOrgan(string? slotId, string? expectedProtoId, string? candidateProtoId)
    {
        if (candidateProtoId == null)
            return false;

        if (expectedProtoId != null && candidateProtoId == expectedProtoId)
            return true;

        if (slotId == null)
            return false;

        var token = GetOrganToken(slotId);
        if (token == null)
            return false; // unknown slot: exact prototype match only (handled above)

        return candidateProtoId.Contains(token, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetOrganToken(string slotId)
    {
        var normalized = slotId.Trim().ToLowerInvariant();

        // Singularize naively: lungs->lung, kidneys->kidney, eyes->eye.
        var singular = normalized.EndsWith('s') ? normalized[..^1] : normalized;

        foreach (var token in KnownOrganTokens)
        {
            if (singular == token || normalized.Contains(token))
                return token;
        }

        return null;
    }

    /// <summary>
    /// Automated-mode helper: puts an extracted organ/amputated part into the autodoc's internal
    /// storage container ("autodoc_input"). Returns false when the machine has no such container
    /// or the item does not fit, in which case the caller drops it next to the machine.
    /// </summary>
    private bool TryStoreInAutodocStorage(EntityUid itemUid, EntityUid storageOwner)
    {
        if (!_containers.TryGetContainer(storageOwner, "autodoc_input", out var storage))
            return false;

        // Enforce the machine's storage capacity when the owner is an autodoc; when full the
        // caller drops the item next to the machine instead (never destroys it).
        if (TryComp<Content.Shared._NF.Autodoc.AutodocComponent>(storageOwner, out var autodoc)
            && storage.Count >= Math.Max(0, autodoc.MaxStorageItems))
        {
            return false;
        }

        return _containers.Insert(itemUid, storage);
    }

    private bool IsPreferredItemAvailable(EntityUid? preferredItem, EntityUid surgeon, EntityUid? itemSource)
    {
        if (preferredItem is not { } item || Deleted(item))
            return false;

        return _containers.TryGetContainingContainer(surgeon, item, out _)
               || (itemSource is { } source && _containers.TryGetContainingContainer(source, item, out _));
    }

    private void DropNearTable(EntityUid entityUid, EntityUid tableUid)
    {
        if (Deleted(entityUid))
            return;

        _transform.AttachToGridOrMap(entityUid);

        if (TryComp<TransformComponent>(entityUid, out var entityXform)
            && TryComp<TransformComponent>(tableUid, out var tableXform))
        {
            _transform.DropNextTo((entityUid, entityXform), (tableUid, tableXform));
        }
    }

    private void Popup(EntityUid recipient, string locKey, params (string, object)[] args)
    {
        if (Deleted(recipient))
            return;

        _popup.PopupEntity(Loc.GetString(locKey, args), recipient, recipient, PopupType.Medium);
    }

    private string GetDisplayName(EntityUid uid)
    {
        var name = Identity.Name(uid, EntityManager);
        return string.IsNullOrWhiteSpace(name) ? uid.ToString() : name;
    }

    private string? GetEntityPrototypeId(EntityUid uid)
    {
        return TryComp<MetaDataComponent>(uid, out var meta) ? meta.EntityPrototype?.ID : null;
    }

    private string GetPrototypeDisplayName(string protoId)
    {
        if (Loc.TryGetString($"ent-{protoId}", out var localized) && !string.IsNullOrWhiteSpace(localized))
            return localized;

        if (_prototypeManager.TryIndex<EntityPrototype>(protoId, out var proto)
            && !string.IsNullOrWhiteSpace(proto.Name))
        {
            return proto.Name;
        }

        return protoId;
    }

    /// <summary>
    /// Insert/attach operations this exact storage item can be used for on the patient right
    /// now (target slot is empty and the item matches its compatibility rules). Used by the
    /// autodoc UI so it never has to guess a target slot by localized organ name.
    /// </summary>
    public List<string> GetCompatibleOperationsForItem(EntityUid patient, EntityUid item)
    {
        var result = new List<string>();
        if (Deleted(patient) || Deleted(item) || !TryComp<BodyComponent>(patient, out var body))
            return result;

        var isOrgan = HasComp<OrganComponent>(item);
        var hasPart = TryComp<BodyPartComponent>(item, out var part);

        foreach (var def in BuildOperationDefs(patient, body))
        {
            if (def.Kind == SurgeryOperationKind.InsertOrgan && isOrgan
                && IsSlotCompatible(def.SlotId, def.OrganProtoId, item))
            {
                result.Add(def.Id);
            }
            else if (def.Kind == SurgeryOperationKind.AttachPart && hasPart
                     && def.ExpectedPartType is { } expectedType
                     && def.ExpectedSymmetry is { } expectedSymmetry
                     && part!.PartType == expectedType
                     && part.Symmetry == expectedSymmetry)
            {
                result.Add(def.Id);
            }
        }

        return result;
    }

    /// <summary>
    /// Fast pre-check used when starting an automated operation: returns false when an
    /// insert/attach operation has no compatible organ/limb available in the machine storage
    /// (<paramref name="itemSource"/>), so the autodoc fails immediately instead of running
    /// the incision/retract steps only to abort at the main step.
    /// </summary>
    public bool HasAutomatedItemForOperation(EntityUid patient, string operationId, EntityUid itemSource, EntityUid? preferredItem)
    {
        if (Deleted(patient) || Deleted(itemSource) || !TryComp<BodyComponent>(patient, out var body))
            return false;

        // A pending-cautery operation only has its final Cautery step left; it never needs an item.
        if (_pendingCautery.ContainsKey((patient, operationId)))
            return true;

        OperationDef? match = null;
        foreach (var def in BuildOperationDefs(patient, body))
        {
            if (def.Id == operationId)
            {
                match = def;
                break;
            }
        }

        if (match == null)
            return false;

        if (match.Kind == SurgeryOperationKind.InsertOrgan)
        {
            if (preferredItem is { } preferred
                && IsPreferredItemAvailable(preferred, itemSource, itemSource)
                && HasComp<OrganComponent>(preferred)
                && IsSlotCompatible(match.SlotId, match.OrganProtoId, preferred))
            {
                return true;
            }

            return FindOrganInContainers(itemSource, match.SlotId, match.OrganProtoId) != null;
        }

        if (match.Kind == SurgeryOperationKind.AttachPart)
        {
            if (match.ExpectedPartType is not { } expectedType || match.ExpectedSymmetry is not { } expectedSymmetry)
                return false;

            if (preferredItem is { } preferred
                && IsPreferredItemAvailable(preferred, itemSource, itemSource)
                && TryComp<BodyPartComponent>(preferred, out var preferredPart)
                && preferredPart.PartType == expectedType
                && preferredPart.Symmetry == expectedSymmetry)
            {
                return true;
            }

            return FindBodyPartInContainers(itemSource, expectedType, expectedSymmetry) != null;
        }

        // Extract/amputate do not need an item loaded into storage.
        return true;
    }

    /// <summary>Drops stale step progress for an operation (keeps pending-cautery bookkeeping).</summary>
    public void ClearAutomatedProgress(EntityUid patient, string operationId)
    {
        _progress.Remove((patient, operationId));
    }

    private static string GetToolLocKey(SurgeryToolKind kind)
    {
        return kind switch
        {
            SurgeryToolKind.Scalpel => "surgery-tool-scalpel",
            SurgeryToolKind.Retractor => "surgery-tool-retractor",
            SurgeryToolKind.Hemostat => "surgery-tool-hemostat",
            SurgeryToolKind.Cautery => "surgery-tool-cautery",
            SurgeryToolKind.Saw => "surgery-tool-saw",
            SurgeryToolKind.Drill => "surgery-tool-drill",
            _ => "surgery-tool-scalpel"
        };
    }

    #endregion
}
