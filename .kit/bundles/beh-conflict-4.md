# The spec is indexed, so a behaviour like a new one is found quickly
Work-item: beh-conflict-4
Flag: no card is added or changed; the blocked default parks BEH-CONFLICT-4 out of Cards, as the spec-conflict-handling bundle left it (level: low)
Review: agreed — BEH-CONFLICT-4 is listed only so the bundle has a Cards entry; it is pending with needs-context in the spec, so nothing is built and no spec changes
Cards:
- BEH-CONFLICT-4
Notes:
- kit.notes.md#2026-11-02-1747
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-conflict-4 had no reply from him, so its default applies: keep BEH-CONFLICT-4 parked out of Cards, as the spec-conflict-handling bundle left it. Build nothing on it, and make no spec change.
The card needs a design first: where the index lives and what it costs to keep. If he says go, a review request proposes one.
Test plan:
- BEH-CONFLICT-4: the card in kit-ui.beh still parses as pending with needs-context, and its review line stays unreviewed, so the parked state is visible to the user.
- BEH-CONFLICT-4: the card's "contract my assumption:" line (verb matching before any vector index) is still present, so the guess stays open for him to deny.
- BEH-CONFLICT-4: no test or code for the index exists on the branch, and the diff touches only .kit/bundles/beh-conflict-4.md (no spec change).

Built:
- BEH_CONFLICT_4_stays_pending_with_needs_context_and_unreviewed_so_the_parked_state_shows (CommittedArtefactTests.cs; passes on arrival, since the parked state is what the card already holds)
- BEH_CONFLICT_4_keeps_the_verb_matching_guess_open_for_him_to_deny (CommittedArtefactTests.cs; passes on arrival, for the same reason)
- Whole suite: backend 2524 tests ran, 2482 passed and 42 failed on the first run (named below); UI 746 passed, 1 todo; lint, build, `check kit` and `check kit-ui` pass. The 42 pass on re-run with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 (151 tests in RunnerScriptTests and ClaimerSidecarTests, 0 failing), because those tests spawn children with a cleared environment that drops the ICU path in this sandbox. So the backend suite passed only as two runs, not as one clean run.
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claim_Kit_has_already_ended_is_let_go_and_the_pod_claims_again(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claim_is_made_with_the_pool_token_and_handed_over_exactly_as_Kit_wrote_it(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claim_unreported_past_the_limit_is_reported_failed_and_the_pod_claims_again(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claim_whose_runner_never_asks_again_is_reported_failed_by_the_sidecar_itself(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claims_limit_never_exceeds_the_pods_maximum(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_claims_own_limit_is_its_maxSeconds_plus_five_minutes_capped_at_the_pods_maximum(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_report_Kit_refuses_is_relayed_and_the_claim_stays_outstanding_for_the_retry(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.A_report_with_no_claim_outstanding_is_refused_and_not_forwarded(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.Asking_again_while_a_claim_is_unreported_releases_nothing_and_never_reaches_Kit(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.Nothing_queued_is_a_204_and_leaves_the_sidecar_free_to_ask_again(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.Only_POST_is_answered_and_other_paths_are_not_found(impl: "csharp")
- failed on first run, passed on re-run: ClaimerSidecarTests.The_report_goes_to_Kit_under_the_runs_own_token_never_the_pool_token_and_frees_the_next_claim(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_claim_that_cannot_be_read_is_retried_and_does_not_use_up_a_run(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_claim_that_is_not_a_200_or_a_204_is_asked_for_again_after_a_pause(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_failed_run_reports_the_step_and_exit_code_its_runner_wrote(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_failed_run_that_wrote_no_failure_is_reported_as_the_run_failing_with_its_status(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_failure_reason_with_awkward_characters_reaches_Kit_as_the_runner_wrote_it(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_pool_told_to_do_no_runs_exits_at_once_without_asking_for_one(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_refused_failed_report_is_sent_again_as_the_status_alone(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_refused_report_is_sent_again_without_usage_but_with_bundles_and_then_with_the_status_alone(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_report_Kit_never_accepts_is_tried_three_ways_and_then_named_as_not_reported(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_run_is_given_its_claim_the_usage_and_failure_files_and_runs_the_one_command(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_run_that_wrote_no_usage_is_reported_finished_exactly_once_and_plain(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_run_with_usage_and_bundles_sends_one_report_carrying_both(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.A_subscription_run_is_reported_finished_with_its_usage_and_never_sees_the_pool_token(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.An_unreachable_claimer_is_the_same_as_any_other_refusal(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.BEH_COST_1_the_pool_reports_the_run_cost_with_its_usage_and_bundles(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: "test")
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: null)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: 1800)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: null)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: False)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: True)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 100)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 15)
- failed on first run, passed on re-run: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: null)
- failed on first run, passed on re-run: RunnerScriptTests.Bundles_without_usage_refused_once_are_followed_by_the_status_alone_not_by_the_same_body_twice(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.Every_request_to_the_claimer_carries_a_length_so_the_csharp_claimer_accepts_it(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.Nothing_queued_is_asked_again_at_once_and_does_not_use_up_a_run(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.The_scratch_disks_are_emptied_after_a_run_but_the_disks_themselves_stay(impl: "csharp")
- failed on first run, passed on re-run: RunnerScriptTests.When_Kit_refuses_a_report_that_carries_usage_it_is_sent_again_without_it(impl: "csharp")
