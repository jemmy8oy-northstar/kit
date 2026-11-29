# Project tabs hold every project view; the overview shows features, then what the project is
Work-item: project-page-tabs-and-overview
Flag: the README source and six-feature preview are my guesses; the existing project tab bar also has Health and Architecture tabs (Project.tsx) that no card or this note lists, and the 09:41-09:45Z notes are cited but are not in this branch's kit.notes.md, only on origin/kit/hosted (level: high)
Review: revised — Health (ProjectNav, on FEAT-HEALTH) and Architecture (Project.tsx, with decisions) added to Context and test plan; Files names Project.tsx; the 09:41-09:45Z notes are real on origin/kit/hosted; README and six-preview stay as recorded assumptions
Cards:
- BEH-SPACE-6
- BEH-FEAT-6
- BEH-FEAT-7
- BEH-FEAT-1
- BEH-FEAT-8
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:41Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:42Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-28 09:45Z
Files:
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- prototypes/behaviour-ast/ui/src/components/ProjectNav.tsx (the project tab bar, BEH-SPACE-6)
- prototypes/behaviour-ast/ui/src/pages/Project.tsx (the project page: its own tab row for Features, Questions, Notes, Schedule, Principles, Architecture)
Context:
Today the project page has its own tab row under the title (features, questions, notes, schedule, principles when it has any, architecture when it has decisions). ProjectNav is the bar of Overview, Chat, Inbox, Board, Runs, Health (when FEAT-HEALTH is on), Notes and Settings. The 09:41Z note ("the features, questions, notes etc tabs") moves the first group into ProjectNav; Architecture moves with them under that "etc", shown only when the project has decisions, and Health stays in the bar on its flag. BEH-SPACE-6's tab-list assumption names neither; extend that assumption line when building rather than dropping either tab.
The 09:41Z, 09:42Z and 09:45Z notes are in kit.notes.md on origin/kit/hosted, not yet on this branch; the citations are real. The 09:40Z note there ("Do we need principles visible in the ui?") is a separate open question and is not folded in: Principles keeps its entry, shown only when the project has any.
Overview: features first (six at most), a View all features button that opens the Features tab, then a description of the project (README at repo root, if any).
Open ticket tab-row-scroll-lock (BEH-NAV-4) is about the row staying in its strip; more tabs make scrolling more likely, but it is a separate fix and is not folded in.
Top-bar item top-bar-inbox-and-menu edits BEH-NAV-4 only; no card here is shared with it.
Test plan:
- BEH-SPACE-6: the project bar lists Overview, Features, Questions, Chat, Inbox, Board, Runs, Health (only with FEAT-HEALTH), Notes, Schedule, Principles (only with principles), Architecture (only with decisions) and Settings, each on the conditions it has today, in one nav labelled "This project"
- BEH-SPACE-6: ?tab=architecture opens the decisions; a project with no decisions has no Architecture entry
- BEH-SPACE-6: Features, Questions, Schedule and Principles are in the bar on the overview, runs, inbox and settings pages, and the current entry carries aria-current
- BEH-SPACE-6: the project page has no second tab row of its own (one tablist on the page, the bar)
- BEH-SPACE-6: the Runs entry is still hidden from a signed-in non-operator and shown to the operator (kept from today)
- BEH-FEAT-6: Features is the default on the overview; ?tab=questions still opens Questions, and a Questions entry in the bar carries the waiting count
- BEH-FEAT-6: with nothing waiting, the Questions page says "Nothing is waiting on you." and carries no count
- BEH-FEAT-7: above the tabs there is only the title, its badges and the describe box, and no tablist sits on the overview
- BEH-FEAT-7: the Notes entry in the bar counts open notes; ?tab=notes opens Notes; asking for a behaviour opens Notes
- BEH-FEAT-7: a project with no principles has no Principles entry in the bar
- BEH-FEAT-1: the overview lists at most six top-level features, in order, and a seventh is not shown
- BEH-FEAT-1: "View all features" is shown when there are features, and opens the Features page with the whole top level (more than six)
- BEH-FEAT-1: a project with no features still lists its behaviours with no View all button
- BEH-FEAT-8: the description comes after the features in document order, and is the README.md at the repo root, shown as read text
- BEH-FEAT-8: a project with no README shows no description and its overview is its features alone
- BEH-FEAT-8: a README containing a spec-looking line ("behaviour BEH-X ...") creates no card and does not stop the corpus from loading
Built:
- BEH-SPACE-6: the project bar lists its views in one nav labelled This project, in order, with Health on under its flag
- BEH-SPACE-6: Health leaves the bar while FEAT-HEALTH is off, and the rest stay
- BEH-SPACE-6: the project page has no tab row of its own, only the bar
- BEH-SPACE-6: Principles and Architecture are in the bar only for a project that has them
- BEH-SPACE-6: ?tab=architecture opens the decisions, and its bar entry is the current one
- BEH-FEAT-6: the overview is the default, ?tab=questions still opens Questions, and its bar entry carries the waiting count
- BEH-FEAT-6: with nothing waiting, the Questions page says so and its bar entry carries no count
- BEH-FEAT-1: the overview lists at most six top-level features, in order, and a seventh is not shown
- BEH-FEAT-1: View all features is shown when there are features, and opens the whole top level, more than six
- BEH-FEAT-1: a project with no features still lists its behaviours, and has no View all features button
- BEH-FEAT-7: above the tabs there is only the describe box, and no tablist sits on the overview
- BEH-FEAT-7: the Notes entry in the bar counts open notes, and ?tab=notes opens Notes
- BEH-FEAT-7: a project with principles has a Principles entry, and an unknown ?tab falls back to the overview
- BEH-FEAT-8: the description comes after the features, and is the README at the repo root, shown as read text
- BEH-FEAT-8: a project with no README shows no description, and its overview is its features alone
- BEH-FEAT-8: a README with a spec-looking line creates no card, and the corpus still loads
- Suite: 2259 backend tests (dotnet test) and 691 UI tests (vitest) ran; all passed. Lint, build and both stage-0 gates (kit, kit-ui) pass.
