# The chat shows the state of the item it is showing him
Work-item: beh-chat-19
Flag: "the state" is read as the board column (columnOf in ui/src/board.ts: Review requested, Proposed, Backlog, Queue, Blocked, In progress, Done, Denied), not the raw review state; he may want the raw state or the pending/built flag instead, and Files is empty so the card's Chat page files are not listed (level: high)
Review: revised — the board column is the reading the card's own assumption asks for ("the state the board shows"), and that assumption is already an unreviewed contract he can deny, so no decision is needed; added ui/src/board.ts (columnOf) to Files, the chat-in-hand files are left for the implement stage to find
Cards:
- BEH-CHAT-19
Notes:
- kit.notes.md#2026-11-15-1250
Files:
- ui/src/board.ts
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-CHAT-19. Its contracts:
- his note (kit.notes.md#2026-11-15-1250): "When in chat you should see the state of the top of stack item that you are being shown"
- my assumption: the state is the one the board shows for that item (for example pending, approved, blocked, built), next to its id, and it updates when he answers the item from the chat

Test plan:
- BEH-CHAT-19: with an item in hand, the chat-in-hand block shows the item's board column as text next to its id, not the id alone.
- BEH-CHAT-19: each column is labelled as the board names it: a review request reads Review requested, a needs-context item reads Blocked, a paused one reads Backlog, a built one reads Done, a pending one with no schedule place reads Queue.
- BEH-CHAT-19: Approve in the chat changes the label to the item's new column without a reload.
- BEH-CHAT-19: Undo after Approve puts the previous label back.
- BEH-CHAT-19: Skip to next item shows the label of the next item in hand, not the skipped one.
- BEH-CHAT-19: with nothing in hand, no state label is shown.
- BEH-CHAT-19: the state is shown as words, so it reads without colour.

Built:
- BEH-CHAT-19: with an item in hand, the chat-in-hand block shows its board column as text next to its id (Chat.test.tsx).
- BEH-CHAT-19: each column is labelled as the board names it, for a review request, a proposed item, a paused one and a needs-context one (Chat.test.tsx).
- BEH-CHAT-19: a pending item with no schedule place reads Queue, and a built one Done, as the board names them (Chat.test.tsx).
- BEH-CHAT-19: Approve in the chat brings up the next item with its own label, with no reload (Chat.test.tsx).
- BEH-CHAT-19: Undo after Approve puts the previous label back (Chat.test.tsx).
- BEH-CHAT-19: Skip to next item shows the label of the next item in hand, not the skipped one (Chat.test.tsx).
- BEH-CHAT-19: with nothing in hand, no state label is shown (Chat.test.tsx).
- BEH-CHAT-19: the state is shown as words, so it reads without colour (Chat.test.tsx).
Whole suite: 2365 backend tests (dotnet test ./backend) and 708 UI tests (npm test) ran, plus lint, build and both stage-0 gates; all passed.
