# The pipeline is switched on and off per project, and starts off for every project except kit
Work-item: beh-orch-15
Cards:
- BEH-ORCH-15
Notes:
- kit.notes.md#2026-11-15-1247
Files:
- backend: PipelineDirective, Pipeline.On, POST /api/projects/{app}/pipeline, ProjectSettings row
- prototypes/behaviour-ast/behaviours/kit-ui.beh
Context:
Blocked ticket beh-orch-15 had no reply from him, so its default applies: treat the card as built and build nothing. The spec change adds one contract line to BEH-ORCH-15 saying so. The card already records the switch as built (PipelineDirective, Pipeline.On, the ProjectSettings row).
Test plan lines with no named test: the 400/403 refusal, and a PipelineTests per-project switch. A later triage checks them and adds tests only if they are missing.
Owner's note (kit.notes.md#2026-11-15-1247): pipelines run on projects independently and can be switched on and off per project, starting with all off but on for kit.
