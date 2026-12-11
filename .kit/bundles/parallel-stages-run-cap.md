# Parallel stages, and a per-user cap on concurrent runs
Work-item: parallel-stages-run-cap
Flag: the cap is per user across all projects of that user, though the note says "global"; KIT_MAX_CONCURRENT_RUNS is my name for the setting; the parallel rule is one live run per stage kind per project; the note cites BEH-SCHED-1 but the kit-ui card of that id is the project schedule list, so the stage-schedule card in kit.beh (not editable here) is the one the note means (level: high)
Review: revised — the flagged readings stand: "a global cap on concurrent runs per user" reads as one cap per user across that user's projects, KIT_MAX_CONCURRENT_RUNS (default 3) is recorded as an assumption, and one live run per stage kind per project is what the note asks; Context now says the kit-ui BEH-SCHED-1 line is only a clarification and the kit.beh stage-schedule card is left to the kit project's triage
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
BEH-SCHED-1 here is kit-ui's project schedule list, not the stage-schedule card in kit.beh that the note likely means; that card lives in the kit repo and this bundle does not change it. The kit-ui line only says the schedule orders builds, not runs, so nothing on the schedule page changes and the builder writes no code for it. BEH-ORCH-3's older line "Per user, and a user's own setting, can come later" is about who configures the one-live rule, not the cap, and does not conflict with the new cap line.
Builder: the one-live check is in the orchestrator state machine ("at most one run per project") and in the runner queue. Change it to one per stage kind per project, and add a per-user cap check where runs are claimed, defaulting to 3 when KIT_MAX_CONCURRENT_RUNS is unset.
