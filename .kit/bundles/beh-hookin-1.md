# An external integration can trigger Kit
Work-item: beh-hookin-1
Cards:
- BEH-HOOKIN-1
Notes:
- kit.notes.md#2026-11-02-1859
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-HOOKIN-1. Its contracts:
- "and even some way that external integrations can trigger kit"
- my assumption: this is the inbound half, an outside system starting something in Kit with a credential the user issues in Settings; what it may start is for him to decide, and it is a public-facing surface so it needs his review before it is built

Test plan:
- BEH-HOOKIN-1: opening the KitSettings page shows the KitMain region (the card's when/then, the only observable the card states).
- BEH-HOOKIN-1: an inbound request carrying a credential the user issued in Settings is accepted and starts the one action the user has chosen; the test uses a stub action, since what may be started is still undecided.
- BEH-HOOKIN-1: an inbound request with no credential, an unknown credential, or a revoked one is rejected and starts nothing.
- BEH-HOOKIN-1: a credential issued in Settings can be revoked there, and a request made with it afterwards is rejected.
