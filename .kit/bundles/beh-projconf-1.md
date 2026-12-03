# Each project has an integrations page where its user configures secrets and integrations such as a database or API keys
Work-item: beh-projconf-1
Flag: BEH-PROJCONF-1 is on origin/main's kit-ui.beh but not on this branch's (it started from an older commit), and its needs-context still says it waits on the vault choice, which was made on 2026-11-03 (kit-ui.notes.md#2026-11-03-2337), and its "shown once" assumption reads differently from BEH-USERS-5's "never shown back" (level: low)
Review: revised — Context assumption reworded to "never shown back" to match BEH-USERS-5 and the test plan; the vault choice (2026-11-03) is made so the card is not blocked; the branch lacking the card is a stale base, so rebase onto origin/main before building.
Cards:
- BEH-PROJCONF-1
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-PROJCONF-1. Its contracts:
- "Kit backlog: some integration page or config page for projects where users can configure secrets and integrations such as db or api keys."
- my assumption: this builds on the per-user production secrets (FEAT-USER-SECRETS), and a secret is write-only and never shown back, matching BEH-USERS-5 (the vault choice of 2026-11-03 is made, so this is not waiting on it)

Test plan:
- BEH-PROJCONF-1: opening a project's page shows the integrations page in its main region (KitMain), listing that project's secrets and integrations.
- BEH-PROJCONF-1: the page lists each secret by name, its key names and when it was last written, and never a value.
- BEH-PROJCONF-1: saving a value writes it through the secrets store seam (write-only); reading it back, in the page, the API response or a log, never returns the value.
- BEH-PROJCONF-1: integrations and secrets configured for one project are not shown on another project's integrations page.
- BEH-PROJCONF-1: a signed-in non-operator gets 403 not-yours on any write to the integrations page (existing gate, BEH-USERS-8), and a signed-out request gets 401.
