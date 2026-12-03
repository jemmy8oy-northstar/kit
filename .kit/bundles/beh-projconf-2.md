# Migrations against a user's production database are limited to preprod at first, or come with strong disclosure
Work-item: beh-projconf-2
Flag: the card's rule is the owner's to set (preprod only, or production with disclosure), and the test plan below assumes the preprod-only reading until he decides; the notes it cites (kit.notes.md#2026-11-02-2022) are not in kit.notes.md on this branch, so the bundle's wording is the only source for the two options (level: high)
Cards:
- BEH-PROJCONF-2
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-PROJCONF-2. Its contracts:
- "With this we will need to think about migration strategies when hooked up to users production databases, maybe at first we should only handle migrations on preprod servers."
- "Or maybe we should have some strong disclosure or something where we heavily recommend that users manage their own production dbs and we take no responsibility if migrations cause data loss or db corruption or something."
- my assumption: until he decides, Kit runs migrations on preprod only; a production database is never migrated by Kit without the disclosure having been shown and accepted

Test plan:
- BEH-PROJCONF-2: with the preprod-only reading in force, a migration request aimed at a production database is refused and nothing is run against it.
- BEH-PROJCONF-2: a migration request aimed at a preprod database runs.
- BEH-PROJCONF-2: a production migration is refused until the data-loss disclosure has been shown on the project's integrations page.
- BEH-PROJCONF-2: the disclosure shown names the data-loss and corruption risk and recommends the user manage their own production database; it is not shown as accepted before the user acts on it.
- BEH-PROJCONF-2: accepting the disclosure records who accepted it and when, and a later refusal or withdrawal of acceptance stops production migrations again.
- BEH-PROJCONF-2: the production option is not offered to a project with no production database configured.
