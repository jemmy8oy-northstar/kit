# Kit can trigger an external integration when something happens in a project
Work-item: beh-hookout-1
Cards:
- BEH-HOOKOUT-1
Notes:
- kit.notes.md#2026-11-02-1859
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-HOOKOUT-1. Its contracts:
- "Another later backlog feature would be maybe hooks where kit can trigger external integrations"
- "Anyway this is probably three different features please separate and file for me."
- my assumption: this is the outbound half, Kit calling out on an event such as an item approved or a build finished; inbound (FEAT-HOOKS-IN) and reading external data (FEAT-EXTERNAL-DATA) are separate features
Test plan:
- BEH-HOOKOUT-1: with one integration configured for a project, an item approved in that project makes Kit send exactly one outbound call to that integration's address, carrying the project and the event.
- BEH-HOOKOUT-1: with one integration configured for a project, a finished build in that project makes Kit send exactly one outbound call to it, carrying the project and the event.
- BEH-HOOKOUT-1: an event in project A never calls an integration configured only for project B.
- BEH-HOOKOUT-1: with no integration configured, an approved item or finished build makes no outbound call and the event still completes as before.
- BEH-HOOKOUT-1: when the integration refuses or times out, the event still completes, and the failure is recorded on the project rather than raised to the user as an error.
- BEH-HOOKOUT-1: nothing in this change opens an inbound endpoint or accepts a call from an outside system (that is FEAT-HOOKS-IN, BEH-HOOKIN-1).
- BEH-HOOKOUT-1: nothing in this change reads external data such as logs (that is FEAT-EXTERNAL-DATA, BEH-EXTDATA-1).
