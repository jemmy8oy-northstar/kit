# Each user's apps get their own databases: a cheaper dev tier and a production tier
Work-item: beh-users-6
Flag: implement stopped before any code: BEH-USERS-6's own needs-context default is "their own account" AND "I build nothing here before AI support (BEH-USERS-9) is done", and BEH-USERS-9 is still pending and listed ahead of it on kit-ui.schedule; the write-only seam from BEH-USERS-5 does not exist in code either. His pricing question (kit-ui.notes.md#2026-10-31-0107) is unanswered; the Neon claims are unchecked (level: high)
Review: revised — the lapsed default (their own account) is what gets built; I dropped the three tests for Kit-made Neon databases (one project per app, asleep-not-broken, per-project usage), since they rest on an unreviewed answer and unchecked Neon claims and belong to a later card after BEH-USERS-9 and BEH-USERS-7
Cards:
- BEH-USERS-6
Notes:
- kit.notes.md#2026-10-19-1721
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-USERS-6. Its contracts:
- his list: "per-user databases (a cheaper dev tier, and a production tier)"
- his priority (kit.notes.md#2026-10-31-0058): "Ai support is higher priority than db support for now we can allow users to manage their own deployments for now". So 3 to 5: users bring their own deployments and databases until AI support (BEH-USERS-9) is done
- his second thought (kit-ui.notes.md#2026-10-26-2300): "Dbs are a lot of admin to manage right. Maybe better to outsource this at the start. Just as lovable does"
- my assumption: a hosted Postgres provider, as Lovable uses Supabase, with one project per user app and a free or branch tier for dev; Kit stores only each database's connection secret, write-only (BEH-USERS-5)
- his question (kit-ui.notes.md#2026-10-29-0804): "Do you have any other suggestions here?"
- my answer, unreviewed: (1) Neon, hosted Postgres where a database branch is cheap and sleeps when idle, so a dev tier per app is a branch: my pick; (2) Supabase, Postgres plus sign-in and file storage, Lovable's choice, more than our apps need since each has its own backend; (3) CloudNativePG on our own cluster, no new account or bill, but it is the admin he wants to avoid; (4) Oracle's Autonomous Database, same cloud as the cluster with a free tier, but not Postgres
- his question (kit-ui.notes.md#2026-10-31-0107): "would it be better to let the user integrate their own account or spin up instances for the user? Which would be better for our pricing model as well? I guess we could price the user for what they use. Do you think neon would be good for us?"
- my answer, unreviewed: their own account first. It costs Kit nothing, holds no one's data, and matches your 00:58Z call that users manage their own deployments for now; Kit then stores only their connection string, write-only (BEH-USERS-5)
- my answer, unreviewed: spinning up instances for them is the better business later, because pay-for-what-you-use only works if Kit owns the bill and can count each user's usage. Neon suits that well: one API call makes a project per user app, an idle database scales to zero so a quiet app costs almost nothing, and its usage is metered per project, which is what a per-user bill (BEH-USERS-7) needs

Built:
- Nothing. Stopped at implement: BEH-USERS-6's card says "I build nothing here before AI support (BEH-USERS-9) is done", BEH-USERS-9 is pending (priority 2, listed ahead on kit-ui.schedule), and BEH-USERS-5's write-only seam is not in code. No tests written, no code changed. Suite not run for this item.

Test plan:
- BEH-USERS-6: with no Kit-made database, a user's app accepts their own Postgres connection string and Kit calls no database provider API
- BEH-USERS-6: the connection string is written through the BEH-USERS-5 write-only seam; no page, API response or log ever returns its value
- BEH-USERS-6: each user app has a dev and a production database entry with separate connection secrets, and the dev entry never resolves to the production secret
- BEH-USERS-6: a database entry is readable and changeable only by the user who owns the app; another signed-in user gets 403 not-yours
- BEH-USERS-6: no code path in this build provisions a database or holds a provider (Neon or other) API key; Kit-made databases wait for their own card
- BEH-USERS-6: the two "my answer, unreviewed" contract lines stay unreviewed after the build; the build does not promote them to approved
