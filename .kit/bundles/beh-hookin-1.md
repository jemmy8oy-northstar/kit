# An external integration can trigger Kit
Work-item: beh-hookin-1
Flag: BEH-HOOKIN-1 still says "needs your go before it is built" (needs-context) and is "review unreviewed", and no go is recorded, so I built nothing; the default if you stay silent is to build nothing. It is a public endpoint that takes a credential and starts actions, which is your decision (level: high).
Review: escalated — the card itself waits on your go for a public endpoint that accepts a user-issued credential and starts actions in Kit; decide whether to build it and which one action it may start first (the test plan stubs that action). Silence: build nothing on BEH-HOOKIN-1 and take the next card toward EPIC-KIT-USERS.
Cards:
- BEH-HOOKIN-1
Notes:
- kit.notes.md#2026-11-02-1859
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-HOOKIN-1. Its contracts:
- "and even some way that external integrations can trigger kit"
- my assumption: this is the inbound half, an outside system starting something in Kit with a credential the user issues in Settings; what it may start is for him to decide, and it is a public-facing surface so it needs his review before it is built
Built:
- nothing: BEH-HOOKIN-1 needs the owner's go before it is built (public auth endpoint), and no go is recorded, so no tests or code were written.

Test plan:
- BEH-HOOKIN-1: opening the KitSettings page shows the KitMain region (the card's when/then, the only observable the card states).
- BEH-HOOKIN-1: an inbound request carrying a credential the user issued in Settings is accepted and starts the one action the user has chosen; the test uses a stub action, since what may be started is still undecided.
- BEH-HOOKIN-1: an inbound request with no credential, an unknown credential, or a revoked one is rejected and starts nothing.
- BEH-HOOKIN-1: a credential issued in Settings can be revoked there, and a request made with it afterwards is rejected.
