# His Chat transcripts are saved to a dedicated volume, outside the repo
Work-item: beh-transcript-1
Flag: the 42 failing suite cases are csharp-impl runner/claimer tests whose child dotnet cannot load ICU here (same 42 on the base commit), the volume is unprovisioned so the card stays pending with a contract-left line, and the conversation file is named by a hash of its first message since Chat sends no id (level: high).
Review: revised — the 42 failures and the pending card stand, but the hash-of-first-message file name is a guess buried in TranscriptWriter.cs with no contract line; Context now asks for one, and Files names the real files.
Cards:
- BEH-TRANSCRIPT-1
Notes:
- kit.notes.md#2026-11-02-1854
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- backend/Balenthiran.Kit.Services/TranscriptWriter.cs
- backend/Balenthiran.Kit.Services/TranscriptRouter.cs
- backend/Balenthiran.Kit.WebApi/KitSettings.cs
- backend/Balenthiran.Kit.WebApi/ServiceRegistration.cs
- backend/Balenthiran.Kit.Tests/TranscriptTests.cs
Context:
Blocked ticket beh-transcript-1 had no reply from him, so its default applies. Build the transcript writer against a configured volume path, which no-ops when the path is unset or not mounted. Provision no volume: the PVC is his to add (claude-code-bot#58). Save nothing for other users or testers.
The spec change adds two contract lines to BEH-TRANSCRIPT-1: the no-op default above, and "contract my assumption: Chat sends no conversation id, so each file is named by the project and a hash of the conversation's first message; two conversations that open with the same message share one file". The second is missing from kit-ui.beh on this branch and must be added before the PR.
Built:
- BEH_TRANSCRIPT_1_with_no_volume_path_a_chat_turn_still_replies_200_and_writes_nothing
- BEH_TRANSCRIPT_1_a_path_that_is_set_but_missing_writes_nothing_and_still_replies_200
- BEH_TRANSCRIPT_1_a_path_that_is_set_but_not_a_mount_point_writes_nothing_and_still_replies_200
- BEH_TRANSCRIPT_1_the_real_mount_check_refuses_a_plain_directory_and_accepts_the_root
- BEH_TRANSCRIPT_1_with_the_path_mounted_one_turn_from_his_session_writes_one_file_for_that_conversation
- BEH_TRANSCRIPT_1_a_turn_from_another_user_or_a_tester_writes_no_file_at_all
- BEH_TRANSCRIPT_1_nothing_is_written_under_the_repo_tree
- BEH_TRANSCRIPT_1_the_written_file_is_owner_only
- BEH_TRANSCRIPT_1_a_write_error_on_the_mounted_volume_is_logged_and_does_not_fail_the_reply
- BEH_TRANSCRIPT_1_the_path_comes_only_from_configuration
- BEH_TRANSCRIPT_1_no_volume_claim_or_mount_manifest_names_the_transcripts
- the whole suite ran 2561 tests: 2519 passed and 42 failed (not all passed); the 42 are named below and fail the same way on the base commit, so they are this sandbox's ICU, not this change
- failing, same on base commit: ClaimerSidecarTests.A_claim_Kit_has_already_ended_is_let_go_and_the_pod_claims_again(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claim_is_made_with_the_pool_token_and_handed_over_exactly_as_Kit_wrote_it(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claim_unreported_past_the_limit_is_reported_failed_and_the_pod_claims_again(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claim_whose_runner_never_asks_again_is_reported_failed_by_the_sidecar_itself(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claims_limit_never_exceeds_the_pods_maximum(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_claims_own_limit_is_its_maxSeconds_plus_five_minutes_capped_at_the_pods_maximum(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_report_Kit_refuses_is_relayed_and_the_claim_stays_outstanding_for_the_retry(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.A_report_with_no_claim_outstanding_is_refused_and_not_forwarded(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.Asking_again_while_a_claim_is_unreported_releases_nothing_and_never_reaches_Kit(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.Nothing_queued_is_a_204_and_leaves_the_sidecar_free_to_ask_again(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.Only_POST_is_answered_and_other_paths_are_not_found(impl: "csharp")
- failing, same on base commit: ClaimerSidecarTests.The_report_goes_to_Kit_under_the_runs_own_token_never_the_pool_token_and_frees_the_next_claim(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_claim_that_cannot_be_read_is_retried_and_does_not_use_up_a_run(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_claim_that_is_not_a_200_or_a_204_is_asked_for_again_after_a_pause(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_failed_run_reports_the_step_and_exit_code_its_runner_wrote(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_failed_run_that_wrote_no_failure_is_reported_as_the_run_failing_with_its_status(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_failure_reason_with_awkward_characters_reaches_Kit_as_the_runner_wrote_it(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_pool_told_to_do_no_runs_exits_at_once_without_asking_for_one(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_refused_failed_report_is_sent_again_as_the_status_alone(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_refused_report_is_sent_again_without_usage_but_with_bundles_and_then_with_the_status_alone(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_report_Kit_never_accepts_is_tried_three_ways_and_then_named_as_not_reported(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_run_is_given_its_claim_the_usage_and_failure_files_and_runs_the_one_command(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_run_that_wrote_no_usage_is_reported_finished_exactly_once_and_plain(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_run_with_usage_and_bundles_sends_one_report_carrying_both(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.A_subscription_run_is_reported_finished_with_its_usage_and_never_sees_the_pool_token(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.An_unreachable_claimer_is_the_same_as_any_other_refusal(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.BEH_COST_1_the_pool_reports_the_run_cost_with_its_usage_and_bundles(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: "test")
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_12_The_pool_gives_a_run_its_stage_only_when_the_claim_has_one(impl: "csharp", stage: null)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: 1800)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_17_The_pool_gives_a_run_the_claims_time_limit_and_none_when_the_claim_has_none(impl: "csharp", maxSeconds: null)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: False)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_18_The_pool_gives_a_run_the_claims_test_command_branch_and_commit_only_when_it_has_them(impl: "csharp", has: True)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 100)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: 15)
- failing, same on base commit: RunnerScriptTests.BEH_ORCH_5_The_pool_gives_a_run_the_claims_turn_limit_and_none_when_the_claim_has_none(impl: "csharp", maxTurns: null)
- failing, same on base commit: RunnerScriptTests.Bundles_without_usage_refused_once_are_followed_by_the_status_alone_not_by_the_same_body_twice(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.Every_request_to_the_claimer_carries_a_length_so_the_csharp_claimer_accepts_it(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.Nothing_queued_is_asked_again_at_once_and_does_not_use_up_a_run(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.The_scratch_disks_are_emptied_after_a_run_but_the_disks_themselves_stay(impl: "csharp")
- failing, same on base commit: RunnerScriptTests.When_Kit_refuses_a_report_that_carries_usage_it_is_sent_again_without_it(impl: "csharp")
Test plan:
- BEH-TRANSCRIPT-1: with the volume path unset, a chat turn on POST /api/projects/:app/chat still replies 200 and writes no file anywhere.
- BEH-TRANSCRIPT-1: with the path set but not mounted (missing directory or not a mount point), the writer does nothing and the turn still replies 200.
- BEH-TRANSCRIPT-1: with the path mounted, one turn from his session writes one file for that conversation under the configured path.
- BEH-TRANSCRIPT-1: a turn from another user's session, or from a tester, writes no file at all.
- BEH-TRANSCRIPT-1: nothing is written under the repo tree, and no file is staged or committed by the writer.
- BEH-TRANSCRIPT-1: the written file is created with owner-only permissions, so it is readable by him alone.
- BEH-TRANSCRIPT-1: a write error on the mounted volume (for example read-only or disk full) is swallowed, logged, and does not fail or delay the chat reply.
- BEH-TRANSCRIPT-1: the diff adds no PVC, volume claim or mount manifest; the path comes only from configuration.
