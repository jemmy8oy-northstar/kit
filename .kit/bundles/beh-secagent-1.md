# A security agent is switched on or off in Settings, audits code and files tickets
Work-item: beh-secagent-1
Flag: The spec change "adds one contract line to BEH-SECAGENT-1" is already on this branch (commit 9be82515 added the default line), so I added no duplicate; I am unsure whether the bundle meant that line or a new one (level: low)
Review: agreed — the bundle meant the default line already in kit-ui.beh (BEH-SECAGENT-1, "default on ticket beh-secagent-1"); no second line is needed
Cards:
- BEH-SECAGENT-1
Notes:
- kit.notes.md#2026-11-02-1857
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-secagent-1 had no reply from him, so its default applies: keep the Settings switch as built, start no audit, and leave BEH-SECAGENT-1 pending. An audit spends model tokens and waits on his spend cap (BEH-USERS-9). The spec change adds one contract line to BEH-SECAGENT-1.
Test plan:
- BEH-SECAGENT-1: a fresh project's KitSettings shows the security agent switched off, and opening the page starts no audit
- BEH-SECAGENT-1: switching the security agent on in KitSettings persists it for that project and says so
- BEH-SECAGENT-1: switching it off again persists it off for that project and says so
- BEH-SECAGENT-1: with the agent off or on, no audit runs and no ticket is filed, since the audit is not built and waits on BEH-USERS-9
