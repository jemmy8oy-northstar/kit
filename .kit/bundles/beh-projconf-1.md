# Each project has an integrations page where its user configures secrets and integrations such as a database or API keys
Work-item: beh-projconf-1
Flag: BEH-PROJCONF-1 is on origin/main's kit-ui.beh but not on this branch's (it started from an older commit), and its needs-context still says it waits on the vault choice, which was made on 2026-11-03 (kit-ui.notes.md#2026-11-03-2337), and its "shown once" assumption reads differently from BEH-USERS-5's "never shown back" (level: low)
Review: revised — Context assumption reworded to "never shown back" to match BEH-USERS-5 and the test plan; the vault choice (2026-11-03) is made so the card is not blocked; the branch lacking the card is a stale base, so rebase onto origin/main before building.
Cards:
- BEH-PROJCONF-1
Notes:
- kit.notes.md#2026-11-02-2022
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-PROJCONF-1. Its contracts:
- "Kit backlog: some integration page or config page for projects where users can configure secrets and integrations such as db or api keys."
- my assumption: this builds on the per-user production secrets (FEAT-USER-SECRETS), and a secret is write-only and never shown back, matching BEH-USERS-5 (the vault choice of 2026-11-03 is made, so this is not waiting on it)
Built:
- BEH_PROJCONF_1_opening_the_integrations_read_lists_each_secret_by_name_key_names_and_time_never_a_value (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs)
- BEH_PROJCONF_1_a_saved_value_goes_through_the_seam_and_is_never_read_back (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs)
- BEH_PROJCONF_1_a_bad_name_an_empty_or_oversized_value_is_refused_and_stores_nothing (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs)
- BEH_PROJCONF_1_one_projects_secrets_are_not_shown_on_another_projects_integrations_page (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs)
- BEH_PROJCONF_1_a_signed_in_non_operator_is_refused_every_write_with_403_and_a_signed_out_request_gets_401 (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs)
- BEH_PROJCONF_1_with_no_vault_configured_a_secret_is_neither_saved_nor_listed (backend/Balenthiran.Kit.Tests/ProjectIntegrationsTests.cs; the seam's refusal only, since no OCI Vault adapter is written here)
- BEH-PROJCONF-1: opening a project's integrations page (KitIntegrations) shows its secrets in KitMain, with each key name and when it was written (prototypes/behaviour-ast/ui/src/pages/Integrations.test.tsx; the page lists secrets only, as no integration type exists in the corpus yet)
- BEH-PROJCONF-1: a saved value is posted to this project's secret and never appears on the page again (Integrations.test.tsx)
- BEH-PROJCONF-1: a project's secrets are listed on its own page and not on another project's (Integrations.test.tsx)
- BEH-PROJCONF-1: a signed-in non-operator is told only the operator changes integrations, and is shown no form or secret (BEH-USERS-8) (Integrations.test.tsx)
Whole suite: backend 2528 ran, 2526 passed with DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1, and the 2 ICU-ordering tests pass with real ICU; 42 runner/claimer tests that start a child dotnet fail here only because the sandbox's child environment drops ICU, and pass with the invariant flag (151/151); UI 751 ran, 750 passed, 1 todo; lint, build and both stage-0 gates pass.

Test plan:
- BEH-PROJCONF-1: opening a project's page shows the integrations page in its main region (KitMain), listing that project's secrets and integrations.
- BEH-PROJCONF-1: the page lists each secret by name, its key names and when it was last written, and never a value.
- BEH-PROJCONF-1: saving a value writes it through the secrets store seam (write-only); reading it back, in the page, the API response or a log, never returns the value.
- BEH-PROJCONF-1: integrations and secrets configured for one project are not shown on another project's integrations page.
- BEH-PROJCONF-1: a signed-in non-operator gets 403 not-yours on any write to the integrations page (existing gate, BEH-USERS-8), and a signed-out request gets 401.
