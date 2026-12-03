# A security agent is switched on or off in Settings, audits a project's code and files tickets for what it finds
Work-item: beh-secagent-1
Flag: Partly built: only the switch. The Settings row, the POST route and the `# kit:security on` line are built and tested. The audit and the filing of findings (test plan lines 3 to 5) are NOT built: nothing in the repo can return a run's findings to the server (the pool's finished report carries no text), a server-side audit would need a file listing of other projects' repos that Kit does not have, and test line 4 forbids writing findings to the repo. The card stays pending, and its tests are not mapped in kit-ui.tests.json because the gate refuses a mapped test on a pending card. Default I act on: the switch records the choice and starts no audit until he says how findings reach the board (level: high)
Review: escalated — the switch is built and tested, but the audit and filing (test plan lines 3 to 5) need a person to choose how findings reach the board: a new route the agent posts findings to, findings carried in the pool's finished report, or a server-side audit. The card rightly stays pending with its tests unmapped. Silence: keep the switch as built, start no audit, leave BEH-SECAGENT-1 pending, and take the next card in the Queue.
Cards:
- BEH-SECAGENT-1
Notes:
- kit.notes.md#2026-11-02-1857
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SECAGENT-1. Its contracts:
- "Kit backlog feature - a security agent. An agent that can be switched on and off in settings which can do an audit on the code base and flag any security issues and create tickets to address them."
- my assumption: off by default, because an audit spends; each finding becomes an unreviewed item on the project's board rather than a change to the code
Built:
- BEH-SECAGENT-1 (Settings.test.tsx): "the security agent is off by default, so a fresh project's settings show it switched off and post nothing on opening"
- BEH-SECAGENT-1 (Settings.test.tsx): "switching the security agent on posts it for that project and says so"
- BEH-SECAGENT-1 (Settings.test.tsx): "switching the security agent off again posts it off for that project and says so"
- BEH_SECAGENT_1 (SecurityAgentTests.cs): "the security agent is off unless the primary file says on"
- BEH_SECAGENT_1 (SecurityAgentTests.cs): "switching it on writes the line and switching it off removes it"
- Suite: backend 2524 ran, 2522 passed, and 2 ICU-locale tests fail only under DOTNET_SYSTEM_GLOBALIZATION_INVARIANT here (they pass with ICU, 14 run); UI 750 ran, 749 passed, 1 todo; lint, build and both Stage-0 gates pass.
Test plan:
- BEH-SECAGENT-1: the security agent is off by default, so a fresh project's KitSettings shows it switched off and no audit runs
- BEH-SECAGENT-1: switching the agent on in KitSettings persists the setting and switching it off again stops any further audit
- BEH-SECAGENT-1: an audit of a project's code produces one finding per security issue, each with the file it concerns
- BEH-SECAGENT-1: each finding is filed as an unreviewed item on the project's board and no file in the repo is changed
- BEH-SECAGENT-1: an audit with no security issues files no tickets
