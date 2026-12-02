# Backlog tickets can depend on other tickets
Work-item: ticket-depends-on-tickets
Flag: the note does not say whether a dependency is met at done or at merged, nor whether the wake change belongs in this item; I chose done (merged) and included BEH-ROUTE-2 (level: high)
Review: agreed — both readings are recorded as unreviewed contracts he can deny (met at done (merged) in BEH-TICKET-14; wake skip in BEH-ROUTE-2 and BEH-TICKET-13), and "until the rest of the code base is ready" means merged; the wake must skip waiting tickets or they get picked up, so BEH-ROUTE-2 belongs here
Cards:
- BEH-TICKET-2 (changed: triage may add a dependent backlog ticket)
- BEH-ROUTE-2 (changed: a dependent backlog item does not wake the pipeline)
- BEH-TICKET-14 (new: triage marks a backlog ticket as depending on tickets; board shows them)
- BEH-TICKET-13 (new: a dependent ticket waits until every dependency is met)
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-02 08:01Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit.notes.md
- .kit/bundles/ticket-depends-on-tickets.md
Context:
Note: triage can add a backlog ticket marked as depending on other tickets, so it is not picked up until the rest of the code base is ready. Dependencies are named by ticket id. A dependency is met at done (merged); denied or blocked counts as unmet. Waiting tickets are skipped by the pipeline wake (BEH-ROUTE-2) and the driver (BEH-TICKET-11), and are shown on the board with what they wait on. Builder: find where backlog state and ticket priority are stored and where the wake and driver pick tickets; add the dependency mark there. Do not change how blocked tickets work (BEH-TICKET-3, BEH-TICKET-10).

Test plan:
- BEH-TICKET-2: triage adds a backlog ticket with the dependency mark and the ids it names; a dependency naming no existing ticket becomes a question on the dependent ticket and is not added silently
- BEH-ROUTE-2: a backlog item marked ready to schedule with an unmet dependency does not wake the pipeline; the same item with every dependency met wakes it
- BEH-TICKET-14: the dependency mark is stored on the ticket, not in the spec file; the board shows the dependent ticket with the ids it waits on beside it
- BEH-TICKET-14: a dependency reaching done (merged) is met; a denied dependency stays unmet
- BEH-TICKET-13: a dependent ticket with any unmet dependency is skipped by the pipeline wake, reported as wake:Waiting
- BEH-TICKET-13: the driver (BEH-TICKET-11) skips a waiting ticket and takes the next ticket by priority that has no unmet dependency
- BEH-TICKET-13: once the last dependency is met, the dependent ticket is eligible at its own priority with no note needed, and wakes under BEH-ROUTE-2
- BEH-TICKET-13: a dependency on a blocked ticket is unmet, so the dependent ticket keeps waiting; the blocked ticket's default (BEH-TICKET-10) still applies to the blocked ticket only
- BEH-TICKET-13: a dependent ticket is shown as waiting, not as blocked, and is not counted as holding a question for him
- BEH-TICKET-13 (regression): a ticket with no dependency mark is picked up and woken exactly as before, and BEH-TICKET-3 and BEH-TICKET-10 blocked handling is unchanged

Built:
- BEH_TICKET_2_triage_adds_a_backlog_ticket_marked_as_depending_on_the_tickets_it_names (PipelineTests.cs)
- BEH_TICKET_2_a_dependency_naming_no_ticket_is_a_question_on_the_dependent_ticket_and_is_not_added_silently (PipelineTests.cs)
- BEH_TICKET_2_the_triage_task_tells_triage_how_to_name_the_tickets_a_new_one_depends_on (PipelineTests.cs)
- BEH_TICKET_14_the_mark_is_kept_on_the_ticket_not_in_the_spec_and_the_board_shows_what_it_waits_on (PipelineTests.cs)
- BEH_TICKET_14_a_dependency_reaching_merged_is_met_and_a_denied_or_unfinished_one_stays_unmet (PipelineTests.cs, 3 cases: merged, denied, ready)
- BEH_ROUTE_2_a_backlog_item_with_an_unmet_dependency_does_not_wake_the_pipeline (PipelineTests.cs)
- BEH_ROUTE_2_the_same_item_with_every_dependency_met_wakes_the_pipeline (PipelineTests.cs)
- BEH_TICKET_13_a_dependent_ticket_is_skipped_by_the_wake_and_reported_as_waiting_not_as_blocked (PipelineTests.cs)
- BEH_TICKET_13_once_the_last_dependency_is_met_the_dependent_ticket_is_eligible_and_wakes_under_BEH_ROUTE_2_with_no_note (PipelineTests.cs)
- BEH_TICKET_13_a_ticket_triage_made_with_a_dependency_waits_as_triaged_and_goes_to_spec_once_the_dependency_is_met_and_it_is_scheduled (PipelineTests.cs)
- BEH_TICKET_13_the_driver_skips_a_waiting_ticket_and_takes_the_next_card_by_priority_with_no_unmet_dependency (PipelineTests.cs)
- BEH_TICKET_13_a_dependency_on_a_blocked_ticket_is_unmet_so_the_dependent_keeps_waiting_and_the_blocked_ticket_keeps_its_own_block (PipelineTests.cs)
- BEH_TICKET_13_regression_a_ticket_with_no_dependency_mark_is_woken_exactly_as_before (PipelineTests.cs)
- shows a dependent ticket as waiting, with the ids it waits on beside it, and not as blocked (BEH-TICKET-14, BEH-TICKET-13) (Tickets.test.tsx)
The backend suite ran 2500 tests: 2458 passed and 42 failed (ClaimerSidecarTests and RunnerScriptTests, the same 42 that fail on the base commit in this sandbox, whose child processes cannot load ICU); the UI suite ran 723 tests: 722 passed, 1 todo.
