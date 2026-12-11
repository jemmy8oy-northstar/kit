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
Test plan:
- BEH-TRANSCRIPT-1: with the volume path unset, a chat turn on POST /api/projects/:app/chat still replies 200 and writes no file anywhere.
- BEH-TRANSCRIPT-1: with the path set but not mounted (missing directory or not a mount point), the writer does nothing and the turn still replies 200.
- BEH-TRANSCRIPT-1: with the path mounted, one turn from his session writes one file for that conversation under the configured path.
- BEH-TRANSCRIPT-1: a turn from another user's session, or from a tester, writes no file at all.
- BEH-TRANSCRIPT-1: nothing is written under the repo tree, and no file is staged or committed by the writer.
- BEH-TRANSCRIPT-1: the written file is created with owner-only permissions, so it is readable by him alone.
- BEH-TRANSCRIPT-1: a write error on the mounted volume (for example read-only or disk full) is swallowed, logged, and does not fail or delay the chat reply.
- BEH-TRANSCRIPT-1: the diff adds no PVC, volume claim or mount manifest; the path comes only from configuration.
