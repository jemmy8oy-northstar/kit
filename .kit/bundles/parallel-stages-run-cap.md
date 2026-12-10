# Parallel stages, and a per-user cap on concurrent runs
Work-item: parallel-stages-run-cap
Flag: the cap is per user across all projects of that user, though the note says "global"; KIT_MAX_CONCURRENT_RUNS is my name for the setting; the parallel rule is one live run per stage kind per project; the note cites BEH-SCHED-1 but the kit-ui card of that id is the project schedule list, so the stage-schedule card in kit.beh (not editable here) is the one the note means (level: high)
Cards:
- BEH-SCHED-1
- BEH-ORCH-3
- BEH-ORCH-14
Notes:
- prototypes/behaviour-ast/behaviours/kit-ui.notes.md#2026-12-10 19:01Z
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- backend: the pipeline and runner queue (grep for Pipeline, RunnerPool, KIT_PIPELINE)
Context:
Owner's note (Chat v2 on kit, 2026-12-10): stages run in parallel, so building can run while triage is taking place on the same project, and a triage does not wait for a build. Add a global cap on concurrent runs per user, starting at about three, set as a setting the operator can change. The owner sees nothing new on the page beyond the setting; runs start beside each other up to the cap.
Spec change already on this branch (contract my assumption lines): BEH-SCHED-1 says the schedule orders builds, not runs; BEH-ORCH-3 replaces the one-live-run-per-project reading with one live run per stage kind per project, and adds the cap line; BEH-ORCH-14 gets the per-stage slot reading for runs ended by time limit or lost.
Builder: the one-live check is in the orchestrator state machine ("at most one run per project") and in the runner queue. Change it to one per stage kind per project, and add a per-user cap check where runs are claimed, defaulting to 3 when KIT_MAX_CONCURRENT_RUNS is unset.
