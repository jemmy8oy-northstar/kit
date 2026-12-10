# Navbar

stage development

<!-- carried from kit-ui.beh -->
═══ Navigation and the board (kit#237) ═══════════════════════════════════════
"What I am seeing is more like an agile tool … a navbar with two views for now:
board view and project view." The project view is the existing pages until the
feature model is decided (kit#237). The board's columns map onto what the corpus
already says: proposed = an inference nobody has adjudicated, backlog = pending,
done = built. Scheduled and in progress are not in the .beh: they read each
file's schedule (BEH-SCHED, BEH-BOARD-3). Nor is when a behaviour was done:
BEH-BOARD-4 reads that from git, through GET /api/projects/<app>/history.
