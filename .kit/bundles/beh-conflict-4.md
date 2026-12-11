# The spec is indexed, so a behaviour like a new one is found quickly
Work-item: beh-conflict-4
Flag: no card is added or changed; the blocked default parks BEH-CONFLICT-4 out of Cards, as the spec-conflict-handling bundle left it (level: low)
Review: agreed — BEH-CONFLICT-4 is listed only so the bundle has a Cards entry; it is pending with needs-context in the spec, so nothing is built and no spec changes
Cards:
- BEH-CONFLICT-4
Notes:
- kit.notes.md#2026-11-02-1747
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-conflict-4 had no reply from him, so its default applies: keep BEH-CONFLICT-4 parked out of Cards, as the spec-conflict-handling bundle left it. Build nothing on it, and make no spec change.
The card needs a design first: where the index lives and what it costs to keep. If he says go, a review request proposes one.
Test plan:
- BEH-CONFLICT-4: the card in kit-ui.beh still parses as pending with needs-context, and its review line stays unreviewed, so the parked state is visible to the user.
- BEH-CONFLICT-4: the card's "contract my assumption:" line (verb matching before any vector index) is still present, so the guess stays open for him to deny.
- BEH-CONFLICT-4: no test or code for the index exists on the branch, and the diff touches only .kit/bundles/beh-conflict-4.md (no spec change).
