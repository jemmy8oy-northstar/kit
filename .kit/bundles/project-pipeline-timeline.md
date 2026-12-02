# Project home shows the pipeline as dots on a stage timeline
Work-item: project-pipeline-timeline
Flag: the 23:06Z note is a vision, not a fault, so he may want it later; BEH-UI-7 here shares its id with the runs-page card in kit-ui.beh, so a builder needs a free id before mapping tests (level: high)
Review: revised — the card already parks pressure behind colour-by-stage, so the vision needs no decision; kit.beh is one project with kit-ui.beh, so the builder first renumbers this card to a free BEH-UI id
Cards:
- BEH-UI-7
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
