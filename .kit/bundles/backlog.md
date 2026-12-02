# Ideas for later: user feedback box, working status, user technical-level profile, Kit reading pod logs, chat transcripts, security and custom agents, external integrations and data, onboarding tour, project integrations and secrets, lite hosting, project spaces, market research, hosted coding agent and token-credit pricing, reading the queue from CLAUDE.md, design ticket setting, pipeline timeline
Work-item: backlog
Flag: the 12-01 design-ticket setting is new and the owner is still thinking; it changes how Kit stores project settings, and the 11-24 timeline changes how Kit shows work (level: high)
Cards:
- BEH-FEEDBACK-1
- new: Kit shows when it is working
- BEH-CHAT-18
- BEH-EXTDATA-2
- BEH-TRANSCRIPT-1
- BEH-SECAGENT-1
- BEH-AGENTS-1
- BEH-HOOKOUT-1
- BEH-HOOKIN-1
- BEH-EXTDATA-1
- BEH-TOUR-1
- BEH-PROJCONF-1
- BEH-PROJCONF-2
- BEH-LITE-1
- BEH-LITE-2
- BEH-SPACE-1
- BEH-SPECAGENT-5
- new: Hosted coding agent and token-credit pricing
- new: Agent reads the queue from its instructions
- new: Pipeline runs as C# async instead of a node script
- new: Rename the spec file extension from .beh (owner leans to .kit)
- new: Design the spec structure per project; one file per project is not structured
- BEH-ORCH-12
- new: Compare a paid plan and self-hosting with the free Actions minutes
- new: Promotion pipeline that deploys from main, apart from the dev gate
- new: Kit shows a hint when items need the user's action and the pipeline is not acting on them
- new: Project home page shows a timeline of the pipeline, with a coloured dot per active work item placed in its stage
- new: Per-project setting at creation: design ticket after each feature (function first), or design as a pipeline stage (design first)
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-10-16 07:30Z (backlog idea for when there are real users)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-10-26 23:12Z (Kit shows when it is working)
- ../home/app/kit/prototypes/behaviour-ast/behaviours/kit-ui.notes.md#2026-11-06 00:01Z
- ../home/app/kit/prototypes/behaviour-ast/behaviours/kit-ui.notes.md#2026-11-06 13:50Z
- ../home/app/kit/prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 18:54Z (chat logging and transcript volume)
- ../home/app/kit/prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 18:57Z (security agent; custom agents)
- ../home/app/kit/prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 18:59Z (outbound hooks; inbound triggers; logs)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 19:28Z (onboarding; "let's backlog this for now")
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 20:22Z (project secrets page; migration strategy; lite hosting)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-02 20:27Z (project spaces; whether a global board is still worth having)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-03 10:19Z (market research and competitor analysis)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-03 11:17Z (does reading the queue need to be built into CLAUDE.md)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-04 00:52Z (hosting the user's coding agent; pricing)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-04 00:57Z (duplicate of 00:52Z, filed once here)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-07 02:11Z (pipeline as a node script; C# async suggested)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-07 21:13Z (rename the .beh extension; owner leans to .kit)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-07 21:14Z (design the spec structure properly)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-12 08:08Z (minutes used up; paid plan, self-hosting, free tier?)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-12 08:37Z (pipeline for deployment; promotion pipeline from main)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-14 08:27Z (minimising credit use while private)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-18 00:14Z (hints when items need the user's action; tentative)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 23:20Z (pipeline timeline on the project home page)
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:11Z (design ticket after each feature, or design first; set per project)
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh (lines ~3205 onward: FEAT-CHAT-TRANSCRIPTS, FEAT-SECURITY-AGENT, FEAT-CUSTOM-AGENTS, FEAT-HOOKS-OUT, FEAT-HOOKS-IN, FEAT-EXTERNAL-DATA)
- prototypes/behaviour-ast/behaviours/kit-ui.beh (BEH-CHAT-18, BEH-FEEDBACK-1, BEH-TOUR-1, BEH-PROJCONF-1, BEH-PROJCONF-2, BEH-LITE-1, BEH-LITE-2, BEH-SPACE-1, BEH-SPECAGENT-5)
- prototypes/behaviour-ast/behaviours/kit-ui.beh (BEH-ORCH-12, the private-project minutes card on main)
- prototypes/behaviour-ast/behaviours/kit.notes.md (the notes listed above)
Context:
Ideas only, not to be specced or built now. Existing cards already hold their ideas in kit-ui.beh; the new cards are unspecced. This run edited no spec.
Working status (10-26) is a backlog idea by the owner's words; pick it up only if showing working state costs little. Feedback is BEH-FEEDBACK-1.
Technical-level profile (11-06 00:01Z, BEH-CHAT-18): unspecced, waits for more detail from the owner.
Pod logs (11-06 13:50Z): BEH-EXTDATA-2, wanted later, unscheduled. Branch kit/work/kit-reads-pod-logs exists on origin from earlier work; it is not an open ticket.
Chat logging (18:54Z): BEH-TRANSCRIPT-1, personal transcript volume outside the repo; needs a cluster volume.
Security (18:57Z): BEH-SECAGENT-1 is off by default and spends per audit, so it waits on the spend cap. BEH-AGENTS-1 reuses its switch and ticket filing.
Integrations (18:59Z): BEH-HOOKOUT-1, BEH-HOOKIN-1 (public credentialed endpoint, needs his go), BEH-EXTDATA-1; each needs a platform choice or his decision.
Onboarding (19:28Z): BEH-TOUR-1. Its contract says built, but he asked to backlog it; he should confirm which he means.
Secrets, migrations, lite hosting (20:22Z): BEH-PROJCONF-1 waits on the vault choice in BEH-USERS-5; BEH-PROJCONF-2 is his migration rule to set; BEH-LITE-1 waits on claude-code-bot#58; BEH-LITE-2 builds on the two before it.
Project spaces (20:27Z): BEH-SPACE-1, partly built. Whether a global board is still worth having is on no card; it overlaps tester-feature-access only on the projects page, so it is not folded in.
Market research (11-03 10:19Z): BEH-SPECAGENT-5; waits on whether web search may spend and a design-session cost cap.
Queue in CLAUDE.md (11-03 11:17Z): a question for the owner; the card line is new and waits for his answer.
Hosted coding agent pricing (11-04): design thinking, no decision. The owner should decide before any card is written.
C# async pipeline (11-07 02:11Z), .beh rename (21:13Z, owner leans to .kit), spec structure per project (21:14Z): the owner's call, not built.
GitHub minutes (11-12 08:08Z, 08:37Z; 11-14 08:27Z): paid plan and self-hosting is a research question for the owner. A promotion pipeline from main is a new card, apart from the dev gate; BEH-ORCH-12 covers the private-project part. Paying for GitHub waits until the project makes money.
Hints for user action (11-18 00:14Z): new card, tentative. BEH-SCHED-1 covers per-stage schedules only.
Design ticket setting (12-01 23:11Z): the owner is still thinking. Idea: a per-project setting, chosen when the project is created, between "function first" (after each feature is built, a design ticket goes to the backlog) and "design first" (design is a pipeline stage). Rapid delivery of function versus refining the experience. New card, unspecced, not built.
Timeline (11-24 23:20Z): read first BEH-TICKET-1, BEH-TICKET-6, BEH-TICKET-4, BEH-SCHED-1, BEH-UI-6. Open question for the owner: now or later, and whether it sits beside the ticket board.
Next step toward the goal: none from this bundle; the goal is the open chat and tester work, and these wait.
