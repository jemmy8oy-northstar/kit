# A user sees what their compute and AI tokens cost, and pays for them
Work-item: beh-users-7
Flag: only part of BEH-USERS-7 is built: its usage page and the no-charge state are; the user's credit stop, the £15 subscription and its monthly expiry, bought credit and refunds have no code or tests, because no payment provider or credit store exists in this repo and the card leaves both open (level: high)
Flag: the "my reading" line mixes £ and $ with no exchange rate, and its "3 to 6 PRs" range uses Opus at the low end and Sonnet at the high end, so the Sonnet figure is about 6 to 8 PRs (level: low)
Review: escalated — the £/$ and PR-range fix already stands (a rate of $1.30 to the £ is stated; Opus 3 to 4 PRs, Sonnet 6 to 8); the open question is the unbuilt half: the credit stop, £15 subscription and monthly expiry, bought credit and refunds all need a payment provider and a credit store, which the card leaves open and BEH-USERS-9 still asks for, so he must pick the provider and where credit lives, or say to split those four into their own card. Silence: ship the usage page and no-charge state as built, and leave the four payment behaviours unbuilt on the card, waiting on his provider answer in BEH-USERS-9
Cards:
- BEH-USERS-7
Notes:
- kit.notes.md#2026-10-19-1721
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-USERS-7. Its contracts:
- his answer (kit.notes.md#2026-10-31-0058): AI support comes first, so this card waits for BEH-USERS-9, which now asks for the provider and cap
- his list: "usage, cost and payment, charging for compute and AI tokens"
- his answer (kit.notes.md#2026-10-23-0641): test users will not want to pay, so during testing Kit covers the AI cost and users bring no key of their own
- in later testing, usage is tracked and billed before anyone is charged, so a user sees a bill coming before payment exists
- his thoughts as we start to design this (kit.notes.md#2026-11-04-0052, kit.notes.md#2026-11-04-0057): a base subscription, say £15 a month, covering some number of projects, which gives £15 of monthly token credit priced with a premium, so about £10 is spent on tokens and £5 funds the pod and running costs; monthly credit expires unused, though that may push idle users to cancel; extra credit can be bought, does not expire, and needs an active subscription; refunds have to be supported
- his ask (kit.notes.md#2026-11-04-1058): "we should start recording the cost that Claude code bot incurs from kit sessions… figure out weekly cost historically? And compare to subscription cost?" Done 2026-11-04: tools/session-cost.js in claude-code-bot prices every session at API list prices, per week; the figures are on BEH-USERS-9
- my reading, unreviewed: at the measured $3 to $4 a merged PR with Opus (about half with Sonnet), and an assumed rate of about $1.30 to the £ (£10 is about $13), £10 of tokens is roughly 3 to 4 PRs a month with Opus or 6 to 8 with Sonnet, so the £15 tier fits a light user; a busy one buys credit, which is where the premium earns
- my assumption: no volume is priced, because a run needs none (BEH-USERS-9); the £5 pays for compute while a run is live

Built:
- BEH-USERS-7: a signed-in user's own runs show their tokens and cost, and never another user's (UserUsageTests.BEH_USERS_7_a_signed_in_user_sees_the_tokens_and_cost_of_their_own_runs_only)
- BEH-USERS-7: with no payment taken, nothing is charged and the cost shows as a bill to come (UserUsageTests.BEH_USERS_7_with_no_payment_taken_nothing_is_charged_and_the_cost_is_shown_as_a_bill_to_come)
- BEH-USERS-7: a run is costed at its token cost, with no compute share added (UserUsageTests.BEH_USERS_7_a_run_is_costed_at_its_token_cost_and_no_compute_share_is_added)
- BEH-USERS-7: usage is refused without a session (UserUsageTests.BEH_USERS_7_usage_is_refused_without_a_session)
- BEH-USERS-7: the usage page shows own runs and what they cost (Usage.test.tsx "shows the signed-in user own runs and what their tokens cost")
- BEH-USERS-7: the usage page says nothing is charged yet and the cost is a bill to come (Usage.test.tsx "says nothing is charged yet and that the cost is a bill that comes before any payment")
Whole suite: backend 2491 ran, 42 failed (all in ClaimerSidecarTests and RunnerScriptTests, child processes that cannot load ICU in this sandbox, failing the same on the base commit); UI 724 ran, 723 passed, 1 todo; both Stage-0 gates pass. Not all passed.

Test plan:
- BEH-USERS-7: a signed-in user's usage page shows the tokens and cost of their own runs, and never another user's
- BEH-USERS-7: with no payment taken, the usage page charges nothing and shows a bill coming before payment exists
- BEH-USERS-7: a run that would pass the user's credit is stopped before it spends, and the user is told why
- BEH-USERS-7: the £15 base subscription gives £15 of monthly token credit, and monthly credit that is not used expires at period end
- BEH-USERS-7: extra credit bought does not expire, and buying it is refused without an active subscription
- BEH-USERS-7: during testing a user's runs cost them nothing and no API key is asked of them
- BEH-USERS-7: a refund returns unused credit or payment, and the refunded amount is reflected on the usage page
- BEH-USERS-7: the £5 compute share is not metered per run; a run's charge is its token cost only
