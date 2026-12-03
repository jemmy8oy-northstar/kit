# A user can start a preprod copy of their app from Kit and try it
Work-item: beh-preview-1
Flag: BEH-PREVIEW-1's needs-context says it waits on the platform choice (claude-code-bot#58), yet the bundle treats it as the next card toward the goal, so it is unclear whether it is buildable now (level: high)
Cards:
- BEH-PREVIEW-1
Notes:
- kit.notes.md#2026-10-31-1643
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-PREVIEW-1. Its contracts:
- "From kit I am able to spin up a preprod version of my app and use the app and play around and evaluate the success of the agents. If I find any gaps I can discuss with the realtime spec agent"
- my assumption: it waits on deploying users' apps at all (BEH-USERS-6 databases, and where their apps run), which he set below AI support on 2026-10-31; until then a user deploys their own, and Kit links to it

Test plan:
- BEH-PREVIEW-1: opening a project's page shows its main region, as the card's then-clause says
- BEH-PREVIEW-1: with no Kit-run deployment for the user, the page links to the user's own deployment and offers no preprod start (the assumption that it waits on BEH-USERS-6 and where apps run)
- BEH-PREVIEW-1: once a preprod copy exists, the page shows its address and a way to discuss gaps with the realtime spec agent (the contract's wording)
- BEH-PREVIEW-1: a failed or missing preprod shows a clear message, not an empty page
