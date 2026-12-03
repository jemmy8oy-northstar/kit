# A lite version of a user's app is hosted cheaply, with no integrations, fake data of the right shape, and an in-memory database seeded with start data
Work-item: beh-lite-1
Flag: BEH-LITE-1's needs-context says it waits on the platform choice (claude-code-bot#58), and the bundle's "cheap dotnet and react pod" does not say that choice is made; unsure whether building may start before he decides the platform and who pays for it (spends money) (level: high)
Review: escalated — BEH-LITE-1 waits on the platform choice (claude-code-bot#58) and hosting pods spends money, so he must decide which platform hosts lite versions and who pays before any pod is provisioned. Silence: build only the platform-independent parts (seeded in-memory database, fake responses of the right shape, no integrations or secrets) as a local lite mode behind a flag, test them without deploying, and provision no hosting or spend until he decides.
Cards:
- BEH-LITE-1
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-LITE-1. Its contracts:
- "host some really light version of there app maybe call it a lite version where there are no integrations, external dependencies mostly return bogus faker data or something but of the correct shape, and maybe these pods spin up with an in memory db which is injected with some start data to enable basic use and testing."
- "Here we wouldnt need a block volume or anything just a really cheap dotnet and react pod."
- my assumption: this is the stage before a user sets up a database, and a restart loses whatever was entered

Test plan:
- BEH-LITE-1: a lite version deploys as one dotnet pod and one react pod, with no block volume or other persistent volume attached.
- BEH-LITE-1: on start, the lite pod's in-memory database is created and filled with the project's start data, so basic reads return rows without any database being set up.
- BEH-LITE-1: a call the app makes to an external dependency in the lite version returns fake data whose shape (field names and types) matches the real response.
- BEH-LITE-1: the lite version reads no project integration or secret, and makes no outbound call to a real external service.
- BEH-LITE-1: data entered in the lite version is lost on pod restart, and after restart the database holds only the start data again.
- BEH-LITE-1: the project page for a lite-hosted project renders its main region (KitMain) with no integrations shown as connected.
