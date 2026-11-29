# Every kit project moves to the ticket boards; behaviour boards retire
Work-item: migrate-projects-to-ticket-boards
Flag: which open items count as the remaining open tickets, and whether every project (not only kit) moves, are my reading; this touches how Kit stores and shows his work (level: high)
Review: revised — the board columns in the test plan were wrong and the column-to-ticket-state mapping was left open; Context now names the real columns and the reading to build, recorded on BEH-TICKET-9 as an unreviewed assumption
Cards:
- BEH-TICKET-9
- BEH-TICKET-6
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:52Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit-ui.beh (behaviour board cards BEH-STAGE-*, BEH-BOARD-*: not edited here)
- prototypes/behaviour-ast/behaviours/ (each project .beh file; the kit ones are kit, kit-ui, kit-hosted, ideas)
- backend/Balenthiran.Kit.Database/UserProjects.cs (project detection lists any .beh on a repo's default branch)
- prototypes/behaviour-ast/ui/src/board.ts, ui/src/tickets.ts, ui/src/components/Tickets.tsx
Context:
BEH-TICKET-6 already says there is no feature or spec board, and carries the open deletion list (BEH-STAGE-1, 7, 8, 9, 10, 11, 12 and BEH-BOARD-1). That list is unconfirmed and is not touched here; retiring the boards does not delete cards.
Projects in other users' repos need their tickets written in their own repos, which this item does not reach; say so if it is wanted.
Overlaps top-bar-inbox-and-menu on BEH-NAV-4 only through the layout line that BEH-TICKET-6 points at.
The 2026-11-28 09:52Z note is not in kit.notes.md (its newest entry is 2026-11-15 15:20Z); BEH-TICKET-9 quotes it in full, so build from that quote.
Every project's corpus in prototypes/behaviour-ast/behaviours/ is in reach, not only kit's: also james-habits-app, longlist, macro-metrics, trial-habits-a, trial-habits-b and trial-lend.
The behaviour board's columns (board.ts columnOf) are proposed, review, backlog, blocked, queue, in-progress and done; a denied card is on no column. The ticket states (tickets.ts TICKET_STATES) are new, ready, planned, built and stopped, then merged. Build this reading and add it to BEH-TICKET-9 as a `contract my assumption:` line: backlog and proposed become new; queue becomes ready; in-progress becomes planned; blocked becomes ready with blockedBecause set to its needs-context line; a pending card waiting in review gets the state it would have without the request, blocked on that request; a built card still waiting on him (BEH-BOARD-23: needs-context and not pending) becomes built, blocked on its line; done and denied cards get no ticket.
Built:
- BEH_TICKET_9_a_project_with_open_behaviours_gets_one_ticket_per_open_item_and_a_built_or_stopped_behaviour_gets_none (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_each_migrated_ticket_carries_the_state_its_behaviour_shows_on_the_board (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_the_migration_covers_a_project_other_than_kit (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_after_migration_every_card_is_still_there_with_the_same_text_including_the_eight_on_the_deletion_list (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_a_project_with_no_open_behaviour_writes_no_tickets (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_a_project_that_already_has_tickets_is_not_migrated_again (backend/Balenthiran.Kit.Tests/TicketMigrationTests.cs)
- BEH_TICKET_9_a_project_whose_repo_still_holds_its_beh_files_stays_listed_after_migration (backend/Balenthiran.Kit.Tests/UserProjectsTests.cs)
- once the tickets of a project are written, its project page no longer links to its behaviour board (BEH-TICKET-9) (prototypes/behaviour-ast/ui/src/components/ProjectNav.test.tsx)
- a project with no tickets written yet keeps its behaviour board link (BEH-TICKET-9) (prototypes/behaviour-ast/ui/src/components/ProjectNav.test.tsx)
- a migrated project still has its project page, its settings and its spec pages open (BEH-TICKET-9) (prototypes/behaviour-ast/ui/src/components/ProjectNav.test.tsx)
The whole suite ran 2266 backend tests and 685 UI tests, and all passed (kit and kit-ui Stage-0 gates also pass).

Test plan:
- BEH-TICKET-9: a project with open behaviours gets one ticket per open item, and a built or stopped behaviour gets no ticket
- BEH-TICKET-9: the migration covers a project other than kit (a fixture with a second project and open work yields tickets for both)
- BEH-TICKET-9: each migrated ticket carries the state its behaviour shows on the behaviour board, by the mapping in Context: one fixture card per column (proposed, review, backlog, blocked, queue, in-progress, done, built-but-blocked, denied) pins each ticket state and blockedBecause
- BEH-TICKET-9: after migration every .beh card in the corpus is still there, with the same text, including the eight cards on BEH-TICKET-6's deletion list
- BEH-TICKET-9: once a project's tickets are written, its project page no longer links to its behaviour board, and its project page and spec files still open
- BEH-TICKET-9: a project whose repo still holds its .beh files stays listed as a project after migration (UserProjects.cs lists any .beh on the default branch)
- BEH-TICKET-9: a project with no open behaviour writes no tickets
- BEH-TICKET-6: no new test; the existing mapped tests in App.test.tsx, Board.test.tsx and ticketBoardSpec.test.ts must still pass with the migrated projects
