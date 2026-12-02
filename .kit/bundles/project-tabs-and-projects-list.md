# Project name inline with its tabs, a Tickets tab, and a compact projects list
Work-item: project-tabs-and-projects-list
Flag: note 1 is split on purpose: its project-tab part is here and its top-bar part is in top-bar-inbox-and-menu; note 4 changes the projects page that opening-page-working-towards also changes, but asks for a different thing (level: low)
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
