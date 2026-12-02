# His Chat transcripts are saved to a dedicated volume, outside the repo, and never for other users
Work-item: beh-transcript-1
Flag: his two contract lines are open questions ("Does the chat get logged...", "Do you think it would be good...") and the card's storing of chat transcripts on a volume touches how Kit stores his work; the card's assumption is the only decision recorded so far (level: high)
Review: escalated — his contracts are questions, not decisions: he must say whether to provision a dedicated volume for his chat transcripts (new storage, may cost money) and confirm only his own chats are kept. Silence: build the transcript writer against a configured volume path that no-ops when unset or unmounted, provision no volume, and save nothing for other users or testers.
Cards:
- BEH-TRANSCRIPT-1
Notes:
- kit.notes.md#2026-11-02-1854
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-TRANSCRIPT-1. Its contracts:
- "Does the chat get logged or saved at all when chatting with Kit? I am thinking this could have great value with the kit chat videos, however it could blow up the repo size."
- "Do you think it would be good to dedicate a volume to this for personal chat saving. Probably no need to save chats for users"
- my assumption: only his own session's chats are written, one file per conversation on the volume, readable only by him; nothing is committed to any repo and nothing is saved for a tester

Test plan:
- BEH-TRANSCRIPT-1: opening KitChat as him shows region KitMain, with the chat area present (the card's when/then)
- BEH-TRANSCRIPT-1: after a chat exchange in his session, exactly one transcript file exists for that conversation under the configured volume path, and a second exchange in the same conversation appends to that file rather than creating another
- BEH-TRANSCRIPT-1: the transcript file is readable only by his account (owner-only permissions), not by other accounts on the pod
- BEH-TRANSCRIPT-1: no transcript is written anywhere inside the repo working tree and nothing is staged or committed
- BEH-TRANSCRIPT-1: a chat session by any other user, or a tester session, writes no transcript file
- BEH-TRANSCRIPT-1: when the volume path is not configured or not mounted, the chat still works and nothing is saved, with no error shown in KitMain
