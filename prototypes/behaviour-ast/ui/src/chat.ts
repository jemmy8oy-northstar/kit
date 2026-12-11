import type { Note, TriageMessage } from './api/types'

/**
 * A line on the Chat page (BEH-CHAT-1): his or the agent's, each with the project and the item in hand it
 * was about; the note that the chat moved to another project (`named` when he named it in a message
 * rather than picking it); the item itself, in the thread as soon as it is in hand (his 19:04Z note); or
 * Kit's own line after he acted on an item (his 17:54Z note), with the way to undo it while it can be
 * (BEH-CHAT-6). An item or Kit line carries `tell`, what the agent is told about it, at the head of his next
 * message, so it reads the chat in the order he saw it. A `local` user line (he typed "help", his 19:28Z
 * note) is answered by the page alone: the agent never sees it, and it is not his last message to it.
 */
export type Line =
  // `hidden` (BEH-CHATV2-3): a turn Kit sends for him when he asks to talk an item through; the agent reads it,
  // and the page does not show it as his words.
  | { from: 'user'; text: string; sent: string; app: string; item: string | null; local?: boolean; hidden?: boolean }
  // `quiet` (his kit#1003 19:01Z screenshot): the reply had no words, only an action, so Kit's own line says it
  // and this one is kept for the agent's history but not shown.
  | { from: 'agent'; text: string; app: string; item: string | null; options?: string[]; quiet?: boolean }
  | { from: 'switch'; app: string; named?: boolean }
  | { from: 'item'; app: string; id: string; title: string; ask: string | null; tell: string }
  // `opens` (BEH-CHATV2-3): Chat v2's opening line, written from Kit's agenda; a long chat's fold keeps it.
  // `brings` (his kit#1003 13:40Z note): in Chat v2, the `app/id` key of the item this line brings up in Kit's words.
  // `choices` (his kit#1003 19:35Z note: "I liked it before where the proposed answers were given as options"):
  // answers he can tap, each done by the page with no model call; live only on the newest Kit line with choices.
  | { from: 'kit'; text: string; tell: string; undo?: () => Promise<unknown>; undone?: boolean; opens?: boolean; brings?: string; choices?: Choice[] }
  // BEH-CHAT-12: a note put into the thread on request, with its text, answer and origin; read-only, so no undo.
  | { from: 'note'; app: string; note: Note; tell: string }

/** An answer offered on a Kit line: its words, and what tapping it does. */
export interface Choice {
  label: string
  pick: () => void
}

/** What the agent has not yet been told: the `tell` of every item, note or Kit line since his last message. */
export function untold(lines: Line[]): string[] {
  const last = lines.map((l) => (l.from === 'user' && l.local ? 'local' : l.from)).lastIndexOf('user')
  // An empty tell is a line the agent need not hear of (the help text).
  return lines.slice(last + 1).flatMap((l) => ((l.from === 'item' || l.from === 'kit' || l.from === 'note') && l.tell !== '' ? [l.tell] : []))
}

/**
 * BEH-CHAT-15: `text` cut into plain strings and the item ids `known` says Kit has (an epic, feature or
 * behaviour in any project). An id Kit does not know stays plain text.
 */
export function splitIds(text: string, known: (id: string) => boolean): (string | { id: string })[] {
  const out: (string | { id: string })[] = []
  let at = 0
  for (const m of text.matchAll(/(?<![\w-])[A-Z][A-Z0-9]*(?:-[A-Z0-9]+)+(?![\w-])/g)) {
    if (!known(m[0])) continue
    if (m.index > at) out.push(text.slice(at, m.index))
    out.push({ id: m[0] })
    at = m.index + m[0].length
  }
  return at === 0 ? [text] : [...out, ...(at < text.length ? [text.slice(at)] : [])]
}

/** The server's limits (KitRouter.Triage.cs): at most 40 turns, each at most 4000 characters. */
export const MAX_TURNS = 40
export const MAX_TEXT = 4000

/**
 * What a turn sends: his and the agent's lines, the newest that fit. The chat keeps its history across
 * projects, so it can outgrow the server's 40 turns; an odd count keeps it starting and ending with his.
 */
export function toMessages(lines: Line[], fold = false): TriageMessage[] {
  const all = lines.flatMap((l): TriageMessage[] =>
    l.from === 'user' && !l.local ? [{ from: 'user', text: l.sent }] : l.from === 'agent' ? [{ from: 'agent', text: l.text.slice(0, MAX_TEXT) }] : [],
  )
  if (!fold || all.length <= MAX_TURNS - 1) return all.slice(-(MAX_TURNS - 1))
  // BEH-CHATV2-6: the turns that no longer fit are folded into one of his, ahead of the newest that do. An even
  // tail of a chat that ends with his starts with the agent's, so the folded turn keeps the turns alternating.
  const tail = all.slice(-(MAX_TURNS - 2))
  return [{ from: 'user', text: folded(lines, all.length - tail.length) }, ...tail]
}

/** How much of Chat v2's opening agenda a folded turn keeps. */
export const FOLD_AGENDA = 1500

/**
 * BEH-CHATV2-6 (kit#1003): what stands in for the turns a long Chat v2 no longer sends, with no model call.
 * What a topic agreed is already a note (BEH-CHATV2-5), so the summary is the agenda it opened on and what was
 * saved or started since, newest kept first when it must be cut; the agent reads detail on demand.
 */
export function folded(lines: Line[], dropped: number): string {
  const opener = lines.find((l): l is Line & { from: 'kit' } => l.from === 'kit' && !!l.opens)
  const done = lines.flatMap((l) => (l.from === 'kit' && !l.undone && /^\[Kit (saved a note|asked the coding agent)/.test(l.tell) ? [l.tell] : []))
  let text = [
    `[${dropped} earlier turns of this chat are folded away to keep it within the model's limits. What was agreed in them was saved as the notes below; read detail with show_note or read_spec when you need it, or ask him, rather than guess.]`,
    ...(opener ? ['The agenda the chat opened on:', opener.tell.slice(0, FOLD_AGENDA)] : []),
    done.length ? 'Saved and started in this chat so far:' : 'Nothing was saved or started in it so far.',
  ].join('\n')
  for (const d of [...done].reverse()) {
    if (text.length + d.length + 1 > MAX_TEXT) break
    text += `\n${d}`
  }
  return text
}

/**
 * BEH-CHAT-1 (his 14:12Z note): the project a message names, when it names one other than the one being
 * talked about. An app is named by its own name, or by its project's name when that project has only the
 * one app. Null when it names none, names more than one, or also names the current project: a message
 * comparing two projects should not move the chat.
 */
export function named(text: string, apps: { app: string; project: string }[], current: string): string | null {
  const said = (name: string) => new RegExp(`(^|[^\\w-])${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}($|[^\\w-])`, 'i').test(text)
  const alone = (project: string) => apps.filter((a) => a.project === project).length === 1
  const hits = apps.filter((a) => (a.app !== '' && said(a.app)) || (a.project !== '' && alone(a.project) && said(a.project)))
  const here = apps.find((a) => a.app === current)
  if (hits.some((a) => a.app === current || (here && a.project === here.project && said(a.project)))) return null
  return hits.length === 1 ? hits[0].app : null
}
