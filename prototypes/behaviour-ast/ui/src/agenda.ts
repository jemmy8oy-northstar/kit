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

/**
 * BEH-CHATV2-3: the message Kit sends for him on open, which the page does not show: the agenda, and the ask
 * to open the conversation the way a teammate would. Its reply is the first line he sees.
 */
export function openingMessage(project: string, agenda: Agenda, since: string | null): string {
  return [
    `[He opened Chat v2 on ${project}. Kit's agenda${since ? ` since he last talked here (${since.slice(0, 16).replace('T', ' ')}Z)` : ''}:]`,
    ...(agenda.worked.length ? ['Kit worked on:', ...listed(agenda.worked)] : ['Kit has run nothing here since.']),
    ...(agenda.waiting.length ? ['Waiting on him, top first:', ...listed(agenda.waiting)] : ['Nothing is waiting on him here.']),
    ...(agenda.answered.length ? ['Answered in the background, newest first (show_note shows one by its time):', ...listed(agenda.answered)] : []),
    '[Open the conversation as a teammate, in a few sentences: say what Kit has been working on and what came back from the background, ask your first question (the top waiting item, if there is one), say what you suggest discussing next, and offer to follow whatever he has in mind instead. Do not act on any item until he answers.]',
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
