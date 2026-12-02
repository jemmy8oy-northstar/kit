# Top bar shows the Inbox and a menu, not a row of buttons
Work-item: top-bar-inbox-and-menu
Flag: overrides the built top bar of BEH-NAV-4, which is under an open review request, and adds Notifications to the menu for him alone (level: high)
Cards:
- BEH-NAV-4
- BEH-NAV-5
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:04Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:05Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- prototypes/behaviour-ast/ui/src/App.tsx
- prototypes/behaviour-ast/ui/src/components/ProjectNav.tsx
Context:
Top bar: the Inbox and a menu button, inline with the title. The menu lists Epics, All Tickets, Projects, Settings, Notifications (him only), and the rest (Ideas, Principles). Wide screen: dropdown from the button. Phone: full panel. Built today: top bar shows Epics, Tickets, Projects, Settings (BEH-NAV-4 built line); the open review request on it stays for him.
Ideas and Principles stay reachable from the menu.
Not in this bundle: the project tab row (its own bundle, project-tabs-and-projects-list).
kit-ui.beh still says the old header in BEH-NAV-1 to BEH-NAV-3 and BEH-NOTIFY-1 ("reached from the navbar"); reconcile them to "reached from the menu" in this bundle, not in kit.beh.
Old refs kit.notes.md#2026-11-28-0938Z and 0940Z are not in kit.notes.md; the 23:04Z and 23:05Z notes are the current asks. Principles (0940Z) is a question: keep the page until he answers.
Test plan: on the board, the top bar's direct links are only the Inbox and a menu button; the menu opens and lists every global page; Notifications appears in it only for him; under a project the tab row is unchanged; at 390px the header is one line.
