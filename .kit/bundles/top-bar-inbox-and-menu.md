# Top bar shows the Inbox and a menu, not a row of buttons
Work-item: top-bar-inbox-and-menu
Flag: overrides the built top bar of BEH-NAV-4, which is under an open review request, and adds Notifications to the menu for him alone; BEH-NAV-5 says another signed-in user is refused the Notifications page while BEH-NOTIFY-1 says their feed is empty, and the menu list here omits Activity, Health and Chat, which are still global pages (level: high)
Review: revised — the 23:04Z/23:05Z notes rightly override NAV-4's built top bar, and its review request stays open for him; the menu now also lists Activity, Health and Chat (NAV-4: "every global page"); NAV-5 vs NOTIFY-1 is built as the empty feed with a review request, since kit.beh has no kit:conflicts line (build)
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
Top bar: the Inbox and a menu button, inline with the title. The menu lists Epics, All Tickets, Projects, Settings, Notifications (him only), and the rest: Ideas, Principles, Activity, Health and Chat, each still a global page with its own URL (BEH-NAV-4: the menu lists every global page). Listing them in the menu is the reading offered to NAV-4's open review request (IDEA-1, PRIN-1, ACTIVITY-1, NOTIFY-1 with no top-bar link); he still approves or denies it. Wide screen: dropdown from the button. Phone: full panel. Built today: top bar shows Epics, Tickets, Projects, Settings (BEH-NAV-4 built line); the open review request on it stays for him.
Ideas and Principles stay reachable from the menu.
NAV-5 vs NOTIFY-1 (no kit:conflicts line, so build): NAV-5 says the page refuses another user, NOTIFY-1 says their feed is empty, and NAV-5 also says "no new check". Build that: no new check, so another signed-in user gets the empty feed as today (NOTIFY-1, BEH-USERS-8) and sees no Notifications entry. Raise a review request on BEH-NAV-5 naming BEH-NOTIFY-1 and this reading; a denial means adding a refusal. Do not reword either card to hide the conflict.
Not in this bundle: the project tab row (its own bundle, project-tabs-and-projects-list).
kit-ui.beh still says the old header in BEH-NAV-1 to BEH-NAV-3 and BEH-NOTIFY-1 ("reached from the navbar"); reconcile them to "reached from the menu" in this bundle, not in kit.beh.
Old refs kit.notes.md#2026-11-28-0938Z and 0940Z are not in kit.notes.md; the 23:04Z and 23:05Z notes are the current asks. Principles (0940Z) is a question: keep the page until he answers.
Built:
- BEH-NAV-4: on the board, the top bar holds only the Inbox and a menu button, with no Epics, Tickets, Projects or Settings button in it (App.test.tsx, new)
- BEH-NAV-4: the menu button opens the menu, and the menu lists Epics, All Tickets, Projects, Settings, Ideas, Principles, Activity, Health and Chat, each linking to its own page (App.test.tsx, new)
- BEH-NAV-4: under a project the project tab row (Overview, Chat, Inbox, Board, Runs, Health, Notes, Settings) is unchanged and sits beneath the top bar, and the menu does not replace it (App.test.tsx, new)
- BEH-NAV-4: opens the menu as a dropdown from its button on a wide screen, and as a full panel on a phone at 390px (layout.test.ts, new)
- BEH-NAV-4: at 390px the header holds the title, the Inbox and the menu button on one line (layout.test.ts, new)
- BEH-NAV-5: the operator sees a Notifications entry in the menu, and it opens the notifications page (App.test.tsx, new)
- BEH-NAV-5: a signed-in user who is not the operator sees no Notifications entry in the menu, and opening /notifications directly shows an empty feed and never the messages of the operator (App.test.tsx, new)
- BEH-NAV-5: Notifications is not a button in the top bar for any user (App.test.tsx, new)
- BEH-FLAGS-2 (BEH-NAV-4): leaves the Inbox out of the top bar when it is off for testers (FeatureGate.test.tsx, new)
- BEH-NAV-1: renders the navbar with the Inbox and the menu, and the board and the projects in the menu, on five pages (App.test.tsx, rewritten)
- BEH-NAV-2: keeps the Inbox and the menu button on the header line on a phone (layout.test.ts, rewritten)
- BEH-TICKET-6: the global menu links to the epic board and the ticket board (App.test.tsx, rewritten)
- BEH-EPIC-4: /epics opens the epic board, marked current in the menu (App.test.tsx, rewritten)
- BEH-SPACE-5: Projects and Settings in the menu, the Inbox in the top bar, no Runs link (App.test.tsx, rewritten)
- BEH-SPACE-5: the all-projects Inbox is reached from the entry page as well as the top bar (App.test.tsx, retitled)
- BEH-FLAGS-2: leaves the Epics and All Tickets entries out of a testers' menu when their board is off (FeatureGate.test.tsx, rewritten)
- BEH-FLAGS-2: shows the same feature in his menu when it is on for him (FeatureGate.test.tsx, rewritten)
- BEH-FLAGS-2: hides a board view that is off, and leaves the epic board in the menu (FeatureGate.test.tsx, rewritten)
- BEH-FLAGS-2: shows everything when the switches cannot be read, All Tickets in the menu (FeatureGate.test.tsx, rewritten)
- Board tests: links the board and the projects from the menu, switches between the epic and ticket boards with the menu entry current, Ideas is in the menu and not the top bar (Board.test.tsx, rewritten)
- Whole suite: UI 730 tests ran, 729 passed and 1 todo, with lint and build clean; backend 2444 ran, 2431 passed and 13 failed, all ClaimerSidecarTests, because the claimer child process cannot find ICU in this sandbox. The whole suite did not pass.

Test plan:
- BEH-NAV-4: on the board, the top bar's direct links are only the Inbox and a menu button, with no Epics, Tickets, Projects or Settings button in the bar
- BEH-NAV-4: the menu button opens the menu, and the menu lists Epics, All Tickets, Projects, Settings, Ideas, Principles, Activity, Health and Chat, each linking to its own page
- BEH-NAV-4: on a wide screen the menu opens as a dropdown from its button, and on a phone at 390px it opens as a full panel listing the same pages
- BEH-NAV-4: under a project the project tab row (Overview, Chat, Inbox, Board, Runs, Health, Notes, Settings) is unchanged and sits beneath the top bar, and the menu does not replace it
- BEH-NAV-4: at 390px the header holds the title, the Inbox and the menu button on one line
- BEH-NAV-5: the operator sees a Notifications entry in the menu, and it opens the notifications page
- BEH-NAV-5: a signed-in user who is not the operator sees no Notifications entry in the menu, and opening /notifications directly is shown an empty feed, never the operator's messages
- BEH-NAV-5: Notifications is not a button in the top bar for any user
