# What a discussion decides goes back into the spec by itself, as notes he can see and undo
Work-item: beh-chatv2-5
Flag: the card has the agent save notes without being asked, where BEH-CHAT-6 saves only when he says so, and it never defines when a topic closes, so the owner may want a say in both (level: high)
Review: revised — saving by itself is the card's own title, not a guess, and Undo keeps it reversible; BEH-CHAT-6 stays as is on v1, so no conflict; added an assumption defining when a topic closes and made the "no topic closed" test checkable
Cards:
- BEH-CHATV2-5
Notes:
- kit#1003
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-CHATV2-5. Its contracts:
- "Not trying to navigate the codebase whilst discussion happens with the chat but can talk about design, concepts, user experience etc in realtime and have these discussions get folded back into doscumentatuon/ spec and turn into background work"
- my assumption: when a topic closes, the agent saves what was agreed as a note on the project (save_note, BEH-CHAT-6) without being asked, and Kit's line shows it with an Undo; v1's "Ask Kit to note this chat" button is not needed on v2
- my assumption: this does not change BEH-CHAT-6; v1 Chat still saves only when he asks, and saving by itself applies to Chat v2 alone
- my assumption: a topic closes when the agent states what was agreed and he confirms it or moves to another subject without objecting; the agent says "Noting: …" as it saves, so a close he did not mean is one Undo away

Test plan:
- BEH-CHATV2-5: when he confirms what the agent states as agreed in Chat v2, it calls save_note on the project with what was agreed, in his words, without him asking for a note
- BEH-CHATV2-5: while a topic is still open (nothing confirmed, no move to another subject), the chat saves nothing and calls no save_note
- BEH-CHATV2-5: the saved note shows in the thread as Kit's line with its full text and an Undo button
- BEH-CHATV2-5: Undo on that line dismisses exactly that note, Kit says "Undone: …", and the agent is told
- BEH-CHATV2-5: a save the server refuses shows "That did not go through, so nothing was done" and no note is shown as saved
- BEH-CHATV2-5: the Chat v2 page shows no "Ask Kit to note this chat" button, and the v1 Chat keeps its button unchanged
- BEH-CHATV2-5: an automatically saved note sits in the same project notes as one saved by the chat on request (BEH-CHAT-6), so it is found and reversible the same way
