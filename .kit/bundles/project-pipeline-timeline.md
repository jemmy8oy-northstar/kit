# Project home shows the pipeline as dots on a stage timeline
Work-item: project-pipeline-timeline
Flag: the 23:06Z note is a vision, not a fault, so he may want it later; BEH-UI-7 here shares its id with the runs-page card in kit-ui.beh, so a builder needs a free id before mapping tests (level: high)
Cards:
- BEH-UI-7
Notes:
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-11-24 23:20Z
- prototypes/behaviour-ast/behaviours/kit.notes.md#2026-12-01 23:06Z
Files:
- prototypes/behaviour-ast/behaviours/kit.beh
- prototypes/behaviour-ast/behaviours/kit.tests.json
- prototypes/behaviour-ast/ui/src/tickets.ts
- prototypes/behaviour-ast/ui/src/components/Tickets.tsx
Context:
Owner wants the project home to show, at a glance, what the pipeline is working on: one dot per active work item, coloured by stage, on a timeline across the stages. The 23:06Z note asks for the same picture, with each stage as a labelled bubble, and suggests size or shade for pressure (how many wait); pressure is an unreviewed idea, so build colour-by-stage first. Write the test first and map it in kit.tests.json. The data is BEH-UI-6's, so the picture must agree with the board. Nouns pipeline:Running, diagram:StageTimeline and page:ProjectHome are not yet bound.
