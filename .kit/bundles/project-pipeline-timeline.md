# Project home shows the pipeline as dots on a stage timeline
Work-item: project-pipeline-timeline
Flag: the 23:06Z note is a vision, not a fault, so he may want it later; BEH-UI-7 here shares its id with the runs-page card in kit-ui.beh, so a builder needs a free id before mapping tests (level: high)
Review: revised — the card already parks pressure behind colour-by-stage, so the vision needs no decision; kit.beh is one project with kit-ui.beh, so the builder first renumbers this card to a free BEH-UI id
Cards:
- BEH-UI-10
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 23:20Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:06Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit.tests.json
- prototypes/behaviour-ast/behaviours/kit-ui.beh
- prototypes/behaviour-ast/ui/src/tickets.ts
- prototypes/behaviour-ast/ui/src/components/Tickets.tsx
Context:
Before anything else: kit.beh, kit-ui.beh and kit-hosted.beh are one project (kit#237), and the runs-page card in kit-ui.beh already holds BEH-UI-7. Renumber this card in kit.beh to the next BEH-UI id free in all three files, and use that id in the tests and in kit.tests.json. Owner wants the project home to show, at a glance, what the pipeline is working on: one dot per active work item, coloured by stage, on a timeline across the stages. The 23:06Z note asks for the same picture, with each stage as a labelled bubble, and suggests size or shade for pressure (how many wait); pressure is an unreviewed idea, so build colour-by-stage first. Write the test first and map it in kit.tests.json. The data is BEH-UI-6's, so the picture must agree with the board. Nouns pipeline:Running, diagram:StageTimeline and page:ProjectHome are not yet bound.
Built:
- BEH-UI-11: shows the stage timeline on the project home when work is running, and asks for that project tickets only (ui/src/pages/ProjectTimeline.test.tsx)
- BEH-UI-11: has one labelled column per pipeline stage, in pipeline order from left to right, and each stage name sits outside the dots (ui/src/components/StageTimeline.test.tsx)
- BEH-UI-11: shows each active work item as one dot in the column of its current stage, coloured by that stage, so two items in one stage give two dots (ui/src/components/StageTimeline.test.tsx)
- BEH-UI-11: draws dot size and shade the same whatever number of tickets wait at a stage, so pressure is not shown in this step (ui/src/components/StageTimeline.test.tsx)
- BEH-UI-11: draws no dot for a merged ticket, so a finished item is not drawn (ui/src/components/StageTimeline.test.tsx)
- BEH-UI-11: agrees with the board: each stage has as many dots as the board lists open tickets in that state column (ui/src/components/StageTimeline.test.tsx)
- BEH-UI-11: with no active work the stages still show and no dot appears (ui/src/components/StageTimeline.test.tsx)
Whole suite: 2867 tests ran (UI 671 vitest, backend 2196 dotnet) and all passed; the UI lint, build and the kit and kit-ui gates also passed.
Test plan:
- BEH-UI-10: opening the project home with work running shows the stage timeline on that page, and not on any other project's page
- BEH-UI-10: the timeline has one labelled column per pipeline stage, in pipeline order from left to right, and each stage's name is visible without reading the text beneath
- BEH-UI-10: each active work item is one dot, placed in the column of its current stage and coloured by that stage; two items in one stage give two dots in that column
- BEH-UI-10: dot size and shade are the same whatever number of tickets wait at a stage, so pressure is not shown in this step
- BEH-UI-10: a merged, finished or parked ticket or run produces no dot
- BEH-UI-10: the dots are built from the same run and ticket data as the board (BEH-UI-6): for each stage the dot count equals the number of open work items the board lists in that state's column
- BEH-UI-10: with no active work the stages still show and no dot appears (assumption from "only work being worked on now")
