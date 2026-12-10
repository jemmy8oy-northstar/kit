# Kit keeps a rough sense of how technical each user is, and pitches replies to it
Work-item: beh-chat-18
Cards:
- BEH-CHAT-18
Notes:
- kit-ui.notes.md#2026-11-06-0001
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-chat-18 had no reply from him, so its default applies: build it invisible and wording-only, as the bundle plans. The spec change adds one contract line to BEH-CHAT-18.
Keep the needs-context question open on the card (should the user see and correct their profile, or should it stay invisible?). Revisit the visibility test once he answers.
Test plan:
- BEH-CHAT-18: opening KitChat shows no profile, technical-level label or correction control anywhere in KitMain (default: invisible; revisit when he answers the needs-context question).
- BEH-CHAT-18: two users whose profiles differ get the same actions, buttons and links for the same item; the profile changes no action Kit takes and no panel it shows.
- BEH-CHAT-18: a reply to a profile marked non-technical explains terms that a reply to a technical profile leaves unexplained; the rest of the reply text is unchanged.
