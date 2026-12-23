# OBSCUR autodoc window HUD (redesign): new keys only, existing autodoc keys live in
# _NF/medical/surgery.ftl and are reused where possible.

ent-AutodocOpenUIAction = Open autodoc
    .desc = Open the autodoc control panel.

autodoc-hud2-title = ■ AUTODOC
autodoc-hud2-close = Close the autodoc window
autodoc-hud2-chip-ok = Powered · Patient in chair
autodoc-hud2-chip-no-power = No power
autodoc-hud2-chip-no-patient = No patient in chair
autodoc-hud2-power-yes = powered
autodoc-hud2-power-no = unpowered
autodoc-hud2-conscious-sleep = asleep
autodoc-hud2-conscious-awake = awake
autodoc-hud2-patient = PATIENT
autodoc-hud2-patient-place = AUTODOC CHAIR
autodoc-hud2-patient-meta = { $species } · { $sex } · age: { $age }
autodoc-hud2-sex-male = Male
autodoc-hud2-sex-female = Female
autodoc-hud2-sex-none = None
autodoc-hud2-sex-unsexed = Unsexed
autodoc-hud2-no-patient-title = No patient in chair
autodoc-hud2-no-patient-meta = Buckle a patient into the autodoc to see operations.
autodoc-hud2-patient-chip = ● { $power } · Consciousness: { $conscious }
autodoc-hud2-state = State: { $state }
autodoc-hud2-state-idle = Idle
autodoc-hud2-operations = Operations: { $done }

autodoc-hud2-tab-organs = Body part organs
autodoc-hud2-tab-implants = Implants
autodoc-hud2-tab-journal = Operation log
autodoc-hud2-region-hint = Body part selected — click an organ to operate
autodoc-hud2-implants-hint = Patient implant and other organ slots
autodoc-hud2-journal-hint = Latest machine actions
autodoc-hud2-journal-empty = The log is empty. Started operations will appear here.
autodoc-hud2-no-implants = The patient has no implant slots.
autodoc-hud2-organs-other = Other organs and implants

autodoc-hud2-organ-health = Health: { $health }%
autodoc-hud2-organ-present = Organ installed
autodoc-hud2-organ-empty-sub = Empty slot — no organ
autodoc-hud2-extract-hint = Extract { $organ } into internal storage
autodoc-hud2-implant-hint = Implant { $organ } from internal storage
autodoc-hud2-implant-selected = Implant the selected item: { $item }

autodoc-hud2-reason-busy = An operation is running — wait for it to finish or stop it.
autodoc-hud2-reason-no-patient = No patient: buckle a patient into the autodoc.
autodoc-hud2-reason-no-power = The autodoc has no power.
autodoc-hud2-reason-op-unavailable = This operation is currently unavailable.
autodoc-hud2-reason-no-compatible = There is no suitable organ for this slot in internal storage.
autodoc-hud2-reason-no-organ-storage = There are no organs in internal storage: click the autodoc with an organ in hand, or extract one from the patient.
autodoc-hud2-reason-no-slot = There is no free matching body part or slot for this item.

autodoc-hud2-storage = INTERNAL STORAGE
autodoc-hud2-storage-empty-title = Storage is empty
autodoc-hud2-storage-empty-explain = Extracted organs and implants will appear here — they can be installed back or taken out. To store an item: click the autodoc while holding it.
autodoc-hud2-store-held = Store item from hand
autodoc-hud2-store-held-hint = Put the item in your active hand into internal storage. Only organs and body parts are accepted (never brains).
autodoc-hud2-install = Install
autodoc-hud2-take = Take out
autodoc-hud2-take-hint = Take { $item } out of storage (drops next to the autodoc)
autodoc-hud2-kind-organ = organ
autodoc-hud2-kind-part = body part
autodoc-hud2-kind-item = item
autodoc-hud2-kind-arm = arm
autodoc-hud2-kind-hand = hand
autodoc-hud2-kind-leg = leg
autodoc-hud2-kind-foot = foot
autodoc-hud2-kind-head = head
autodoc-hud2-kind-torso = torso
autodoc-hud2-side-left = left
autodoc-hud2-side-right = right
autodoc-hud2-kind-part-side = { $side } { $kind }
autodoc-hud2-storage-item-health = { $kind } · health: { $health }%

autodoc-hud2-right-hint = Hint: click a limb to select it for amputation/prosthesis; click torso or head for organs.

autodoc-hud2-progress-running = RUNNING: { $operation }
autodoc-hud2-progress-selected = SELECTED: { $operation } — press Start
autodoc-hud2-progress-waiting = WAITING — SELECT AN OPERATION
autodoc-hud2-step-idle = Step: — · Time: —
autodoc-hud2-step-info = Step: { $current }/{ $total } · { $step } · Time: ~{ $time } s
autodoc-hud2-start = Start
autodoc-hud2-start-ready = Start operation: { $operation }
autodoc-hud2-start-reason-active = An operation is already running.
autodoc-hud2-start-reason-no-patient = No patient: buckle a patient into the autodoc.
autodoc-hud2-start-reason-no-power = The autodoc has no power.
autodoc-hud2-start-reason-no-operation = Select an operation first: click an organ, a limb on the diagram, or Install in storage.
autodoc-hud2-stop-hint = Stop the current operation
autodoc-hud2-stop-disabled = No operation is running right now.

autodoc-hud2-footer-hints = LMB — select body part / operation · Wheel — scroll list · Enter — confirm · Esc — close
autodoc-hud2-footer-version = OBSCUR · Autodoc v0.08n

autodoc-hud2-diagram-no-patient = No patient in chair
autodoc-hud2-diagram-legend = body part · amputated/replaced
autodoc-hud2-diagram-hint = Click a body part to select its operation.
autodoc-hud2-part-missing-label = { $part } — missing
autodoc-hud2-pending-selected = Selected: { $operation }
autodoc-hud2-extra-parts = Other body parts
autodoc-hud2-amputate-select = Select for amputation: { $part }

autodoc-hud2-popup-nothing-held = Hold an organ or body part in your active hand to store it.
autodoc-hud2-popup-stored = Stored in internal storage: { $item }.
autodoc-hud2-popup-brain-refused = A brain cannot be put into internal storage: the mind follows the brain. Put it in an MMI or implant it into a new body.
autodoc-hud2-popup-not-storable = Only organs and body parts can be stored here.
autodoc-hud2-popup-no-storage = This autodoc has no internal storage.
autodoc-hud2-popup-storage-full = The autodoc internal storage is full.
autodoc-hud2-popup-not-held = The item is not in your hand.

autodoc-hud2-log-started = Started operation: { $operation }
autodoc-hud2-log-done = Completed: { $operation }
autodoc-hud2-log-aborted = Aborted: { $operation }
autodoc-hud2-log-stored = Stored: { $item }
autodoc-hud2-log-ejected = Taken out: { $item }
autodoc-hud2-log-last = Log: { $line }
