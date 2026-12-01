# Production Kit has a splash page with a register-interest page, served from the preprod cluster for now
Work-item: beh-splash-1
Flag: the bundle says nothing on BEH-SPLASH-1 is left, but the owner's last request (kit.notes.md 2026-11-07 14:22Z, www.kitstudio.dev broken) stays open until balenthiran.co.uk#42 merges, and the card's move date of 2026-11-09 has passed with the card still here (level: high)
Review: escalated — the flag holds: "nothing left" dates from his 2026-11-03 approval, before his 2026-11-07 www.kitstudio.dev request, whose fix (balenthiran.co.uk#40) is built and waits only on him merging the promotion balenthiran.co.uk#42; he needs to decide whether to merge #42 now or say why it is held. Silence: keep BEH-SPLASH-1 open with no new build work, remind him of #42 at the next triage, and close the card once #42 is merged and www.kitstudio.dev serves the splash with no 526.
Cards:
- BEH-SPLASH-1
Notes:
- kit.notes.md#2026-11-07-1422
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SPLASH-1. Its contracts:
- "We should probably have a splash page for the production kit, with a register interest page."
- "We can just use the preprod cluster for now then later decide whether we want a separate cluster for production kit."
- my assumption: this is public-facing, so its wording and design wait for his approval before anything is published
- "Kitstudio should currently show a splash page with a register interest flow, maybe this flow is powered by balenthiran backend"
- my assumption: kitstudio.dev is served by the balenthiran.co.uk pods, whose frontend renders the Kit splash for that hostname, so no new app or database is needed
- my assumption: interest is stored by balenthiran's existing register-interest API under a hidden "kit" project, so Kit is not added to the portfolio's project grid
- my assumption: the splash also shows at balenthiran.co.uk/kitstudio, so he can preview it before the domain points anywhere
- built in balenthiran.co.uk#33 and balenthiran.co.uk#34, which he merged and promoted to main (balenthiran.co.uk#37) on 2026-11-03; kitstudio.dev serves it with its own certificate, and its test is balenthiran.co.uk's frontend/e2e/kitstudio.spec.ts
- my assumption: it stays marked pending only because `check kit-ui` can see tests in Kit's own repo and no other, so a test in balenthiran.co.uk cannot be mapped here
- his question, is it complete: yes. kitstudio.dev serves the splash and its register-interest flow, and the live check reads it green on 2026-11-03
- he approved it on 2026-11-03, so it is closed: it stays marked pending only for the reason above, and nothing on it is left for him or the agent
- "www.kitstudio.dev seems to be broken what do i need to change"
- my assumption: www.kitstudio.dev serves the same splash as the apex, without redirecting to it; it returned a Cloudflare 526 because the Ingress named only the apex, which balenthiran.co.uk#40 fixes on dev, and it goes live when he merges the promotion balenthiran.co.uk#42
Test plan:
- BEH-SPLASH-1: kitstudio.dev root shows the Kit splash with its register-interest form, not the portfolio's project grid
- BEH-SPLASH-1: submitting the register-interest form stores the interest through balenthiran's register-interest API under the hidden "kit" project
- BEH-SPLASH-1: balenthiran.co.uk/kitstudio shows the same splash as kitstudio.dev
- BEH-SPLASH-1: www.kitstudio.dev shows the same splash as the apex, with no redirect and no 526 (open until balenthiran.co.uk#42 is merged)
