# When the spec agent marks a feature ready, a coding agent builds it into dev and the user is told
Work-item: beh-specagent-2
Flag: Blocked, nothing built: this card waits on BEH-USERS-9, which is still pending (kit-ui.beh, priority 2, first on kit-ui.schedule; CommittedArtefactTests asserts it) and has no test mapped in kit-ui.tests.json, so the coding-agent run this card needs does not exist yet. Built the card on the run seam anyway and it would sit ahead of its own dependency. Default I act on: leave it queued until BEH-USERS-9 is built, then build this card straight after (level: high)
Review: revised — the hold stands: BEH-USERS-9 (the coding-agent run) is unbuilt, and his note says this card is built straight after it; added that note, kit-ui.notes.md#2026-11-03-2330, to Notes because Context cites it
Cards:
- BEH-SPECAGENT-2
Notes:
- kit.notes.md#2026-10-31-1643
- kit-ui.notes.md#2026-11-03-2330
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SPECAGENT-2. Its contracts:
- "As the spec is created and the agent marks it as ready for implementation the feature gets created and a worker agent picks up the agent and gets cracking"
- my assumption: "ready" is the move from the Backlog to the Queue that exists today; the coding agent is BEH-USERS-9, and "I get notified when a feature is implemented" is a notification (BEH-NOTIFY-1, BEH-NOTIFY-3)
- his question, is a coding harness such as Claude Code sufficient or necessary: sufficient. My default is the Claude Agent SDK (Claude Code's own engine, run without a terminal), given Kit's dev process as its instructions (BEH-USERS-4) and Kit's commands as tools
- his question, is a separate Kit agent needed beside it: my default is no. Kit's process and tools go into the one coding agent, and the only second agent is the spec agent, which writes no code
- his note (kit-ui.notes.md#2026-11-03-2330): the API key is in and the spend cap is the user's credit plus their own daily, weekly or monthly allowance, so this waits only on BEH-USERS-9 being built, and is built straight after it
Built:
- none: no tests written and no code changed, because BEH-USERS-9 is not built yet
- Suite: not run, since nothing changed in code
Test plan:
- BEH-SPECAGENT-2: on the board, a feature the spec agent moves from Backlog to Queue as ready appears in KitBoardQueue, and a feature still in Backlog does not
- BEH-SPECAGENT-2: marking a feature ready queues one coding-agent run for that feature only, and the spec agent itself starts no code run
- BEH-SPECAGENT-2: the coding-agent run is given the shared dev process (BEH-USERS-4) as its instructions and Kit's commands as its tools, and no API key is passed into the run
- BEH-SPECAGENT-2: when the run finishes building the feature into dev, one notification appears on the Notifications page (BEH-NOTIFY-1) and is pushed to the phone (BEH-NOTIFY-3)
