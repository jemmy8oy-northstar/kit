# An epic shows the work left on it; out-of-scope features move to a new epic
Work-item: epic-work-left
Flag: the step list is my reading of his list, and moving features into a new epic changes how the epic tree is stored (level: high)
Review: escalated — the 09:48Z and 09:50Z notes are not in kit.notes.md (no 2026-11-28 entry on this branch or main), so the five-step work-left list in BEH-EPIC-10 cannot be checked against his words; the move half is safe (proposal only, new epic in BEH-EPIC-2 form). Decision: confirm the list (plan features not yet planned, review assumed specs, define the definition of done, plan the user experience, define requirements), and that BEH-EPIC-10's "the epic's count is its open steps" is a separate work-left count, not a replacement for built-out-of-total. Silence: build the list as BEH-EPIC-10 states it, show the work-left count beside built-out-of-total (never instead of it), and build BEH-EPIC-11 as propose-only via a review request.
Cards:
- BEH-EPIC-10
- BEH-EPIC-11
- BEH-EPIC-4
- BEH-EPIC-8
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:48Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:50Z
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh (FEAT-EPICS: BEH-EPIC-4, BEH-EPIC-8, new BEH-EPIC-10 and BEH-EPIC-11)
- prototypes/behaviour-ast/ui/src/epics.ts (epic counts, epicsOfTicket)
- prototypes/behaviour-ast/ui/src/components/ (the epic board and the epic page)
Context:
Epic board (BEH-EPIC-4) and epic page (BEH-EPIC-8) count behaviours built out of total today. Work left (BEH-EPIC-10) is separate from that count and must not replace it. Epic status toward the goal counted from tickets is BEH-TICKET-8 in kit.beh; do not change it here.
Epic blocks are parsed by the corpus parser (`epic EPIC-...`, BEH-EPIC-2), so a new epic from BEH-EPIC-11 is written in that same form.
09:50Z is a proposal, not a move: Kit raises a review request and changes nothing until he approves.
Test plan:
- BEH-EPIC-4: the epic board card shows the epic's open work-left steps beside its built-out-of-total progress
- BEH-EPIC-4: the epic card's built-out-of-total count is the same before and after a work-left step is added or closed
- BEH-EPIC-8: the epic page lists its open work-left steps, and its built-out-of-total count is unchanged by them
- BEH-EPIC-8: an epic with no definition of done lists "define the definition of done" as one of its work-left steps
- BEH-EPIC-10: each open item (feature to plan, spec to review, definition of done, user experience, requirements) is one step, and closing the item removes its step
- BEH-EPIC-10: an epic's work left is read from its features and specs and is not written into the corpus; the epic's status toward the goal (BEH-TICKET-8) is not changed by it
- BEH-EPIC-11: with a definition of done set, a feature whose own text does not serve it produces one review request on the epic, naming that feature and the new epic it would go to
- BEH-EPIC-11: a feature whose text serves the definition of done is not named in any proposal
- BEH-EPIC-11: no feature's `in` line changes before the review request is approved
- BEH-EPIC-11: approving writes a new `epic EPIC-…` block with its project as its one `in` line, which the corpus parser accepts (BEH-EPIC-2)
- BEH-EPIC-11: approving points each moved feature's epic `in` line at the new epic, and keeps the feature's id and its other parents
- BEH-EPIC-11: an epic with no definition of done proposes no new epic
