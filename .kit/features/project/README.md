# Project page

stage development

<!-- carried from kit-ui.beh -->
═══ The projects view: features, and parents as tags (kit#237) ═══════════════
"Features can parent other features, they can also parent spec … consider the
parent relationships as tags … a feature can be a sub feature of multiple
features." Decided on kit#237 (2026-10-11); the language is in
docs/design/features.md. `feature FEAT-X "title"` declares a feature, and an
`in FEAT-X` line on a feature or a behaviour tags it under a parent — repeat
the line for several parents. Nothing has to be tagged: a corpus with no
features is shown exactly as it was, as a flat list.

<!-- carried from kit-ui.beh -->
═══ His Kit notes, 2026-10-16 07:13–07:30Z ════════════════════════════════════
"Let's leverage the tab view more", "Are ui/ux/logic implementation even treated
as tags right now … Let's get that implemented", "Notes should be ordered most
recently written at the top", "Boards could probably have a free form text input",
"Could we move towards a shadcn style ui?", and "these notes are being wrapped into
kit spec right?". Each behaviour below names the note it folds in its source line,
which is what BEH-NOTE-10 reads. Where I had to choose a shape, the build marks it
`review requested` so he can say no in Kit.
