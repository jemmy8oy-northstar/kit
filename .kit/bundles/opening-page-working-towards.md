# Opening page shows the projects page with Working towards first
Work-item: opening-page-working-towards
Flag: the note does not say which card the opening page belongs to, and "the current projects page" plus "first thing that shows" could mean the projects list or each project's own lead; I read it as the projects page opens first and each project leads with Working towards (level: high)
Review: agreed — the reading stands: the note asks for the projects page as the opening page (BEH-NAV-1) and for "Working towards: {epic}" first on each project there (BEH-NARR-1), and Projects.tsx already lists projects one per row, so both contracts fit; both are written as unreviewed assumptions the user can deny. The 2026-11-24 22:46Z entry is not in kit.notes.md on this branch or main, so the quote in Context could not be checked against the note itself
Cards:
- BEH-NAV-1
- BEH-NARR-1
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 22:46Z
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- prototypes/behaviour-ast/ui/src/pages/Projects.tsx
Context:
- The note says that when the UI is separated by project, the opening page should be the current projects page, and "Working towards: {epic}" should be the first thing shown.
- BEH-NARR-1 (kit-ui.beh) already builds "Working towards" on the project page. The new contract asks for it on the projects page too, and first.
- BEH-NAV-1 (kit-ui.beh) has the navbar and the projects link. The new contract makes the projects page the opening page once the UI is split by project.
- The cards live in kit-ui.beh, not kit.beh, so the spec edit went there.
- No open ticket covers this, so it is a new slug.
Test plan:
- BEH-NAV-1: opening the app at / shows the projects page (KitProjects) with the navbar (KitNav) on it, and the navbar marks the projects link as the view you are on.
- BEH-NAV-1: the navbar's board link (KitNavBoard) still opens the board (KitBoardTitle) from the projects page.
- BEH-NARR-1: on the projects page each project row shows "Working towards: {epic}" with the goal epic linked, and it is the first element in that row, before its other content.
- BEH-NARR-1: the epic shown on the projects page is the same goal epic the project page shows as "Working towards" (first open epic in the corpus, skipping any whose title parks it out of scope).
- BEH-NARR-1: the project page still leads with "Working towards" after the projects-page change (no regression to the built contract).
