# Kit reads the logs of the pods it runs for a project, with nothing for the user to wire up
Work-item: beh-extdata-2
Flag: The owner's note (kit-ui.notes.md#2026-11-06-1350) says this is "wanted later, not now: keep it in the backlog, unscheduled", yet this bundle picks it as the next card toward the goal, and the card's needs-context question (does the user see these logs too, or only the agent?) is unanswered; the owner decides whether it goes ahead and how far users see it (level: high)
Review: escalated — The owner's note (kit-ui.notes.md#2026-11-06-1350) parks BEH-EXTDATA-2 as "wanted later, not now: keep it in the backlog, unscheduled", so building it now overrides him, and its needs-context question (do users see these logs, or only the agent?) is unanswered; he must decide whether to schedule it now and, if so, who sees the logs. Silence: build nothing on this card, leave BEH-EXTDATA-2 unscheduled in the backlog as his note says, and take the next card toward EPIC-KIT-USERS.
Cards:
- BEH-EXTDATA-2
Notes:
- kit-ui.notes.md#2026-11-06-1350
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-EXTDATA-2. Its contracts:
- "Kit should be able to read the internal logs of the backend and service pods that Kit has run for a project. The user should not have to wire these up, since they come from pods Kit itself runs."
- my assumption: only the pods Kit deployed for that project, read with Kit's own cluster access, never a user's credentials; that is what separates it from BEH-EXTDATA-1, which reads sources outside Kit with the user's stored secrets

Test plan:
- BEH-EXTDATA-2: opening the project page (KitProject) shows the logs region (KitMain) with the log lines of the backend and service pods Kit deployed for that project.
- BEH-EXTDATA-2: the logs are read with Kit's own cluster access; the read succeeds with no integration, secret or credential configured by the user, and no user credential is read.
- BEH-EXTDATA-2: only pods Kit deployed for that project are listed; pods of other projects and pods Kit did not deploy are not returned.
- BEH-EXTDATA-2: a signed-in user who does not own the project gets the existing per-project refusal (BEH-USERS-8, 403 not-yours) and no log lines. This assumes the existing gate applies; the card does not state it.
- BEH-EXTDATA-2: no test is written for whether the user or only the agent sees the logs until the needs-context question is answered; the plan holds that case open.
