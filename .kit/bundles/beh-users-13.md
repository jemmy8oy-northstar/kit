# A user brings their own AI subscription by signing in with its provider, as a cheaper tier
Work-item: beh-users-13
Flag: not built, no tests written: the card waits on the cost work and on reading OpenAI's and Anthropic's terms, and neither is in the repo; BEH-USERS-9 is pending and runs are operator-only (KitRouter.Runs.cs:191), and no credit ledger exists (BEH-USERS-7 pending), so the test plan has nothing to call and the terms policy in test 2 cannot be verified here (level: high)
Cards:
- BEH-USERS-13
Notes:
- kit#669
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-USERS-13. Its contracts:
- his ask (kit#669, kit#678): "open ai has announced a sign in with chat gpt. Meaning users can bring there open ai subscription to my app… We can offer different tiers api, bring your own… later this is definitely a feature worth integrating."
- his answer (kit#678): the cost work (FEAT-AGENT-PIPELINE) comes first, so this waits at priority 4
- my assumption: before building, the provider's terms are read, because a subscription token used by Kit's server on a user's behalf has to be something the provider allows
- my assumption: a Claude sign-in is added the same way if Anthropic offers one, as he expects (kit#678)

Test plan:
- BEH-USERS-13: a user who signs in with their own AI subscription is offered the cheaper tier beside the API and Kit-covered options on the projects page, as in his "different tiers" ask
- BEH-USERS-13: a provider sign-in whose terms do not allow Kit's server to use the subscription token is refused, and no token is stored
- BEH-USERS-13: when the user's own subscription is used for a run, no Kit-covered AI credit is spent on that run
- BEH-USERS-13: a Claude sign-in option appears only if Anthropic offers one, and it uses the same flow as the other provider
