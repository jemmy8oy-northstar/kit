# The discussion can later be a quick voice call, not only a chat
Work-item: beh-chatv2-7
Flag: BEH-CHATV2-7 is marked pending with needs-context "Voice is a new paid dependency (speech in and out), so it waits on your call on spend", so the owner must decide on spend before any build; the bundle asks for a test plan only (level: high)
Review: escalated — voice adds a paid speech-in/out dependency, so the owner must decide whether to approve that spend (and which provider/budget) before BEH-CHATV2-7 is built; the card's own pending/needs-context says so and no Files are listed to build against. Silence: keep BEH-CHATV2-7 parked as pending, build and spend nothing on it, and take the next item in the Queue.
Cards:
- BEH-CHATV2-7
Notes:
- kit#1003
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-CHATV2-7. Its contracts:
- "Thinking in the future these could even become quick call discussions not just chat"

Test plan:
- BEH-CHATV2-7: while the card stays pending, Chat v2 (page:KitChat, region:KitMain) shows no call control, and no speech service is called; once the owner lifts pending and approves the spend, a call starts from Chat v2 and its turns land in the same transcript as the chat
