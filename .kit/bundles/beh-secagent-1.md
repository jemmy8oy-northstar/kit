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
Blocked ticket beh-secagent-1 had no reply from him, so its default applies: keep the Settings switch as built, start no audit, and leave BEH-SECAGENT-1 pending. An audit spends model tokens and waits on his spend cap (BEH-USERS-9). The spec change adds one contract line to BEH-SECAGENT-1. The card stays pending, so it gets a "contract left" line naming the audit and the ticket filing as not built.
Test plan items 1 to 3 were already written in d1ae5d62 (SecurityAgentTests.cs, Settings.test.tsx) and pass unchanged; this run added item 4 and a check that the switch writes only its own line.
Built:
- BEH_SECAGENT_1_with_the_agent_on_or_off_the_switch_changes_no_behaviour_because_no_audit_is_built (backend/Balenthiran.Kit.Tests/SecurityAgentTests.cs)
- BEH-SECAGENT-1: with the agent on or off, no audit runs and no ticket is filed: a switch reaches only the security route (prototypes/behaviour-ast/ui/src/pages/Settings.test.tsx)
- Whole suite ran 3276 tests (backend 2525, UI 751), not all passed: 3273 passed, 1 todo, 2 failed. Failing, both environmental (ICU locale order, rerun alone and failed again under DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1): ReportConformanceTests.Report_reproduces_Node_on_the_branches_the_goldens_miss and ReportConformanceTests.Globalization_is_ICU_so_locale_order_is_reachable
Test plan:
- BEH-SECAGENT-1: a fresh project's KitSettings shows the security agent switched off, and opening the page starts no audit
- BEH-SECAGENT-1: switching the security agent on in KitSettings persists it for that project and says so
- BEH-SECAGENT-1: switching it off again persists it off for that project and says so
- BEH-SECAGENT-1: with the agent off or on, no audit runs and no ticket is filed, since the audit is not built and waits on BEH-USERS-9
