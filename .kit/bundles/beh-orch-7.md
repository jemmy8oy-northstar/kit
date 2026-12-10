# The runner that takes Kit's runs is a C# program, as Kit is
Work-item: beh-orch-7
Flag: the default moves the pool token out of the CLI container, a secrets-handling choice he has not answered on the ticket (level: high)
Review: agreed — the default does not move the pool token: runner/claimer.js (BEH-USERS-9, kit#701) already holds it outside the runner container, and the C# claimer keeps that same split, so no new secrets choice is made.
Cards:
- BEH-ORCH-7
Notes:
- kit.notes.md#2026-11-07-0211
Files:
- runner/claimer.js
- backend/Balenthiran.Kit.Claimer
Context:
Blocked ticket beh-orch-7 had no reply from him, so its default applies: keep the split. The C# worker replaces runner/claimer.js as the sidecar and holds the pool token. The CLI container gets only the claim file and run token.
Spec change: contract lines on BEH-ORCH-7 record this as unreviewed, with a test that the CLI container cannot read the pool token. A review requested line asks him to restate the when/then. The when/then itself is left as it is.
Test to add (for the spec stage's Test plan, not written by triage): the CLI container cannot read the pool token.
Test plan:
- BEH-ORCH-7: the CLI container cannot read the pool token; the claim file and run token are the only credentials it is given.
</content>
