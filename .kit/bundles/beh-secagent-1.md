# A security agent is switched on or off in Settings, audits a project's code and files tickets for what it finds
Work-item: beh-secagent-1
Cards:
- BEH-SECAGENT-1
Notes:
- kit.notes.md#2026-11-02-1857
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SECAGENT-1. Its contracts:
- "Kit backlog feature - a security agent. An agent that can be switched on and off in settings which can do an audit on the code base and flag any security issues and create tickets to address them."
- my assumption: off by default, because an audit spends; each finding becomes an unreviewed item on the project's board rather than a change to the code
Test plan:
- BEH-SECAGENT-1: the security agent is off by default, so a fresh project's KitSettings shows it switched off and no audit runs
- BEH-SECAGENT-1: switching the agent on in KitSettings persists the setting and switching it off again stops any further audit
- BEH-SECAGENT-1: an audit of a project's code produces one finding per security issue, each with the file it concerns
- BEH-SECAGENT-1: each finding is filed as an unreviewed item on the project's board and no file in the repo is changed
- BEH-SECAGENT-1: an audit with no security issues files no tickets
