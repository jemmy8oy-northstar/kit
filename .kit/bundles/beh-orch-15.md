# The pipeline is switched on and off per project, and starts off for every project except kit
Work-item: beh-orch-15
Flag: the 400 refusal is already named by BEH_ORCH_15_the_body_must_say_true_or_false (kit-ui.tests.json), so only the 403 has no named test; the per-project PipelineTests exist but are not mapped (level: low)
Review: agreed — the bundle is consistent: the 400 is named, the 403 has no named test yet and the PipelineTests are unmapped, so a later triage may add or map them; nothing needs a person's decision.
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
Test plan:
- BEH-ORCH-15: POST /api/projects/{app}/pipeline refuses a body that is not { pipeline: true|false } with 400 and writes nothing (named: PipelineSwitchTests.BEH_ORCH_15_the_body_must_say_true_or_false)
- BEH-ORCH-15: POST /api/projects/{app}/pipeline refuses a signed-in non-operator with 403 and writes nothing (no named test yet; a later triage adds one only if it is missing)
- BEH-ORCH-15: a project switched off takes no new triage work, and one switched on takes it, through Pipeline's per-project switch (PipelineTests.BEH_ORCH_15_a_project_in_the_starting_set_but_switched_off_is_not and BEH_ORCH_15_a_project_outside_the_starting_set_but_switched_on_is_triaged exist but are not yet mapped in kit-ui.tests.json)
Built:
- BEH_ORCH_15_a_signed_in_non_operator_is_refused_with_403_and_writes_nothing (backend/Balenthiran.Kit.Tests/PipelineSwitchTests.cs; passes on the existing gate, so it pins the refusal rather than catching a new bug)
- Mapped in kit-ui.tests.json (no new test): PipelineTests.BEH_ORCH_15_a_project_outside_the_starting_set_but_switched_on_is_triaged and PipelineTests.BEH_ORCH_15_a_project_in_the_starting_set_but_switched_off_is_not, and the 403 test above
- Suite: 2551 ran, 2549 passed, 2 failed, so it did not pass clean. Failed: ReportConformanceTests.Report_reproduces_Node_on_the_branches_the_goldens_miss and ReportConformanceTests.Globalization_is_ICU_so_locale_order_is_reachable. Both fail only with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, which this sandbox needs (no libicu, no root) so the claimer and pool child processes start; they fail the same way on rerun, alone. Not run without the flag: then 42 RunnerScriptTests and ClaimerSidecarTests fail, because the child process cannot load ICU in this sandbox.
