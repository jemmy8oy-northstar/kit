# Repo memory

## Running the backend tests in a bare sandbox
- No `dotnet` on PATH: the SDK is net10.0. Install with `dotnet-install.sh --channel 10.0` into a temp dir.
- ICU is missing and nobody can `apt-get install` without root. Without it the SDK aborts, and `ReportConformanceTests` expects ICU collation. Fix without root: `apt-get download` `libicu72` and `procps` from a private apt cache (`-o Dir::State::Lists=... -o Dir::Cache=...`), `dpkg -x` them into a local dir, then set `LD_LIBRARY_PATH` to its `usr/lib/aarch64-linux-gnu` and put its `bin` on `PATH`.
- `ClaimerSidecarTests` starts `kill` by name, so `procps` must be on PATH.
- Setting `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` avoids the ICU abort but makes `ReportConformanceTests` fail. Do not use it.
- Full run: `dotnet test backend/Balenthiran.Kit.slnx`, about 30 s, 1997 tests.

## Sign-in gates
- The sign-in gate answers before routing, for every method. A signed-out request to any path, even one that does not exist, gets 401 `not-signed-in`. A signed-in non-operator gets 403 `not-yours` on any write. Only a signed-in operator reaches the 404 `no-such-route`. See BEH-GATE-H1 and BEH-USERS-8.

## Pipeline PRs (BEH-PR-1/2, bundle pipeline-raises-pull-requests)
- Raising a pull request after a build is already shipped as BEH-ORCH-3 (`Pipeline.OpenPullRequestAsync`), and merge-off is BEH-ORCH-10 with `KIT_PIPELINE_MERGE` off by default. BEH-PR-2's "merge only with a corpus line" conflicts with BEH-ORCH-10's "merge on green checks when the switch is on". Raised as a review request on BEH-PR-2 in kit.beh; the built reading is BEH-ORCH-10 as shipped. Owner's answer on "complete means merge" is still open.

## Stage-0 gate
- `dotnet run --project backend/Balenthiran.Kit.Cli --no-build -- check kit --repo . --dir prototypes/behaviour-ast/behaviours`. `--configuration Release` has no build output here, so leave it out.

- `depends-on` in a `.beh` file takes decision ids only (`ADR-<PART>-<N>`). A behaviour id there fails `CommittedArtefactTests.Every_committed_corpus_parses` and so the whole backend suite. Write a dependency on a behaviour as a `contract` line instead.
- Running `dotnet test ./backend` on a host without ICU fails with "Couldn't find a valid ICU package". `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` avoids the crash but then `ReportConformanceTests` fails on purpose. Install libicu, or extract `libicu72` from Debian into a local directory and set `LD_LIBRARY_PATH`.
- Mapping entries in `kit.tests.json` and `kit-ui.tests.json` are a human's claim that the named test asserts the behaviour. The `kit-ui` mapping can name C# tests (see the BEH-FLAGS-1 entries). `verified` is optional and nothing reads it.
- Tester scope (BEH-FLAGS-3, BEH-SCOPE-1, BEH-SCOPE-2): what is built and what is not is recorded as `contract built (tester-feature-access)` and `contract not built (tester-feature-access)` lines on those cards.
- **Pipeline PRs (BEH-PR-1/2, bundle pipeline-raises-pull-requests):** raising a pull request after a build is already shipped as BEH-ORCH-3 (`Pipeline.OpenPullRequestAsync`), and merge-off is BEH-ORCH-10 with `KIT_PIPELINE_MERGE` off by default. BEH-PR-2's "merge only with a corpus line" conflicts with BEH-ORCH-10's "merge on green checks when the switch is on". Raised as a review request on BEH-PR-2 in kit.beh; the built reading is BEH-ORCH-10 as shipped. Owner's answer on "complete means merge" is still open.
- **Running the C# suite here:** the SDK is at `/tmp/dotnet`. libicu and `kill` are absent from the host, but Debian's arm64 debs can be fetched from deb.debian.org (`libicu72_72.1-3+deb12u1_arm64.deb`, `procps_4.0.2-3_arm64.deb`) and unpacked with `dpkg -x` into `/tmp/localpkgs/root`. Then `PATH=/tmp/killshim:/tmp/dotnet:$PATH LD_LIBRARY_PATH=/tmp/localpkgs/root/usr/lib/aarch64-linux-gnu` and no invariant flag: all 2184 backend tests pass. Without them, `ClaimerSidecarTests` and the ICU-ordering tests fail for environmental reasons, not code reasons.
- **`kill` in this sandbox (2026-12-02):** the procps `kill` unpacked into `/tmp/localpkgs/root/usr/bin` needs GLIBC 2.38, which the host lacks, so it fails and sends no signal. `A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped` then fails with "the sidecar must exit on SIGTERM". Do not rely on it. Put a shim first on PATH: `/tmp/killshim/kill` is `#!/bin/bash` + `exec bash -c 'kill "$@"' kill "$@"` (`chmod +x`). The shim is outside the repo, so recreate it there if it is gone.
- **Tester reads by URL (kit#795, 2026-11-14):** BEH-USERS-8 refuses another user's per-project read with 403 not-yours, even for a public repo. Older tests and the tester bundle asked for a public read by URL; that was superseded, and the test now asserts the 403. Recorded as a contract on BEH-FLAGS-3.
- **Stage-0 gate:** `dotnet run --project backend/Balenthiran.Kit.Cli --no-build -- check kit --repo . --dir prototypes/behaviour-ast/behaviours`. `--configuration Release` has no build output here, so leave it out.
- The build agent's sandbox had no .NET SDK. Installing it with `dotnet-install.sh --channel 10.0 --install-dir /tmp/dotnet` works. The runtime also needs `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` (no ICU). With that set, three tests fail for environment reasons, not code: `ClaimerSidecarTests` (no `kill` binary), and two `ReportConformanceTests` (ICU ordering). Run them on a machine with ICU and procps to confirm.
- `FEAT-*` ids are resolved within one `.beh` file only. A card in `kit.beh` cannot name a feature defined in `kit-ui.beh`; `CommittedArtefactTests.Every_committed_corpus_parses` catches it.
- Project detection (`backend/Balenthiran.Kit.Database/UserProjects.cs`) lists any `.beh` on a repo's default branch. That already covers `.kit/` and the BEH-USERS-3 `behaviours/<name>.beh` fallback, so the fallback must stay until BEH-USERS-3's starter file moves into `.kit/`.

## Running the tests in this sandbox
- `dotnet` is not on PATH here; a copy lives under /tmp/dotnet (SDK 10.0.404).
- .NET aborts without ICU. Set `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` to run at all. With it on, the two `ReportConformanceTests` (locale order) fail; that is the sandbox, not the code. Install libicu to get a clean run.
- UI: `cd prototypes/behaviour-ast/ui && npm ci && npx vitest run`.

## Spec conflicts (BEH-CONFLICT-1 to 3)
- The branch carried the conflict code and tests already (`ConflictModeTests.cs`, `ConflictsDirective.cs`, `agent.md` "When two specs conflict", Settings "When specs conflict"). A build of this item is verification, not new code, unless a test in the plan is missing.

## Session cost (BEH-COST-1)

- A run's dollar cost is the `total_cost_usd` of its `claude -p --output-format json` result. kit-run writes it to `KIT_COST_FILE`, pool.sh sends it as `costUsd` in the finished report, and the server records it in the `session_cost` table before it answers.
- The list-price estimate the proxy stores (`AddUsage`) is a different number. Never store it as a session cost.

## Tickets and the pipeline
- The blocked tag is `BlockedBecause` on the ticket row. A question for him is an escalated review; its note may end with `Silence: <default>`, which triage acts on if he stays silent (BEH-TICKET-3).
- `kit.beh` cards may not tag `in FEAT-*` for a feature that lives in `kit-ui.beh`; the parser refuses it (CommittedArtefactTests).
- The board's Tickets section (pipeline tickets, BEH-ORCH-16) is `prototypes/behaviour-ast/ui/src/components/Tickets.tsx`, with ordering in `ui/src/tickets.ts`. Cards (behaviours) on the board are `ui/src/board.ts`. They are different things.
- The UI test suite is `npm test` in `prototypes/behaviour-ast/ui` (vitest, 618 tests as of 2026-11-24). The C# backend tests need `dotnet`, which is not installed on the build runner, so they have not run here.
- Ticket state columns (`Tickets.tsx`) sit in a `div.board` with the spec board's CSS. Their headings stay `h4`, not the spec board's `h2`: `Board.test.tsx` reads the Tickets total as the only `h2` and the card titles as `h3`, so an `h2` or `h3` heading there breaks the existing tests.
- BEH-UI-6 (kit.beh) builds on tickets, not cards, and conflicts with the built BEH-ORCH-16 blocked-first ordering. It is under review; see its `review requested` line.
- **The agents page was removed (BEH-AGENTPAGE-1, bundle scrap-agents-page, 2026-11-24).** FEAT-AGENTS and its card are gone from kit-ui.beh. The guard test `ui/src/test/agentsPageRemoved.test.ts` keeps the removal honest. The ticket-board card is still BEH-UI-6 in kit.beh; do not renumber it back.
- **Malformed bundles (BEH-TICKET-5):** a malformed bundle stops its item with `TriageStage.MalformedPrefix` + the parser's line-named reason, and that reason is the ticket's blocked tag. Triage gets those tickets under "## Malformed bundles (rewrite each)" and reports the fix; the fix is a `kit` comment on the ticket. Nothing starts a triage for a malformed ticket by itself: a note or his reply on it does. The raw bad text is not stored, so the board shows the reason and line, not the bundle.
- **Test counts here:** `dotnet test ./backend` prints no summary in this sandbox, so use `dotnet test backend/Balenthiran.Kit.Tests` for the count: 1640 passed on 2026-11-21 after BEH-TICKET-5.
- **BEH-UI-7 (pipeline runs, kit.beh):** kit/work/pipeline-runs-recent-first took BEH-UI-5 before dev reserved it for the agents page, and dev's ticket card took BEH-UI-6. The runs card is BEH-UI-7 after the merge of dev on 2026-11-20 (its C# tests are BEH_UI_7_*).
- **Runs cards and run details (BEH-UI-7, BEH-UI-8, BEH-UI-9, bundle runs-page-cards-and-details):** the three cards live in kit-ui.beh now, after BEH-VIS-2. kit-ui.beh cannot tag `in FEAT-SERVER` (that feature is in kit.beh), so the moved cards have no feature tag, as BEH-VIS-1 and BEH-VIS-2 have none. The cards read `recent` from GET /api/runs/visibility, which reads cost through NoStageCostRecord, so every card shows "cost unknown" until a session cost is read there.
- **Mapped test titles are matched by their string value:** `check` decodes JS/TS escapes, so `it('run\'s state')` matches the `.tests.json` title `run's state`. Escapes are fine.
- **Only CommittedArtefactTests.cs may read `RepoLayout.Behaviours`** (ConformanceTests.Only_the_committed_artefact_checks_read_the_live_corpora). A corpus check in any other test file fails the suite.

## Pipeline routing (BEH-ROUTE-*)
- A flag's level is read by `FlagLevels.Of`: low and medium go to the review-low model (sonnet by default), high or unreadable goes to opus. Medium's model is an assumption until the owner confirms it.
## Per-project views (BEH-SPACE-5, bundle per-project-views-and-settings)
- The project's Inbox, Runs and Settings are the global pages given a project: `<Inbox only>`, `<Runs only>`, `<ProjectSettings>` at `/projects/:app/{inbox,runs,settings}`. The Inbox filter comes from the `only` prop, not the `?project=` url, so a project's page cannot inherit another project's filter. `Queue` is keyed on the project so switching project remounts it.
- Per-project promotion, conflict and depth moved off the global Settings page; their rows are filtered by `ofProject` in `Settings.tsx`.
- The bundle called the Inbox assertion "in Project.test.tsx"; the main-navigation Inbox assertions were in `FeatureGate.test.tsx`.

## Sandbox: `kill` and the claimer test (2026-12-02)
- procps unpacks `kill` to `/tmp/localpkgs/root/usr/bin`, not `.../bin`. Put that dir on PATH, or `ClaimerSidecarTests` fails with "No such file 'kill'".
- `ClaimerSidecarTests.A_claim_never_reported_is_reported_failed_when_the_pod_is_stopped` fails every run on this branch: "the sidecar must exit on SIGTERM" after 10 s. Standalone, `runner/claimer.js` exits about 2 s after SIGTERM when Kit is unreachable, so the hang is on the live-server path. Not investigated further; the UI-only change does not touch it.

## Projects page goal line (BEH-NARR-1, bundle opening-page-working-towards)
- Each projects-page row reads its own detail with `fetchProject` (`RowGoal` in `Projects.tsx`) and renders `WorkingTowards`, so it names the same goal as the project page. A row whose read fails shows no goal line and keeps its counts.
- `goalOf` defaults a missing `behaviours` list to `[]`: the existing Projects tests stub every URL with the list body.
## Note triage tag (BEH-TICKET-12, bundle notes-show-triage-tag)
- "Triaged" on a note is the BEH-ORCH-8 sorted-notes store, keyed by `Pipeline.KeyOf(at, text)`. `Pipeline.IsTriaged(app, note)` reads it and the notes GET route sets `Note.Triaged` (omitted from JSON when false). Nothing is written to `<app>.notes.md` for it, and a user cannot set it by typing the word.
- Only `note` and `request` kinds can carry it; bells and resolutions are never triaged.
## Feature folders under .kit/features (BEH-PARSE-5/6, bundle kit-feature-folder-layout)
- Superseded by claude-code-bot#151 slice 2 (docs/design/feature-tree.md). The one reader is `backend/Balenthiran.Kit.Database/FeatureTree.cs`: it composes `.kit/project.kit` and `.kit/features/**` into ONE corpus text (each file after a `# kit:file <path>` line, which the parser reads so every location names the real file and line), and `Changes` splits an edited text back into the files it changed. `CorpusDirectory`, `GitHubCorpusDirectory` and `kit check --dir <repo>/.kit` all use it; with no `.kit` file under `features/`, everything reads the flat `<app>.beh` exactly as before.
- A folder's feature id is `FEAT-` plus its name upper-cased (`features/notes/` is `FEAT-NOTES`). A card's own `in FEAT-X` lines are its tags. Every card must be `in` its folder's feature; a nested folder's README must carry `in FEAT-<PARENT>` (`MissingParentTag`). A README's first `#` heading is the feature's title; its `in FEAT-X` / `stage x` lines are the feature's fields.
- A new card is written to `<folder of its first in>/<area>.kit` (`BEH-NOTE-3` → `note.kit`); one with no `in` is refused, not guessed. Tests sit beside cards in `<name>.tests.json` and are merged into one map.
- `CorpusParseException` has a `Refusal` name (`BadFeatureTag`, `MissingParentTag`) for the cards to name. The three existing BEH-PARSE-2 refusals in `CorpusParser.cs` carry `BadFeatureTag`.
- **kit.beh BEH-PARSE-3 header lost its space** in fd373305 (`behaviour BEH-PARSE-3"A priority…`). A `behaviour` line needs whitespace before the quote, or `Every_committed_corpus_parses` fails the whole suite. Restored to main's text.
- UI job here: `npm ci && npm run lint && npm run build && npm test` in `prototypes/behaviour-ast/ui`, 648 passed on 2026-11-24.
## Ticket board and epic board (BEH-TICKET-6 to 8, bundle ticket-board-only-model)
- The gate reads test titles as literal strings. A title built from `it.each` or a template string is not found, so `check kit-ui` fails with "has no test titled ...". Give each mapped test a literal title.
- When a test title is renamed, check `kit-ui.tests.json` for every card that maps to it. BEH-STAGE-8 and BEH-EPIC-4 share one title, and the gate names only the first missing one.
- A ticket has no epic field. It names the epics of the features its specs sit in (`epicsOfTicket` in `ui/src/epics.ts`, the BEH-TICKET-7 contract), so an epic's ticket counts are derived in the page, not stored.
- The feature board (`/stages`) and the spec board (`/board` behaviour list) are out of the navbar and the view switch; the routes still work by URL. The `/board` page still lists behaviour cards under the tickets until the owner answers the spec-board question on BEH-TICKET-6.
- `ui/src/tickets.ts` and `ui/src/components/Tickets.tsx` do exist, under `prototypes/behaviour-ast/ui/src/`.

## Project home timeline (BEH-UI-11, bundle project-pipeline-timeline)
- The card was BEH-UI-10 in kit.beh and was renumbered to BEH-UI-11, the first id free in kit.beh, kit-ui.beh and kit-hosted.beh.
- A "stage" on the timeline is a ticket state (`TICKET_STATES` in `ui/src/tickets.ts`), built with `stageColumns` from the board's own `ticketColumns`, so the dot counts cannot drift from the board.
- The bundle cites kit.notes.md#2026-11-24 23:20Z and #2026-12-01 23:06Z, but neither heading exists in `behaviours/kit.notes.md`; the card's contract lines carry the substance.
- Backend `ClaimerSidecarTests` needs `kill` on PATH. Unpack Debian's `procps_4.0.2-3_arm64.deb` into `/tmp/localpkgs/root` (the same place as libicu) and add its `bin` to PATH.
## Site navigation (BEH-NAV-4, bundle site-navigation-github-style)
- The top bar is Epics, Tickets, Projects and Settings: `BoardLinks` in `ui/src/App.tsx`. Ideas, Principles, Health, Activity, Chat and Notifications have no top-bar link now and keep their URLs. BEH-IDEA-1, BEH-PRIN-1, BEH-ACTIVITY-1 and BEH-NOTIFY-1 carry a `review requested` conflict line against BEH-NAV-4; the built reading is BEH-NAV-4.
- The project tab row is `ProjectNav`. Pages under a project wrap in `InProject` (App.tsx). Chat and the board take the row from their `?project=` query, and only when it names one project. The project overview, runs, inbox and settings render it themselves.
- `kit.notes.md#2026-11-25-1916`, cited by BEH-NAV-4, is not in kit.notes.md. The card was built from its contracts as written.
- Integration branch is `dev`, not `main`. A work branch cut from an older dev is missing the BEH-SPACE-6 tab row, so merge `origin/dev` before building on it.

## Project page and its bar (BEH-FEAT-1/6/7/8, BEH-SPACE-6, bundle project-page-tabs-and-overview)
- The project page has no tab row. Its Features, Questions, Notes, Schedule, Principles and Architecture are entries in `ProjectNav` and pick the page with `?tab=`; no `?tab` is the overview (`Project.tsx`, `Overview`, `ProjectPanels`).
- `ProjectNav` loads the project's files itself (`filesOf`) for the Questions count and for Principles/Architecture visibility, so it works on the runs, inbox and settings pages too. The Notes count only shows on the project page, which passes `open`.
- `repoFiles` (README source for BEH-FEAT-8) is typed in `api/types.ts` but no backend code serves it, so the description does not appear in production until the server sends `repoFiles`.
- Only one panel is mounted at a time, except the notes panel (hidden) for its bar count. Rendering every panel put a project's behaviours in the DOM twice.
- Local gate setup: `dotnet` at `/tmp/dotnet`, ICU from deb `libicu72` and procps from deb `procps`, unpacked into `/tmp/localpkgs/root`. Put `/tmp/localpkgs/root/bin` on PATH and `/tmp/localpkgs/root/usr/lib/aarch64-linux-gnu` on `LD_LIBRARY_PATH`. `dotnet build backend/Balenthiran.Kit.slnx` first, then `--no-build` for the tests and for `check`.

## Chat's in-hand state (BEH-CHAT-19)
- The Chat's in-hand block only ever holds his moves: `mine()` in `ui/src/inbox.ts` keeps `ownerOf === 'james'`. So Queue and Done never appear there; their words come from `COLUMN_TITLE` in `ui/src/board.ts`, which the Board also uses.
- Approve and Skip take the item off the block (BEH-CHAT-3), so the approved item's new column is not shown there. Undo brings it back with its earlier label.
- The UI lives at `prototypes/behaviour-ast/ui/`, not `ui/`. Its job: `npm ci && npm run lint && npm run build && npm test`.

## Project header and tickets tab (BEH-NAV-6/7/8, bundle project-tabs-and-projects-list)
- `ProjectNav` renders the name and the tabs as `.project-head`; the project page passes `heading` so the name is its h1. On a phone (`matchMedia('(max-width: 40rem)')`) the tabs become one "Project menu" button. jsdom has no matchMedia, so tests stub it.
- The project's Tickets tab is `/projects/:app/tickets` with `<Tickets apps={[app]} tab />`. `tab` makes its headings h4; the board's Tickets section keeps h2/h3 because `Board.test.tsx` counts them.
- The projects list gets each project's goal from `filesOf` + `goalOf` per row (one read per project), so a row that cannot be read shows no goal instead of failing the list.
## Top bar menu (BEH-NAV-4/5, bundle top-bar-inbox-and-menu)
- The top bar is the Inbox and a Menu button (`ui/src/components/TopMenu.tsx`). The list is `ul[aria-label="Global pages"]` and exists only while open, so a test that reads Epics, All Tickets, Projects, Settings, Chat or Notifications must click Menu first. `openMenu()` helpers sit at the foot of App.test.tsx, FeatureGate.test.tsx and Board.test.tsx.
- `layout.test.ts` reads the first `.top-menu {` rule in index.css, so the dropdown rule must stay before the phone override, which is its own `@media (max-width: 40rem)` block after it.
- Claimer tests (`ClaimerSidecarTests`) start the child with a cleared environment (PATH, HOME, DOTNET_ROOT only), so `LD_LIBRARY_PATH` never reaches it. On a host with no system libicu the 13 tests fail with "claimer never listened ... ICU". That is the host, not the code: install libicu on the host.
- A fresh checkout needs `npm ci` in `prototypes/behaviour-ast/ui` before lint, build or `npm test` will run.
## Bundle beh-specagent-2 waits on BEH-USERS-9
- BEH-SPECAGENT-2 is blocked until BEH-USERS-9 (the coding-agent run) is built. USERS-9 is pending, priority 2, first on kit-ui.schedule, and has no test mapping. Do not build SPECAGENT-2 on the run seam before it: flag the bundle instead.

## C# child processes and the invariant flag
- `test-suite.sh` sets `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` on an ICU-less host, but the C# Claimer and Pool tests start their children with a cleared environment. The flag must be on their whitelist (`ClaimerSidecarTests.StartClaimer`, `RunnerScriptTests.PoolCommand`), or 42 csharp cases abort with "Couldn't find a valid ICU package". Each whitelist passes a variable only when it is set, so ICU hosts are unaffected.

## Partly built cards and the Stage-0 gate (BEH-SECAGENT-1, 2026-12-03)
- `check kit-ui` fails a mapped test on a `pending` card ("delete the pending line"). A card whose switch is built but whose audit is not stays pending, so its tests stay unmapped in `kit-ui.tests.json` until the card is built.
- Both ICU-locale tests (`Report_reproduces_Node_on_the_branches_the_goldens_miss`, `Globalization_is_ICU_so_locale_order_is_reachable`) pass with ICU loaded and no invariant flag; run them with `--filter` if the sandbox has ICU.

## Backend child processes and ICU in this sandbox (2026-12-11, beh-secagent-1)
- ICU deb: `libicu72_72.1-3+deb12u1_arm64.deb` from `deb.debian.org/debian/pool/main/i/icu/`, unpacked with `dpkg -x` into `/tmp/localpkgs/root`. `kill` still needs the shim in `/tmp/killshim`.
- The parent test process loads ICU fine with `LD_LIBRARY_PATH` set. The claimer and pool tests start children with a cleared environment (only PATH, HOME, DOTNET_ROOT), and those children still abort with "Couldn't find a valid ICU package" (about 40 tests in `ClaimerSidecarTests` and `RunnerScriptTests`) even with a `dotnet` wrapper on PATH. Not root-caused.
- With `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` exported, those children pass. Only the two `ReportConformanceTests` (locale order) fail, which is the expected environmental result here. Full run: 2523 of 2525 pass.
## Integrations page and the secrets seam (BEH-PROJCONF-1, bundle beh-projconf-1)
- `ISecretStore` (Abstractions/Services) is write-only: it has `Write` and `List`, and no read. The default is `UnconfiguredSecretStore`, which refuses both with 503 `no-vault`, so no value is ever kept in memory by accident. No OCI Vault adapter is written; it needs his vault and access rules (BEH-USERS-5).
- Runner and claimer tests (`RunnerScriptTests`, `ClaimerSidecarTests`) start a child `dotnet` with a scrubbed environment (only HOME, DOTNET_ROOT, PATH and the invariant flag). `LD_LIBRARY_PATH` never reaches them, so in this sandbox they fail with "Couldn't find a valid ICU package" unless `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` is set. With that flag all 151 pass. Do not chase this as a code failure.
- `kit/work/*` branches are cut from `dev`, not `main`. `origin/main` has about 88 commits `dev` lacks and `dev` about 65 `main` lacks, so `git rebase origin/main` replays dozens of commits and conflicts. Build on the branch as it is, and say so if a bundle asks for a rebase.
- Stage-0 `check kit-ui` fails on a card that is mapped in `kit-ui.tests.json` but still has a `pending` line. Delete the `pending` line when the card is built.

## User-database migrations (BEH-PROJCONF-2, bundle beh-projconf-2)
- The repo has no migration request, no database target and no preprod/production setting. `TicketMigration` migrates Kit's own tickets, not a user's database. So "a migration aimed at production is refused" and "one aimed at preprod runs" have no code to test. Build them only once a user-database migration runner exists.
- The integrations page has no migration control. Its guard test (`BEH-PROJCONF-2: ... no way to turn on production migrations`) is in `Integrations.test.tsx`. BEH-PROJCONF-2 stays `pending` and unmapped in `kit-ui.tests.json` because two of its three tests are not built.
- Backend in this sandbox: `dotnet test` gives 2526/2528 with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`. The 2 failures are the ICU-ordering tests in `ReportConformanceTests`. Without the flag, 42 `ClaimerSidecarTests`/child-process cases fail because the scrubbed child env has no `LD_LIBRARY_PATH`.

## Spec structure and the .kit extension (BEH-SPACE-4, bundle beh-space-4)
- BEH-SPACE-4 is a design job parked on his answer (`needs-context`, "I build nothing" until he says). Its bundle's test plan renames every `.beh` to `.kit`, which is a build. Do not build the rename until he answers.
- The bundle says BEH-USERS-12 lands first, but it is not finished: holiday-planning's spec is already in its own repo's `.kit/` (2026-11-13), and Kit's own move waits on kit#919. Re-check BEH-USERS-12's state before sequencing any rename.

## Chat transcripts and the router's size ceiling (BEH-TRANSCRIPT-1, bundle beh-transcript-1)
- `KitRouter.cs` is exactly at its grandfathered 1865-line cap (`SourceSizeTests.Grandfathered`), so it may not grow. Chat-side behaviour that needs a new constructor argument goes in a wrapper, not in the router: `TranscriptRouter` wraps `IKitRouter` in `ServiceRegistration`.
- The transcript writer is `TranscriptWriter` (path from `KIT_TRANSCRIPT_DIR`, `KitSettings.TranscriptDirectory`). It decides whether to write synchronously (path set, directory exists, mount point) and does the file I/O on a background task. Tests await `writer.Flushed`.
- The sandbox's `dotnet test` puts its own SDK directory first on PATH for the test host, so a PATH shim for `dotnet` never reaches a child process the tests start. The claimer and runner tests build the child environment from scratch (`psi.Environment.Clear()`), so only `PATH`, `HOME`, `DOTNET_ROOT` and the invariant flag reach the child. A `LD_LIBRARY_PATH` set in the shell does not.
- On 2026-12-11 the base commit and the BEH-TRANSCRIPT-1 branch both fail the same 42 `csharp`-impl runner/claimer cases here for this reason, so they are not a regression from a change. CI, which has ICU, is the authority for them.
## Parallel stages and the run cap (kit-ui BEH-ORCH-3, BEH-ORCH-14, bundle parallel-stages-run-cap)
- One live run per stage kind per project, not per project: `Orchestrator.Startable` keys on (project, stage) and `RunnerPool` keys its `handedOut` slots on (project, run stage, "" for none). A triage and a build of one project run beside each other; so does a spec and a triage.
- The cap is per owner across all their projects: `RunnerPool(maxConcurrentRuns:)`, set from `KIT_MAX_CONCURRENT_RUNS` (`KitSettings.MaxConcurrentRuns`, default 3, anything but a whole number above zero throws). A run over that cap waits in `RunnerPool.Take`.
- Consequences raised for review on BEH-ORCH-3 (not decided here): a bundle a triage reports for an item whose spec or build is already Running is not applied to that run (`Pipeline.Record`), and a scheduled card's spec can start beside the triage that would find its dependency (BEH-TICKET-13) or sit after "any queued triage" (BEH-ORCH-4).
- `SourceSizeTests` grandfathers `backend/Balenthiran.Kit.Tests/PipelineTests.cs` at 5994 lines and only lets it shrink. Test edits there must not add net lines; trim comments first.
- Child-process tests in this sandbox: `ClaimerSidecarTests` and `RunnerScriptTests` (csharp cases, 42 of them) fail here on the unchanged base too. The `dotnet` CLI puts its own directory first on PATH and the child environment is cleared, so `LD_LIBRARY_PATH` for the local ICU never reaches the child. Wrapping the SDK's `dotnet` is refused by the muxer, so there is no sandbox-only fix without root. Name them in the bundle's Built line rather than calling them passing.
## ICU in the runner tests' child processes (2026-12-10, BEH-SPECAGENT-5 build)
- `ClaimerSidecarTests` and `RunnerScriptTests` start the C# claimer/pool with a cleared environment that passes only PATH, HOME, DOTNET_ROOT and the invariant flag. A host ICU put on `LD_LIBRARY_PATH` does not reach the child, so the `csharp` cases die with "Couldn't find a valid ICU package" (42 cases, 37 methods). The same 42 fail on the base commit: pre-existing, not a code fault. The `bash` cases pass.
- The parent test run needs ICU (see the Running-the-tests section); the child does not inherit it. Fixing this means changing the harness, not the sandbox.

## KitRouter.cs size cap (BEH-DEBT-2)
- `SourceSizeTests` grandfathers `KitRouter.cs` at its measured size (1857 after BEH-SPECAGENT-5). Growing it fails the suite. New routes go in a partial file: `KitRouter.Research.cs` (research, its GET trigger), `KitRouter.Notes.cs` (TriagedNotes). Lower the cap in the same change when the file shrinks.
