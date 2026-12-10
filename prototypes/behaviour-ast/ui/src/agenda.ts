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

/** The agenda in full, as the agent is told it: one line per entry, the first few of each kind listed. */
export function agendaText(project: string, agenda: Agenda): string {
  const { worked, waiting, answered } = agenda
  return [
    ...(worked.length ? [`Worked on in ${project} since he last talked here:`, ...listed(worked)] : []),
    ...(answered.length ? ['Background work that came back:', ...listed(answered)] : []),
    ...(waiting.length ? [`Waiting on him (${count(waiting.length, 'item')}):`, ...listed(waiting)] : [`Nothing is waiting on him in ${project}.`]),
  ].join('\n')
}

/** How many of the items Kit worked on its opening names; the rest are "and more", never a count. */
const NAMED_MAX = 3

/** The work items Kit worked on, named as he would say them: "a, b and c", or "a, b, c and more". */
function names(worked: string[]): string {
  const ids = worked.map((l) => l.split(':')[0])
  const shown = ids.slice(0, NAMED_MAX)
  if (ids.length > NAMED_MAX) return `${shown.join(', ')} and more`
  return shown.length > 1 ? `${shown.slice(0, -1).join(', ')} and ${shown[shown.length - 1]}` : shown[0]
}

/**
 * BEH-CHATV2-3 (his kit#1003 notes, 2026-12-08): Kit's opening line, written here from the agenda with no model
 * call, so it is on the page as soon as the chat opens and has nothing to fail on. His 19:35Z note: no count of
 * the agenda ("They don't really need to know the size of the agenda"), little text, and asking whether to get
 * into it or to talk about something of his. So it says in a line what Kit worked on and, when anything waits on
 * him, asks how he wants to take it; the page offers the answers as choices. The full agenda goes to the agent.
 */
export function openingLine(agenda: Agenda): string {
  const { worked, waiting, answered } = agenda
  return [
    ...(worked.length ? [`Since we last talked I've been working on ${names(worked)}.`] : []),
    ...(answered.length ? ['Some background work came back too.'] : []),
    waiting.length
      ? 'Shall we run through a few quick ones, talk some through, or is there something you want to get into?'
      : "Nothing is waiting on you. What's on your mind?",
  ].join(' ')
}

/**
 * BEH-CHATV2-3 (his kit#1003 19:35Z note: "maybe the links and the quoted names aren't important. Maybe just the
 * direct question"): how Kit asks an item in a quick run-through: what the item asks him, and nothing else. An
 * item that asks nothing in words is a proposal, so the question is whether to keep it. No model call.
 */
export function quickLine(item: { title: string }, ask: string | null): string {
  return ask ?? `Keep this: “${item.title}”?`
}

/**
 * BEH-CHATV2-3: what the agent is told, at the head of his first message, about the line Kit opened with:
 * the line itself and the agenda behind it, so it carries on from it rather than opening again.
 */
export function openingTell(project: string, line: string, since: string | null, agenda?: string): string {
  return [
    `[Kit opened Chat v2 on ${project} for him with this message, from its agenda${since ? ` since he last talked here (${since.slice(0, 16).replace('T', ' ')}Z)` : ''}. Answered notes show with show_note by their time. Carry on from his reply as a teammate, and act on no item until he answers:]`,
    line,
    ...(agenda ? ['[The agenda behind it:]', agenda] : []),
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
