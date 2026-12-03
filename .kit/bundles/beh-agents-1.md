# Custom agents, such as a Kit health agent or a QA agent, run with objectives and goals the user configures
Work-item: beh-agents-1
Flag: BEH-AGENTS-1 is blocked: its needs-context waits on the owner's spend cap, and its switch and ticket filing come from BEH-SECAGENT-1 and its runs from BEH-USERS-9, none built; building it here would mean building those cards too (level: high)
Review: escalated — the block is real: BEH-AGENTS-1 cannot run before the owner sets a spend cap (money is his call), and it reuses BEH-SECAGENT-1's switch and ticket filing and BEH-USERS-9's runs, none built; he needs to set the spend cap and say whether BEH-SECAGENT-1 and BEH-USERS-9 go ahead of this card in the Queue. Silence: leave BEH-AGENTS-1 parked with nothing built, and take the next Queue item toward EPIC-KIT-USERS.
Cards:
- BEH-AGENTS-1
Notes:
- kit.notes.md#2026-11-02-1857
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-AGENTS-1. Its contracts:
- "On this point a later backlog feature could be various custom agents. Kit health agent, QA agent with configurable objectives and goals."
- my assumption: the security agent (BEH-SECAGENT-1) is the first of these, and the others reuse its switch in Settings and its way of filing tickets
Built:
- nothing: BEH-AGENTS-1 waits on the owner's spend cap (its needs-context) and builds on BEH-SECAGENT-1 and BEH-USERS-9, neither built, so no test or code was written here

Test plan:
- BEH-AGENTS-1: opening Settings shows the KitMain region listing the custom agents the user has configured.
- BEH-AGENTS-1: a user can set an objective and a goal for a custom agent, and the saved values are shown again after a reload.
- BEH-AGENTS-1: a custom agent uses the security agent's on/off switch in Settings, is off by default, and starts no run while it is off.
- BEH-AGENTS-1: each finding from a custom agent is filed as an unreviewed item on the project's board and does not change the code.
- BEH-AGENTS-1: no custom agent starts a run before the user's spend cap is set.
