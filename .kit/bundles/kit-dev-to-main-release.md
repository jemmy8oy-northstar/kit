# Enable dev -> main release for kit
Work-item: kit-dev-to-main-release
Flag: Turning on the dev -> main release for kit lets the pipeline merge into main; the spec line states the assumption that this is his intent (level: high)
Review: revised — the switch is already on for kit: kit.beh carries `# kit:promote self` from approved BEH-SETTINGS-4 (his grant, kit#286), so no intent is assumed and nothing new is turned on; Context and Cards corrected, the build is tests only
Cards:
- BEH-PR-2
- BEH-SETTINGS-4
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 23:08Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Note asks that kit be able to perform a dev -> main release. The release is a project setting, toggled in project settings, default off. The setting already exists and is already on for kit: BEH-SETTINGS-4 (kit-ui.beh, approved) built the "Promotion to main" switch as a `# kit:promote self` line in the project's own file, and kit.beh already carries that line, seeded from his grant (kit#286). Build step: change no corpus setting line; add the tests below so that "on for kit only, off by default" is pinned. If kit.beh ever lacks the line, do not add it in this work item; raise it with him instead. Do not run a release; only enable the ability. BEH-PR-2 was edited with one contract line recording this assumption, marked unreviewed.
Built:
- BEH_PR_2_kit_is_the_only_committed_corpus_whose_promote_switch_is_on (CommittedArtefactTests)
- BEH_PR_2_with_the_switch_on_the_gate_permits_a_release_and_runs_none (PromoteTests)
Whole suite: backend 2184 tests ran, all passed (0 failed); UI 648 passed, 5 todo, 0 failed; stage-0 gates for kit and kit-ui pass; UI lint and build pass.

Test plan:
- BEH-PR-2: kit's primary corpus file (kit.beh) carries `# kit:promote self`, and no other committed corpus file carries a `kit:promote` line, so the switch is on for kit only (new test reading the committed corpora, in CommittedArtefactTests)
- BEH-PR-2: a project whose primary file has no `kit:promote` line reads with no promote key, so the default is off (PromoteTests Absent_means_no_key_at_all_never_false_or_null)
- BEH-PR-2: a built pull request of a project with the switch off is left open and nothing is merged into main (new test in PipelineTests, beside BEH_PR_2_a_raised_pull_request_with_merging_off_is_left_open_and_nothing_is_merged)
- BEH-PR-2: with the switch on, the pipeline may perform a dev -> main release, checked as the permission gate only; the test runs no release and makes no merge call
- BEH-PR-2: the operator turns the switch off and on over the route, and the line is written to the project's own file only (PromoteTests The_operator_turns_it_on_and_off_over_the_route)
- BEH-PR-2: a signed-in user who is not the operator cannot change the switch, and nothing is written (PromoteTests A_signed_in_user_who_is_not_the_operator_is_refused_and_nothing_is_written)
