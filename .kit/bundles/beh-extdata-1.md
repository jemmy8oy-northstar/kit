# Kit can read an external data source, such as logs or a log trigger
Work-item: beh-extdata-1
Flag: BEH-EXTDATA-1 says "when opens page:KitSettings", but its integrations page (BEH-PROJCONF-1) and the other project-feature cards open page:KitProject; the page it opens may be wrong (level: low)
Review: agreed — the test plan never names a page and puts credentials on the project integrations page (BEH-PROJCONF-1), so the bundle holds whichever page BEH-EXTDATA-1 opens; the "page:KitSettings" wording is a spec detail for the card to settle when built, not a bundle fault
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
