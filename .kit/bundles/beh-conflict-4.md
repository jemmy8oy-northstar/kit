# The spec is indexed, so a behaviour like a new one is found quickly however large the spec grows
Work-item: beh-conflict-4
Flag: BEH-CONFLICT-4 is pending with needs-context saying its design waits for his "go", and the older spec-conflict-handling bundle parked it out of Cards, yet this bundle makes it the next card toward the goal, and its index would store data in the repo, so his intent needs checking before a design is committed (level: high)
Review: escalated — BEH-CONFLICT-4 is still pending a design he said waits for his "go", yet the bundle commits one anyway (verb/noun matching plus a snapshot-tied index stored in the repo) and lists no Files, so he needs to decide: give "go" for a first cut that is an in-memory verb/noun lookup on the existing parse with nothing written to the repo (no stored index, no vectors), or keep the card parked until he designs it. Silence: keep BEH-CONFLICT-4 parked out of Cards as the spec-conflict-handling bundle left it, build nothing on it, and take the next card toward EPIC-KIT-USERS.
Cards:
- BEH-CONFLICT-4
Notes:
- kit.notes.md#2026-11-02-1747
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-CONFLICT-4. Its contracts:
- "With smaller scale this is easier right the agent can identify compared to the top level readme or soemthing or a kit overview or something. But with scale this is harder, have to think of some way to index the spec well so that we can identify similar features quickly. Or maybe verb matching or semantic meaning checks. Maybe some vectorisation of the spec happens for each dev snapshot and it is stored in the repo so the agent can easily identify similar behaviour. Idk needs more design but you see the direction I am heading with this"
- my assumption: this needs design before it is built; verb matching on the existing parse comes before any vector index, since it costs nothing to run
Test plan:
- BEH-CONFLICT-4: a proposed behaviour is matched against the existing parse by its verbs and nouns, and the cards sharing them come back by id, most overlap first
- BEH-CONFLICT-4: a proposed behaviour sharing no verb or noun with any card returns no match, so no false conflict is raised
- BEH-CONFLICT-4: the lookup runs with no network call and no model call, so it costs nothing per proposal
- BEH-CONFLICT-4: an index stored in the repo is tied to the snapshot it was built from, and a lookup against a stale snapshot is refused or rebuilt rather than trusted
- BEH-CONFLICT-4: the lookup over the whole of kit-ui.beh returns the same cards as over a single file of the spec with the same content, so growth in the spec does not change the answer for a behaviour already in it
- BEH-CONFLICT-4: the chat receives the matched card ids so it can name them when it asks which reading holds (BEH-CONFLICT-3)
- BEH-CONFLICT-4: a vector index is not built in this card; a test asserts that no embedding or vector file is written to the repo
