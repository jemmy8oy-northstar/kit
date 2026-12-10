# Feature stages

stage development

<!-- carried from kit-ui.beh -->
═══ Feature stages (kit.notes.md 2026-10-19 08:23Z) ═════════════════════════
"a board view which enforces the feature creation pipeline. Let's make this
separate from the existing board for now and we can unify them later if it
makes sense before public release". Ids are STAGE, not PIPELINE: snip-it.beh
already has a FEAT-PIPELINE for its video board, and one word meaning two
boards a corpus apart is the trap the BEH-UI note above describes.

A feature's stage lives in the corpus as `stage <problem|ux|logic|development|ui>`
under its `feature` line: a corpus LANGUAGE change (claude-code-bot#58), which he
approved on BEH-STAGE-1 at 2026-10-19 13:39Z. Built: BEH-STAGE-1, -2, -3 and -8
(-2 on 2026-10-21: every feature in the real corpora got a stage line; split into
FEAT-STAGE-READING on 2026-10-22). The agent's other halves (-5, -6) were closed
on 2026-10-22 (kit#401) with the evidence written on each.
