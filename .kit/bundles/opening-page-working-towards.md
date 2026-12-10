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
Built:
- BEH-NARR-1: each project row names its goal epic as a link, after its name and before its corpus and counts
- BEH-NARR-1: the goal on the projects page is the one the project page shows, text and link alike
- BEH-NARR-1: the projects page skips an epic its title parks out of scope, as the project page does
- BEH-NARR-1: a project with no epic shows no working-towards line on the projects page
- BEH-NAV-1: at / shows the projects page with the navbar, and marks Projects as the view you are on
- BEH-NAV-1: the navbar board link opens the board from the projects page
- BEH-NARR-1: the project page still leads with Working towards, after its name and before its counts
- The whole suite ran 2182 backend tests (2181 passed, 1 failed: ClaimerSidecarTests.A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped, which fails the same way every run here and is not in this change) and 655 UI tests (5 todo) passed; the two stage-0 check gates, UI lint and UI build pass.
Test plan:
- BEH-NAV-1: opening the app at / shows the projects page (KitProjects) with the navbar (KitNav) on it, and the navbar marks the projects link as the view you are on.
- BEH-NAV-1: the navbar's board link (KitNavBoard) still opens the board (KitBoardTitle) from the projects page.
- BEH-NARR-1: on the projects page each project row shows "Working towards: {epic}" with the goal epic linked, and it is the first element in that row, before its other content.
- BEH-NARR-1: the epic shown on the projects page is the same goal epic the project page shows as "Working towards" (first open epic in the corpus, skipping any whose title parks it out of scope).
- BEH-NARR-1: the project page still leads with "Working towards" after the projects-page change (no regression to the built contract).
