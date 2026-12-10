# Production Kit has a splash page with a register-interest page
Work-item: beh-splash-1
Flag: BEH-SPLASH-1 has contract lines that conflict: "he approved it on 2026-11-03, so it is closed" and "stays open with no new build work"; the "contract my assumption: stays open" line is already on the card so this bundle adds nothing; the needs-context deadline (2026-11-09) has passed (today 2026-12-10) (level: high)
Review: escalated — the flag holds: the card already carries the "stays open" line, so this bundle changes nothing; "approved on 2026-11-03, so it is closed" predates the www 526 and is superseded by it, not a true conflict; and the needs-context default (move BEH-SPLASH-1 into balenthiran's spec after 2026-11-09) lapsed without being acted on. He needs to decide: merge balenthiran.co.uk#42 so the card closes, and say whether the card moves to balenthiran's spec. Silence: drop this bundle's spec change, leave BEH-SPLASH-1 pending with no build work, and move the card into balenthiran's spec (the lapsed needs-context default) once #42 is merged.
Cards:
- BEH-SPLASH-1
Notes:
- kit.notes.md#2026-11-02-2015
- kit.notes.md#2026-11-02-2350
- kit-ui.notes.md#2026-11-03-0823
- kit-ui.notes.md#2026-11-03-0857
- kit-ui.notes.md#2026-11-03-0917
- kit-ui.notes.md#2026-11-03-1058
- kit.notes.md#2026-11-07-1422
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-splash-1 had no reply from him, so its default applies: keep BEH-SPLASH-1 open with no new build work. The spec change adds one contract line to the card.
REMINDER for the next triage: ask him to merge balenthiran.co.uk#42. The card closes once #42 is merged and www.kitstudio.dev serves the splash with no 526.
The card's test lives in balenthiran.co.uk, which kit-ui's check cannot read.
Test plan:
- BEH-SPLASH-1: opens the Kit page and sees the splash with its register-interest flow in the main region, not the project grid.
- BEH-SPLASH-1: register-interest submission is stored by balenthiran's register-interest API under the hidden "kit" project, and Kit does not appear in the portfolio project grid.
- BEH-SPLASH-1: balenthiran.co.uk/kitstudio serves the same splash as a preview.
- BEH-SPLASH-1: www.kitstudio.dev serves the same splash as the apex, without redirecting and without a Cloudflare 526.
