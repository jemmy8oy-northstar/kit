# Migrations against a user's production database are limited to preprod at first, or come with strong disclosure
Work-item: beh-projconf-2
Flag: the card's rule is the owner's to set (preprod only, or production with disclosure), and the test plan below assumes the preprod-only reading until he decides; the notes it cites (kit.notes.md#2026-11-02-2022) are not in kit.notes.md on this branch, so the bundle's wording is the only source for the two options (level: high)
Review: revised — the test plan mixed both readings (production refused outright, yet tests for unlocking it by accepting a disclosure); narrowed the assumption and tests to preprod-only, and the disclosure path waits on his choice
Cards:
- BEH-PROJCONF-2
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-PROJCONF-2. Its contracts:
- "With this we will need to think about migration strategies when hooked up to users production databases, maybe at first we should only handle migrations on preprod servers."
- "Or maybe we should have some strong disclosure or something where we heavily recommend that users manage their own production dbs and we take no responsibility if migrations cause data loss or db corruption or something."
- my assumption: until he decides, Kit runs migrations on preprod only and never migrates a production database; the production-with-disclosure option is not built until he chooses it

Test plan:
- BEH-PROJCONF-2: a migration request aimed at a production database is refused, nothing is run against it, and the refusal says Kit migrates preprod only.
- BEH-PROJCONF-2: a migration request aimed at a preprod database runs.
- BEH-PROJCONF-2: the project's integrations page offers no way to turn on production migrations, whether or not a production database is configured.
