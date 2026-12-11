# Kit keeps a rough sense of how technical each user is, and pitches replies to it
Work-item: beh-chat-18
Flag: the profile is read per chat from his own messages with a short word list and a half-of-messages threshold, not kept per user, and the hand-edit signal is not read; four existing triage tests and one depth test now expect the plain-owner wording line (level: high)
Review: escalated — the build is a per-chat word-list guess, not kept per user and blind to the hand-edit sign, short of his own contract on the card ("keeps a rough profile of each user ... whether they hand-edit the repo"); the gaps are recorded honestly as contract left and the card stays pending, but whether this slice is acceptable, and whether existing chats should now get the plain-owner wording line (the five changed tests), is his call. Silence: keep the per-chat wording-only slice as a first step, leave BEH-CHAT-18 pending with the contract left lines as the remainder, and make a per-user store plus the hand-edit sign the next bundle on this card
Cards:
- BEH-CHAT-18
Notes:
- kit-ui.notes.md#2026-11-06-0001
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-chat-18 had no reply from him, so its default applies: build it invisible and wording-only, as the bundle plans. The spec change adds one contract line to BEH-CHAT-18.
Keep the needs-context question open on the card (should the user see and correct their profile, or should it stay invisible?). Revisit the visibility test once he answers.
Built:
- BEH_CHAT_18_two_owners_whose_profiles_differ_get_the_same_actions_and_offers_for_the_same_item (backend/Balenthiran.Kit.Tests/TriageTests.cs)
- BEH_CHAT_18_a_reply_to_a_plain_owner_explains_terms_a_technical_one_leaves_them_and_the_rest_of_the_reply_is_unchanged (backend/Balenthiran.Kit.Tests/TriageTests.cs)
- BEH_CHAT_18_no_owner_words_adds_no_clause_and_the_inbox_turn_is_unchanged (backend/Balenthiran.Kit.Tests/TriageTests.cs)
- BEH-CHAT-18: opening KitChat shows no profile, technical-level label or correction control anywhere in KitMain (prototypes/behaviour-ast/ui/src/pages/Chat.test.tsx; passes at once, since nothing is shown to test against)
- Whole suite: backend 2553 tests, 2551 passed in the sandbox's invariant-globalization run; the 2 that failed, ReportConformanceTests.Report_reproduces_Node_on_the_branches_the_goldens_miss and ReportConformanceTests.Globalization_is_ICU_so_locale_order_is_reachable, passed on a rerun with ICU; UI 794 tests, 793 passed and 1 todo; kit and kit-ui stage-0 checks pass
Test plan:
- BEH-CHAT-18: opening KitChat shows no profile, technical-level label or correction control anywhere in KitMain (default: invisible; revisit when he answers the needs-context question).
- BEH-CHAT-18: two users whose profiles differ get the same actions, buttons and links for the same item; the profile changes no action Kit takes and no panel it shows.
- BEH-CHAT-18: a reply to a profile marked non-technical explains terms that a reply to a technical profile leaves unexplained; the rest of the reply text is unchanged.
