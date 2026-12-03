# Kit can read an external data source, such as logs or a log trigger
Work-item: beh-extdata-1
Flag: nothing built: the test plan needs a stored-credentials store (BEH-USERS-5) and the integrations page (BEH-PROJCONF-1), both pending with no code, and BEH-USERS-5 says Kit can write a secret but never read it back while the plan has the trigger read its source with those credentials, so where the trigger runs (in Kit or in the cluster) is the owner's call; also BEH-EXTDATA-1 says "when opens page:KitSettings" while BEH-PROJCONF-1 and the other project-feature cards open page:KitProject (level: high)
Review: escalated — the owner must decide where the log trigger runs: BEH-USERS-5 lets Kit write a secret but never read it back, yet the test plan has the trigger read its source with the stored credentials, so either the trigger runs in the cluster with the secret mounted or BEH-USERS-5 is relaxed for triggers; the card is also blocked until BEH-USERS-5 and BEH-PROJCONF-1 are built, and its "page:KitSettings" wording differs from the project integrations page (page:KitProject) the plan uses. Silence: park the card until BEH-USERS-5 and BEH-PROJCONF-1 land, then build the trigger to run in the cluster with the secret mounted so Kit never reads it back, configured from the integrations page on page:KitProject, recording both as unreviewed assumptions
Cards:
- BEH-EXTDATA-1
Notes:
- kit.notes.md#2026-11-02-1859
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-EXTDATA-1. Its contracts:
- "and maybe even some way for kit to integrate with external data sources. I am thinking logs or log triggers."
- my assumption: a log trigger would raise an item on the project when a pattern appears, and it needs the project's integrations page (BEH-PROJCONF-1) to hold the credentials it reads with

Test plan:
- BEH-EXTDATA-1: with a log source and its credentials stored on the project's integrations page (BEH-PROJCONF-1), a log trigger reads the source using those credentials.
- BEH-EXTDATA-1: when a configured pattern appears in the source, the trigger raises one item on the project naming the pattern and the source.
- BEH-EXTDATA-1: when the pattern does not appear, no item is raised.
- BEH-EXTDATA-1: with no stored credentials, or rejected ones, the trigger does not read the source and the project shows the reason, without falling back to any other credentials.
- BEH-EXTDATA-1: stored credentials are never shown back on the page or in the item the trigger raises.

Built:
- nothing: BEH-EXTDATA-1 needs a stored-credentials store (BEH-USERS-5) and the integrations page (BEH-PROJCONF-1), both pending with no code, and the test plan has the trigger read the source with those credentials while BEH-USERS-5 says Kit never reads a secret back; no tests written, see Flag
Whole suite: backend `dotnet test backend/Balenthiran.Kit.Tests` on the unchanged branch ran 2522 tests, 2480 passed, 42 failed, all in ClaimerSidecarTests and RunnerScriptTests with "Couldn't find a valid ICU package" in the spawned process (sandbox, not this change), so the suite did not pass here
