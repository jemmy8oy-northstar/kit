# The structure of the spec is redesigned, as one file dump per project is not well structured
Work-item: beh-space-4
Flag: the .kit extension would share its name with the .kit/ directory that BEH-USERS-12 and the BEH-USERS-2 detection rule (kit-ui.beh line 111, "a .kit/ directory holding a .beh file") already use, and the bundle assumes BEH-USERS-12 can land first unchanged, so the extension choice and its order against BEH-USERS-12 are his to decide (level: high)
Review: revised — the card is already a design job that builds nothing until he answers, so the .kit name clash and the order against BEH-USERS-12 go into Context as open questions for that design talk, with defaults, rather than escalated on their own
Cards:
- BEH-SPACE-4
Notes:
- kit.notes.md#2026-11-07-2114
Files:
Context:
Kit made this bundle from the next card toward the goal EPIC-KIT-USERS BEH-SPACE-4. Its contracts:
- his note (kit.notes.md#2026-11-07-2114): "Backlog: I want to do some proper work on designing the kit spec structure I think one file dump per project is not structured well at all"
- my assumption: this is a design job for him and me together, not a build; no spec file is split or moved until he has said what the structure should be
- my assumption: BEH-USERS-12 (the .kit/ directory) moves the files and does not change their shape, so it can go ahead without this
- his note (kit.notes.md#2026-11-07-2113): "I think it would be worth changing the .beh extension to .kit or .spec or something. .beh is not intuitive it's not easy to say i don't really like it. Currently im leaning towards .kit"
- my assumption: the extension change is part of this redesign, not done on its own, so the files are renamed once; .kit is his leaning and the default, and the parser, gh-sync and every path that names .beh move with it
- my assumption: the .kit extension would share its name with the .kit/ directory (BEH-USERS-12, and the BEH-USERS-2 detection rule at kit-ui.beh line 111, "a .kit/ directory holding a .beh file"), giving paths like .kit/kit-ui.kit; that is a question for him in the design talk, not settled here. Default if he says nothing: keep .kit, his stated leaning, and reword the detection rule to "a .kit/ directory holding a .kit file" as part of the rename
- my assumption: BEH-USERS-12 lands first and moves the .beh files into .kit/ unchanged, and the rename comes after it in this card, so each step can be checked on its own; if he picks a different name for the directory or the extension, the order is worked out again then
Built:
- nothing: BEH-SPACE-4 is pending with needs-context "Until you say, it stays on the Backlog and I build nothing", and no answer is in kit.notes.md; the rename would move every spec file, and BEH-USERS-12, which the bundle says lands first, is itself pending on kit#919 with holiday-planning's spec already in its .kit/

Test plan:
- BEH-SPACE-4: after the rename, a project whose .kit/ directory holds a spec file is listed, and a project holding only a leftover .beh file is not listed as having a spec (the BEH-USERS-2 detection rule)
- BEH-SPACE-4: the parser reads a .kit spec file and the behaviours it yields match the same file before the rename, counts and ids unchanged
- BEH-SPACE-4: a .beh file left in place is reported with a message naming the rename, not parsed silently
- BEH-SPACE-4: gh-sync reads and writes the .kit name, and no path the code or bindings reference still names .beh (a repo-wide search for the old extension finds nothing outside history and this card)
- BEH-SPACE-4: moving a spec file into .kit/ by BEH-USERS-12 changes no bytes of its content, so the move and the rename can be checked separately
- BEH-SPACE-4: the project page's file-level view shows the same behaviour and bindings after the rename as before it
