# When the bot wakes, it reads how the pipeline did and fixes its weakest stage
Work-item: beh-orch-6
Flag: the card's built lines cover the read key and the summed Runs row, but no built line or card covers the bot's fix-the-weakest-stage loop the Context assumptions describe, so it is unclear whether that loop belongs on BEH-ORCH-6 or on a card of its own (level: low)
Review: agreed — the loop is the card's own title and its last test-plan line already names it as not yet built, so it belongs on BEH-ORCH-6 and the bundle stands; the read key and Runs row are the built groundwork for it
Cards:
- BEH-ORCH-6
Notes:
- kit#714
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-ORCH-6. Its contracts:
- approved by him 2026-11-14. I read that as yes to the question this card carried, whether the bot gets a read-only key for Runs. The key is an auth change, so I build it and he merges it. He can deny it
- his Runs screenshot (kit#803, 2026-11-14) is the screenshot route this card offered until the key exists. The weakest stage it shows is triage: two runs today finished, pushed no bundle, and will be paid for again (BEH-ORCH-1)
- his note (kit#714, 2026-11-07): "we also probably need some kind of feedback loop so that we can ensure that the pipeline keeps improving in development, maybe even it reports back when things are not going well in production as well"
- my assumption: at each scheduled wake the bot reads the items the pipeline stopped, its flags and how their reviews came out, and what each item cost, and fixes the stage that did worst, one change at a time
- my assumption: a work item's runs are summed on Runs, so what an item cost is read in one place
- my assumption: reports from production wait on the Backlog until the pipeline does the work of real users
- built: each pipeline run records its work item (agent_runs.work_item, null for triage), and Runs sums an item's runs, tokens and cost in one row (kit#751)
- built: with KIT_BOT_READ_TOKEN set, a GET carrying "Authorization: Bearer <that token>" is read as the operator, so the bot reads Runs, the pipeline and the projects with no session; it never writes, a wrong token is the same 401 as none, unset changes nothing, and a session cookie wins over it. The token comes from a `kit-bot-read` secret he creates
Test plan:
- BEH-ORCH-6: with KIT_BOT_READ_TOKEN set, a GET of Runs carrying "Authorization: Bearer <that token>" and no session returns the Runs data as the operator
- BEH-ORCH-6: the same bearer GET reads the pipeline and the projects with no session
- BEH-ORCH-6: a POST, PUT or DELETE carrying the bearer token is refused and writes nothing
- BEH-ORCH-6: a wrong bearer token gets the same 401 as no credentials at all
- BEH-ORCH-6: with KIT_BOT_READ_TOKEN unset, a bearer header changes nothing and gets the 401
- BEH-ORCH-6: a valid session cookie sent with a bearer header is read as the session user, so the cookie wins
- BEH-ORCH-6: a pipeline run records its work item in agent_runs.work_item, and a triage run records null
- BEH-ORCH-6: opening page:KitRuns shows one row per work item with its runs, tokens and cost summed; triage runs (null) join no item's row
- BEH-ORCH-6: an item with runs whose total is zero or not yet recorded shows a row without crashing the page
- BEH-ORCH-6: given stopped items, their flags, review outcomes and costs, the wake logic names the weakest stage and proposes one change, and changes no other stage (the loop is not built yet; this is the test it must pass)
