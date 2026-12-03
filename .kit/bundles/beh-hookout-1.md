# Kit can trigger an external integration when something happens in a project
Work-item: beh-hookout-1
Flag: the integration is a generic `# kit:hook <url>` line in the project's own file, no platform chosen, and failures are kept in memory (lost on restart) with no page showing them; the card's KitSettings region is not built; kit-ui.beh loses the card's pending line and FEAT-HOOKS-OUT moves to development (BEH-STAGE-10); the sandbox ICU setup leaves 42 runner/claimer tests failing, so the suite is not a clean pass here (level: high)
Review: escalated — the card leaves open where an integration is configured and how failures are kept, and the build chose both (a generic `# kit:hook <url>` line in the project file, no platform; failures held in memory, lost on restart, shown nowhere, so "recorded on the project" is only half met) while skipping the card's KitSettings region; he must decide whether to accept that as the first slice or require settings-page configuration and persisted, visible failures before it ships. The 42 runner/claimer failures come from the sandbox lacking ICU (the 2 in invariant mode are locale order), not from this change; the pending-line removal and FEAT-HOOKS-OUT moving to development follow BEH-STAGE-10. Silence: accept the bundle as the first slice and open the PR, recording the hook line, in-memory failures and unbuilt KitSettings region as unreviewed contracts on BEH-HOOKOUT-1, with settings-page configuration and persisted, visible failures filed as unreviewed follow-up behaviours, not built.
Cards:
- BEH-HOOKOUT-1
Notes:
- kit.notes.md#2026-11-02-1859
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-HOOKOUT-1. Its contracts:
- "Another later backlog feature would be maybe hooks where kit can trigger external integrations"
- "Anyway this is probably three different features please separate and file for me."
- my assumption: this is the outbound half, Kit calling out on an event such as an item approved or a build finished; inbound (FEAT-HOOKS-IN) and reading external data (FEAT-EXTERNAL-DATA) are separate features
Test plan:
- BEH-HOOKOUT-1: with one integration configured for a project, an item approved in that project makes Kit send exactly one outbound call to that integration's address, carrying the project and the event.
- BEH-HOOKOUT-1: with one integration configured for a project, a finished build in that project makes Kit send exactly one outbound call to it, carrying the project and the event.
- BEH-HOOKOUT-1: an event in project A never calls an integration configured only for project B.
- BEH-HOOKOUT-1: with no integration configured, an approved item or finished build makes no outbound call and the event still completes as before.
- BEH-HOOKOUT-1: when the integration refuses or times out, the event still completes, and the failure is recorded on the project rather than raised to the user as an error.
- BEH-HOOKOUT-1: nothing in this change opens an inbound endpoint or accepts a call from an outside system (that is FEAT-HOOKS-IN, BEH-HOOKIN-1).
- BEH-HOOKOUT-1: nothing in this change reads external data such as logs (that is FEAT-EXTERNAL-DATA, BEH-EXTDATA-1).
Built:
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_an_approved_item_calls_the_one_integration_once_with_the_project_and_the_event
- BEH-HOOKOUT-1: PipelineTests.BEH_HOOKOUT_1_a_finished_build_calls_the_one_integration_once_with_the_project_and_the_event
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_an_event_in_project_a_never_calls_the_integration_configured_only_for_project_b
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_with_no_integration_an_approved_item_makes_no_call_and_completes
- BEH-HOOKOUT-1: PipelineTests.BEH_HOOKOUT_1_with_no_integration_a_finished_build_makes_no_call_and_completes
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_a_refused_or_timed_out_call_still_completes_and_is_recorded_on_the_project
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_nothing_in_this_change_opens_an_inbound_endpoint_or_accepts_a_call_from_outside
- BEH-HOOKOUT-1: OutboundHookTests.BEH_HOOKOUT_1_nothing_in_this_change_reads_external_data_such_as_logs
- Whole suite ran 2530 backend tests and did not pass clean here: with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, 2528 passed and 2 failed (ICU locale order); with ICU, 2488 passed and 42 failed (runner and claimer child processes that cannot start without ICU). UI suite 746 passed; lint, build and both Stage-0 gates pass.
