import { describe, expect, it, vi } from 'vitest'
import { render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import Tickets from './Tickets'
import { ticketColumns } from '../tickets'
import type { Behaviour, Feature, Ticket } from '../api/types'

function ticket(over: Partial<Ticket> = {}): Ticket {
  return {
    slug: 'a-ticket',
    title: 'A ticket',
    state: 'ready',
    priority: 3,
    cards: [],
    pullRequest: null,
    blockedBecause: null,
    comments: [],
    ...over,
  }
}

function beh(id: string, inFeatures: string[]): Behaviour {
  return {
    id,
    title: `title of ${id}`,
    actor: 'engineer',
    steps: [],
    open: [],
    filled: [],
    source: { origin: 'defined', ref: null },
    review: { state: 'approved', note: null },
    asks: null,
    pending: false,
    layer: 'ux',
    at: 'x.beh:1',
    in: inFeatures,
  } as Behaviour
}

function feat(id: string): Feature {
  return { id, title: `title of ${id}`, in: [], at: 'x.beh:1' }
}

/** Answers the ticket list and the project's detail; anything else is refused, as the server would. */
function renderTickets(tickets: Ticket[], detail: { features: Feature[]; behaviours: Behaviour[] }) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (path: string) => {
      const body = path.endsWith('/tickets')
        ? { on: true, tickets }
        : path.endsWith('/api/projects/alpha')
          ? { app: 'alpha', project: 'alpha', ...detail }
          : null
      return body
        ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
        : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
    }),
  )
  render(
    <MemoryRouter>
      <Tickets apps={['alpha']} />
    </MemoryRouter>,
  )
}

describe('the ticket board (BEH-TICKET-1)', () => {
  it('shows a dependent ticket as waiting, with the ids it waits on beside it, and not as blocked (BEH-TICKET-14, BEH-TICKET-13)', async () => {
    renderTickets(
      [ticket({ slug: 'after', title: 'After the import', state: 'ready', dependsOn: ['import', 'export'], waitingOn: ['import'] })],
      { features: [], behaviours: [] },
    )
    const after = within((await screen.findByText('After the import')).closest('.board-card') as HTMLElement)
    expect(after.getByTestId('waiting-on')).toHaveTextContent('Waits on import')
    expect(after.getByText('⏳ waiting')).toBeInTheDocument()
    expect(after.queryByTestId('blocked-because')).not.toBeInTheDocument()
    expect(after.queryByText('🚧 blocked')).not.toBeInTheDocument()
  })

  it('shows each ticket with its status and its open question (BEH-TICKET-1)', async () => {
    renderTickets(
      [
        ticket({ slug: 'asks', title: 'Asks him', state: 'ready', blockedBecause: 'Which colour is the header?' }),
        ticket({ slug: 'builds', title: 'Builds', state: 'built' }),
      ],
      { features: [], behaviours: [] },
    )
    const asks = within((await screen.findByText('Asks him')).closest('.board-card') as HTMLElement)
    expect(asks.getByText('ready')).toBeInTheDocument()
    expect(asks.getByTestId('blocked-because')).toHaveTextContent('Which colour is the header?')
    const builds = within(screen.getByText('Builds').closest('.board-card') as HTMLElement)
    expect(builds.getByText('built')).toBeInTheDocument()
    expect(builds.queryByTestId('blocked-because')).not.toBeInTheDocument()
  })

  it('shows the behaviours a ticket changes as its own list, and a ticket that names none stays in its column, under no behaviour (BEH-TICKET-1)', async () => {
    renderTickets(
      [
        ticket({ slug: 'two', title: 'Changes two', state: 'ready', cards: ['A-1', 'A-2'] }),
        ticket({ slug: 'none', title: 'Changes none', state: 'ready', cards: [] }),
      ],
      { features: [feat('FEAT-ONE')], behaviours: [beh('A-1', ['FEAT-ONE']), beh('A-2', ['FEAT-ONE'])] },
    )
    const two = within((await screen.findByText('Changes two')).closest('.board-card') as HTMLElement)
    const list = two.getByRole('list', { name: 'Specs touched' })
    expect(within(list).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['A-1', 'A-2'])

    // Removing its list (it names no behaviour) leaves the ticket in its column, not under a behaviour.
    const none = screen.getByText('Changes none').closest('li') as HTMLElement
    expect(none.closest('[data-card]')).toBeNull()
    expect(none.closest('[data-state="ready"]')).not.toBeNull()
    expect(within(none).queryByRole('list', { name: 'Specs touched' })).not.toBeInTheDocument()
  })

  it('still shows a ticket that names no epic, on the ticket board (BEH-TICKET-7)', async () => {
    renderTickets([ticket({ slug: 'loose', title: 'Names no epic', cards: ['A-1'] })], {
      features: [feat('FEAT-ONE')],
      behaviours: [beh('A-1', ['FEAT-ONE'])],
    })
    expect(await screen.findByText('Names no epic')).toBeInTheDocument()
  })
})

describe('a ticket touches many features and specs (BEH-TICKET-7)', () => {
  it('lists every feature its specs sit in, and every spec it touches (BEH-TICKET-7)', async () => {
    renderTickets([ticket({ slug: 'wide', title: 'Wide change', cards: ['A-1', 'A-2', 'B-1'] })], {
      features: [feat('FEAT-ONE'), feat('FEAT-TWO')],
      behaviours: [beh('A-1', ['FEAT-ONE']), beh('A-2', ['FEAT-TWO']), beh('B-1', ['FEAT-TWO'])],
    })
    const card = within((await screen.findByText('Wide change')).closest('.board-card') as HTMLElement)
    const features = await card.findByLabelText('Features touched')
    expect(within(features).getByText('FEAT-ONE')).toBeInTheDocument()
    expect(within(features).getByText('FEAT-TWO')).toBeInTheDocument()
    for (const id of ['A-1', 'A-2', 'B-1']) expect(card.getByRole('link', { name: id })).toBeInTheDocument()
  })
})

/** Answers each project's ticket list and detail from `byApp`, and keeps every path asked, as the server would. */
function stubServer(byApp: Record<string, Ticket[]>) {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (path: string) => {
      asked.push(path)
      const tickets = /^\/api\/projects\/([^/]+)\/tickets$/.exec(path)
      const detail = /^\/api\/projects\/([^/]+)$/.exec(path)
      const body = tickets
        ? { on: true, tickets: byApp[decodeURIComponent(tickets[1])] ?? [] }
        : detail
          ? { app: decodeURIComponent(detail[1]), project: decodeURIComponent(detail[1]), features: [], behaviours: [] }
          : null
      return body
        ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
        : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
    }),
  )
  return asked
}

describe("a project's Tickets tab (BEH-NAV-7)", () => {
  it('lists only the tickets of that project, and asks the server for that project alone (BEH-NAV-7)', async () => {
    const asked = stubServer({
      alpha: [ticket({ slug: 'alpha-one', title: 'Alpha work' })],
      beta: [ticket({ slug: 'beta-one', title: 'Beta work' })],
    })
    render(
      <MemoryRouter>
        <Tickets apps={['alpha']} tab />
      </MemoryRouter>,
    )
    expect(await screen.findByText('Alpha work')).toBeInTheDocument()
    expect(screen.queryByText('Beta work')).not.toBeInTheDocument()
    expect(asked).toContain('/api/projects/alpha/tickets')
    expect(asked.some((p) => p.includes('beta'))).toBe(false)
  })

  it('orders its tickets in the same order ticketColumns gives them on the ticket board, so the two views agree (BEH-NAV-7)', async () => {
    const tickets = [
      ticket({ slug: 'ready-p3', title: 'Ready three', state: 'ready', priority: 3 }),
      ticket({ slug: 'ready-p1-open', title: 'Ready one open', state: 'ready', priority: 1 }),
      ticket({ slug: 'ready-p1-blocked', title: 'Ready one blocked', state: 'ready', priority: 1, blockedBecause: 'Which?' }),
      ticket({ slug: 'new-p2', title: 'New two', state: 'new', priority: 2 }),
      ticket({ slug: 'built-p1', title: 'Built one', state: 'built', priority: 1 }),
      ticket({ slug: 'merged-p1', title: 'Merged one', state: 'merged', priority: 1 }),
    ]
    stubServer({ alpha: tickets })
    const { container } = render(
      <MemoryRouter>
        <Tickets apps={['alpha']} tab />
      </MemoryRouter>,
    )
    await screen.findByText('Ready three')
    const shown = [...container.querySelectorAll('[data-ticket]')].map((el) => el.getAttribute('data-ticket'))
    const expected = ticketColumns(tickets).flatMap((c) => c.tickets.map((t) => t.slug))
    expect(shown).toEqual(expected)
    // The ticket board sorts the same tickets the same way: the tab is not a second order.
    expect(expected).toEqual(['new-p2', 'ready-p1-blocked', 'ready-p1-open', 'ready-p3', 'built-p1', 'merged-p1'])
  })

  it('its headings are h4 and add no h2 or h3, so the Board tests that count those still hold (BEH-NAV-7)', async () => {
    stubServer({ alpha: [ticket({ slug: 'alpha-one', title: 'Alpha work', state: 'ready' })] })
    const { container } = render(
      <MemoryRouter>
        <Tickets apps={['alpha']} tab />
      </MemoryRouter>,
    )
    await screen.findByText('Alpha work')
    expect(container.querySelectorAll('h2, h3')).toHaveLength(0)
    expect(container.querySelectorAll('h4').length).toBeGreaterThan(0)
  })

  it('the all-projects Tickets page still lists tickets from every project (BEH-NAV-7)', async () => {
    stubServer({
      alpha: [ticket({ slug: 'alpha-one', title: 'Alpha work' })],
      beta: [ticket({ slug: 'beta-one', title: 'Beta work' })],
    })
    render(
      <MemoryRouter>
        <Tickets apps={['alpha', 'beta']} />
      </MemoryRouter>,
    )
    expect(await screen.findByText('Alpha work')).toBeInTheDocument()
    expect(screen.getByText('Beta work')).toBeInTheDocument()
  })
})
