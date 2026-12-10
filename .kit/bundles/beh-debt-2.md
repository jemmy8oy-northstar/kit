# No hand-written backend file grows past 1,500 lines, and the ones already past it only shrink
Work-item: beh-debt-2
Flag: BEH-DEBT-2's scenario ("when opens page:KitProjects, then sees region:KitMain") is copied from BEH-DEBT-1 and does not check the size rule, which is a build-time check on .cs files; the card's contracts describe the rule, so the tests will follow the contracts, not the scenario (level: low)
Review: agreed — the test plan already follows the contracts (a kit check on .cs line counts), so the copied scenario is harmless and the bundle stands
Cards:
- BEH-DEBT-2
Notes:
- claude-code-bot#35
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-DEBT-2. Its contracts:
- my assumption (Northstar Review 2026-12-10): Pipeline.cs went from 2,247 to 2,912 lines in 14 days and PipelineTests.cs from 4,978 to 5,994, while the split waited on the spec move. The size rule does not depend on where the spec lives, so it does not wait for it
- my assumption: kit check fails a non-generated .cs file over 1,500 lines, unless the file is on a list of files already over that size. Each listed file records its line count, and the check fails if the file grows past it. So the rule lands today without a big refactor, and Kit's agents, who write these files most, meet it on their next run
- my assumption: when a listed file shrinks, its recorded count goes down in the same PR, and a file under 1,500 lines comes off the list
- my assumption, first slice after the check: Pipeline.cs is split by stage (triage, design, implement, review, merge) into partial-class files, with no behaviour change and the tests unchanged
Built:
- BEH_DEBT_2_a_new_hand_written_cs_file_over_1500_lines_fails_the_gate
- BEH_DEBT_2_a_hand_written_cs_file_of_exactly_1500_lines_passes
- BEH_DEBT_2_a_generated_cs_file_over_1500_lines_is_ignored
- BEH_DEBT_2_a_listed_cs_file_at_its_recorded_count_passes
- BEH_DEBT_2_a_listed_cs_file_grown_past_its_recorded_count_fails_the_gate
- BEH_DEBT_2_a_listed_cs_file_shrunk_below_its_recorded_count_fails_until_the_count_is_lowered
- BEH_DEBT_2_a_listed_cs_file_now_under_1500_lines_fails_until_it_leaves_the_list
- BEH_DEBT_2_the_size_check_reads_the_recorded_count_from_the_list_and_names_the_file_and_both_counts
- BEH_DEBT_2_the_pipeline_stages_each_live_in_their_own_partial_file_with_the_tests_unchanged
The whole suite (dotnet test backend/Balenthiran.Kit.slnx, Release) ran 2557 tests: 2555 passed with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1; 2 failed under it, ReportConformanceTests.Globalization_is_ICU_so_locale_order_is_reachable and ReportConformanceTests.Report_reproduces_Node_on_the_branches_the_goldens_miss, and both pass when run again without the flag (ICU is needed for them, and the flag is what the sandbox needs so its child processes start).

Test plan:
- BEH-DEBT-2: kit check fails a new non-generated .cs file over 1,500 lines that is not on the list
- BEH-DEBT-2: kit check passes a non-generated .cs file of exactly 1,500 lines that is not on the list
- BEH-DEBT-2: kit check ignores a generated .cs file over 1,500 lines
- BEH-DEBT-2: kit check passes a listed file whose line count equals its recorded count
- BEH-DEBT-2: kit check fails a listed file that has grown past its recorded count
- BEH-DEBT-2: kit check fails a listed file that has shrunk below its recorded count, so the recorded count is lowered in the same PR
- BEH-DEBT-2: kit check fails a listed file that is now under 1,500 lines until it is removed from the list
- BEH-DEBT-2: the size check reads the recorded count from the list and reports the file and both counts when it fails
- BEH-DEBT-2: after the Pipeline.cs split by stage (triage, design, implement, review, merge), the existing PipelineTests pass unchanged and the behaviour is the same
