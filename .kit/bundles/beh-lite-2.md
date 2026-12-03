# A lite version can optionally use a test database and test integrations, so data survives pod restarts
Work-item: beh-lite-2
Flag: nothing built: the lite pod, its test database, restart persistence and test integrations are not code in this repo (BEH-LITE-1 is pending on the hosting platform, claude-code-bot#58), and the integrations-page option has nowhere to save a choice, since the secrets store is write-only with no vault adapter; the option's storage and whether to build it now are the owner's call (level: high)
Review: escalated — the flag holds: the lite pod is not in this repo (BEH-LITE-1 waits on claude-code-bot#58) and a test-db/integrations option has no store to save to, so the owner must decide whether to park BEH-LITE-2 until BEH-LITE-1 lands and where the option is stored (e.g. a vault adapter or a non-secret project setting). Silence: park BEH-LITE-2 until BEH-LITE-1 ships on the hosting platform, build nothing for it, and take the next card toward EPIC-KIT-USERS.
Cards:
- BEH-LITE-2
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-LITE-2. Its contracts:
- "Maybe they can have the option to setup a test db and test integrations so that they get more accurate ux for testing and also data persistence between pod restarts."
- my assumption: the test database and integrations are set up on the project's integrations page (BEH-PROJCONF-1), separate from anything production
Built:
- nothing: no test was written and no code added; the lite pod does not exist in this repo, and the integrations-page option would be a control with nowhere to save to (see Flag)
Whole suite: backend 2528 ran, 2526 passed with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, the 2 failing are the ICU-ordering tests in ReportConformanceTests on this host (no libicu), so it did not pass clean; UI 752 ran, 751 passed, 1 todo; lint, build, and both stage-0 gates (check kit, check kit-ui) pass.
Test plan:
- BEH-LITE-2: the project's integrations page offers a test database and test integrations as an option, and the lite pod is not offered it unless the user sets it up
- BEH-LITE-2: a test database configured on the integrations page is used by the lite pod, and its connection settings never point at the user's production database
- BEH-LITE-2: data written to the test database survives a lite pod restart
- BEH-LITE-2: without a test database, the lite pod still uses the in-memory seeded database and a restart loses what was entered (BEH-LITE-1 behaviour kept)
- BEH-LITE-2: test integrations are used in place of real external calls, and a test integration's secrets are shown once and never read back
