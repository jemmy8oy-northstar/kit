# Top bar shows the Inbox and a menu, not a row of buttons
Work-item: top-bar-inbox-and-menu
Flag: overrides BEH-NAV-4's built reading, which is under an open review request, and the top-bar cards live in kit-ui.beh, not kit.beh; the principles note is a question, not a build (level: high)
Review: escalated — the two notes the bundle rests on (2026-11-28 09:38Z, 09:40Z) are not in kit.notes.md, so the override of BEH-NAV-4's built top bar under its open review request cannot be checked; confirm the notes and that the menu reading answers that request. Silence: leave the bundle unbuilt until both notes are in kit.notes.md, then build it as written.
Cards:
- BEH-NAV-4
- BEH-NAV-1
- BEH-NAV-2
- BEH-PRIN-1
- BEH-NAV-3
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:38Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:40Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- prototypes/behaviour-ast/ui/src/App.tsx (BoardLinks, the top bar)
- prototypes/behaviour-ast/ui/src/components/ProjectNav.tsx (the project row, not the top bar)
Context:
Owner: make the top bar the Inbox and a menu button, the title inline; the menu holds the epic board, ticket board, Projects, Settings and the rest. Built today: the top bar holds Epics, Tickets, Projects and Settings (BEH-NAV-4). His newer note wins, so NAV-4's top-bar line is corrected and the review request on it stays open for him.
Ideas and Principles stay reachable from the menu, so BEH-IDEA-1 and BEH-PRIN-1 still hold as pages in the navbar.
Principles (09:40Z) is a question: do we need them visible at all. Spec keeps them until he answers; no build removes the page or the project tab.
Review: neither cited note is in kit.notes.md (its last entry is 2026-11-15), so the spec lines citing kit.notes.md#2026-11-28-0938Z point at nothing yet. BEH-NAV-3 (kit-ui.beh) still says the global header keeps the epic board, ticket board, Projects and Settings, and BEH-NAV-2's older line still has the links in a scrolling row; under this bundle both read as "reached from the menu". The builder reconciles them and does not rewrite them. The menu answers BEH-NAV-4's review request (IDEA-1, PRIN-1, ACTIVITY-1, NOTIFY-1 with no top-bar link) only if he says it does.
Not the same as the open ticket tab-row-scroll-lock (BEH-NAV-4): that is the project tab row, not the top bar.
Test plan:
- BEH-NAV-4: on the board page the top bar's direct links are only the Inbox and a menu button; no Epics, Tickets, Projects or Settings button sits beside them.
- BEH-NAV-4: the title is on the same line as the Inbox and menu button, so the top bar is one line tall at wide width.
- BEH-NAV-4: opening the menu lists the epic board, the ticket board, Projects, Settings and the other global pages, and each entry navigates to its page.
- BEH-NAV-4: under a project the project tab row still shows beneath the top bar, with the active tab marked, and the top bar is unchanged there.
- BEH-NAV-1: every page shows the navbar with the Inbox and menu button; the board link is reached through the menu and, once there, the board view is marked as the current view.
- BEH-NAV-1: the projects link in the menu opens the existing project list.
- BEH-NAV-2: at 390px wide the brand, account, Inbox and menu button sit on one header line and the tagline is hidden.
- BEH-NAV-2: at 390px every global link (epic board, ticket board, Projects, Settings, Ideas, Principles and the rest) is reachable from the menu, none is lost off-screen.
- BEH-NAV-2: at wide width the header is unchanged apart from the new top bar links.
- BEH-PRIN-1: the Principles page is reachable from the menu and still lists global principles first, then each project's own.
- BEH-PRIN-1: each project page still shows its own principles, and neither the Principles page nor the project tab is removed.
