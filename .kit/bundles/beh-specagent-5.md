# In a new project's first analysis, the spec agent researches the market and competitors
Work-item: beh-specagent-5
Cards:
- BEH-SPECAGENT-5
Notes:
- kit.notes.md#2026-11-03-1019
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-specagent-5 had no reply from him, so its default applies. Build with at most 5 searches per research run. Run research only when the project starts or when he asks. Count each run as one reply against KIT_TRIAGE_DAILY_LIMIT. The spec change records these as an unreviewed contract on BEH-SPECAGENT-5.
The card's own needs-context question (how much a design session may spend) stays open until he answers.
Test plan:
- BEH-SPECAGENT-5: a new project's first analysis runs market research once and writes one note on the project naming the closest existing products, what each does and charges, and where the user's idea differs.
- BEH-SPECAGENT-5: a research run makes at most 5 web searches and stops at the 5th even when the model asks for more.
- BEH-SPECAGENT-5: opening a project that has already been analysed does not start research.
- BEH-SPECAGENT-5: research runs again only when he asks, and each such run counts as one reply against KIT_TRIAGE_DAILY_LIMIT.
- BEH-SPECAGENT-5: KIT_TRIAGE_DAILY_LIMIT set to 0 switches the daily cap off, so research runs are not refused for the cap.
- BEH-SPECAGENT-5: a research run that fails (no credit, or a model error) costs nothing from the day's allowance and reports that it failed.
- BEH-SPECAGENT-5: without the Anthropic key, research does not run and no note is written.
- BEH-SPECAGENT-5: the card carries the unreviewed contract recording the 5-search cap, runs only at project start or on request, and one reply per run.
