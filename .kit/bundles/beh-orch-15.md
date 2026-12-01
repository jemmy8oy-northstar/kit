# The pipeline is switched on and off per project, and starts off for every project except kit
Work-item: beh-orch-15
Flag: BEH-ORCH-15 is marked pending but its contract says built and PipelineSwitchTests.cs already holds its tests, and Files is empty so there are no files to start from (level: low)
Review: escalated — the card is marked pending but its own contract says built, and I was told to read no files beyond the bundle (Files is empty), so I could not check whether PipelineSwitchTests.cs and the code exist. He needs to say whether BEH-ORCH-15 is already built (then its status should be fixed to built) or still to build. Silence: treat it as built, mark the card built, build nothing, and only add tests for the two Test plan lines with no named test (the 400/403 refusal and the PipelineTests per-project switch) if a later check finds them missing.
Cards:
- BEH-ORCH-15
Notes:
- kit.notes.md#2026-11-15-1247
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-ORCH-15. Its contracts:
- his note (kit.notes.md#2026-11-15-1247): "Pipelines are run on projects independently. Pipeline can be switched on and off for individual projects. Let's start with all off but on for kit"
- my assumption: today the list is the KIT_PIPELINE_PROJECTS setting, which production sets to kit and kit-ui. This card moves it to a row per project on that project's Settings page, saved in Kit, with KIT_PIPELINE_PROJECTS read once as the starting values
- my assumption: "kit" means kit and kit-ui, which both live in the kit repo; every other project starts off
- my assumption: the switch is a # kit:pipeline on|off line in the project's primary file, written from its Settings page like # kit:promote self, so each change is a commit he can see. No line means the starting value: on when KIT_PIPELINE_PROJECTS names the project (or it is unset), else off
- built (PipelineDirective, Pipeline.On, POST /api/projects/{app}/pipeline, ProjectSettings row)

Test plan:
- BEH-ORCH-15: the directive reads the first well-formed "# kit:pipeline on|off" line and skips any line not spelled exactly (PipelineSwitchTests.BEH_ORCH_15_the_directive_reads_the_first_well_formed_line)
- BEH-ORCH-15: the writer writes both "on" and "off" and replaces an existing line, leaving the rest of the primary file unchanged (PipelineSwitchTests.BEH_ORCH_15_the_writer_writes_both_states_and_replaces_what_is_there)
- BEH-ORCH-15: POST /api/projects/{app}/pipeline writes the line, and GET /api/projects then reports the new state for that project (PipelineSwitchTests.BEH_ORCH_15_the_route_writes_the_line_and_the_summary_follows)
- BEH-ORCH-15: with no line, a project is on only when KIT_PIPELINE_PROJECTS names it or the setting is unset; kit and kit-ui start on, every other project starts off (PipelineSwitchTests.BEH_ORCH_15_with_no_line_the_starting_value_decides)
- BEH-ORCH-15: the route refuses a body that is not { pipeline: true|false } and any signed-in non-operator, with 400 and 403 respectively, and writes nothing
- BEH-ORCH-15: a project switched off takes no new triage or build work, and one switched on takes it, checked through Pipeline with a per-project switch (PipelineTests)
