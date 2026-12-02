# Backlog tickets can depend on other tickets
Work-item: ticket-depends-on-tickets
Flag: the note does not say whether a dependency is met at done or at merged, nor whether the wake change belongs in this item; I chose done (merged) and included BEH-ROUTE-2 (level: high)
Review: agreed — both readings are recorded as unreviewed contracts he can deny (met at done (merged) in BEH-TICKET-12; wake skip in BEH-ROUTE-2 and BEH-TICKET-13), and "until the rest of the code base is ready" means merged; the wake must skip waiting tickets or they get picked up, so BEH-ROUTE-2 belongs here
Cards:
- BEH-TICKET-2 (changed: triage may add a dependent backlog ticket)
- BEH-ROUTE-2 (changed: a dependent backlog item does not wake the pipeline)
- BEH-TICKET-12 (new: triage marks a backlog ticket as depending on tickets; board shows them)
- BEH-TICKET-13 (new: a dependent ticket waits until every dependency is met)
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-02 08:01Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit.notes.md
- .kit/bundles/ticket-depends-on-tickets.md
Context:
Note: triage can add a backlog ticket marked as depending on other tickets, so it is not picked up until the rest of the code base is ready. Dependencies are named by ticket id. A dependency is met at done (merged); denied or blocked counts as unmet. Waiting tickets are skipped by the pipeline wake (BEH-ROUTE-2) and the driver (BEH-TICKET-11), and are shown on the board with what they wait on. Builder: find where backlog state and ticket priority are stored and where the wake and driver pick tickets; add the dependency mark there. Do not change how blocked tickets work (BEH-TICKET-3, BEH-TICKET-10).

Test plan:
- BEH-TICKET-2: triage adds a backlog ticket with the dependency mark and the ids it names; a dependency naming no existing ticket becomes a question on the dependent ticket and is not added silently
- BEH-ROUTE-2: a backlog item marked ready to schedule with an unmet dependency does not wake the pipeline; the same item with every dependency met wakes it
- BEH-TICKET-12: the dependency mark is stored on the ticket, not in the spec file; the board shows the dependent ticket with the ids it waits on beside it
- BEH-TICKET-12: a dependency reaching done (merged) is met; a denied dependency stays unmet
- BEH-TICKET-13: a dependent ticket with any unmet dependency is skipped by the pipeline wake, reported as wake:Waiting
- BEH-TICKET-13: the driver (BEH-TICKET-11) skips a waiting ticket and takes the next ticket by priority that has no unmet dependency
- BEH-TICKET-13: once the last dependency is met, the dependent ticket is eligible at its own priority with no note needed, and wakes under BEH-ROUTE-2
- BEH-TICKET-13: a dependency on a blocked ticket is unmet, so the dependent ticket keeps waiting; the blocked ticket's default (BEH-TICKET-10) still applies to the blocked ticket only
- BEH-TICKET-13: a dependent ticket is shown as waiting, not as blocked, and is not counted as holding a question for him
- BEH-TICKET-13 (regression): a ticket with no dependency mark is picked up and woken exactly as before, and BEH-TICKET-3 and BEH-TICKET-10 blocked handling is unchanged
