# Notes show a triage tag once triaged
Work-item: notes-show-triage-tag
Flag: the earlier wording was wrong: BEH-TICKET-6 in kit.beh already covers this, so no card is added; the cited note 2026-11-24 22:45Z is not in kit.notes.md or any file in the repo, so its wording is taken from the Context below, and the mark is stored beside the note, which touches how Kit stores his notes (level: high)
Review: agreed — checked: BEH-TICKET-6 is in kit.beh with the tag, triage-sets-it and stored-beside-the-note assumptions as unreviewed contracts, so the user can deny the storage choice there; the 2026-11-24 22:45Z note is indeed absent from kit.notes.md, and the card and Context carry its wording, so nothing here needs a decision before building
Cards:
- BEH-TICKET-6
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 22:45Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit.notes.md
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
- The note asks that a note show a triage tag once triage has taken it. Only the Notes page shows it, beside the existing source tag (chat, note button, agent), which kit-ui's BEH-NOTE-15 already covers.
- Triage sets the tag; the user does not type it. Where the mark is stored (a line beside the note, or elsewhere) is the builder's choice; the note's own text is not edited.
- Untriaged notes show no tag. Kit already has triage (BEH-TICKET-2), so the tag is set when triage makes a bundle, a set-aside or a backlog item from the note.
Test plan:
- BEH-TICKET-6: a note triage has not reached shows no triage tag on the Notes page, and still shows its source tag if it has one.
- BEH-TICKET-6: a note triage turned into a bundle shows the triage tag beside its source tag.
- BEH-TICKET-6: a note triage set aside shows the triage tag.
- BEH-TICKET-6: a note triage put in the backlog shows the triage tag.
- BEH-TICKET-6: the triage mark is stored beside the note; the note's own text is byte-identical before and after triage.
- BEH-TICKET-6: a note the user writes with the word "Triaged" in its text shows no triage tag; only triage sets it.
