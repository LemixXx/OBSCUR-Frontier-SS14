using System;
using System.Linq;
using Content.Server._NF.Surgery;
using Content.Server.Bed;
using Content.Server.Buckle.Systems;
using Content.Server.Body.Components;
using Content.Shared._NF.Autodoc;
using Content.Shared._NF.Surgery;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Bed.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Prototypes;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage;
using Content.Shared.Hands.Components;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Server.Power.Components;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._NF.Autodoc;

/// <summary>
/// Server-side Autodoc: runs one queued surgery operation at a time on the buckled patient,
/// stepping through the same operation definitions as the manual surgery UI
/// (<see cref="SurgerySystem.TryAutomatedStep"/>). The machine's internal storage (its input
/// slot container) holds organs/limbs to implant and receives extracted organs/amputated parts;
/// brains are dropped next to the machine instead, because the patient's mind follows the brain.
/// The operator may be the patient themselves (self-operation is allowed), with one exception:
/// nobody may extract their own brain through the autodoc.
/// </summary>
public sealed partial class AutodocSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SurgerySystem _surgery = default!;
    [Dependency] private SleepingSystem _sleeping = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;

    private sealed class ActiveJob
    {
        public required EntityUid Patient;
        public required string OperationId;
        public required string OperationName;
        public required EntityUid Actor;
        public EntityUid? PreferredItem;
        public bool SedatedByUs;
        public float Elapsed;
        public float CurrentDelay = 1f;
    }

    private readonly Dictionary<EntityUid, ActiveJob> _jobs = new();
    private readonly Dictionary<EntityUid, string> _statusKeys = new();
    private readonly Dictionary<EntityUid, List<string>> _logLines = new();
    private readonly Dictionary<EntityUid, int> _operationsDone = new();
    private float _uiTimer;

    /// <summary>Action replacing the inherited bed "Sleep" action for the buckled patient.</summary>
    public static readonly EntProtoId OpenUiActionId = "AutodocOpenUIAction";

    private const float UiRefreshInterval = 0.25f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AutodocComponent, GetVerbsEvent<InteractionVerb>>(OnVerb);

        // Capsule lid + patient actions. Strapped runs after the bed system so the inherited
        // "Sleep" action (granted on strap by HealOnBuckle) can be taken away again.
        SubscribeLocalEvent<AutodocComponent, StrappedEvent>(OnStrapped, after: new[] { typeof(BedSystem) });
        SubscribeLocalEvent<AutodocComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<AutodocComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ActionsContainerComponent, AutodocOpenActionEvent>(OnOpenAction);

        // Left click with an empty hand opens the autodoc UI instead of buckling the user
        // like a bed (the parent OperatingTable/Bed Strap would otherwise do it first).
        SubscribeLocalEvent<AutodocComponent, InteractHandEvent>(OnInteractHand, before: new[] { typeof(BuckleSystem) });

        // Clicking the machine with an organ/limb in hand stores it in the internal storage.
        SubscribeLocalEvent<AutodocComponent, InteractUsingEvent>(OnInteractUsing);

        Subs.BuiEvents<AutodocComponent>(AutodocUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<AutodocStartMessage>(OnStartMessage);
            subs.Event<AutodocStopMessage>(OnStopMessage);
            subs.Event<AutodocEjectItemMessage>(OnEjectItemMessage);
            subs.Event<AutodocStoreHeldMessage>(OnStoreHeldMessage);
        });
    }

    public override void Update(float frameTime)
    {
        // Advance running programs.
        if (_jobs.Count > 0)
        {
            foreach (var (machineUid, job) in _jobs.ToArray())
            {
                if (Deleted(machineUid) || !TryComp<AutodocComponent>(machineUid, out var comp))
                {
                    _jobs.Remove(machineUid);
                    continue;
                }

                job.Elapsed += frameTime;
                if (job.Elapsed < job.CurrentDelay)
                    continue;

                StepJob(machineUid, comp, job);
            }
        }

        // Refresh open windows (progress bar needs frequent updates).
        _uiTimer += frameTime;
        if (_uiTimer < UiRefreshInterval)
            return;
        _uiTimer = 0f;

        var query = EntityQueryEnumerator<AutodocComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!_ui.GetActors(uid, AutodocUiKey.Key).Any())
                continue;

            RefreshUi(uid, comp);
        }
    }

    private void OnVerb(Entity<AutodocComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        var machineUid = ent.Owner;

        // A patient sealed inside the closed capsule is buckled in and normally cannot interact,
        // but must still be able to open the UI from the action menu (they also get the
        // AutodocOpenUIAction action; see OnStrapped). For everyone else the usual access and
        // interaction checks apply.
        var isPatientInside = IsBuckledPatient(machineUid, user);
        if (!args.CanAccess || (!args.CanInteract && !isPatientInside))
            return;

        // Self-operation is allowed: a patient buckled into the autodoc may open it and operate
        // on themselves (the single exception is extracting their own brain, enforced server-side
        // when an operation is started).
        var verb = new InteractionVerb
        {
            Text = Loc.GetString("autodoc-verb-open"),
            Act = () => _ui.OpenUi(machineUid, AutodocUiKey.Key, user)
        };
        args.Verbs.Add(verb);
    }

    private void OnMapInit(Entity<AutodocComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.OpenUiAction is { } action && Deleted(action))
            ent.Comp.OpenUiAction = null;
        UpdateLidAppearance(ent.Owner, ent.Comp);
    }

    private void OnStrapped(Entity<AutodocComponent> ent, ref StrappedEvent args)
    {
        var machineUid = ent.Owner;
        var patient = args.Buckle.Owner;

        // The patient sinks into the closed capsule instead of lying on top of the bed.
        ent.Comp.LidClosed = true;
        Dirty(machineUid, ent.Comp);
        UpdateLidAppearance(machineUid, ent.Comp);

        // The autodoc is not a bed: take away the inherited HealOnBuckle "Sleep" action
        // (granted to the patient by the bed system on strap) ...
        if (TryComp<HealOnBuckleComponent>(machineUid, out var healOnBuckle)
            && healOnBuckle.SleepAction is { } sleepAction
            && TryComp<ActionComponent>(sleepAction, out var sleepActionComp)
            && sleepActionComp.AttachedEntity == patient)
        {
            _actions.RemoveAction(patient, sleepAction);
        }

        // ... and grant the action to open this UI from inside the capsule instead.
        if (ent.Comp.OpenUiAction is { } staleAction && Deleted(staleAction))
            ent.Comp.OpenUiAction = null;
        _actions.AddAction(patient, ref ent.Comp.OpenUiAction, OpenUiActionId, machineUid);
        Dirty(machineUid, ent.Comp);
    }

    private void OnUnstrapped(Entity<AutodocComponent> ent, ref UnstrappedEvent args)
    {
        ent.Comp.LidClosed = false;
        Dirty(ent.Owner, ent.Comp);
        UpdateLidAppearance(ent.Owner, ent.Comp);

        if (ent.Comp.OpenUiAction is { } openAction)
        {
            if (Exists(openAction)
                && TryComp<ActionComponent>(openAction, out var openActionComp)
                && openActionComp.AttachedEntity == args.Buckle.Owner)
            {
                _actions.RemoveAction(args.Buckle.Owner, openAction);
            }
            else if (Deleted(openAction))
            {
                ent.Comp.OpenUiAction = null;
            }

            Dirty(ent.Owner, ent.Comp);
        }
    }

    private void OnOpenAction(Entity<ActionsContainerComponent> ent, ref AutodocOpenActionEvent args)
    {
        // The action container is the machine itself (see OnStrapped); fall back to wherever
        // the performer is buckled if the container does not resolve to an autodoc.
        var machineUid = args.Action.Comp.Container;
        if (!HasComp<AutodocComponent>(machineUid)
            && TryComp<BuckleComponent>(args.Performer, out var buckle)
            && buckle.BuckledTo is { } buckledTo
            && HasComp<AutodocComponent>(buckledTo))
        {
            machineUid = buckledTo;
        }

        if (machineUid is not { } machine || !HasComp<AutodocComponent>(machine))
            return;

        _ui.TryOpenUi(machine, AutodocUiKey.Key, args.Performer);
        args.Handled = true;
    }

    private void UpdateLidAppearance(EntityUid machineUid, AutodocComponent comp)
    {
        if (TryComp<AppearanceComponent>(machineUid, out var appearance))
            _appearance.SetData(machineUid, AutodocVisuals.LidClosed, comp.LidClosed, appearance);
    }

    private bool IsBuckledPatient(EntityUid machineUid, EntityUid user)
    {
        return TryComp<BuckleComponent>(user, out var buckle)
               && buckle.BuckledTo == machineUid;
    }

    #region BUI messages

    private void OnUiOpened(Entity<AutodocComponent> ent, ref BoundUIOpenedEvent args)
    {
        RefreshUi(ent.Owner, ent.Comp, force: true);
    }

    private void OnStartMessage(Entity<AutodocComponent> ent, ref AutodocStartMessage args)
    {
        var machineUid = ent.Owner;
        var actor = args.Actor;

        if (!Exists(actor))
            return;

        Log.Info($"Autodoc start request: machine={ToPrettyString(machineUid)} actor={ToPrettyString(actor)} op='{args.OperationId}'");

        if (_jobs.ContainsKey(machineUid))
        {
            Popup(actor, "autodoc-popup-busy");
            return;
        }

        var patient = GetPatient(machineUid);
        if (patient == null)
        {
            Popup(actor, "autodoc-popup-no-patient");
            return;
        }

        // The operator must be alive, except a patient operating on themselves: removing their
        // own heart puts them into Critical, and they must still be able to implant a new one.
        var isSelf = actor == patient.Value;
        // Entities without a MobState (admin observers/ghosts) are allowed to drive the
        // machine; ordinary mobs must be alive (or the patient themselves, who may be
        // Critical after losing an organ like the heart).
        if (TryComp<MobStateComponent>(actor, out _))
        {
            if (isSelf)
            {
                if (_mobState.IsDead(actor))
                    return;
            }
            else if (!_mobState.IsAlive(actor))
            {
                Log.Info($"Autodoc start rejected for {ToPrettyString(actor)}: actor is not alive");
                Popup(actor, "autodoc-popup-cannot-operate");
                return;
            }
        }

        // Self-operation is allowed, except extracting your own brain: the mind follows the
        // brain item, so pulling your own brain out would detach you from the body mid-operation
        // and leave the machine running on a mindless body.
        if (isSelf && IsBrainExtraction(args.OperationId))
        {
            Popup(actor, "autodoc-popup-self-brain");
            return;
        }

        if (!IsPowered(machineUid))
        {
            Popup(actor, "autodoc-popup-no-power");
            SetStatus(machineUid, "autodoc-status-no-power");
            RefreshUi(machineUid, ent.Comp, force: true);
            return;
        }

        var operations = _surgery.GetOperationInfos(machineUid);
        var requestedOperationId = args.OperationId;
        var operation = operations.FirstOrDefault(o => o.Id == requestedOperationId);
        if (operation == null || operation.NextStep >= operation.Steps.Count)
        {
            Popup(actor, "autodoc-popup-operation-unavailable");
            return;
        }

        // Optional preferred storage item picked in the UI (exact organ/limb to implant).
        EntityUid? preferredItem = null;
        if (args.ItemEntity is { } itemNetEntity
            && TryGetEntity(itemNetEntity, out var itemUid)
            && _containers.TryGetContainingContainer(machineUid, itemUid.Value, out var containing)
            && containing.ID == ent.Comp.ItemSlotId)
        {
            preferredItem = itemUid;
        }

        // Fail fast for insert/attach when storage does not contain a compatible organ/limb;
        // otherwise the incision and retract steps would run and abort at the main step.
        if (!_surgery.HasAutomatedItemForOperation(patient.Value, operation.Id, machineUid, preferredItem))
        {
            Log.Info($"Autodoc start rejected: missing item for {operation.Id} on {ToPrettyString(machineUid)}");
            Popup(actor, "autodoc-popup-missing-item");
            return;
        }

        // Fresh run from the first step (a pending-cautery operation still resumes at its last step).
        _surgery.ClearAutomatedProgress(patient.Value, operation.Id);

        // Anesthesia: put the buckled patient to sleep (best effort - buckle still immobilizes).
        // Self-operating patients are not put to sleep - they have to stay awake to run the UI.
        var sedated = false;
        if (!isSelf && _mobState.IsAlive(patient.Value))
            sedated = _sleeping.TrySleeping(patient.Value);

        var job = new ActiveJob
        {
            Patient = patient.Value,
            OperationId = operation.Id,
            OperationName = operation.Name,
            Actor = actor,
            PreferredItem = preferredItem,
            SedatedByUs = sedated,
            Elapsed = 0f,
            CurrentDelay = GetStepDelay(machineUid, ent.Comp, operation)
        };
        _jobs[machineUid] = job;
        Log.Info($"Autodoc job started: machine={ToPrettyString(machineUid)} patient={ToPrettyString(patient.Value)} actor={ToPrettyString(actor)} op={operation.Id}");
        AddLog(machineUid, "autodoc-hud2-log-started", ("operation", operation.Name));
        SetStatus(machineUid, "autodoc-status-running", ("operation", operation.Name));
        _audio.PlayPvs(new Robust.Shared.Audio.SoundPathSpecifier("/Audio/Items/drill_hit.ogg"), machineUid);

        RefreshUi(machineUid, ent.Comp, force: true);
    }

    private void OnStopMessage(Entity<AutodocComponent> ent, ref AutodocStopMessage args)
    {
        if (!_jobs.Remove(ent.Owner, out var job))
            return;

        if (!Deleted(job.Patient))
            _surgery.ClearAutomatedProgress(job.Patient, job.OperationId);
        WakePatientIfSedated(job);
        SetStatus(ent.Owner, "autodoc-status-stopped");
        Popup(job.Actor, "autodoc-popup-stopped");
        RefreshUi(ent.Owner, ent.Comp, force: true);
    }

    private void OnEjectItemMessage(Entity<AutodocComponent> ent, ref AutodocEjectItemMessage args)
    {
        var machineUid = ent.Owner;

        if (args.ItemEntity is not { } itemNetEntity
            || !TryGetEntity(itemNetEntity, out var itemUid)
            || !_containers.TryGetContainingContainer(machineUid, itemUid.Value, out var container)
            || container.ID != ent.Comp.ItemSlotId)
            return;

        if (_jobs.ContainsKey(machineUid))
        {
            Popup(args.Actor, "autodoc-popup-busy");
            return;
        }

        var item = itemUid.Value;
        var itemName = Identity.Name(item, EntityManager);
        if (!_containers.Remove(item, container))
            return;

        _transform.AttachToGridOrMap(item);
        if (TryComp<TransformComponent>(item, out var itemXform)
            && TryComp<TransformComponent>(machineUid, out var machineXform))
        {
            _transform.DropNextTo((item, itemXform), (machineUid, machineXform));
        }

        AddLog(machineUid, "autodoc-hud2-log-ejected", ("item", itemName));
        RefreshUi(machineUid, ent.Comp, force: true);
    }

    private void OnStoreHeldMessage(Entity<AutodocComponent> ent, ref AutodocStoreHeldMessage args)
    {
        var machineUid = ent.Owner;
        var actor = args.Actor;

        if (!Exists(actor) || _jobs.ContainsKey(machineUid))
        {
            if (_jobs.ContainsKey(machineUid))
                Popup(actor, "autodoc-popup-busy");
            return;
        }

        if (!_hands.TryGetActiveItem(actor, out var heldItem) || heldItem is not { } item)
        {
            Popup(actor, "autodoc-hud2-popup-nothing-held");
            return;
        }

        if (TryStoreHeldItem(machineUid, ent.Comp, actor, item, out var reasonKey))
            Popup(actor, reasonKey, ("item", Identity.Name(item, EntityManager)));
        else
            Popup(actor, reasonKey);
    }

    private void OnInteractHand(Entity<AutodocComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        var user = args.User;
        if (!Exists(user))
            return;

        Log.Info($"Autodoc LMB open UI: machine={ToPrettyString(ent.Owner)} user={ToPrettyString(user)}");
        _ui.OpenUi(ent.Owner, AutodocUiKey.Key, user);
        args.Handled = true;
    }

    private void OnInteractUsing(Entity<AutodocComponent> ent, ref InteractUsingEvent args)
    {
        // Brains are explained and refused explicitly; other non-storable items fall through
        // to the machine's other interactions (buckling, surgery verbs, ...).
        if (HasComp<BrainComponent>(args.Used))
        {
            args.Handled = true;
            Popup(args.User, "autodoc-hud2-popup-brain-refused");
            return;
        }

        if (!IsStorableItem(args.Used, out _))
            return;

        args.Handled = true;
        var machineUid = ent.Owner;

        if (_jobs.ContainsKey(machineUid))
        {
            Popup(args.User, "autodoc-popup-busy");
            return;
        }

        if (!TryStoreHeldItem(machineUid, ent.Comp, args.User, args.Used, out var reasonKey))
        {
            Popup(args.User, reasonKey);
            return;
        }

        Popup(args.User, "autodoc-hud2-popup-stored", ("item", Identity.Name(args.Used, EntityManager)));
    }

    /// <summary>
    /// Moves an item held by <paramref name="actor"/> into the internal storage, validating item
    /// kind (organs/body parts only, never brains), hand ownership and storage capacity.
    /// Returns true on success; <paramref name="reasonKey"/> is then the success popup key.
    /// </summary>
    private bool TryStoreHeldItem(EntityUid machineUid, AutodocComponent comp, EntityUid actor, EntityUid item, out string reasonKey)
    {
        reasonKey = "autodoc-hud2-popup-stored";

        if (!IsStorableItem(item, out var notStorableKey))
        {
            reasonKey = notStorableKey;
            return false;
        }

        if (!_containers.TryGetContainer(machineUid, comp.ItemSlotId, out var storage))
        {
            reasonKey = "autodoc-hud2-popup-no-storage";
            return false;
        }

        if (storage.Count >= Math.Max(0, comp.MaxStorageItems))
        {
            reasonKey = "autodoc-hud2-popup-storage-full";
            return false;
        }

        // The item must currently be held by the actor (active or any hand): never pull items
        // out of other containers, the floor or someone else's hands.
        if (!_containers.TryGetContainingContainer(actor, item, out var handContainer)
            || !_containers.Remove(item, handContainer))
        {
            reasonKey = "autodoc-hud2-popup-not-held";
            return false;
        }

        if (!_containers.Insert(item, storage))
        {
            // Never lose the item: hand it back or drop it next to the machine.
            if (!_hands.TryPickupAnyHand(actor, item))
                _transform.AttachToGridOrMap(item);
            reasonKey = "autodoc-hud2-popup-storage-full";
            return false;
        }

        AddLog(machineUid, "autodoc-hud2-log-stored", ("item", Identity.Name(item, EntityManager)));
        RefreshUi(machineUid, comp, force: true);
        return true;
    }

    /// <summary>
    /// Internal storage accepts organs and whole body parts (incl. cyberlimbs/implants, which are
    /// body parts or organs). Brains are refused: the mind follows the brain, so a stored brain
    /// would strand the player inside the machine's container - it belongs in an MMI/new body.
    /// </summary>
    private bool IsStorableItem(EntityUid item, out string reasonKey)
    {
        if (HasComp<BrainComponent>(item))
        {
            reasonKey = "autodoc-hud2-popup-brain-refused";
            return false;
        }

        if (HasComp<OrganComponent>(item) || HasComp<BodyPartComponent>(item))
        {
            reasonKey = string.Empty;
            return true;
        }

        reasonKey = "autodoc-hud2-popup-not-storable";
        return false;
    }

    #endregion

    #region Job stepping

    private void StepJob(EntityUid machineUid, AutodocComponent comp, ActiveJob job)
    {
        // Validate machine/patient still usable.
        if (!IsPowered(machineUid))
        {
            AbortJob(machineUid, job, "autodoc-status-no-power");
            return;
        }

        if (Deleted(job.Patient) || GetPatient(machineUid) != job.Patient)
        {
            AbortJob(machineUid, job, "autodoc-status-patient-gone");
            return;
        }

        // Keep the patient sedated between steps (best effort), unless they are operating on
        // themselves and need to stay awake to drive the machine.
        if (job.Actor != job.Patient && _mobState.IsAlive(job.Patient) && _sleeping.TrySleeping(job.Patient))
            job.SedatedByUs = true;

        bool success;
        bool completed;
        try
        {
            success = _surgery.TryAutomatedStep(machineUid, job.Patient, job.OperationId, machineUid, out completed, job.PreferredItem);
        }
        catch (Exception e)
        {
            Log.Error($"Autodoc operation '{job.OperationId}' on {ToPrettyString(machineUid)} threw: {e}");
            AbortJob(machineUid, job, "autodoc-status-failed");
            return;
        }

        if (!success)
        {
            AbortJob(machineUid, job, "autodoc-status-failed");
            return;
        }

        job.Elapsed = 0f;

        if (completed)
        {
            _jobs.Remove(machineUid);
            WakePatientIfSedated(job);
            _operationsDone[machineUid] = _operationsDone.GetValueOrDefault(machineUid) + 1;
            AddLog(machineUid, "autodoc-hud2-log-done", ("operation", job.OperationName));
            SetStatus(machineUid, "autodoc-status-done", ("operation", job.OperationName));
            Popup(job.Patient, "autodoc-popup-done-patient");
            Popup(job.Actor, "autodoc-popup-done");
            _audio.PlayPvs(new Robust.Shared.Audio.SoundPathSpecifier("/Audio/Effects/lightburn.ogg"), job.Patient);
            RefreshUi(machineUid, comp, force: true);
            return;
        }

        // Schedule the next step's delay.
        var operations = _surgery.GetOperationInfos(machineUid);
        var operation = operations.FirstOrDefault(o => o.Id == job.OperationId);
        if (operation == null || operation.NextStep >= operation.Steps.Count)
        {
            // Operation finished transforming (e.g. pending-cautery handled above normally);
            // treat a vanished operation as aborted unless completed flag said otherwise.
            AbortJob(machineUid, job, "autodoc-status-failed");
            return;
        }

        job.CurrentDelay = GetStepDelay(machineUid, comp, operation);
        RefreshUi(machineUid, comp, force: true);
    }

    private void AbortJob(EntityUid machineUid, ActiveJob job, string statusKey)
    {
        _jobs.Remove(machineUid);
        Log.Info($"Autodoc job aborted: machine={ToPrettyString(machineUid)} patient={ToPrettyString(job.Patient)} op={job.OperationId} status={statusKey}");
        if (!Deleted(job.Patient))
            _surgery.ClearAutomatedProgress(job.Patient, job.OperationId);
        WakePatientIfSedated(job);
        AddLog(machineUid, "autodoc-hud2-log-aborted", ("operation", job.OperationName));
        SetStatus(machineUid, statusKey);
        Popup(job.Actor, statusKey);
        if (Exists(job.Patient))
            Popup(job.Patient, "autodoc-popup-aborted-patient");

        if (TryComp<AutodocComponent>(machineUid, out var comp))
            RefreshUi(machineUid, comp, force: true);
    }

    private void WakePatientIfSedated(ActiveJob job)
    {
        if (job.SedatedByUs && Exists(job.Patient))
            _sleeping.TryWaking(job.Patient, force: true);
    }

    private float GetStepDelay(EntityUid machineUid, AutodocComponent comp, SurgeryOperationInfo operation)
    {
        var nextStep = Math.Clamp(operation.NextStep, 0, operation.Steps.Count - 1);
        var manualDelay = operation.Steps.Count > 0 ? operation.Steps[nextStep].Delay : 0f;
        return Math.Max(comp.MinStepSeconds, manualDelay * comp.StepDelayMultiplier);
    }

    #endregion

    #region State / UI

    private AutodocBuiState BuildState(EntityUid machineUid, AutodocComponent comp)
    {
        var patient = GetPatient(machineUid);
        var operations = patient != null
            ? _surgery.GetOperationInfos(machineUid)
            : new List<SurgeryOperationInfo>();

        _jobs.TryGetValue(machineUid, out var job);
        var stepProgress = 0f;
        var activeNextStep = -1;
        var activeStepCount = 0;
        string? activeName = null;
        if (job != null)
        {
            stepProgress = job.CurrentDelay > 0f ? Math.Clamp(job.Elapsed / job.CurrentDelay, 0f, 1f) : 0f;
            activeName = job.OperationName;
            var current = operations.FirstOrDefault(o => o.Id == job.OperationId);
            if (current != null)
            {
                activeNextStep = current.NextStep;
                activeStepCount = current.Steps.Count;
            }
        }

        var state = new AutodocBuiState(
            hasPatient: patient != null,
            powered: IsPowered(machineUid),
            patientName: patient != null ? Identity.Name(patient.Value, EntityManager) : null,
            patientEntity: patient != null ? GetNetEntity(patient.Value) : null,
            active: job != null,
            activeOperationId: job?.OperationId,
            activeOperationName: activeName,
            stepProgress: stepProgress,
            activeNextStep: activeNextStep,
            activeStepCount: activeStepCount,
            statusText: _statusKeys.TryGetValue(machineUid, out var statusText) ? statusText : null,
            inputItems: GetInputItemNames(machineUid, comp),
            operations: operations);

        if (patient != null)
        {
            state.BodyParts = BuildBodyParts(patient.Value, operations);
            state.Organs = BuildOrgans(patient.Value, operations);
            state.PatientMeta = GetPatientMeta(patient.Value);
            state.PatientSleeping = HasComp<SleepingComponent>(patient.Value);
        }

        state.StorageItems = BuildStorageItems(machineUid, comp, patient);
        state.StorageCapacity = Math.Max(0, comp.MaxStorageItems);
        state.OperationsDone = _operationsDone.GetValueOrDefault(machineUid);
        if (_logLines.TryGetValue(machineUid, out var logLines))
            state.LogLines = new List<string>(logLines);

        return state;
    }

    /// <summary>Indexes operation ids (see SurgerySystem.BuildOperationDefs) by kind and target.</summary>
    private sealed class OperationIndex
    {
        public readonly Dictionary<(string PartUid, string SlotId), string> ExtractByPartSlot = new();
        public readonly Dictionary<(string PartUid, string SlotId), string> InsertByPartSlot = new();
        public readonly Dictionary<string, string> AmputateByPart = new();
        public readonly Dictionary<(string ParentUid, string SlotId), string> AttachByParentSlot = new();

        public static OperationIndex Build(List<SurgeryOperationInfo> operations)
        {
            var index = new OperationIndex();
            foreach (var operation in operations)
            {
                // Prefer the structured metadata; fall back to parsing the id for older states.
                var kind = operation.Kind;
                var part = operation.PartId;
                var slot = operation.SlotId;
                if (string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(part))
                {
                    var parts = operation.Id.Split(':');
                    if (parts.Length < 2)
                        continue;
                    kind = parts[0];
                    part = parts[1];
                    if (slot == null && parts.Length >= 3)
                        slot = parts[2];
                }

                switch (kind)
                {
                    case "extract" when slot != null:
                        index.ExtractByPartSlot[(part, slot)] = operation.Id;
                        break;
                    case "insert" when slot != null:
                        index.InsertByPartSlot[(part, slot)] = operation.Id;
                        break;
                    case "amputate":
                        index.AmputateByPart[part] = operation.Id;
                        break;
                    case "attach" when slot != null:
                        index.AttachByParentSlot[(part, slot)] = operation.Id;
                        break;
                }
            }

            return index;
        }
    }

    private List<AutodocBodyPartInfo> BuildBodyParts(EntityUid patient, List<SurgeryOperationInfo> operations)
    {
        var result = new List<AutodocBodyPartInfo>();
        if (!TryComp<BodyComponent>(patient, out var body))
            return result;

        var index = OperationIndex.Build(operations);
        var protoSlots = MapPrototypeSlots(patient, body);

        foreach (var (partUid, part) in _body.GetBodyChildren(patient, body).ToArray())
        {
            protoSlots.TryGetValue(partUid, out var slotId);
            index.AmputateByPart.TryGetValue(partUid.ToString(), out var amputateOp);

            var partType = part.PartType;
            var symmetry = part.Symmetry;
            result.Add(new AutodocBodyPartInfo(
                slotId ?? string.Empty,
                GetPartDisplayName(partUid, part, slotId),
                partType.ToString(),
                symmetry.ToString(),
                present: true,
                amputateOperationId: amputateOp,
                attachOperationId: null));

            // Missing limb slots on this (present) part: the surgery system generates an
            // "attach" operation for every empty limb slot, which is exactly what the scheme
            // needs to offer reattachment of a storage part.
            foreach (var (childSlotId, childSlot) in part.Children)
            {
                if (childSlot.Type is not (BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot))
                    continue;

                var containerId = SharedBodySystem.GetPartSlotContainerId(childSlotId);
                var occupied = _containers.TryGetContainer(partUid, containerId, out var container)
                               && container.ContainedEntities.Any(x => HasComp<BodyPartComponent>(x));
                if (occupied)
                    continue;

                if (!index.AttachByParentSlot.TryGetValue((partUid.ToString(), childSlotId), out var attachOp))
                    continue;

                result.Add(new AutodocBodyPartInfo(
                    childSlotId,
                    GetLimbSlotDisplayName(childSlot.Type, childSlotId),
                    childSlot.Type.ToString(),
                    GetSlotSide(childSlotId).ToString(),
                    present: false,
                    amputateOperationId: null,
                    attachOperationId: attachOp));
            }
        }

        return result;
    }

    private List<AutodocOrganSlotInfo> BuildOrgans(EntityUid patient, List<SurgeryOperationInfo> operations)
    {
        var result = new List<AutodocOrganSlotInfo>();
        if (!TryComp<BodyComponent>(patient, out var body))
            return result;

        var index = OperationIndex.Build(operations);
        var protoSlots = MapPrototypeSlots(patient, body);
        var bodyProto = GetBodyPrototype(body);
        var rootPartUid = _body.GetRootPartOrNull(patient, body)?.Entity;

        foreach (var (partUid, part) in _body.GetBodyChildren(patient, body).ToArray())
        {
            protoSlots.TryGetValue(partUid, out var protoSlotId);
            var region = GetOrganRegion(partUid, protoSlotId, rootPartUid, bodyProto);

            Dictionary<string, string> expectedOrgans = new();
            if (bodyProto != null
                && protoSlotId != null
                && bodyProto.Slots.TryGetValue(protoSlotId, out var protoSlot))
            {
                expectedOrgans = protoSlot.Organs;
            }

            var slotIds = new HashSet<string>(part.Organs.Keys);
            foreach (var expectedSlotId in expectedOrgans.Keys)
                slotIds.Add(expectedSlotId);

            foreach (var slotId in slotIds)
            {
                EntityUid? organUid = null;
                var containerId = SharedBodySystem.GetOrganContainerId(slotId);
                if (_containers.TryGetContainer(partUid, containerId, out var container))
                {
                    foreach (var contained in container.ContainedEntities)
                    {
                        if (HasComp<OrganComponent>(contained))
                        {
                            organUid = contained;
                            break;
                        }
                    }
                }

                var present = organUid != null;
                string name;
                if (organUid is { } presentOrgan)
                    name = Identity.Name(presentOrgan, EntityManager);
                else if (expectedOrgans.TryGetValue(slotId, out var expectedProto))
                    name = GetPrototypeDisplayName(expectedProto);
                else
                    name = GetSlotDisplayName(slotId);

                string? extractOp = null;
                string? insertOp = null;
                if (present)
                    index.ExtractByPartSlot.TryGetValue((partUid.ToString(), slotId), out extractOp);
                else
                    index.InsertByPartSlot.TryGetValue((partUid.ToString(), slotId), out insertOp);

                result.Add(new AutodocOrganSlotInfo(
                    slotId,
                    name,
                    region,
                    present,
                    organUid is { } netOrgan ? GetNetEntity(netOrgan) : null,
                    extractOp,
                    insertOp,
                    organUid is { } healthOrgan ? GetHealthPercent(healthOrgan) : -1f));
            }
        }

        return result;
    }

    private List<AutodocStorageItemInfo> BuildStorageItems(EntityUid machineUid, AutodocComponent comp, EntityUid? patient)
    {
        var result = new List<AutodocStorageItemInfo>();
        if (!_containers.TryGetContainer(machineUid, comp.ItemSlotId, out var container))
            return result;

        foreach (var contained in container.ContainedEntities)
        {
            string kind;
            if (HasComp<OrganComponent>(contained))
            {
                kind = "organ";
            }
            else if (TryComp<BodyPartComponent>(contained, out var part))
            {
                kind = $"part:{part.PartType}:{part.Symmetry}";
            }
            else
            {
                kind = "item";
            }

            var compatible = patient != null
                ? _surgery.GetCompatibleOperationsForItem(patient.Value, contained)
                : new List<string>();

            result.Add(new AutodocStorageItemInfo(
                GetNetEntity(contained),
                Identity.Name(contained, EntityManager),
                kind,
                GetHealthPercent(contained),
                compatible));
        }

        return result;
    }

    private void RefreshUi(EntityUid machineUid, AutodocComponent comp, bool force = false)
    {
        if (!_ui.HasUi(machineUid, AutodocUiKey.Key))
            return;

        _ui.SetUiState(machineUid, AutodocUiKey.Key, BuildState(machineUid, comp));
    }

    private List<string> GetInputItemNames(EntityUid machineUid, AutodocComponent comp)
    {
        var names = new List<string>();
        if (_containers.TryGetContainer(machineUid, comp.ItemSlotId, out var container))
        {
            foreach (var contained in container.ContainedEntities)
                names.Add(Identity.Name(contained, EntityManager));
        }

        return names;
    }

    private void SetStatus(EntityUid machineUid, string statusKey, params (string, object)[] args)
    {
        _statusKeys[machineUid] = args.Length > 0
            ? Loc.GetString(statusKey, args)
            : Loc.GetString(statusKey);
    }

    private void AddLog(EntityUid machineUid, string locKey, params (string, object)[] args)
    {
        if (!_logLines.TryGetValue(machineUid, out var lines))
        {
            lines = new List<string>();
            _logLines[machineUid] = lines;
        }
        lines.Add(args.Length > 0 ? Loc.GetString(locKey, args) : Loc.GetString(locKey));
        while (lines.Count > 12)
            lines.RemoveAt(0);
    }

    /// <summary>
    /// Organ/part health for the UI bars: 100 minus total damage (clamped), or -1 when the
    /// entity carries no DamageableComponent (no meaningful health value exists then).
    /// </summary>
    private float GetHealthPercent(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable))
            return -1f;

        return Math.Clamp(100f - (float)damageable.TotalDamage, 0f, 100f);
    }

    /// <summary>"Species · sex · age" from the patient's humanoid appearance, or null when unavailable.</summary>
    private string? GetPatientMeta(EntityUid patient)
    {
        if (!TryComp<HumanoidAppearanceComponent>(patient, out var appearance))
            return null;

        var species = _prototypeManager.TryIndex<SpeciesPrototype>(appearance.Species.ToString(), out var proto)
            ? Loc.GetString(proto.Name)
            : appearance.Species.ToString();
        var sexKey = appearance.Sex switch
        {
            Sex.Female => "autodoc-hud2-sex-female",
            Sex.Unsexed => "autodoc-hud2-sex-unsexed",
            _ => "autodoc-hud2-sex-male",
        };

        return Loc.GetString("autodoc-hud2-patient-meta",
            ("species", species),
            ("sex", Loc.GetString(sexKey)),
            ("age", appearance.Age));
    }

    #endregion

    #region Body scheme helpers

    /// <summary>
    /// Maps each body part entity to the slot id of the body prototype it was spawned from.
    /// Same walk as SurgerySystem.MapPrototypeSlots (species-agnostic: slot names vary).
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

    private BodyPrototype? GetBodyPrototype(BodyComponent body)
    {
        if (body.Prototype is { } protoId
            && _prototypeManager.TryIndex<BodyPrototype>(protoId.ToString(), out var indexed))
        {
            return indexed;
        }

        return null;
    }

    private string GetBodyPrototypeRoot(BodyComponent body)
    {
        return GetBodyPrototype(body)?.Root ?? string.Empty;
    }

    private string GetOrganRegion(EntityUid partUid, string? protoSlotId, EntityUid? rootPartUid, BodyPrototype? bodyProto)
    {
        var normalized = NormalizeSlot(protoSlotId ?? string.Empty);
        if (normalized.Contains("head"))
            return "head";

        if (partUid == rootPartUid
            || normalized.Contains("torso")
            || (bodyProto != null && protoSlotId == bodyProto.Root))
            return "torso";

        return string.IsNullOrEmpty(protoSlotId) ? "torso" : protoSlotId;
    }

    private string GetPartDisplayName(EntityUid partUid, BodyPartComponent part, string? protoSlotId)
    {
        var normalized = NormalizeSlot(protoSlotId ?? string.Empty);

        if (normalized.Contains("head") || part.PartType == BodyPartType.Head)
            return Loc.GetString("surgery-part-head");

        if (normalized.Contains("torso") || part.PartType == BodyPartType.Torso)
            return Loc.GetString("surgery-part-torso");

        if (part.PartType is BodyPartType.Arm or BodyPartType.Hand or BodyPartType.Leg or BodyPartType.Foot)
        {
            var side = part.Symmetry;
            if (side == BodyPartSymmetry.None && !string.IsNullOrEmpty(protoSlotId))
                side = GetSlotSide(protoSlotId);

            return GetLimbDisplayName(part.PartType, side);
        }

        var name = Identity.Name(partUid, EntityManager);
        return string.IsNullOrWhiteSpace(name) ? partUid.ToString() : name;
    }

    private string GetLimbSlotDisplayName(BodyPartType type, string slotId)
    {
        return GetLimbDisplayName(type, GetSlotSide(slotId));
    }

    private string GetLimbDisplayName(BodyPartType type, BodyPartSymmetry side)
    {
        var typeKey = type switch
        {
            BodyPartType.Arm => "arm",
            BodyPartType.Hand => "hand",
            BodyPartType.Leg => "leg",
            BodyPartType.Foot => "foot",
            _ => "limb"
        };

        var key = side switch
        {
            BodyPartSymmetry.Left => $"surgery-part-left-{typeKey}",
            BodyPartSymmetry.Right => $"surgery-part-right-{typeKey}",
            _ => $"surgery-part-{typeKey}"
        };

        return Loc.GetString(key);
    }

    private static BodyPartSymmetry GetSlotSide(string slotId)
    {
        var normalized = slotId.ToLowerInvariant();
        if (normalized.Contains("left"))
            return BodyPartSymmetry.Left;
        if (normalized.Contains("right"))
            return BodyPartSymmetry.Right;
        return BodyPartSymmetry.None;
    }

    private string GetSlotDisplayName(string slotId)
    {
        var locKey = $"surgery-slot-{slotId}";
        var localized = Loc.GetString(locKey);
        return localized != locKey ? localized : slotId;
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

    /// <summary>True for "extract:{partUid}:brain" operation ids (see SurgerySystem).</summary>
    private static bool IsBrainExtraction(string operationId)
    {
        var parts = operationId.Split(':');
        return parts.Length >= 3 && parts[0] == "extract" && parts[2] == "brain";
    }

    private static string NormalizeSlot(string slotId)
    {
        return slotId.ToLowerInvariant().Replace("_", string.Empty).Replace(" ", string.Empty);
    }

    #endregion

    #region Helpers

    private EntityUid? GetPatient(EntityUid machineUid)
    {
        if (!TryComp<StrapComponent>(machineUid, out var strap))
            return null;

        foreach (var candidate in strap.BuckledEntities.ToArray())
        {
            if (Deleted(candidate) || !HasComp<BodyComponent>(candidate))
                continue;

            if (TryComp<BuckleComponent>(candidate, out var buckle) && buckle.BuckledTo == machineUid)
                return candidate;
        }

        return null;
    }

    private bool IsPowered(EntityUid machineUid)
    {
        return !TryComp<ApcPowerReceiverComponent>(machineUid, out var receiver)
               || receiver.Powered
               || !receiver.NeedsPower;
    }

    private void Popup(EntityUid recipient, string locKey, params (string, object)[] args)
    {
        if (Deleted(recipient))
            return;

        _popup.PopupEntity(Loc.GetString(locKey, args), recipient, recipient, PopupType.Medium);
    }

    #endregion
}
