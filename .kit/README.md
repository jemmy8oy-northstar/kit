# Kit's spec

Kit, described in its own notation, as a feature tree (claude-code-bot#151, docs/design/feature-tree.md).
Kit reads project.kit and features/; this file is for people, and Kit never reads it.

## What the three old files opened with

Until the move, the spec was kit.beh, kit-ui.beh and kit-hosted.beh. Their opening prose is kept here.

### kit.beh

Kit, described in Kit's own notation.





── Principles (kit#284 slice 5) ──────────────────────────────────────────
Kit is the platform every spec is written in, so its notation principles hold for
every project: they are `global`. James, kit#285 (2026-10-15): "Over time we need to
refine it with a few things in mind. Flexibility… function… readability."


James asked (claude-code-bot#89): "think about how kit looks as a kit managed
project". This corpus is the attempt, and the attempt is the measurement.

⚠️ READ THE NUMBER THIS PRODUCES CAREFULLY. `kit report kit` generates nothing
— with the layer above it says 0/0, "every behaviour is technical"; before the
tag it said 0% — and that is NOT the same finding as james-habits-app's 0%. There,
the app was missing nouns and Kit was working as designed. Here, every noun
could be bound tomorrow and the number would not move, because the generator
emits Playwright and Kit has no browser to point it at. The eight verbs it
knows — opens, activates, sees, shows, attaches, lands, fills, state — are all
browser verbs. A command-line tool has none of them.

So this file is not a corpus that is waiting for bindings. It is evidence for
a claim: **Kit can describe itself and can generate nothing for itself**, and
the missing piece is not notation, it is a UI. That is the same UI James asked
for in the first half of #89, which makes his two asks one ask.

── ✅ THAT PREDICTION HAS NOW BEEN TESTED, AND IT HELD ─────────────────────
The UI shipped (#24 → #26 → #27 → #28) and `behaviours/kit-ui.beh` describes
it. Kit derives **20 Playwright steps** for that corpus where this one still
derives 0, and **5 of the 6 generated tests PASS against the running app**.
So the number here is genuinely about the verbs and not about this file's
authoring — the same author, same notation and same generator produce runnable
tests the moment the subject has a browser.

⚠️ **THIS FILE'S 0 IS STILL THE FINDING AND MUST NOT BE "FIXED".** Do not add
browser behaviours here to make the number move. The 0 is what makes the
contrast measurable, and kit-ui.beh exists so that nobody has to.
Full account: docs/pilots/kit-self-hosting.md.

Every behaviour below is real, and every one is tested: `kit.tests.json` maps
each to the C# test that asserts it (backend/Balenthiran.Kit.Tests), and CI's
`kit check kit` fails the build if one loses its test. (`kit.test.js`, which
this line used to name, went with the Node engine in kit#202.)

═══ Features: the command line's areas (kit#246) ════════════════════════════
Kit is one project (kit#237), and James asked that nothing on its page read as a
file. So the command line's areas are features beside the UI's pages. A tag says
where a behaviour is SHOWN; it is not a dependency (that is `serves`).

### kit-ui.beh

Kit's UI, described in Kit's own notation — the other half of kit.beh.





── Why this is a SECOND corpus and not more of kit.beh ──────────────────────
`kit.beh` declares `# kit:no-ui` and its 0% is not a gap, it is EVIDENCE: Kit
the command-line tool needs `runs`, `exits`, `reports`, `raises`, and the
generator's whole vocabulary is browser verbs. Adding browser behaviours to
that file would dilute the one measurement that makes the point.

So Kit is two apps in its own registry, and only one of them has a UI.

── What this file is FOR ────────────────────────────────────────────────────
kit.beh's header states a falsifiable claim: *"this file is not a corpus that
is waiting for bindings… the missing piece is not notation, it is a UI. That
is the same UI James asked for in the first half of #89."*

That UI now exists (kit#16 → #24 → #26 → #27 → #28). This corpus is the test
of the claim: if it was right, a browser corpus of Kit's own surface should
derive real Playwright, and Kit stops being a special case in its own
registry. If it was wrong, this file says so at the same cost.

⚠️ **THE CONFOUND, STATED FIRST.** I built this UI, so a corpus I write about
it measures recall as much as description — the same objection that made
kit#23 use two isolated agents. It does NOT undermine the question being asked
here, which is whether the GENERATOR can emit a runnable test for a browser
surface, not whether two authors would pick the same nouns. That second
question is kit#23's and is still open. Read the derived count as evidence
about the generator, never about the notation's learnability.

── Nouns are prefixed `Kit*`, and they no longer need to be ─────────────────
THE REASON IS GONE AS OF claude-code-bot#66 (2026-09-25). The old bindings file
warned that THE NOUN NAMESPACE IS GLOBAL ACROSS APPS: an unprefixed `page:Home`
here would silently reuse snip-it's binding and emit `page.goto('./')` — a test
that RUNS, against the wrong app, with no unbound-noun warning. James ended
that; a corpus now binds its own nouns in `kit-ui.bindings.json` beside this
file, so the collision cannot occur.

The prefixes are therefore harmless history rather than a rule, and they stay:
renaming a noun is a change to the CORPUS and his to make (claude-code-bot#58),
not a tidy-up. Do NOT tell the next corpus to copy the habit.

Every accessible name below was READ OFF THE RUNNING APP, not invented — the
same rule every bindings file holds itself to.

⚠️ Ids here are NOT `BEH-UI-*`, deliberately. `kit.beh` already uses that
prefix for four behaviours of the ui.js SERVER — the loopback bind, the
traversal refusal, the method-not-allowed handler. Same spelling, different
subject, and one file away from each other. Ids are corpus-scoped so nothing
would have broken; a reader would simply have been wrong.

═══ Features: the pages, and the parts on more than one (kit#237) ═══════════
Each page is a feature, and a part shown on several pages is a feature in each of
them: the notes panel sits on the project page and the behaviour page, and the
schedule on the project page and the board. A tag says where a behaviour is
SHOWN; it is not a dependency (that is `serves`).

### kit-hosted.beh



─────────────────────────────────────────────────────────────────────────────
HOSTED KIT — the app James described on kit#88

✅ UPDATE 2026-10-09 (claude-code-bot#105): most of this now EXISTS — it is the
deployed C# server. `kit-hosted.tests.json` maps the behaviours a test asserts,
BEH-PULL-1..3 are built and mapped (kit#88, 2026-10-10), and `kit check kit-hosted` lists the rest by id.
The paragraphs below are the 2026-09-30 reasoning, kept as written.

James, kit#88 (2026-09-27), after the paragraphs describing the workflow:

  "Also, just an additional note, when I am describing user workflows as I
  have above, you can add these in kits beh since I am effectively descriving
  how we should enhance the spec right."

Yes. So this file is that paragraph of his, and the four before it, rewritten
as behaviours instead of left as prose on an issue. It is the thing he asked
for one line later: "Ideally I want to be driving the development of kit in
kit."

⚠️ EVERY BEHAVIOUR HERE DESCRIBES SOFTWARE THAT HAS NOT BEEN WRITTEN. That is
the point of writing it down first, and it has two consequences a reader must
not mistake for defects:

  1. **No test names any of these**, so `node check.js kit-hosted --repo .`
     exits 1. That red is the WORK ITEM, not a failure of the corpus — it is
     `BEH-GATE-1` in kit.beh doing exactly what it says. Measured on kit#88
     (2026-09-30) on a throwaway copy before this file was written.
  2. **The nouns are deliberately unbound.** There is no `kit-hosted.bindings.json`
     beside this file, so generation reports `marker:Ungenerated` rather than
     emitting Playwright. That is not an oversight to be fixed: every bindings
     file in this directory holds itself to "read off the running app, not
     invented", and there is no running app to read. Inventing locators for
     screens that do not exist is the one thing that rule forbids.

── `# kit:not-a-real-app` was DROPPED (kit#246, 2026-10-12) ─────────────────
It stood here while none of this existed, and kept the file out of a saturation
study (saturation.js, deleted with the Node engine). The hosted server is now
most of what is deployed, so the tag was false, and it hid these cards from the
board. The reasoning it carried is in git history.

── Why this is a THIRD Kit corpus and not more of the other two ────────────
`kit.beh` closes with "Every behaviour below is real, and every one is already
tested in `kit.test.js`". Putting unbuilt behaviours there would falsify that
sentence AND turn kit's own CI gate red, since `kit` is the corpus CI checks
by name. Its separate warning — do not add browser behaviours to move its 0 —
points the same way.

`kit-ui.beh` describes the LOCAL browser UI, which exists, and records that 5
of its 6 generated tests pass against the running app. Unbuilt behaviours
would cost that claim its meaning too.

So Kit is three apps in its own registry: the command-line tool (kit.beh, no
UI), the local UI (kit-ui.beh, built), and the hosted service (this file, not
built).

── ✅ THE CONTRADICTION A READER WILL EXPECT, AND WHY THERE ISN'T ONE ───────
kit.beh's `BEH-WRITE-5` says "A write route is unreachable unless the server
is bound to loopback" — and hosted Kit is, by definition, not on loopback. It
reads like a straight conflict, and Kit would not catch it: the symbol table
is per-corpus, so nothing here can conflict with anything there.

It is not a conflict, because of his own qualification on the C# decision:
"maybe we can keep node around for now for local dev as an option". The Node
server keeps serving local dev and BEH-WRITE-5 stays true OF IT. This corpus
describes a different deployment of a different server, whose write gate is
`BEH-GATE-*` below rather than the interface it binds. Two apps, two answers,
both true. That is why nobody has to reach for a `supersede` keyword — which
does not exist, and whose addition would be a change to the corpus LANGUAGE
and therefore his (claude-code-bot#58).
⚠️ The Node server was deleted in kit#179 (2026-10-09), so the "local dev"
half of that argument no longer has a server to be true of.

── WHAT IS DELIBERATELY ABSENT ─────────────────────────────────────────────
* **No caching behaviour.** I proposed a per-repo shallow clone on kit#88 and
  he deferred it in the same breath he raised it: "We will see how it goes
  pulling and pushing files from github without any volume for this pod. In
  the future we can talk about optimising this process if need be." So the
  spec says nothing about it. A behaviour asserting a cache would be me
  deciding something he explicitly postponed.
* **No language.** Nothing below says C#, .NET or Node. `kit-interim-dual-runtime`
  (kit#88, acts 2026-10-03) is open, and answering an open question by
  building is exactly what this corpus must not do. Every behaviour here is
  true of the hosted service whichever runtime it ships in — which is also
  the point of specifying before porting.
* **No merge.** He wrote "raise a PR (and potentially merge it)". The
  parenthesis is his own hedge and the merge policy is claude-code-bot#54's,
  not this app's, so the spec stops at the PR.

Every behaviour traces to a line of kit#88 or to a decision recorded in
docs/design/process.md. Nothing is `source inferred` without an `asks`
attached, so an inference cannot pass itself off as something he said.
─────────────────────────────────────────────────────────────────────────────


═══ The read path ═══════════════════════════════════════════════════════════
"The backend can pull the projects and serve the behaviours to the frontend."

═══ Features: the hosted server's areas (kit#246) ═══════════════════════════
The same reason as kit.beh's: on Kit's one page these read as features, not a file.

## The test maps' notes

- **kit.tests.json _**: behaviour -> the test(s) that name it. Option C (docs/design/tagging.md): the corpus carries the mapping, so no test file is edited. Keyed on file + title, the same as snip-it.tests.json.
- **kit.tests.json _authored**: 2026-09-05, by reading kit.beh against kit.test.js. This is the corpus Kit uses on ITSELF — `node check.js kit --repo .` from the repo root, wired into ci.yml (since kit#119 the C# `kit check kit --repo .`, and the tests named below are C#). Kit is now the only app in the estate whose build fails if one of its own documented behaviours loses the test that names it. Extended the same day with BEH-UI-*, the read API — the first behaviours here with a network surface, and the first two of those are security properties.
- **kit.tests.json _honest**: A mapping entry is a HUMAN'S CLAIM that the named test asserts the behaviour. Nothing here checks the test body. That limit is C's and it is not fixable by parsing; it is stated in docs/design/tagging.md and repeated in check.js's output, because a gate quoted second-hand loses its caveats first.
- **kit-ui.tests.json _**: behaviour -> the test(s) that name it. Same shape as kit-hosted.tests.json: the corpus carries the mapping, keyed on file + title (a vitest title is the exact it() string, without its describe() prefix).
- **kit-ui.tests.json _authored**: 2026-10-13, by reading kit-ui.beh against the UI's vitest suite (claude-code-bot#105). Only behaviours whose then-steps or main contract a test ASSERTS are mapped; pending ones stay unmapped, so `kit check kit-ui` keeps naming them. BEH-SHEET-1 had no asserting test and got one in the same change.
- **kit-ui.tests.json _honest**: A mapping entry is a HUMAN'S CLAIM that the named test asserts the behaviour. kit check proves the test exists, not what it asserts. Several entries cover the contract rather than every then-step (PAIR-1 and STEP-1 do not assert their headings; NAV-1 does not click through).
- **kit-hosted.tests.json _**: behaviour -> the test(s) that name it. Same shape as kit.tests.json: the corpus carries the mapping, keyed on file + title (a C# test's title is its method name).
- **kit-hosted.tests.json _authored**: 2026-10-09, from the kit spec audit (claude-code-bot#105). Only behaviours whose `then` line a test ASSERTS are mapped. Built-but-unasserted ones stay unmapped on purpose, so `check.js kit-hosted` keeps naming them.
- **kit-hosted.tests.json _honest**: A mapping entry is a HUMAN'S CLAIM that the named test asserts the behaviour. check.js proves the test exists, not what it asserts.
