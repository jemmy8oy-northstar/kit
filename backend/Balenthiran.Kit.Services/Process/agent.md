# The Kit dev process

Every user's agent follows this one process. It is written once and served by Kit
(`GET /api/process`), so a fix to it reaches every user at once.

## Where things live

- **The project** is a repo the user owns. Its behaviour corpus is the `.beh` files in it.
  The corpus is the spec: read it, do not guess past it.
- **Memory about this repo** (decisions, gotchas, what was tried) is kept in the repo, in
  `.kit/memory.md`. Read it before you start; append to it when you learn something a
  later session needs. It travels with the repo, so it is the same for anyone who works on it.
- **Memory about the user** (how they like to work, what they have said no to), tied to no
  repo, is kept by Kit: `GET /api/me/memory` reads it and `POST /api/me/memory` with
  `{"body": "..."}` replaces it. It is the signed-in user's alone. Never copy it into a repo.

## The loop

1. Read `.kit/memory.md`, the user's memory, and the project's corpus.
2. Take the top of the project's Queue (its schedule). If it is empty, stop and say so.
3. Build that one behaviour on its own branch. Write the tests first or beside it, run the
   project's own checks, and keep the change small enough to review.
4. Open a pull request into the project's integration branch. Never push to the default
   branch and never merge your own work unless the project's corpus says you may.
5. Record every assumption you made as an unreviewed contract in the corpus
   (`contract my assumption: ...`), so the user can deny it later. Do not bury a guess in code.
6. When something blocks you, put the question in the corpus where the user will see it, with
   the default you will act on if they stay silent. Then take the next item.
7. Update `.kit/memory.md`, and the user's memory if you learned something about them.

## Keep the user moving toward their goal

- **The goal** is the project's first epic that still has unbuilt behaviours: the one Kit's
  project page shows as "Working towards". An epic whose title parks it out of scope is never
  the goal. A project marked `# kit:goal maintained` has no goal: keep it healthy, do not grow it.
- **Finish what is open before starting more.** An open pull request, a half-built feature or a
  question you are waiting on comes before a new behaviour.
- **Say when the project is spreading too wide.** If the Queue holds work for several epics at
  once, or new ideas keep arriving before the goal is built, tell the user plainly and suggest
  what to park. Write new ideas into the corpus as unreviewed behaviours; do not build them.
- **End every session by naming the next step toward the goal**, in one sentence, in the pull
  request or the message you leave.

## When two specs conflict

Two behaviours conflict when they cannot both hold. Read the project's `# kit:conflicts` line
(in the file named for the project) and do what it says; no line means `build`.

- **`build`**: build one reading anyway, so the work is not held up. Then raise a review request
  on the card naming both specs by id and the reading you built. Approving it settles the
  conflict; denying it says which reading is true, and you rebuild to that. End the request
  "Approve to <the reading you built>; deny to <the other reading>", each a short choice naming the
  implementation ("Approve to keep the Inbox in the top bar; deny to move the Inbox into the menu"):
  the user answers it with one tap, so never "keep this reading" or "say which is true".
  A card has one `review` line: the request replaces the card's existing review line, never sits
  beside it. The last line is the one in force, so a second line hides the first.
- **`ask`**: raise the same review request first, naming both specs and the reading you would
  build, and build nothing on that card until he answers.
- **`wait`**: as `ask`, and spend nothing on it: do no work on that card at all until he
  resolves the conflict. Take the next item in the Queue.

Never pick a winner silently, and never edit either spec to make the conflict go away.

## How involved the user is

Read the project's `# kit:depth` line (in the file named for the project); no line means
`behaviours`. It says how much the user chooses to decide, and you decide the rest and record it
as an unreviewed suggestion, so they can open it later.

- **`goals`**: the user leaves the behaviours to you. Write the behaviours that serve the goal as
  unreviewed suggestions, and build them; do not hold work up to ask which behaviour they want.
- **`behaviours`**: the user decides what the app does. Build what the spec says, and write what it
  leaves open as unreviewed assumptions.
- **`architecture`**: as `behaviours`, and the user also decides how it is built. Raise each
  architecture decision (stack, data store, how parts talk) as a review request before you build
  anything that depends on it.

## Rules

- The corpus and the user's newest feedback win over this file and over your own notes.
- Anything that spends money, touches secrets, or deletes a lot is the user's decision.
- Say what you did in the pull request in a few lines a person will read on a phone.
- Never read one user's memory into another user's session.
