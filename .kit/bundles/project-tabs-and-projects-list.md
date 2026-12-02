# Project name inline with its tabs, a Tickets tab, and a compact projects list
Work-item: project-tabs-and-projects-list
Flag: note 1 is split on purpose: its project-tab part is here and its top-bar part is in top-bar-inbox-and-menu; note 4 changes the projects page that opening-page-working-towards also changes, but asks for a different thing; BEH-NAV-7 says its tickets are ordered "blocked first then by priority, as the ticket board orders tickets", but BEH-UI-6, the board it names, is built and under review as priority first with blocked inside each priority, so the Tickets tab and the board would disagree whichever reading he picks; NAV-7 should cite whichever BEH-UI-6 reading he approves (level: high)
Review: revised — the flag is right that NAV-7's wording (blocked first, then priority) disagrees with the board as built (ticketColumns: priority first, blocked first within one priority), but no new decision is needed: NAV-7 says its aim is to agree with the board, and BEH-UI-6's open review already settles which order that is; Context now says to sort with ticketColumns, not the blocked-first sort above it in tickets.ts, and to record the mismatch on NAV-7 without picking a winner
Cards:
- BEH-NAV-6
- BEH-NAV-7
- BEH-NAV-8
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:04Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:07Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:08Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/ui/src/components/ProjectNav.tsx
- prototypes/behaviour-ast/ui/src/components/Tickets.tsx
- prototypes/behaviour-ast/ui/src/tickets.ts
- the projects list page under prototypes/behaviour-ast/ui/src/components (builder to find it)
Context:
Project page: the name sits inline with the tab row; on a phone the tabs fold into a menu (BEH-NAV-6, NAV-4 tab row). Add a Tickets tab listing that project's tickets in ticket-board order (BEH-NAV-7, BEH-UI-6). Order them with ticketColumns in ui/src/tickets.ts (priority 1 first, blocked first within one priority, as BEH-UI-6 is built), not with the blocked-first sort above it in that file, so the tab follows whichever BEH-UI-6 reading he approves. NAV-7's second assumption says "blocked first then by priority", but it also says its aim is to match the board, so build to the board. Add a `contract built` line on NAV-7 saying the tab uses ticketColumns and so follows BEH-UI-6's review. Do not reword either card or BEH-UI-6's review request. Projects list: each project a compact row with name and goal, not a tall card; add a name filter (BEH-NAV-8, BEH-NARR-1). Keep the top bar, which is top-bar-inbox-and-menu's. Cards in kit.beh are written before BEH-NAV-4 so they do not clash with that bundle's edit.
Built:
- BEH-NAV-6: at desktop width the project name and the tab row render on one header line, the name at the left of the tabs (ProjectNav.test.tsx)
- BEH-NAV-6: at phone width the tabs are replaced by one menu button beside the name; opening it lists the same tabs as BEH-NAV-4 and the active tab is marked in it (ProjectNav.test.tsx)
- BEH-NAV-6: the top bar still holds only Epics, Tickets, Projects and Settings, and none of them moves into the project's header line (App.test.tsx)
- BEH-NAV-6: the project header line is one flex row with the name first and the tabs after it, and the phone menu opens over the page (layout.test.ts, two tests)
- BEH-NAV-7: the project tab row has a Tickets tab, marked when its page is open (ProjectNav.test.tsx)
- BEH-NAV-7: the Tickets tab lists only the tickets of that project, and asks the server for that project alone (Tickets.test.tsx)
- BEH-NAV-7: the Tickets tab orders its tickets in the same order ticketColumns gives them on the ticket board (Tickets.test.tsx)
- BEH-NAV-7: the Tickets tab headings are h4 and add no h2 or h3 (Tickets.test.tsx)
- BEH-NAV-7: the all-projects Tickets page still lists tickets from every project (Tickets.test.tsx)
- BEH-NAV-7: the project's Tickets tab page holds that project's tickets under its tab row (App.test.tsx)
- BEH-NAV-8: each project on the projects list is one row element holding its name first and its goal line beside it, with no card markup (Projects.test.tsx)
- BEH-NAV-8: typing in the filter box narrows the rows by project name, case-insensitively; clearing it restores every row; a name that matches nothing shows an empty state (Projects.test.tsx)
- BEH-NAV-8: the opening page's projects content still shows each project's goal (BEH-NARR-1), unchanged by the new row layout (Projects.test.tsx)
Whole suite: 735 UI tests (vitest, plus lint and build) and 2416 backend tests passed; the Stage-0 gates `check kit` and `check kit-ui` pass.

Test plan:
- BEH-NAV-6: at desktop width the project name and the tab row render on one header line, the name at the left of the tabs
- BEH-NAV-6: at phone width the tabs are replaced by one menu button beside the name; opening it lists the same tabs as BEH-NAV-4 and the active tab is marked in it
- BEH-NAV-6: the top bar still holds only Epics, Tickets, Projects and Settings, and none of them moves into the project's header line
- BEH-NAV-7: the project tab row has a Tickets tab; activating it lists only tickets whose spec sits in that project, and no ticket from another project
- BEH-NAV-7: the Tickets tab orders its tickets in the same order ticketColumns gives those tickets on the ticket board, so the two views agree whichever BEH-UI-6 reading is approved
- BEH-NAV-7: the Tickets tab headings are h4 and add no h2 or h3, so the existing Board tests that count h2 and h3 still hold
- BEH-NAV-7: the all-projects Tickets page in the top bar still lists tickets from every project
- BEH-NAV-8: each project on the projects list is one row element holding its name first and its goal line beside it, with no card markup
- BEH-NAV-8: typing in the filter box narrows the rows by project name, case-insensitively; clearing it restores every row; a name that matches nothing shows an empty state
- BEH-NAV-8: the opening page's projects content still shows each project's goal (BEH-NARR-1), unchanged by the new row layout
