# The runner that takes Kit's runs is a C# program, as Kit is
Work-item: beh-orch-7
Flag: the C# worker must keep the pool token out of the container that runs the CLI, as the claimer sidecar does today (kit#701, runner/claimer.js). Context reads as one loop with no say on that, and the card's when/then is a KitRuns page check that tests no runner code (level: high)
Review: escalated — the flag holds. The test plan's first line only checks that the run's environment lacks KIT_RUNNER_POOL_TOKEN, but a single C# loop in the CLI's container still holds the token where the run can read it (same user, /proc/<pid>/environ). That loses the sidecar split from kit#701. With Files empty and the card's when/then a KitRuns page check, no test reaches the runner either. Decision needed: does the C# worker stay a separate claimer sidecar that holds the pool token and hands the CLI container only the run's own token (as runner/claimer.js does), or may it be one process beside the CLI? And should BEH-ORCH-7's when/then be restated as runner checks? Silence: keep the split. The C# worker replaces runner/claimer.js as the sidecar and holds the pool token; the CLI container gets only the claim file and run token. Record this as an unreviewed contract, add a test that the CLI container cannot read the pool token, and leave the card's when/then as it is, with a review request asking for it to be restated.
Cards:
- BEH-ORCH-7
Notes:
- kit.notes.md#2026-11-07-0211
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-ORCH-7. Its contracts:
- approved by him 2026-11-14, which answers the platform question: the runner's loop moves to C#. The runner image is packaging, so the change goes up as its own pull request for him to merge (claude-code-bot#83). At priority 4 it waits behind the pipeline's live defects (BEH-ORCH-1)
- his note (kit.notes.md#2026-11-07-0211): "Running kit pipeline with a node script. Surely this is perfect application for csharp async"
- my assumption: the loop that claims a run, starts the CLI, and reports usage, bundles and failure back to Kit moves into a small C# worker; the CLI run itself stays the same

Test plan:
- BEH-ORCH-7: the worker asks Kit for the next run with the pool token and no other process is given that token (the run's environment has no KIT_RUNNER_POOL_TOKEN, as pool.sh today)
- BEH-ORCH-7: an empty queue (204) makes the worker wait and claim again, with no run started
- BEH-ORCH-7: a claim answered 409 while one is outstanding is not a second claim, and the worker never holds two runs at once
- BEH-ORCH-7: a claimed run starts the CLI with KIT_RUN_ID, KIT_RUN_TOKEN, KIT_REPO, KIT_TASK, KIT_BASE_BRANCH and KIT_MODEL set as pool.sh sets them, and the run token is not written to stdout or logs
- BEH-ORCH-7: KIT_MAX_TURNS, KIT_STAGE, KIT_RUN_MAX_SECONDS and KIT_TEST_COMMAND (with KIT_TEST_BRANCH and KIT_TEST_SHA) are exported only when the claim carries them, and KIT_RUN_MAX_SECONDS is not set for a claim without maxSeconds
- BEH-ORCH-7: a claim with maxSeconds gives up at maxSeconds + 300 seconds, capped at KIT_CLAIM_MAX_SECONDS, and reports it failed with the reason "claim exit 124"
- BEH-ORCH-7: on SIGTERM an outstanding claim is reported failed with "pod exit 143" before the worker exits
- BEH-ORCH-7: a finished run reports status, usage (when written), costUsd and bundles; Kit refusing the full body sends the body without usage, then status only, and skips a body identical to the one before
- BEH-ORCH-7: a failed run reports its first line of failure text (at most 100 characters), or "run exit <code>" when it wrote none
- BEH-ORCH-7: the usage, bundles, failure and cost scratch files are removed after each run, and the claim file is written 0600 and removed after reading
- BEH-ORCH-7: the worker exits 0 after KIT_RUNS_PER_CONTAINER runs (default 20) and refuses a non-numeric value with exit 64
- BEH-ORCH-7: a worker started without KIT_URL or without the pool token exits 64 with a message naming the variable
- BEH-ORCH-7: the CLI run is the same program and arguments as kit-run today, so a run's behaviour is unchanged by moving the loop
