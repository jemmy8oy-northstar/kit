# Kit keeps a rough sense of how technical each user is, and pitches its replies to it
Work-item: beh-chat-18
Flag: The card is still marked pending with an open needs-context question (should the user see and correct their profile, or should it stay invisible), and the owner has not answered it; the design covers only the assumption that the profile changes wording alone (level: high)
Review: escalated — the owner must decide whether a user can see and correct their technical profile or it stays invisible; that choice sets the UI and the test plan, and Files is also empty so the builder has no starting point. Silence: build it invisible and wording-only as the bundle plans, keep the needs-context question open on the card, and revisit the visibility test once he answers.
Cards:
- BEH-CHAT-18
Notes:
- kit-ui.notes.md#2026-11-06-0001
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-CHAT-18. Its contracts:
- "Kit keeps a rough profile of each user's technical level, tracking signs such as whether they hand-edit the repo and how technical their prompts are. The profile is meant to set the tone of Kit's replies."
- my assumption: the profile only changes how replies are worded (jargon, how much is explained), never what Kit will do for the user or what it shows them
Test plan:
- BEH-CHAT-18: a hand-edit of the repo and a technical prompt each move the stored profile toward technical; a plain-language prompt moves it back toward non-technical.
- BEH-CHAT-18: for a technical profile, a reply uses the term without a gloss; for a non-technical profile, the same answer explains the term.
- BEH-CHAT-18: for the same question, a technical and a non-technical profile take the same actions and show the same items; the profile changes only the wording.
- BEH-CHAT-18: the profile is not shown anywhere on the chat page while the needs-context question is open; this test is revisited once the owner answers it.
- BEH-CHAT-18: a user with no signals gets the default wording, and one user's profile is never read in another user's session.
