import type { AgentRun, NoteEntry } from './api/types'

/**
 * BEH-CHATV2-2 (kit#1003): Kit's agenda for one project, built from what it already records, with no model
 * call. It holds what Kit worked on since he last opened Chat v2 there (pipeline runs that ended since then)
 * and what is waiting on him, top first. Each entry is one line with its id, so the agenda stays small
 * however much Kit did: the agent reads detail on demand (BEH-CHAT-8).
 */
export interface Agenda {
  /** One line per work item Kit ran a stage for since `since`, newest first. */
  worked: string[]
  /** One line per item waiting on him, in the Inbox's order. */
  waiting: string[]
  /**
   * BEH-CHATV2-4: one line per note whose newest answer came since `since`, newest first. This is how
   * background work started in the chat (a question left for the coding agent) comes back to him.
   */
  answered: string[]
}

/** A note as the agenda reads it: when it was left, its words, and what was written under it. */
export interface AgendaNote {
  at: string
  text: string
  thread: readonly NoteEntry[]
}

/** A note's `2026-10-10 20:41Z` as a time; NaN when it is not one. */
const noteTime = (at: string | null) => (at === null ? NaN : Date.parse(at.replace(' ', 'T')))

/** The longest slice of a note's words an agenda line carries; the agent reads the rest with show_note. */
export const AGENDA_NOTE_CHARS = 80

/** At most this many entries of each kind go to the agent; the rest are counted, not listed. */
export const AGENDA_MAX = 5

export function agendaOf(
  apps: readonly string[],
  runs: readonly AgentRun[],
  since: string | null,
  waiting: readonly { id: string; title: string }[],
  notes: readonly AgendaNote[] = [],
): Agenda {
  const after = since === null ? null : Date.parse(since)
  // A work item's newest ended run says where it got to; runs not for an item (triage, by hand) are left out.
  const latest = new Map<string, AgentRun>()
  for (const r of runs) {
    if (!r.workItem || !r.ended || !apps.includes(r.project)) continue
    if (after !== null && !(Date.parse(r.ended) > after)) continue
    const had = latest.get(r.workItem)
    if (!had || Date.parse(r.ended) > Date.parse(had.ended!)) latest.set(r.workItem, r)
  }
  const worked = [...latest.values()]
    .sort((a, b) => Date.parse(b.ended!) - Date.parse(a.ended!))
    .map((r) => `${r.workItem}: ${r.stage ?? 'run'} ${r.status}${r.failure ? ` (${r.failure})` : ''}`)
  // A note's newest answer says when it came back; an answer with no time cannot be placed, so it is left out.
  const answered = notes
    .map((n) => ({ n, when: Math.max(...(n.thread ?? []).filter((e) => e.kind === 'answer').map((e) => noteTime(e.at)).filter((t) => !Number.isNaN(t))) }))
    .filter(({ when }) => Number.isFinite(when) && (after === null || when > after))
    .sort((a, b) => b.when - a.when)
    .map(({ n }) => {
      const words = n.text.length > AGENDA_NOTE_CHARS ? `${n.text.slice(0, AGENDA_NOTE_CHARS)}…` : n.text
      return `note ${n.at}: answered “${words}”`
    })
  return { worked, waiting: waiting.map((w) => `${w.id} “${w.title}”`), answered }
}

export const isEmpty = (a: Agenda) => a.worked.length === 0 && a.waiting.length === 0 && a.answered.length === 0

const listed = (lines: string[]) => [
  ...lines.slice(0, AGENDA_MAX).map((l) => `- ${l}`),
  ...(lines.length > AGENDA_MAX ? [`- and ${lines.length - AGENDA_MAX} more`] : []),
]

const count = (n: number, one: string) => `${n} ${one}${n === 1 ? '' : 's'}`

/**
 * BEH-CHATV2-3 (his kit#1003 note, 2026-12-08: "I don't see a first message from kit… this should be preloaded
 * instead of a ticket. Maybe we can still link tickets"): Kit's opening line, written here from the agenda
 * with no model call, so it is on the page as soon as the chat opens and has nothing to fail on. Every item
 * is named by its id, which the page links. `ask` is what the top waiting item asks him.
 */
export function openingLine(project: string, agenda: Agenda, ask: string | null): string {
  const { worked, waiting, answered } = agenda
  return [
    ...(worked.length ? [`Since we last talked I worked on ${count(worked.length, 'item')} in ${project}:`, ...listed(worked)] : []),
    ...(answered.length ? [`Background work came back on ${count(answered.length, 'note')}:`, ...listed(answered)] : []),
    ...(waiting.length
      ? [
          `${waiting.length === 1 ? 'I have one question for you' : `I have ${waiting.length} questions for you`}. First, ${waiting[0]}${ask ? `: ${ask}` : '.'}`,
          ...(waiting.length > 1 ? [`After that I'd suggest ${waiting[1]}.`] : []),
        ]
      : [`Nothing is waiting on you in ${project}.`]),
    'Or tell me what you had in mind instead.',
  ].join('\n')
}

/**
 * BEH-CHATV2-3 (his kit#1003 note, 2026-12-08 13:40Z: "After 1 item kit is just showing me rather than guiding
 * me again the chatv2 experience should be largely chat driven unless the user decides to start driving"):
 * once he has dealt with one item, Kit brings up the next in its own words, as it did the first, rather than
 * as a card. `left` counts the items waiting on him in this project, this one included. No model call.
 */
export function nextLine(item: { id: string; title: string }, ask: string | null, left: number): string {
  return [
    `${left > 1 ? `Next, one of ${left} left` : 'Last one'}: ${item.id} “${item.title}”${ask ? `. ${ask}` : '.'}`,
    'Approve it, tell me what is true instead, or ask me about it.',
  ].join('\n')
}

/**
 * BEH-CHATV2-3: what the agent is told, at the head of his first message, about the line Kit opened with:
 * the line itself, so it carries on from it rather than opening again.
 */
export function openingTell(project: string, line: string, since: string | null): string {
  return [
    `[Kit opened Chat v2 on ${project} for him with this message, from its agenda${since ? ` since he last talked here (${since.slice(0, 16).replace('T', ' ')}Z)` : ''}. Answered notes show with show_note by their time. Carry on from his reply as a teammate, and act on no item until he answers:]`,
    line,
  ].join('\n')
}

/** When he last opened Chat v2 on each project, kept in this browser only. */
const SEEN_KEY = 'kit.chatV2Seen'

export function readAgendaSeen(project: string): string | null {
  try {
    const all = JSON.parse(localStorage.getItem(SEEN_KEY) ?? '{}') as Record<string, unknown>
    return typeof all[project] === 'string' ? all[project] : null
  } catch {
    return null
  }
}

export function markAgendaSeen(project: string, at: string): void {
  try {
    const all = JSON.parse(localStorage.getItem(SEEN_KEY) ?? '{}') as Record<string, string>
    localStorage.setItem(SEEN_KEY, JSON.stringify({ ...all, [project]: at }))
  } catch {
    // A browser without storage opens every time with the agenda from the start; nothing else depends on it.
  }
}
