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
Built:
- new, BEH_ORCH_3_A_triage_and_a_build_of_one_project_are_both_startable_at_once (OrchestratorTests.cs)
- new, BEH_ORCH_3_A_second_triage_waits_while_one_is_live_and_a_second_build_waits_while_one_is_live (OrchestratorTests.cs)
- new, BEH_SCHED_1_a_build_on_the_schedule_does_not_hold_back_a_triage_of_its_project (OrchestratorTests.cs)
- new, BEH_ORCH_3_a_triage_and_a_build_of_one_project_are_both_live_at_once_and_neither_waits (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_a_second_triage_waits_while_one_triage_is_live_and_a_second_build_waits_while_one_build_is_live (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_a_triage_of_project_B_is_claimed_while_a_build_of_project_A_is_live (ParallelStagesRunCapTests.cs)
- new, BEH_SCHED_1_a_build_claimed_first_does_not_hold_back_a_triage_of_its_project (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_unset_is_three (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_that_is_not_a_whole_number_above_zero_throws (ParallelStagesRunCapTests.cs, 4 cases)
- new, BEH_ORCH_3_with_KIT_MAX_CONCURRENT_RUNS_unset_a_fourth_run_of_one_user_waits_until_one_finishes (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_set_to_another_whole_number_is_that_limit (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_the_cap_counts_runs_across_all_projects_of_one_user (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_3_another_users_live_runs_do_not_count_toward_a_users_cap (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_14_a_build_that_passes_its_time_limit_fails_with_time_and_frees_only_the_build_slot (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_14_a_run_whose_runner_is_lost_frees_only_its_own_stage_slot (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_14_a_run_ended_by_its_time_limit_no_longer_counts_toward_its_users_cap (ParallelStagesRunCapTests.cs)
- new, BEH_ORCH_14_a_run_lost_no_longer_counts_toward_its_users_cap (ParallelStagesRunCapTests.cs)
- rewritten to the per-stage reading, same name: BEH_ORCH_3_Startable_gives_one_queued_item_per_project_and_stage_in_queue_order and BEH_ORCH_3_A_queued_item_of_a_stage_with_a_live_run_waits_and_other_projects_are_not_held_up (OrchestratorTests.cs)
- rewritten to the per-stage reading, renamed: BEH_ORCH_20_A_test_run_whose_project_is_busy_does_not_hold_up_a_build_on_a_free_one, BEH_ORCH_4_a_queued_triage_runs_beside_the_scheduled_card_and_is_claimed_first (was ..._goes_before_the_scheduled_card), A_running_build_does_not_hold_back_the_projects_next_triage (was A_running_build_holds_the_projects_next_triage_until_it_ends), A_triage_that_updates_a_bundle_whose_spec_is_already_running_leaves_that_run_its_bundle_and_one_item (was ..._waiting_for_spec_hands_the_spec_the_new_bundle), A_bad_update_from_a_later_triage_does_not_stop_an_item_whose_spec_is_already_running (was A_later_triage_updating_a_bundle_replaces_its_item_...) (PipelineTests.cs)
- rewritten to the per-stage reading, same name: BEH_TICKET_13_a_ticket_triage_made_with_a_dependency_waits_as_triaged_and_goes_to_spec_once_the_dependency_is_met_and_it_is_scheduled, BEH_TICKET_2_a_second_note_is_triaged_against_the_tickets_the_first_note_made_so_it_adds_no_duplicate_ticket, BEH_ORCH_11_a_bundle_reported_under_an_open_tickets_slug_updates_it_rather_than_opening_a_second, Notes_a_finished_triage_did_not_take_are_queued_for_another_run_at_once, Notes_waiting_are_triaged_before_any_bundle_is_specced_and_each_item_is_built_before_the_next_is_specced (PipelineTests.cs; the last one's name no longer says what it checks, renaming it is left to the owner)
- the whole suite (dotnet test ./backend, Release, as ci.yml) ran 2570 tests and did not all pass: 2528 passed, 42 failed. Every failure is below, is in ClaimerSidecarTests or RunnerScriptTests (the csharp cases), and fails the same way on the unchanged base: the child process cannot load ICU because the test clears its environment. Rerun on 2026-12-11: the same 42 fail.
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claim_Kit_has_already_ended_is_let_go_and_the_pod_claims_again(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claim_is_made_with_the_pool_token_and_handed_over_exactly_as_Kit_wrote_it(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claim_unreported_past_the_limit_is_reported_failed_and_the_pod_claims_again(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claim_whose_runner_never_asks_again_is_reported_failed_by_the_sidecar_itself(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claims_limit_never_exceeds_the_pods_maximum(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_claims_own_limit_is_its_maxSeconds_plus_five_minutes_capped_at_the_pods_maximum(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_report_Kit_refuses_is_relayed_and_the_claim_stays_outstanding_for_the_retry(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.A_report_with_no_claim_outstanding_is_refused_and_not_forwarded(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.Asking_again_while_a_claim_is_unreported_releases_nothing_and_never_reaches_Kit(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.Nothing_queued_is_a_204_and_leaves_the_sidecar_free_to_ask_again(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.Only_POST_is_answered_and_other_paths_are_not_found(impl: "csharp")
- failing: Balenthiran.Kit.Tests.ClaimerSidecarTests.The_report_goes_to_Kit_under_the_runs_own_token_never_the_pool_token_and_frees_the_next_claim(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_claim_that_cannot_be_read_is_retried_and_does_not_use_up_a_run(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_claim_that_is_not_a_200_or_a_204_is_asked_for_again_after_a_pause(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_failed_run_reports_the_step_and_exit_code_its_runner_wrote(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_failed_run_that_wrote_no_failure_is_reported_as_the_run_failing_with_its_status(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_failure_reason_with_awkward_characters_reaches_Kit_as_the_runner_wrote_it(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_pool_told_to_do_no_runs_exits_at_once_without_asking_for_one(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_refused_failed_report_is_sent_again_as_the_status_alone(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_refused_report_is_sent_again_without_usage_but_with_bundles_and_then_with_the_status_alone(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_report_Kit_never_accepts_is_tried_three_ways_and_then_named_as_not_reported(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_run_is_given_its_claim_the_usage_and_failure_files_and_runs_the_one_command(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_run_that_wrote_no_usage_is_reported_finished_exactly_once_and_plain(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_run_with_usage_and_bundles_sends_one_report_carrying_both(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.A_subscription_run_is_reported_finished_with_its_usage_and_never_sees_the_pool_token(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.An_unreachable_claimer_is_the_same_as_any_other_refusal(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_COST_1_the_pool_reports_the_run_cost_with_its_usage_and_bundles(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: "test")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: null)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: 1800)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: null)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: False)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: True)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 100)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 15)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: null)
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.Bundles_without_usage_refused_once_are_followed_by_the_status_alone_not_by_the_same_body_twice(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.Every_request_to_the_claimer_carries_a_length_so_the_csharp_claimer_accepts_it(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.Nothing_queued_is_asked_again_at_once_and_does_not_use_up_a_run(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.The_scratch_disks_are_emptied_after_a_run_but_the_disks_themselves_stay(impl: "csharp")
- failing: Balenthiran.Kit.Tests.RunnerScriptTests.When_Kit_refuses_a_report_that_carries_usage_it_is_sent_again_without_it(impl: "csharp")
- UI, as ci.yml: npm run lint, npm run build, and npm test (63 files, 792 tests) all passed; check kit and check kit-ui both pass.
- Not run: the docker-build-push and runner-image workflows (image builds, no tests); nothing they build changed.
Test plan:
- BEH-SCHED-1: the project schedule page still shows the schedule and backlog regions and rows as before, with no new element and no change to the order shown; a build on the schedule does not hold back a triage of the same project.
- BEH-ORCH-3: a triage and a build of one project are both live at once, each started by the orchestrator, and neither waits for the other.
- BEH-ORCH-3: a second triage of a project waits while one triage of that project is live, and a second build waits while one build is live.
- BEH-ORCH-3: a triage of project B starts while a build of project A is live; other projects are not held up.
- BEH-ORCH-3: with KIT_MAX_CONCURRENT_RUNS unset, a fourth run of one user waits while three of that user's runs are live, and starts when one of them finishes.
- BEH-ORCH-3: the cap counts runs across all projects of one user, so runs on two of that user's projects count together toward the same limit.
- BEH-ORCH-3: another user's live runs do not count toward a user's cap.
- BEH-ORCH-3: with KIT_MAX_CONCURRENT_RUNS set to another whole number, that number is the limit for the user.
- BEH-ORCH-3: the page shows nothing new beyond the setting when runs start beside each other.
- BEH-ORCH-14: a build that passes its run time limit fails with "time" and frees only the build slot on its project; a triage of the same project that is still live is not failed and keeps its slot.
- BEH-ORCH-14: a run whose runner is lost, on one stage kind, frees only that stage's slot on its project; a run of another kind on the same project is not failed.
- BEH-ORCH-14: a run ended by its time limit or as lost no longer counts toward its user's cap, so a waiting run of that user starts.
