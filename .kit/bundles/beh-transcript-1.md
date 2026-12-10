# His Chat transcripts are saved to a dedicated volume, outside the repo
Work-item: beh-transcript-1
Cards:
- BEH-TRANSCRIPT-1
Notes:
- kit.notes.md#2026-11-02-1854
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- backend: the chat session code that writes conversations (grep for Chat)
Context:
Blocked ticket beh-transcript-1 had no reply from him, so its default applies. Build the transcript writer against a configured volume path, which no-ops when the path is unset or not mounted. Provision no volume: the PVC is his to add (claude-code-bot#58). Save nothing for other users or testers.
The spec change adds one contract line to BEH-TRANSCRIPT-1.
