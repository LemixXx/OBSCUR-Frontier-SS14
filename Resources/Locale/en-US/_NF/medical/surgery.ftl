surgery-verb-open = Surgery
surgery-window-title = Surgery

surgery-ui-no-patient = No patient is buckled to this table. Buckle a patient to the operating table to begin.
surgery-ui-patient = Patient: { $name }
surgery-ui-step-label = Step { $current }/{ $total }: { $name }
surgery-ui-tool = Tool: { $tool }
surgery-ui-perform-step = Perform step
surgery-ui-completed = Completed
surgery-ui-no-operations = No available operations.

surgery-op-extract-organ = Extract: { $organ }
surgery-op-insert-organ = Implant: { $organ }
surgery-op-amputate = Amputate: { $part }

surgery-step-incision = Make incision
surgery-step-retract = Retract incision
surgery-step-extract-organ = Extract organ
surgery-step-insert-organ = Implant organ
surgery-step-saw = Saw through bone
surgery-step-cauterize = Cauterize

surgery-tool-scalpel = Scalpel
surgery-tool-retractor = Retractor
surgery-tool-hemostat = Hemostat
surgery-tool-cautery = Cautery
surgery-tool-saw = Saw
surgery-tool-drill = Drill

surgery-popup-self = You cannot perform surgery on yourself.
surgery-popup-table-required = Surgery must be performed on an operating table. Buckle the patient to an operating table first.
surgery-popup-not-buckled = The patient must be buckled to an operating table before surgery.
surgery-popup-tool-required = Hold the required tool in your active hand: { $tool }.
surgery-popup-cancelled = Surgery interrupted.
surgery-popup-operation-unavailable = This operation is no longer available.
surgery-popup-operation-done = Operation completed.
surgery-popup-organ-removed = You carefully remove the { $organ }.
surgery-popup-organ-inserted = You implant the { $organ }.
surgery-popup-organ-invalid = You need the correct organ in your other hand: { $organ }.
surgery-popup-part-amputated = The { $part } is amputated.
surgery-popup-cannot-amputate = This part cannot be amputated.
surgery-popup-no-organ-container = There is no organ in this slot anymore.
surgery-popup-no-limb-in-hand = Hold a matching limb in your other hand: { $part }.
surgery-popup-limb-wrong = The limb in your hand does not fit this slot: { $part }.
surgery-popup-limb-slot-occupied = This slot is already occupied.
surgery-popup-limb-attach-failed = Failed to attach the limb.
surgery-popup-limb-attached = You attach the { $part }.

surgery-op-attach-limb = Attach limb: { $part }
surgery-step-attach-limb = Attach limb

surgery-part-limb = limb
surgery-part-arm = arm
surgery-part-hand = hand
surgery-part-leg = leg
surgery-part-foot = foot
surgery-part-left-arm = left arm
surgery-part-right-arm = right arm
surgery-part-left-hand = left hand
surgery-part-right-hand = right hand
surgery-part-left-leg = left leg
surgery-part-right-leg = right leg
surgery-part-left-foot = left foot
surgery-part-right-foot = right foot

ent-LeftArmCyber = left cybernetic arm
    .desc = A cybernetic left arm. Can be surgically attached to a patient missing a left arm.
ent-RightArmCyber = right cybernetic arm
    .desc = A cybernetic right arm. Can be surgically attached to a patient missing a right arm.
ent-LeftHandCyber = left cybernetic hand
    .desc = A cybernetic left hand. Can be surgically attached to a patient missing a left hand.
ent-RightHandCyber = right cybernetic hand
    .desc = A cybernetic right hand. Can be surgically attached to a patient missing a right hand.
ent-LeftLegCyber = left cybernetic leg
    .desc = A cybernetic left leg. Can be surgically attached to a patient missing a left leg.
ent-RightLegCyber = right cybernetic leg
    .desc = A cybernetic right leg. Can be surgically attached to a patient missing a right leg.
ent-LeftFootCyber = left cybernetic foot
    .desc = A cybernetic left foot. Can be surgically attached to a patient missing a left foot.
ent-RightFootCyber = right cybernetic foot
    .desc = A cybernetic right foot. Can be surgically attached to a patient missing a right foot.

ent-CyberEyes = cybernetic eyes
    .desc = Cybernetic eyeballs with integrated night-vision optics. The wearer sees clearly in darkness.
ent-CyberHeart = cybernetic heart
    .desc = A reinforced cybernetic heart with stronger pumps. Metabolizes medicine and other chemicals faster than an organic heart.
ent-CyberLungs = cybernetic lungs
    .desc = Filtration-grade cybernetic lungs. They extract oxygen from the air noticeably faster than organic lungs, but you still need air to breathe.
ent-CyberStomach = cybernetic stomach
    .desc = An expanded cybernetic stomach with a larger internal reservoir and faster digestion.
ent-CyberLiver = cybernetic liver
    .desc = A cybernetic liver with industrial-grade toxin filters. Breaks down alcohol and other chemicals much faster than an organic liver.
ent-CyberKidneys = cybernetic kidneys
    .desc = Cybernetic kidneys tuned for filtration. They flush poisons and narcotics out of the bloodstream far faster than organic kidneys.
surgery-slot-subdermal = subdermal armor
surgery-slot-cns = central nervous system
surgery-slot-armimplant = arm implant
surgery-slot-chip = neural chip

ent-OrganSharkLungs = space shark lungs
    .desc = The lungs of a space shark. Whoever carries them never suffocates and does not need to breathe at all - but vacuum pressure and cold will still kill them.

ent-AutodocMachine = autodoc
    .desc = Automated surgical machine. Buckle a patient in, load organs or limbs into the internal storage, click a body part or organ on the scheme and press start. Needs power. The patient may operate on themselves - except extracting their own brain.

autodoc-window-title = Autodoc
autodoc-verb-open = Autodoc

autodoc-ui-patient = Patient: { $name } ({ $power })
autodoc-ui-powered = powered
autodoc-ui-unpowered = no power
autodoc-ui-no-patient = No patient is buckled in. Buckle a patient to the autodoc to begin.
autodoc-ui-progress = Operation progress
autodoc-ui-idle = Idle. Pick an operation to start.
autodoc-ui-input = Input slot: { $items }
autodoc-ui-input-empty = Input slot is empty. Load an organ or limb to implant there.
autodoc-ui-start = Start operation
autodoc-ui-stop = Stop
autodoc-ui-running = Running...
autodoc-ui-completed = Completed
autodoc-ui-no-operations = No available operations.
autodoc-ui-buckle-patient = Buckle a patient to the autodoc to see operations.

autodoc-status-running = Performing: { $operation }
autodoc-status-running-running = Performing: { $operation }
autodoc-status-no-power = No power.
autodoc-status-stopped = Stopped by operator.
autodoc-status-done = Completed: { $operation }
autodoc-status-failed = Operation failed or became unavailable. Check that the needed organ/limb is loaded in the input slot.
autodoc-status-patient-gone = Patient is no longer buckled in.

autodoc-popup-busy = The autodoc is already performing an operation.
autodoc-popup-no-patient = No patient is buckled to the autodoc.
autodoc-popup-self = You cannot operate on yourself.
autodoc-popup-no-power = The autodoc has no power.
autodoc-popup-operation-unavailable = This operation is no longer available.
autodoc-popup-stopped = Autodoc stopped.
autodoc-popup-done = Operation completed.
autodoc-popup-done-patient = The autodoc finishes operating on you.
autodoc-popup-aborted-patient = The autodoc stops operating on you.
autodoc-popup-self-brain = You cannot extract your own brain.
autodoc-popup-missing-item = There is no suitable organ or limb for this operation in internal storage.
autodoc-popup-cannot-operate = You cannot operate the autodoc in this state.

surgery-part-head = head
surgery-part-torso = torso
surgery-popup-heart-removed = Your heart has been removed!
surgery-popup-brain-extracted = Your brain is extracted! Your mind now follows the brain - it can be implanted into a new body or put into an MMI.

autodoc-ui-body-scheme = Body
autodoc-ui-organs = Organs
autodoc-ui-organs-other = Other organs
autodoc-ui-storage = Internal storage
autodoc-ui-storage-empty = Storage is empty. Extract an organ - or load one by interacting with the machine - and it will appear here.
autodoc-ui-drag-hint = Click a limb to amputate it, a missing limb to sew a replacement in, or torso/head to view its organs. Click Extract to move an organ into storage; select a storage item, then click Implant on an empty slot to sew it in.
autodoc-ui-region-hint = Show organs: { $region }
autodoc-ui-amputate-part = Amputate: { $part }
autodoc-ui-attach-part = Sew in a replacement from storage: { $part }
autodoc-ui-part-missing = { $part } (missing)
autodoc-ui-no-organs = No organs in this region.
autodoc-ui-organ-empty = { $organ } (empty)
autodoc-ui-extract = Extract
autodoc-ui-extract-organ = Extract { $organ } into storage
autodoc-ui-implant = Implant
autodoc-ui-implant-organ = Implant { $organ } from storage
autodoc-ui-implant-selected = Implant the selected item: { $item }
autodoc-ui-eject = Eject
autodoc-ui-eject-item = Take out of storage: { $item }
autodoc-ui-select-storage-item = Select { $item } (then click Implant on an empty slot)
autodoc-ui-selected-storage = Selected: { $item }
autodoc-ui-no-storage-selected = No storage item selected.
