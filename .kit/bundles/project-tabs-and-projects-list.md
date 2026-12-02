# Project name inline with its tabs, a Tickets tab, and a compact projects list
Work-item: project-tabs-and-projects-list
Flag: note 1 is split on purpose: its project-tab part is here and its top-bar part is in top-bar-inbox-and-menu; note 4 changes the projects page that opening-page-working-towards also changes, but asks for a different thing; BEH-NAV-7 says its tickets are ordered "blocked first then by priority, as the ticket board orders tickets", but BEH-UI-6, the board it names, is built and under review as priority first with blocked inside each priority, so the Tickets tab and the board would disagree whichever reading he picks; NAV-7 should cite whichever BEH-UI-6 reading he approves (level: high)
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
Project page: the name sits inline with the tab row; on a phone the tabs fold into a menu (BEH-NAV-6, NAV-4 tab row). Add a Tickets tab listing that project's tickets in ticket-board order (BEH-NAV-7, BEH-UI-6). Projects list: each project a compact row with name and goal, not a tall card; add a name filter (BEH-NAV-8, BEH-NARR-1). Keep the top bar, which is top-bar-inbox-and-menu's. Cards in kit.beh are written before BEH-NAV-4 so they do not clash with that bundle's edit.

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
