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
