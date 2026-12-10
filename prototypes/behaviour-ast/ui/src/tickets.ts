import { ApiError, fetchTickets } from './api/client'
import type { Behaviour, Ticket, TicketList } from './api/types'

/**
 * A project's tickets (BEH-ORCH-16 slice 4), or null for someone they are refused to, or a filter naming no project
 * Kit has: the board then shows no section rather than an error.
 */
export async function loadTickets(app: string): Promise<TicketList | null> {
  try {
    return await fetchTickets(app)
  } catch (e) {
    if (e instanceof ApiError && (e.status === 401 || e.status === 403 || e.status === 404)) return null
    throw e
  }
}

/** A ticket with the project it belongs to, so one board can hold every project's tickets (BEH-ORCH-16). */
export type ProjectTicket = Ticket & { app: string }

/**
 * Every named project's tickets on one list (BEH-ORCH-16, last slice: the board's cards are tickets), each tagged
 * with its project. A project refused to this user, or with the pipeline off, adds nothing; `on` is false when no
 * project named runs the pipeline, and the board then shows no ticket section.
 */
export async function loadProjectTickets(apps: string[]): Promise<{ on: boolean; tickets: ProjectTicket[] }> {
  const lists = await Promise.all(apps.map(async (app) => ({ app, list: await loadTickets(app) })))
  const on = lists.flatMap(({ app, list }) => (list?.on ? [{ app, tickets: list.tickets }] : []))
  return {
    on: on.length > 0,
    tickets: on.flatMap(({ app, tickets }) => tickets.map((t) => ({ ...t, app }))),
  }
}

/** The longest reply on a ticket, as the server's MaxReply. */
export const MAX_REPLY = 1000

/** Blocked first, as they are waiting on him; then top priority first; merged ones are done, so off the list (and in the closed column). */
export function openTickets<T extends Ticket>(tickets: T[]): T[] {
  return tickets
    .filter((t) => t.state !== 'merged')
    .map((t, i) => ({ t, i }))
    .sort((x, y) => Number(!!y.t.blockedBecause) - Number(!!x.t.blockedBecause) || x.t.priority - y.t.priority || x.i - y.i)
    .map(({ t }) => t)
}

/** The pipeline's states, in the order a ticket moves through them (BEH-ORCH-16); a state not listed goes after them. */
export const TICKET_STATES = ['new', 'ready', 'planned', 'built', 'stopped']

/** One state column of the ticket board (BEH-UI-6): the open tickets in that state. */
export interface TicketColumn<T extends Ticket = Ticket> {
  state: string
  tickets: T[]
}

/** The column a merged and resolved ticket goes to, after every open column (BEH-UI-6). */
export const CLOSED_COLUMN = 'closed'

/**
 * BEH-UI-6 (his 2026-11-18 note: each ticket keeps its state column; his 2026-11-24 note: merged and resolved tickets
 * go to a closed column): the open tickets grouped by state, columns in {@link TICKET_STATES} order, a state not
 * listed after them, and then one {@link CLOSED_COLUMN} for the merged tickets, if there are any. Within a column a
 * ticket sorts by priority, 1 first, and within one priority a blocked ticket sits above the unblocked ones. A blocked
 * ticket does not rise above a higher priority. Equal keys keep the order the server sent, which is oldest first.
 */
export function ticketColumns<T extends Ticket>(tickets: T[]): TicketColumn<T>[] {
  const open = tickets.filter((t) => t.state !== 'merged')
  const rank = (state: string) => {
    const i = TICKET_STATES.indexOf(state)
    return i === -1 ? TICKET_STATES.length : i
  }
  const byPriority = (of: T[]) =>
    of
      .map((t, i) => ({ t, i }))
      .sort((x, y) => x.t.priority - y.t.priority || Number(!!y.t.blockedBecause) - Number(!!x.t.blockedBecause) || x.i - y.i)
      .map(({ t }) => t)
  const states = [...new Set(open.map((t) => t.state))].sort((a, b) => rank(a) - rank(b))
  const columns: TicketColumn<T>[] = states.map((state) => ({ state, tickets: byPriority(open.filter((t) => t.state === state)) }))
  const merged = tickets.filter((t) => t.state === 'merged')
  if (merged.length > 0) columns.push({ state: CLOSED_COLUMN, tickets: byPriority(merged) })
  return columns
}

/**
 * BEH-UI-11: the project home's timeline has one column per pipeline stage, every listed state in
 * {@link TICKET_STATES} order even when it has no open ticket, then any unlisted open state after them. Each
 * column's tickets are the board's own column for that state (from {@link ticketColumns}), so the dots and the
 * board's cards can never disagree. Merged tickets are not in any stage.
 */
export function stageColumns(tickets: Ticket[]): TicketColumn[] {
  const byState = new Map(ticketColumns(tickets).map((c) => [c.state, c.tickets]))
  const unlisted = [...byState.keys()].filter((s) => s !== CLOSED_COLUMN && !TICKET_STATES.includes(s))
  return [...TICKET_STATES, ...unlisted].map((state) => ({ state, tickets: byState.get(state) ?? [] }))
}

/**
 * BEH-TICKET-7: the features a ticket touches, from the specs it names. A spec sits in the features its `in` lines
 * name, so the features are those, once each, in the order the specs name them. A spec Kit cannot find is skipped.
 */
export function featuresOfTicket(ticket: Ticket, behaviours: Behaviour[]): string[] {
  const named = new Set(ticket.cards)
  return [...new Set(behaviours.filter((b) => named.has(b.id)).flatMap((b) => b.in))]
}
