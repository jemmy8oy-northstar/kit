import { beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import Board from './Board'
import App from '../App'
import { byCompletion, byPriority, columnOf, hueOf, HUES, isQuestion, ownerOf } from '../board'
import type { Behaviour, CompletionList } from '../api/types'

// Hand-built, not the generated fixtures: the board's rules are about the shape
// of a behaviour, and a fixture regenerated from the real corpus would move them.
function beh(id: string, over: Partial<Behaviour> = {}): Behaviour {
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
    layer: 'ui',
    at: 'x.beh:1',
    in: [],
    ...over,
  }
}

const inferred = { origin: 'inferred', ref: null }

const details: Record<string, Behaviour[]> = {
  alpha: [
    beh('A-DONE'),
    beh('A-BACKLOG', { pending: true }),
    beh('A-PROPOSED', { source: inferred, review: { state: 'unreviewed', note: null } }),
    beh('A-DENIED', { source: inferred, review: { state: 'denied', note: 'no' } }),
    beh('A-NEXT', { pending: true }),
    beh('A-SECOND', { pending: true }),
    beh('A-THIRD', { pending: true }),
  ],
  beta: [beh('B-DONE')],
  trial: [beh('T-DONE')],
}

// alpha's schedule: a built entry first (it stays Done), then next, then two in an order
// that is NOT corpus order. Only next reaches the board now (BEH-BOARD-18): the rest is the Queue.
const schedules: Record<string, { id: string; next: boolean }[]> = {
  alpha: [
    { id: 'A-DONE', next: false },
    { id: 'A-NEXT', next: true },
    { id: 'A-THIRD', next: false },
    { id: 'A-SECOND', next: false },
  ],
}

const summaries = [
  { app: 'alpha' },
  { app: 'beta' },
  { app: 'trial', notReal: true },
  { app: 'broken', error: 'broken.beh:3 — expected a verb' },
]

/** Each app's history (BEH-BOARD-4); one not named answers git with nothing dated. */
let histories: Record<string, CompletionList> = {}

/** Each app's unanswered bells (BEH-BELL-3): the item ids rung. One not named has none. */
let bells: Record<string, string[]> = {}

/** Each app's tickets (BEH-ORCH-16), as GET /api/projects/:app/tickets answers. */
let tickets: Record<string, object> = {}

/** The read API: the project list, a project's detail, its schedule (BEH-SCHED-1) or its history. */
function answer(path: string, projects: object[] = summaries) {
  const rest = decodeURIComponent(path.split('/api/projects/')[1] ?? '')
  if (rest.endsWith('/history')) {
    const app = rest.slice(0, -'/history'.length)
    return histories[app] ?? { app, file: `${app}.beh`, history: 'git', reason: null, completed: [], added: [] }
  }
  if (rest.endsWith('/notes')) {
    const app = rest.slice(0, -'/notes'.length)
    const notes = (bells[app] ?? []).map((id) => ({ at: '2026-10-21 06:50Z', kind: 'bell', behaviour: id, resolves: null, text: '', thread: [], questions: [] }))
    return { app, file: `${app}.notes.md`, notes }
  }
  if (rest.endsWith('/tickets')) {
    // BEH-ORCH-16: a project with none named answers as a Kit with the pipeline off.
    return tickets[rest.slice(0, -'/tickets'.length)] ?? { on: false, tickets: [] }
  }
  if (rest.endsWith('/schedule')) {
    const app = rest.slice(0, -'/schedule'.length)
    // The board reads only id, order and next; title and state are the panel's.
    const scheduled = (schedules[app] ?? []).map((s) => ({ ...s, title: null, state: 'pending' }))
    return { app, file: `${app}.schedule`, scheduled, backlog: [] }
  }
  return rest ? { app: rest, behaviours: details[rest] } : { projects }
}

function mockApi(h: Record<string, CompletionList> = {}, b: Record<string, string[]> = {}) {
  histories = h
  bells = b
  vi.stubGlobal(
    'fetch',
    vi.fn(async (path: string) => ({ ok: true, status: 200, statusText: 'OK', json: async () => answer(path) })),
  )
}

function done(app: string, completed: [string, string | null][]): CompletionList {
  return { app, file: `${app}.beh`, history: 'git', reason: null, completed: completed.map(([id, at]) => ({ id, at })), added: [] }
}

/** The ids on Done's cards, top to bottom. */
function doneOrder() {
  return column('Done')
    .getAllByRole('listitem')
    .map((li) => li.querySelector('.id')!.textContent)
}

function Search() {
  return <p data-testid="search">{useLocation().search}</p>
}

function renderBoard(url = '/board') {
  return render(
    <MemoryRouter initialEntries={[url]}>
      <Board />
      <Search />
    </MemoryRouter>,
  )
}

// The columns render once every project has loaded; before that there is only the loading line.
async function loaded() {
  await screen.findByRole('region', { name: 'Done' })
}

function column(name: string) {
  return within(screen.getByRole('region', { name }))
}

describe('Board', () => {
  // A test that stubs fetch itself still answers histories through `answer`; none may inherit another's.
  beforeEach(() => {
    histories = {}
    bells = {}
  })

  it('puts each behaviour in the column for where it stands', async () => {
    mockApi()
    renderBoard()
    await loaded()

    expect(await column('Proposed').findByText('A-PROPOSED')).toBeInTheDocument()
    expect(column('Queue').getByText('A-BACKLOG')).toBeInTheDocument()
    expect(column('Done').getByText('A-DONE')).toBeInTheDocument()
    expect(column('Done').getByText('B-DONE')).toBeInTheDocument()
    // Each is in exactly one column.
    expect(column('Done').queryByText('A-BACKLOG')).not.toBeInTheDocument()
    expect(column('Queue').queryByText('A-DONE')).not.toBeInTheDocument()
  })

  it('puts a denied inference on no work column', async () => {
    mockApi()
    renderBoard()
    await loaded()

    await column('Done').findByText('A-DONE')
    for (const name of ['Review requested', 'Proposed', 'Backlog', 'Queue', 'Blocked', 'In progress', 'Done']) {
      expect(column(name).queryByText('A-DENIED')).not.toBeInTheDocument()
    }
  })

  it('keeps a denied card under Denied with his reason, and counts it nowhere else (BEH-BOARD-21)', async () => {
    mockApi()
    renderBoard()
    await loaded()

    const denied = column('Denied')
    expect(await denied.findByText('A-DENIED')).toBeInTheDocument()
    expect(denied.getByTestId('denied-reason')).toHaveTextContent('no')
    expect(denied.getByRole('link', { name: 'title of A-DENIED' })).toHaveAttribute('href', '/projects/alpha/behaviours/A-DENIED')
    expect(within(screen.getByRole('region', { name: 'Denied' })).getByRole('heading', { level: 2 })).toHaveTextContent('Denied 1')
    // Not work: the other columns' counts are what they were without it.
    expect(within(screen.getByRole('region', { name: 'Done' })).getByRole('heading', { level: 2 })).toHaveTextContent('Done 2')
    expect(within(screen.getByRole('region', { name: 'Proposed' })).getByRole('heading', { level: 2 })).toHaveTextContent('Proposed 1')
  })

  it('has no Denied card to show when nothing is denied, and the filter narrows it (BEH-BOARD-21)', async () => {
    mockApi()
    renderBoard('/board?project=beta')
    await loaded()

    await column('Done').findByText('B-DONE')
    expect(column('Denied').queryByText('A-DENIED')).not.toBeInTheDocument()
  })

  it("leads a project's own board with its open tickets, blocked first, each with its thread (BEH-ORCH-16)", async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'sorting', title: 'Sort the list', state: 'ready', priority: 1, cards: ['A-1'], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'gone', title: 'Already merged', state: 'merged', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          {
            slug: 'move-spec',
            title: 'Move the spec',
            state: 'new',
            priority: 3,
            cards: ['A-2'],
            pullRequest: null,
            blockedBecause: 'which title should the card keep?',
            comments: [{ author: 'kit', body: 'Blocked: which title should the card keep?', at: '2026-11-16T07:50:00Z' }],
          },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getByRole('heading', { level: 2 })).toHaveTextContent('Tickets 2')
    // BEH-UI-6: the merged ticket is in the closed column, which does not add to the open count.
    expect(within(section.getByRole('region', { name: 'closed' })).getByRole('heading', { level: 4 })).toHaveTextContent('closed 1')
    expect(section.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      'Move the spec move-spec',
      'Sort the list sorting',
      'Already merged gone',
    ])
    expect(section.getByTestId('blocked-because')).toHaveTextContent('which title should the card keep?')
    expect(section.getByText('Blocked: which title should the card keep?')).toBeVisible()
    expect(section.getByRole('link', { name: 'A-2' })).toHaveAttribute('href', '/projects/alpha/behaviours/A-2')
    tickets = {}
  })

  it('draws each ticket inside the tickets region and no ticket inside a behaviour card (BEH-TICKET-1)', async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'sorting', title: 'Sort the list', state: 'ready', priority: 1, cards: ['A-1'], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'move-spec', title: 'Move the spec', state: 'new', priority: 3, cards: ['A-2'], pullRequest: null, blockedBecause: 'which title?', comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const region = await screen.findByRole('region', { name: /Tickets/ })
    const nodes = [...region.querySelectorAll<HTMLElement>('[data-ticket]')]
    expect(nodes.map((n) => n.dataset.ticket).sort()).toEqual(['move-spec', 'sorting'])
    for (const node of nodes) {
      // The ticket sits in the tickets region under its state column, and no behaviour is any ancestor of it.
      expect(node.closest('section[aria-labelledby="board-tickets"]')).toBe(region)
      expect(node.closest('[data-card]')).toBeNull()
    }
    // The behaviour cards are still on the board, and none of them holds a ticket.
    const cards = [...document.querySelectorAll<HTMLElement>('[data-card]')]
    expect(cards.length).toBeGreaterThan(0)
    for (const card of cards) expect(card.querySelector('[data-ticket]')).toBeNull()
    tickets = {}
  })

  it('lists each open ticket once, in its state column, and flags each blocked one (BEH-TICKET-6)', async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'a', title: 'Alpha', state: 'ready', priority: 2, cards: [], pullRequest: null, blockedBecause: 'why?', comments: [] },
          { slug: 'b', title: 'Bravo', state: 'ready', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'c', title: 'Charlie', state: 'built', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'd', title: 'Delta', state: 'merged', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getByRole('heading', { level: 2 })).toHaveTextContent('Tickets 3')
    const ready = within(section.getByRole('region', { name: 'ready' }))
    // Blocked first within its priority, and each ticket appears once.
    expect(ready.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Alpha a', 'Bravo b'])
    expect(within(section.getByRole('region', { name: 'built' })).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      'Charlie c',
    ])
    expect(section.getAllByRole('heading', { level: 3 }).filter((h) => h.textContent === 'Delta d')).toHaveLength(1)
    // The blocked ticket carries the blocked flag; the unblocked one does not.
    const alpha = ready.getByRole('heading', { name: 'Alpha a' }).closest('.board-card') as HTMLElement
    const bravo = ready.getByRole('heading', { name: 'Bravo b' }).closest('.board-card') as HTMLElement
    expect(within(alpha).getByText('🚧 blocked')).toBeInTheDocument()
    expect(within(bravo).queryByText('🚧 blocked')).not.toBeInTheDocument()
    tickets = {}
  })

  it('shows the open tickets in one column per state, each column by priority with blocked first within a priority (BEH-UI-6)', async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'p5', title: 'Five', state: 'ready', priority: 5, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'p1', title: 'One', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'blk1', title: 'Blocked one', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: 'which?', comments: [] },
          { slug: 'n2', title: 'Newer', state: 'new', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    const ready = within(section.getByRole('region', { name: 'ready' }))
    expect(ready.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Blocked one blk1', 'One p1', 'Five p5'])
    const fresh = within(section.getByRole('region', { name: 'new' }))
    expect(fresh.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Newer n2'])
    tickets = {}
  })

  it('shows each open state as a labelled column, then a closed column last for merged tickets, and no column for a state with none open (BEH-UI-6)', async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'r1', title: 'Ready one', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'n1', title: 'New one', state: 'new', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'm1', title: 'Merged one', state: 'merged', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const root = await screen.findByRole('region', { name: /Tickets/ })
    const section = within(root)
    const columns = Array.from(root.querySelectorAll('section.ticket-column'))
    expect(columns.map((c) => c.getAttribute('data-state'))).toEqual(['new', 'ready', 'closed'])
    expect(section.getByRole('region', { name: 'new' })).toHaveAttribute('data-state', 'new')
    expect(section.getByRole('region', { name: 'ready' })).toHaveAttribute('data-state', 'ready')
    // BEH-UI-6: the merged ticket is in the closed region, which is last and holds it.
    const closed = section.getByRole('region', { name: 'closed' })
    expect(closed).toHaveAttribute('data-state', 'closed')
    expect(within(closed).getByRole('heading', { level: 3 })).toHaveTextContent('Merged one m1')
    expect(section.queryByRole('region', { name: 'planned' })).not.toBeInTheDocument()
    expect(section.queryByRole('region', { name: 'built' })).not.toBeInTheDocument()
    // The Tickets total still counts only the open tickets: the merged one is not among them.
    expect(section.getByRole('heading', { level: 2 })).toHaveTextContent('Tickets 2')
    tickets = {}
  })

  it("gives each column a visible heading with its open-ticket count, which adds up to the Tickets total (BEH-UI-6)", async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'r1', title: 'Ready one', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'r2', title: 'Ready two', state: 'ready', priority: 2, cards: [], pullRequest: null, blockedBecause: 'which?', comments: [] },
          { slug: 'n1', title: 'New one', state: 'new', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getByRole('heading', { level: 2 })).toHaveTextContent('Tickets 3')
    expect(within(section.getByRole('region', { name: 'ready' })).getByRole('heading', { level: 4 })).toHaveTextContent('ready 2')
    expect(within(section.getByRole('region', { name: 'new' })).getByRole('heading', { level: 4 })).toHaveTextContent('new 1')
    const counts = ['ready', 'new'].map((s) => Number(section.getByRole('region', { name: s }).querySelector('.board-count')?.textContent))
    expect(counts.reduce((a, b) => a + b, 0)).toBe(3)
    tickets = {}
  })

  it('lays the state columns out as siblings in one .board container, so they sit side by side (BEH-UI-6)', async () => {
    mockApi()
    tickets = {
      alpha: {
        on: true,
        tickets: [
          { slug: 'r1', title: 'Ready one', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
          { slug: 'n1', title: 'New one', state: 'new', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] },
        ],
      },
    }
    renderBoard('/board?project=alpha')

    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    const ready = section.getByRole('region', { name: 'ready' })
    const fresh = section.getByRole('region', { name: 'new' })
    expect(ready.parentElement).toBe(fresh.parentElement)
    expect(ready.parentElement).toHaveClass('board')
    tickets = {}
  })

  it('takes his reply under a blocked ticket, posts it to that ticket, and says the first agent will read it (BEH-ORCH-16 slice 3)', async () => {
    const blocked = { slug: 'move-spec', title: 'Move the spec', state: 'new', priority: 3, cards: [], pullRequest: null, blockedBecause: 'which title?', comments: [] }
    const ready = { slug: 'sorting', title: 'Sort the list', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] }
    tickets = { alpha: { on: true, tickets: [blocked, ready] } }
    const posted: { path: string; body: unknown }[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string, init?: RequestInit) => {
        if (init?.method === 'POST') {
          posted.push({ path, body: JSON.parse(String(init.body)) })
          return { ok: true, status: 200, statusText: 'OK', json: async () => ({ woke: true }) }
        }
        return { ok: true, status: 200, statusText: 'OK', json: async () => answer(path) }
      }),
    )
    renderBoard('/board?project=alpha')
    const section = within(await screen.findByRole('region', { name: /Tickets/ }))

    // Only the blocked ticket asks for a reply.
    expect(section.getAllByRole('textbox')).toHaveLength(1)
    fireEvent.change(section.getByRole('textbox', { name: 'Reply on move-spec' }), { target: { value: '  keep the target  ' } })
    fireEvent.click(section.getByRole('button', { name: 'Reply' }))

    expect(await section.findByRole('status')).toHaveTextContent('The first agent reads it next')
    expect(posted).toEqual([{ path: expect.stringMatching(/\/api\/projects\/alpha\/tickets\/move-spec\/comments$/), body: { body: 'keep the target' } }])
    tickets = {}
  })

  it("leads the all-projects board with every project's tickets, each naming its project (BEH-ORCH-16)", async () => {
    mockApi()
    tickets = {
      alpha: { on: true, tickets: [{ slug: 'a1', title: 'Alpha one', state: 'ready', priority: 2, cards: ['A-1'], pullRequest: null, blockedBecause: null, comments: [] }] },
      beta: {
        on: true,
        tickets: [{ slug: 'b1', title: 'Beta one', state: 'new', priority: 1, cards: ['B-1'], pullRequest: null, blockedBecause: 'why?', comments: [] }],
      },
    }
    renderBoard('/board')
    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getByRole('heading', { level: 2 })).toHaveTextContent('Tickets 2')
    const alpha = section.getByRole('heading', { name: 'Alpha one a1' }).closest('.board-card') as HTMLElement
    const beta = section.getByRole('heading', { name: 'Beta one b1' }).closest('.board-card') as HTMLElement
    expect(within(alpha).getByText('alpha')).toBeInTheDocument()
    expect(within(beta).getByText('beta')).toBeInTheDocument()
    // Each card links into its own project, and the blocked one takes a reply sent to its own project.
    expect(within(beta).getByRole('link', { name: 'B-1' })).toHaveAttribute('href', '/projects/beta/behaviours/B-1')
    expect(within(beta).getByRole('textbox', { name: 'Reply on b1' })).toBeInTheDocument()
    tickets = {}
  })

  it("shows only the filtered project's tickets on its own board, and no project name on them (BEH-ORCH-16)", async () => {
    mockApi()
    tickets = {
      alpha: { on: true, tickets: [{ slug: 'a1', title: 'Alpha one', state: 'ready', priority: 2, cards: [], pullRequest: null, blockedBecause: null, comments: [] }] },
      beta: { on: true, tickets: [{ slug: 'b1', title: 'Beta one', state: 'new', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] }] },
    }
    renderBoard('/board?project=alpha')
    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Alpha one a1'])
    expect(section.queryByText('alpha')).not.toBeInTheDocument()
    tickets = {}
  })

  it('shows no Tickets section when the pipeline is off', async () => {
    mockApi()
    renderBoard('/board?project=beta')
    await loaded()
    expect(screen.queryByRole('region', { name: /Tickets/ })).not.toBeInTheDocument()
  })

  it('says a project with the pipeline on and no open ticket has none', async () => {
    mockApi()
    tickets = { alpha: { on: true, tickets: [] } }
    renderBoard('/board?project=alpha')
    const section = within(await screen.findByRole('region', { name: /Tickets/ }))
    expect(section.getByText('No open tickets.')).toBeInTheDocument()
    tickets = {}
  })

  it('shows no Tickets section, and no error, to someone the tickets are refused to', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) =>
        path.endsWith('/tickets')
          ? { ok: false, status: 403, statusText: 'Forbidden', json: async () => ({ error: 'not-yours', reason: 'no' }) }
          : { ok: true, status: 200, statusText: 'OK', json: async () => answer(path) },
      ),
    )
    renderBoard('/board?project=alpha')
    await loaded()
    await column('Done').findByText('A-DONE')
    expect(screen.queryByRole('region', { name: /Tickets/ })).not.toBeInTheDocument()
    expect(screen.queryByText(/403/)).not.toBeInTheDocument()
  })

  it('links a card to its behaviour page and names its project', async () => {
    mockApi()
    renderBoard()
    await loaded()

    const link = await column('Queue').findByRole('link', { name: 'title of A-BACKLOG' })
    expect(link).toHaveAttribute('href', '/projects/alpha/behaviours/A-BACKLOG')
    expect(column('Queue').getByText('A-BACKLOG')).toHaveClass('muted')
    expect(within(link.closest('li')!).getByText('alpha')).toBeInTheDocument()
  })

  it('colours and filters by project, so files naming one # kit:project share a button and a colour', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => ({
        ok: true,
        status: 200,
        statusText: 'OK',
        json: async () => answer(path, [{ app: 'alpha', project: 'one' }, { app: 'beta', project: 'one' }]),
      })),
    )
    renderBoard()
    await loaded()

    expect(await screen.findByRole('button', { name: 'Filter to one' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Filter to alpha' })).not.toBeInTheDocument()
    const a = column('Done').getByText('one · alpha').closest('.board-card')!
    const b = column('Done').getByText('one · beta').closest('.board-card')!
    expect(a.className).toContain(`hue-${hueOf('one')}`)
    expect(b.className).toContain(`hue-${hueOf('one')}`)
  })

  it('names a corpus that will not parse, not drops it', async () => {
    mockApi()
    renderBoard()
    await loaded()

    expect(await screen.findByRole('alert')).toHaveTextContent('expected a verb')
    expect(screen.getByRole('heading', { name: 'broken' })).toBeInTheDocument()
  })

  it('hides trial corpora until asked, and records the ask in the url', async () => {
    mockApi()
    renderBoard()
    await loaded()
    await column('Done').findByText('A-DONE')
    expect(screen.queryByText('T-DONE')).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Show trials' }))

    expect(await column('Done').findByText('T-DONE')).toBeInTheDocument()
    expect(screen.getByTestId('search')).toHaveTextContent('?trials=1')
  })

  it('filters to the selected projects, in the url', async () => {
    mockApi()
    renderBoard()
    await loaded()
    await column('Done').findByText('B-DONE')

    fireEvent.click(screen.getByRole('button', { name: 'Filter to alpha' }))

    expect(column('Done').queryByText('B-DONE')).not.toBeInTheDocument()
    expect(column('Done').getByText('A-DONE')).toBeInTheDocument()
    expect(screen.getByTestId('search')).toHaveTextContent('?project=alpha')
  })

  it('shows each card its layer and filters by layer, in the url beside the project filter (BEH-KIND-1)', async () => {
    const saved = details.beta
    details.beta = [beh('B-DONE', { layer: 'technical' }), beh('B-UX', { layer: 'ux' })]
    try {
      mockApi()
      renderBoard('/board?project=alpha,beta')
      await loaded()
      const card = (await column('Done').findByText('B-DONE')).closest('li')!
      expect(within(card).getByText('technical')).toBeInTheDocument()

      fireEvent.click(screen.getByRole('button', { name: 'Filter to the technical layer' }))
      expect(column('Done').getByText('B-DONE')).toBeInTheDocument()
      expect(column('Done').queryByText('B-UX')).not.toBeInTheDocument()
      expect(column('Done').queryByText('A-DONE')).not.toBeInTheDocument() // alpha's are all ui
      expect(screen.getByTestId('search')).toHaveTextContent('?project=alpha%2Cbeta&layer=technical')

      // Two layers is either, not both.
      fireEvent.click(screen.getByRole('button', { name: 'Filter to the ux layer' }))
      expect(column('Done').getByText('B-UX')).toBeInTheDocument()
      expect(column('Done').getByText('B-DONE')).toBeInTheDocument()
    } finally {
      details.beta = saved
    }
  })

  it('CONTROL: a layer in the url that the corpus has no word for filters nothing out', async () => {
    mockApi()
    renderBoard('/board?layer=logic')
    await loaded()
    expect(await column('Done').findByText('B-DONE')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Filter to the ui layer' })).toHaveAttribute('aria-pressed', 'false')
  })

  it('puts the top of a schedule in progress and the rest of it in the Queue, with no Scheduled column (BEH-BOARD-3, BEH-BOARD-18)', async () => {
    mockApi()
    renderBoard()
    await loaded()

    const inProgress = screen.getByRole('region', { name: 'In progress' })
    expect(await within(inProgress).findByText('A-NEXT')).toBeInTheDocument()
    expect(within(inProgress).getAllByRole('listitem')).toHaveLength(1)
    expect(screen.queryByRole('region', { name: 'Scheduled' })).not.toBeInTheDocument()
    // The rest of the schedule waits in the Queue beside what no schedule names.
    for (const id of ['A-SECOND', 'A-THIRD', 'A-BACKLOG']) expect(column('Queue').getByText(id)).toBeInTheDocument()
    // Built since it was scheduled: Done, not the Queue.
    expect(column('Done').getByText('A-DONE')).toBeInTheDocument()
    expect(column('Queue').queryByText('A-NEXT')).not.toBeInTheDocument()
    expect(column('Queue').queryByText('A-DONE')).not.toBeInTheDocument()
  })

  it('lays the columns out Backlog, Queue, Blocked, In progress, then Done (BEH-BOARD-18)', async () => {
    mockApi()
    renderBoard()
    await loaded()
    const titles = screen.getAllByRole('region').map((r) => r.getAttribute('aria-labelledby'))
    expect(titles).toEqual(['board-review', 'board-proposed', 'board-backlog', 'board-queue', 'board-blocked', 'board-in-progress', 'board-done', 'board-denied'])
  })

  it('puts a card that waits on him in Blocked, not In progress, even with a needs-context line and nothing else (BEH-BOARD-18)', async () => {
    details.alpha.push(beh('A-WAITS-ON-HIM', { pending: true, needsContext: 'which database' }))
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Blocked').findByText('A-WAITS-ON-HIM')

      // Blocked sits before In progress, and what waits on him is not started, so In progress holds only the schedule's next.
      expect(column('Blocked').getByText('A-WAITS-ON-HIM')).toBeInTheDocument()
      expect(column('In progress').queryByText('A-WAITS-ON-HIM')).not.toBeInTheDocument()
      expect(column('In progress').getAllByRole('listitem').map((li) => li.querySelector('.id')!.textContent)).toEqual(['A-NEXT'])
      const regions = screen.getAllByRole('region').map((r) => r.getAttribute('aria-labelledby'))
      expect(regions.indexOf('board-blocked')).toBeLessThan(regions.indexOf('board-in-progress'))
    } finally {
      details.alpha.splice(-1)
    }
  })

  it('an approved card that was paused lands in the Queue, not In progress or Backlog (BEH-BOARD-18, BEH-BOARD-25)', async () => {
    // Approving a paused card removes its paused line (BEH-BOARD-25): it is now plain pending work.
    details.alpha.push(beh('A-RESUMED', { pending: true, priority: 2 }))
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Queue').findByText('A-RESUMED')

      expect(column('Queue').getByText('A-RESUMED')).toBeInTheDocument()
      expect(column('In progress').queryByText('A-RESUMED')).not.toBeInTheDocument()
      expect(column('Backlog').queryByText('A-RESUMED')).not.toBeInTheDocument()
      expect(column('Queue').getByText('A-RESUMED').closest('li')!.textContent).not.toMatch(/paused/)
    } finally {
      details.alpha.splice(-1)
    }
  })

  it('a schedule that cannot be read says so, and its pending behaviours stay on the board in the queue', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) =>
        path.endsWith('/alpha/schedule')
          ? { ok: false, status: 500, statusText: 'x', json: async () => ({ reason: 'alpha.schedule is unreadable' }) }
          : { ok: true, status: 200, statusText: 'OK', json: async () => answer(path) },
      ),
    )
    renderBoard()
    await loaded()

    expect(await screen.findByText(/schedule could not be read/)).toBeInTheDocument()
    expect(screen.getAllByRole('alert').some((a) => a.textContent?.includes('alpha.schedule is unreadable'))).toBe(true)
    expect(column('Queue').getByText('A-NEXT')).toBeInTheDocument()
    expect(column('In progress').queryByText('A-NEXT')).not.toBeInTheDocument()
  })

  it('orders Done most recently completed first, across projects (BEH-BOARD-4)', async () => {
    details.alpha.push(beh('A-OLD'), beh('A-AHEAD'))
    try {
      mockApi({
        alpha: done('alpha', [['A-DONE', '2026-10-02T09:00:00Z'], ['A-OLD', '2026-09-01T09:00:00Z'], ['A-AHEAD', null]]),
        beta: done('beta', [['B-DONE', '2026-10-05T09:00:00Z']]),
      })
      renderBoard()
      await loaded()
      await column('Done').findByText('A-AHEAD')

      // Built ahead of the history is newest of all; the rest by date, whichever project.
      expect(doneOrder()).toEqual(['A-AHEAD', 'B-DONE', 'A-DONE', 'A-OLD'])
      expect(column('Done').queryByText(/Not ordered by date/)).not.toBeInTheDocument()
    } finally {
      details.alpha.splice(-2)
    }
  })

  it('keeps the Ideas file off the board, even when trials are shown (BEH-IDEA-1)', async () => {
    details.ideas = [beh('IDEA-1', { pending: true })]
    try {
      vi.stubGlobal(
        'fetch',
        vi.fn(async (path: string) => ({
          ok: true,
          status: 200,
          statusText: 'OK',
          json: async () => answer(path, [...summaries, { app: 'ideas', idea: true }]),
        })),
      )
      renderBoard('/board?trials=1')
      await loaded()
      await column('Queue').findByText('A-BACKLOG')

      expect(screen.queryByText('IDEA-1')).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'ideas' })).not.toBeInTheDocument()
    } finally {
      delete details.ideas
    }
  })

  // ── BEH-BOARD-24 (his note 2026-10-26 22:51Z): the floating note button replaced the board's box ──
  it('has no note box of its own: a note is added from the floating button (BEH-BOARD-24)', async () => {
    renderBoard()
    await loaded()
    expect(screen.queryByLabelText('Describe what should happen')).not.toBeInTheDocument()
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Ask for behaviour' })).not.toBeInTheDocument()
  })

  it('caps each column at ten, keeps the top of the order, and shows more on request (BEH-BOARD-7)', async () => {
    // 22 more queue cards beside alpha's three: 25, ranked so the top ten are the P1s.
    const extra = Array.from({ length: 22 }, (_, i) =>
      beh(`B-${String(i).padStart(2, '0')}`, { pending: true, priority: i < 10 ? 1 : 4 }),
    )
    details.beta.push(...extra)
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Queue').findByText('B-00')

      const ids = () =>
        column('Queue')
          .getAllByRole('listitem')
          .map((li) => li.querySelector('.id')!.textContent)
      // The header still counts every card; only ten are drawn, and they are the top ten.
      expect(column('Queue').getByText('25')).toBeInTheDocument()
      expect(ids()).toEqual(extra.slice(0, 10).map((b) => b.id))

      fireEvent.click(column('Queue').getByRole('button', { name: 'Show 10 more (15 hidden)' }))
      expect(ids()).toHaveLength(20)
      fireEvent.click(column('Queue').getByRole('button', { name: 'Show 5 more (5 hidden)' }))
      expect(ids()).toHaveLength(25)
      expect(column('Queue').queryByRole('button', { name: /Show .* more/ })).not.toBeInTheDocument()
      // A column under the cap has no button at all.
      expect(column('Done').queryByRole('button', { name: /Show .* more/ })).not.toBeInTheDocument()
    } finally {
      details.beta.splice(-22)
    }
  })

  it('comes back from a card to that card in its column, not to the first column (BEH-BOARD-15)', async () => {
    const scrolled: Element[] = []
    Element.prototype.scrollIntoView = vi.fn(function (this: Element) {
      scrolled.push(this)
    })
    function Opened() {
      const navigate = useNavigate()
      return <button onClick={() => navigate(-1)}>Back</button>
    }
    try {
      mockApi()
      render(
        <MemoryRouter initialEntries={['/board?project=alpha']}>
          <Routes>
            <Route path="/board" element={<><Board /><Search /></>} />
            <Route path="/projects/:app/behaviours/:id" element={<Opened />} />
          </Routes>
        </MemoryRouter>,
      )
      await loaded()
      fireEvent.click(column('Proposed').getByRole('link', { name: 'title of A-PROPOSED' }))
      fireEvent.click(await screen.findByRole('button', { name: 'Back' }))
      await loaded()

      // The filter he had survives beside it, and the board lands on the card he opened.
      expect(new URLSearchParams(screen.getByTestId('search').textContent!)).toEqual(
        new URLSearchParams('project=alpha&col=proposed&card=alpha/A-PROPOSED'),
      )
      const link = column('Proposed').getByRole('link', { name: 'title of A-PROPOSED' })
      await vi.waitFor(() => expect(document.activeElement).toBe(link))
      expect(scrolled).toEqual([link.closest('li')])
    } finally {
      delete (Element.prototype as { scrollIntoView?: unknown }).scrollIntoView
    }
  })

  it('centres the card it comes back to on screen, and brings the column to its start when the card has moved (BEH-BOARD-15)', async () => {
    const calls: { el: Element; opts: ScrollIntoViewOptions }[] = []
    Element.prototype.scrollIntoView = vi.fn(function (this: Element, opts?: ScrollIntoViewOptions) {
      calls.push({ el: this, opts: opts ?? {} })
    })
    try {
      mockApi()
      const first = renderBoard('/board?project=alpha&col=proposed&card=alpha/A-PROPOSED')
      await loaded()
      await vi.waitFor(() => expect(calls).toHaveLength(1))
      // Still in its column: the card is centred vertically, and the column starts at the left edge.
      expect(calls[0].el).toBe(column('Proposed').getByRole('link', { name: 'title of A-PROPOSED' }).closest('li'))
      expect(calls[0].opts).toMatchObject({ block: 'center', inline: 'start' })
      first.unmount()

      // Moved out of Proposed (A-BACKLOG is not there): the column is what comes into view, not the card.
      calls.length = 0
      renderBoard('/board?project=alpha&col=proposed&card=alpha/A-BACKLOG')
      await loaded()
      await vi.waitFor(() => expect(calls).toHaveLength(1))
      expect(calls[0].el).toBe(document.querySelector('section[data-col="proposed"]'))
      expect(calls[0].opts).toMatchObject({ inline: 'start' })
      expect(calls[0].opts.block).not.toBe('center')
    } finally {
      delete (Element.prototype as { scrollIntoView?: unknown }).scrollIntoView
    }
  })

  it('lands on the column when the card has left it, and shows enough of the column to reach it (BEH-BOARD-15)', async () => {
    // Approved out of Proposed: he is triaging Proposed, so he goes back to Proposed, not after the card.
    mockApi()
    const first = renderBoard('/board?col=proposed&card=alpha/A-BACKLOG')
    await loaded()
    await vi.waitFor(() => expect(document.activeElement).toBe(column('Proposed').getByRole('heading', { level: 2 })))
    first.unmount()

    // A card past the cap is drawn, so coming back to it never needs "Show more" first.
    const extra = Array.from({ length: 24 }, (_, i) => beh(`B-${String(i).padStart(2, '0')}`, { pending: true, priority: 1 }))
    details.beta.push(...extra)
    try {
      renderBoard('/board?col=queue&card=beta/B-12')
      await loaded()
      const link = await column('Queue').findByRole('link', { name: 'title of B-12' })
      await vi.waitFor(() => expect(document.activeElement).toBe(link))
      expect(column('Queue').getByRole('button', { name: 'Show 7 more (7 hidden)' })).toBeInTheDocument()
    } finally {
      details.beta.splice(-24)
    }
  })

  it('puts review requests first, by priority, with what to look at on the card (BEH-BOARD-6)', async () => {
    details.beta.push(
      beh('B-ASK-LATER', { priority: 3, review: { state: 'requested', note: 'the empty state wording' } }),
      beh('B-ASK-FIRST', { priority: 1, review: { state: 'requested', note: 'the sort on a phone' } }),
    )
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Review requested').findByText('B-ASK-FIRST')

      const regions = screen.getAllByRole('region').map((r) => r.getAttribute('aria-labelledby'))
      expect(regions[0]).toBe('board-review')
      expect(
        column('Review requested')
          .getAllByRole('listitem')
          .map((li) => li.querySelector('.id')!.textContent),
      ).toEqual(['B-ASK-FIRST', 'B-ASK-LATER'])
      expect(column('Review requested').getByText('the sort on a phone')).toBeInTheDocument()
      // Built, but not Done until he has looked.
      expect(column('Done').queryByText('B-ASK-FIRST')).not.toBeInTheDocument()
    } finally {
      details.beta.splice(-2)
    }
  })

  it('puts questions from the agent above requests that only want a look, whatever their priority (BEH-BOARD-11)', async () => {
    details.beta.push(
      beh('B-LOOK-P1', { priority: 1, review: { state: 'requested', note: 'the sort on a phone' } }),
      beh('B-ASK-P3', { priority: 3, review: { state: 'requested', note: 'Centre or top by default? ' } }),
      // A question mark mid-note is not a question to him.
      beh('B-LOOK-MARK', { priority: 2, review: { state: 'requested', note: 'the "why?" tooltip' } }),
    )
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Review requested').findByText('B-ASK-P3')

      const items = column('Review requested').getAllByRole('listitem')
      expect(items.map((li) => li.querySelector('.id')!.textContent)).toEqual(['B-ASK-P3', 'B-LOOK-P1', 'B-LOOK-MARK'])
      expect(within(items[0]).getByText(/question/)).toBeInTheDocument()
      expect(within(items[0]).getByText('Centre or top by default?')).toBeInTheDocument()
      expect(within(items[1]).queryByText(/question/)).toBeNull()
      expect(within(items[2]).queryByText(/question/)).toBeNull()
    } finally {
      details.beta.splice(-3)
    }
  })

  it('CONTROL: a question mark on a card that is not a review request makes it no question (BEH-BOARD-11)', () => {
    expect(isQuestion(beh('X', { pending: true, review: { state: 'unreviewed', note: 'is this right?' } }))).toBe(false)
    expect(isQuestion(beh('X', { review: { state: 'denied', note: 'why?' } }))).toBe(false)
    expect(isQuestion(beh('X', { review: { state: 'requested', note: 'which one?' } }))).toBe(true)
  })

  it('orders Proposed and the Queue by priority, 1 first, across projects, unranked last (BEH-BOARD-5)', async () => {
    // Priorities that disagree with corpus AND project order, so only reading them sorts right.
    details.beta.push(
      beh('B-LATER', { pending: true, priority: 3 }),
      beh('B-FIRST', { pending: true, priority: 1 }),
      beh('B-SUGGESTED', { source: inferred, review: { state: 'unreviewed', note: null }, priority: 2 }),
    )
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Queue').findByText('B-FIRST')

      const order = (name: string) =>
        column(name)
          .getAllByRole('listitem')
          .map((li) => li.querySelector('.id')!.textContent)
      // A-SECOND and A-THIRD are on alpha's schedule: the Queue ranks them like any card (BEH-BOARD-18).
      expect(order('Queue')).toEqual(['B-FIRST', 'B-LATER', 'A-BACKLOG', 'A-SECOND', 'A-THIRD'])
      expect(order('Proposed')).toEqual(['B-SUGGESTED', 'A-PROPOSED'])
      // The score is on the card, so the order can be read without opening anything.
      expect(column('Queue').getByText('P1')).toBeInTheDocument()
      expect(column('Proposed').getByText('P2')).toBeInTheDocument()
    } finally {
      details.beta.splice(-3)
    }
  })

  it('takes each project in turn within one priority, so equal scores never read as a block of one project (BEH-BOARD-10)', async () => {
    // Two alpha P1s written before two beta P1s: corpus order alone would show alpha, alpha, beta, beta.
    details.alpha.push(beh('A-P1-ONE', { pending: true, priority: 1 }), beh('A-P1-TWO', { pending: true, priority: 1 }))
    details.beta.push(beh('B-P1-ONE', { pending: true, priority: 1 }), beh('B-P1-TWO', { pending: true, priority: 1 }))
    try {
      mockApi()
      renderBoard()
      await loaded()
      await column('Queue').findByText('B-P1-ONE')

      const order = column('Queue')
        .getAllByRole('listitem')
        .map((li) => li.querySelector('.id')!.textContent)
      expect(order.slice(0, 4)).toEqual(['A-P1-ONE', 'B-P1-ONE', 'A-P1-TWO', 'B-P1-TWO'])
    } finally {
      details.alpha.splice(-2)
      details.beta.splice(-2)
    }
  })

  it('puts the most recently added first within one priority, but never above a higher one (BEH-BOARD-12)', async () => {
    // Corpus order is old, new, uncommitted, newest-but-P2: only the history sorts it right.
    details.alpha.push(
      beh('A-OLD', { pending: true, priority: 1 }),
      beh('A-NEW', { pending: true, priority: 1 }),
      beh('A-UNCOMMITTED', { pending: true, priority: 1 }),
      beh('A-NEWEST-P2', { pending: true, priority: 2 }),
    )
    try {
      mockApi({
        alpha: {
          ...done('alpha', []),
          added: [
            { id: 'A-OLD', at: '2026-10-01T09:00:00Z' },
            { id: 'A-NEW', at: '2026-10-02T09:00:00Z' },
            { id: 'A-UNCOMMITTED', at: null },
            { id: 'A-NEWEST-P2', at: '2026-10-03T09:00:00Z' },
          ],
        },
      })
      renderBoard()
      await loaded()
      await column('Queue').findByText('A-OLD')

      const order = column('Queue')
        .getAllByRole('listitem')
        .map((li) => li.querySelector('.id')!.textContent)
      expect(order.slice(0, 4)).toEqual(['A-UNCOMMITTED', 'A-NEW', 'A-OLD', 'A-NEWEST-P2'])
    } finally {
      details.alpha.splice(-4)
    }
  })

  it('puts a rung card above every priority, and a rung feature lifts the cards in it (BEH-BELL-3)', async () => {
    details.alpha.push(
      beh('A-P1', { pending: true, priority: 1 }),
      beh('A-RUNG-P4', { pending: true, priority: 4 }),
      beh('A-IN-RUNG-FEATURE', { pending: true, priority: 5, in: ['FEAT-LOUD'] }),
    )
    try {
      mockApi({}, { alpha: ['A-RUNG-P4', 'FEAT-LOUD'] })
      renderBoard()
      await loaded()
      await column('Queue').findByText('A-P1')

      const items = column('Queue').getAllByRole('listitem')
      expect(items.slice(0, 3).map((li) => li.querySelector('.id')!.textContent)).toEqual(['A-RUNG-P4', 'A-IN-RUNG-FEATURE', 'A-P1'])
      expect(within(items[0]).getByText(/rung/)).toBeInTheDocument()
      expect(within(items[2]).queryByText(/rung/)).toBeNull()
    } finally {
      details.alpha.splice(-3)
    }
  })

  it('starts each run of a ranked column with a heading that counts it, so the order can be read (BEH-BOARD-14)', async () => {
    details.alpha.push(
      beh('A-RUNG-P3', { pending: true, priority: 3 }),
      beh('A-P1', { pending: true, priority: 1 }),
      beh('A-P2-ONE', { pending: true, priority: 2 }),
      beh('A-P2-TWO', { pending: true, priority: 2 }),
    )
    try {
      mockApi({}, { alpha: ['A-RUNG-P3'] })
      renderBoard()
      await loaded()
      await column('Queue').findByText('A-P1')

      // Headings and cards in the order they render; a heading is not a card, so not a listitem.
      const rows = [...column('Queue').getByRole('list').children].map((li) =>
        li.classList.contains('board-tier') ? `# ${li.textContent}` : li.querySelector('.id')!.textContent,
      )
      expect(rows.slice(0, 7)).toEqual(['# 🔔 Rung 1', 'A-RUNG-P3', '# Priority 1 1', 'A-P1', '# Priority 2 2', 'A-P2-ONE', 'A-P2-TWO'])
      expect(column('Queue').getAllByRole('listitem').every((li) => li.querySelector('.id'))).toBe(true)
      // Done is ordered by date, not by priority, so it has no headings.
      expect(column('Done').getByRole('list').querySelector('.board-tier')).toBeNull()
    } finally {
      details.alpha.splice(-4)
    }
  })

  it('holds a paused card in Backlog, not the Queue, under a Paused heading with a paused badge, and a rung bell still lifts it (BEH-BOARD-16, BEH-BOARD-18)', async () => {
    details.alpha.push(
      beh('A-PAUSED-P1', { pending: true, priority: 1, paused: true }),
      beh('A-PAUSED-RUNG', { pending: true, priority: 5, paused: true }),
      beh('A-LIVE-P4', { pending: true, priority: 4 }),
    )
    try {
      mockApi({}, { alpha: ['A-PAUSED-RUNG'] })
      renderBoard()
      await loaded()
      await column('Backlog').findByText('A-PAUSED-P1')

      const rows = [...column('Backlog').getByRole('list').children].map((li) =>
        li.classList.contains('board-tier') ? `# ${li.textContent}` : li.querySelector('.id')!.textContent,
      )
      // The rung one is lifted (and still badged paused); the live card is not on Backlog at all.
      expect(rows).toEqual(['# 🔔 Rung 1', 'A-PAUSED-RUNG', '# ⏸ Paused 1', 'A-PAUSED-P1'])
      const cards = column('Backlog').getAllByRole('listitem')
      expect(within(cards[cards.length - 1]).getByText(/paused/)).toBeInTheDocument()
      expect(within(cards[0]).getByText(/paused/)).toBeInTheDocument()
      const live = column('Queue').getAllByRole('listitem').find((li) => li.querySelector('.id')!.textContent === 'A-LIVE-P4')!
      expect(within(live).queryByText(/paused/)).toBeNull()
      expect(column('Queue').queryByText('A-PAUSED-P1')).not.toBeInTheDocument()
    } finally {
      details.alpha.splice(-3)
    }
  })

  it('keeps a paused behaviour in Backlog even when a schedule lists it (BEH-BOARD-16)', () => {
    expect(columnOf(beh('X', { pending: true, paused: true }), { order: 0, next: true })).toBe('backlog')
    expect(columnOf(beh('X', { pending: true }), { order: 0, next: true })).toBe('in-progress')
    // A built behaviour is done, paused line or not; a denied one is still on no column.
    expect(columnOf(beh('X', { paused: true }))).toBe('done')
    expect(columnOf(beh('X', { pending: true, paused: true, review: { state: 'denied', note: 'no' } }))).toBeNull()
  })

  it('says on every card not yet done whose move it is, and shows on the card what he must add (BEH-BOARD-17)', async () => {
    details.alpha.push(beh('A-NEEDS', { pending: true, needsContext: 'which colour?' }))
    try {
      mockApi()
      renderBoard()
      await loaded()
      const card = (col: string, id: string) =>
        within(column(col).getAllByRole('listitem').find((li) => li.querySelector('.id')?.textContent === id)!)

      const needs = card('Blocked', 'A-NEEDS')
      expect(needs.getByText(/yours/)).toBeInTheDocument()
      expect(needs.getByTestId('needs-context')).toHaveTextContent('which colour?')
      expect(needs.queryByText(/agent's/)).toBeNull()
      expect(card('Queue', 'A-BACKLOG').getByText(/agent's/)).toBeInTheDocument()
      expect(card('Queue', 'A-BACKLOG').queryByText(/yours/)).toBeNull()
      expect(card('Proposed', 'A-PROPOSED').getByText(/yours/)).toBeInTheDocument()
      // A finished card is nobody's move.
      const finished = card('Done', 'A-DONE')
      expect(finished.queryByText(/yours/)).toBeNull()
      expect(finished.queryByText(/agent's/)).toBeNull()
    } finally {
      details.alpha.pop()
    }
  })

  it('says on a Done card that its code is on dev, not live, and what ships it (BEH-BOARD-22)', async () => {
    details.alpha.push(beh('A-ON-DEV', { onDev: 'tracks#24' }), beh('A-ON-DEV-PENDING', { pending: true, onDev: 'tracks#24' }))
    try {
      mockApi()
      renderBoard()
      await loaded()
      const card = (col: string, id: string) =>
        within(column(col).getAllByRole('listitem').find((li) => li.querySelector('.id')?.textContent === id)!)

      expect(card('Done', 'A-ON-DEV').getByTestId('on-dev')).toHaveTextContent('On dev, not live yet: ships with tracks#24')
      // Promoted: the line is gone, and so is the marker.
      expect(card('Done', 'A-DONE').queryByTestId('on-dev')).toBeNull()
      // Only Done claims anything is finished, so only Done says where it is.
      expect(card('Queue', 'A-ON-DEV-PENDING').queryByTestId('on-dev')).toBeNull()
    } finally {
      details.alpha.splice(-2)
    }
  })

  it('keeps every card when a history cannot be read, says so, and puts them after the dated ones', async () => {
    histories = { beta: done('beta', [['B-DONE', '2026-10-05T09:00:00Z']]) }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) =>
        path.endsWith('/alpha/history')
          ? { ok: false, status: 500, statusText: 'x', json: async () => ({ reason: 'boom' }) }
          : { ok: true, status: 200, statusText: 'OK', json: async () => answer(path) },
      ),
    )
    renderBoard()
    await loaded()
    await column('Done').findByText('A-DONE')

    expect(doneOrder()).toEqual(['B-DONE', 'A-DONE'])
    expect(column('Done').getByText(/Not ordered by date/)).toHaveTextContent('alpha (')
    expect(column('Done').getByText(/Not ordered by date/)).toHaveTextContent('boom')
  })

  it('says why a project has no history when the server could not read one', async () => {
    mockApi({ alpha: { app: 'alpha', file: 'alpha.beh', history: 'none', reason: 'the corpus is not in a git work tree', completed: [], added: [] } })
    renderBoard()
    await loaded()
    await column('Done').findByText('A-DONE')

    expect(column('Done').getByText(/Not ordered by date/)).toHaveTextContent('alpha (the corpus is not in a git work tree)')
  })

  it('reads the filter from the url', async () => {
    mockApi()
    renderBoard('/board?project=beta')
    await loaded()

    expect(await column('Done').findByText('B-DONE')).toBeInTheDocument()
    expect(column('Done').queryByText('A-DONE')).not.toBeInTheDocument()
  })
})

describe('board rules', () => {
  it('an unreviewed inference is proposed even when pending', () => {
    expect(
      columnOf(beh('X', { pending: true, source: inferred, review: { state: 'unreviewed', note: null } })),
    ).toBe('proposed')
  })

  it('an approved inference is not proposed', () => {
    expect(columnOf(beh('X', { source: inferred }))).toBe('done')
  })

  it('a review request waits in Review requested whatever else is true of it (BEH-BOARD-6)', () => {
    const requested = { state: 'requested', note: 'the copy' }
    expect(columnOf(beh('X', { review: requested }))).toBe('review')
    expect(columnOf(beh('X', { review: requested, pending: true }), { order: 0, next: true })).toBe('review')
    expect(columnOf(beh('X', { review: requested, source: inferred }))).toBe('review')
    // Answered either way, it leaves: approved is done, denied is a correction on no column.
    expect(columnOf(beh('X', { review: { state: 'approved', note: null } }))).toBe('done')
    expect(columnOf(beh('X', { review: { state: 'denied', note: 'the copy is wrong' } }))).toBeNull()
  })

  it('the schedule moves only pending, adjudicated work (BEH-BOARD-3)', () => {
    const pending = beh('X', { pending: true })
    expect(columnOf(pending)).toBe('queue')
    expect(columnOf(pending, { order: 1, next: false })).toBe('queue')
    expect(columnOf(pending, { order: 0, next: true })).toBe('in-progress')
    // A built behaviour is done whatever the schedule still says; an unadjudicated one is proposed.
    expect(columnOf(beh('X'), { order: 0, next: true })).toBe('done')
    expect(
      columnOf(beh('X', { pending: true, source: inferred, review: { state: 'unreviewed', note: null } }), { order: 0, next: true }),
    ).toBe('proposed')
  })

  it('pending work is Backlog when paused, Blocked when it needs his context, else Queue or In progress (BEH-BOARD-18)', () => {
    const needs = { pending: true, needsContext: 'which colour?' }
    expect(columnOf(beh('X', needs))).toBe('blocked')
    // Blocked outranks the schedule: the agent cannot start what waits on him.
    expect(columnOf(beh('X', needs), { order: 0, next: true })).toBe('blocked')
    // Paused outranks blocked: he has said not to build it, so it is not waiting on anything.
    expect(columnOf(beh('X', { ...needs, paused: true }))).toBe('backlog')
    // An empty line asks for nothing.
    expect(columnOf(beh('X', { pending: true, needsContext: '' }))).toBe('queue')
    // A review request or a proposal waits on his verdict first.
    expect(columnOf(beh('X', { ...needs, review: { state: 'requested', note: 'look' } }))).toBe('review')
  })

  it('a built card still waiting on him is Blocked, not Done, and is Done once the line goes (BEH-BOARD-23)', () => {
    expect(columnOf(beh('X', { needsContext: 'add the kit-push secret' }))).toBe('blocked')
    expect(ownerOf(beh('X', { needsContext: 'add the kit-push secret' }), 'blocked', false)).toBe('james')
    expect(columnOf(beh('X', { needsContext: '' }))).toBe('done')
    expect(columnOf(beh('X'))).toBe('done')
  })

  it('every card not done belongs to him or to the agent, and a finished or denied one to nobody (BEH-BOARD-17)', () => {
    const asked = { state: 'requested', note: 'the copy' }
    const unreviewed = { state: 'unreviewed', note: null }
    // Done and denied (no column): nobody's, even with a bell or a pause or a needs-context line on it.
    expect(ownerOf(beh('X'), 'done', false)).toBeNull()
    expect(ownerOf(beh('X', { paused: true, needsContext: 'x' }), 'done', true)).toBeNull()
    expect(ownerOf(beh('X'), null, false)).toBeNull()
    // A rung bell is the agent's, even on a paused card, a proposal or a review request.
    expect(ownerOf(beh('X', { pending: true, paused: true }), 'backlog', true)).toBe('agent')
    expect(ownerOf(beh('X', { review: asked }), 'review', true)).toBe('agent')
    // His: a request, a proposal, a paused card, a card with a needs-context line.
    expect(ownerOf(beh('X', { review: asked }), 'review', false)).toBe('james')
    expect(ownerOf(beh('X', { source: inferred, review: unreviewed }), 'proposed', false)).toBe('james')
    expect(ownerOf(beh('X', { pending: true, paused: true }), 'backlog', false)).toBe('james')
    expect(ownerOf(beh('X', { pending: true, needsContext: 'which colour?' }), 'blocked', false)).toBe('james')
    expect(ownerOf(beh('X', { pending: true, needsContext: 'which colour?' }), 'in-progress', false)).toBe('james')
    // An empty line says nothing needed, so it does not hand the card over.
    expect(ownerOf(beh('X', { pending: true, needsContext: '' }), 'queue', false)).toBe('agent')
    // The agent's: the rest of what is still to build.
    for (const column of ['queue', 'in-progress'] as const) {
      expect(ownerOf(beh('X', { pending: true }), column, false)).toBe('agent')
    }
  })

  it('Done sorts ahead-of-history first, then newest, then undated, keeping ties in place', () => {
    const at: (string | null | undefined)[] = [undefined, '2026-01-01T00:00:00Z', null, '2026-03-01T00:00:00Z', undefined, '2026-01-01T00:00:00Z']
    const sorted = at.map((a, i) => ({ a, i })).sort((x, y) => byCompletion(x.a, y.a))
    expect(sorted.map((s) => s.i)).toEqual([2, 3, 1, 5, 0, 4])
  })

  it('priority sorts 1 first, unranked last, keeping ties in place', () => {
    const p: (number | undefined)[] = [undefined, 3, 1, undefined, 3, 5]
    const sorted = p.map((v, i) => ({ v, i })).sort((x, y) => byPriority(x.v, y.v))
    expect(sorted.map((s) => s.i)).toEqual([2, 1, 4, 5, 0, 3])
  })

  it('a project keeps its colour', () => {
    expect(hueOf('snip-it')).toBe(hueOf('snip-it'))
    expect(hueOf('snip-it')).toBeGreaterThanOrEqual(0)
    expect(hueOf('snip-it')).toBeLessThan(HUES)
  })
})

describe('navbar', () => {
  it('links the board and the projects from the menu and marks the current view', async () => {
    window.history.pushState({}, '', '/board')
    // App wraps everything in SignIn, which asks /api/session first.
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => ({
        ok: true,
        status: 200,
        statusText: 'OK',
        json: async () =>
          path.endsWith('/api/session') ? { required: false, signedIn: true } : { projects: [] },
      })),
    )
    render(<App />)

    await screen.findByRole('navigation', { name: 'Main' })
    const menu = await openMenu()
    expect(within(menu).getByRole('link', { name: 'All Tickets' })).toHaveAttribute('aria-current', 'page')
    expect(within(menu).getByRole('link', { name: 'Projects' })).not.toHaveAttribute('aria-current')
  })

  it('switches between the epic board and the ticket board, with the menu entry for the page you are on current (BEH-STAGE-8, BEH-EPIC-4)', async () => {
    window.history.pushState({}, '', '/board')
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => ({
        ok: true,
        status: 200,
        statusText: 'OK',
        json: async () =>
          path.endsWith('/api/session') ? { required: false, signedIn: true } : { projects: [] },
      })),
    )
    render(<App />)

    await screen.findByRole('navigation', { name: 'Main' })
    expect(within(await openMenu()).getByRole('link', { name: 'All Tickets' })).toHaveAttribute('aria-current', 'page')
    expect(within(screen.getByRole('navigation', { name: 'Main' })).queryByRole('link', { name: 'Stages' })).not.toBeInTheDocument()
    const views = screen.getByRole('navigation', { name: 'Board view' })
    expect(within(views).getByRole('link', { name: 'Tickets' })).toHaveAttribute('aria-current', 'page')
    fireEvent.click(within(views).getByRole('link', { name: 'Epics' }))
    expect(await screen.findByRole('region', { name: 'Epics' })).toBeInTheDocument()
    expect(window.location.pathname).toBe('/epics')
    expect(within(await openMenu()).getByRole('link', { name: 'Epics' })).toHaveAttribute('aria-current', 'page')
    // BEH-TICKET-6: the feature and spec views are no longer switch options.
    expect(
      within(screen.getByRole('navigation', { name: 'Board view' }))
        .getAllByRole('link')
        .map((a) => a.textContent),
    ).toEqual(['Epics', 'Tickets'])
  })

  it('Ideas is in the menu and not the top bar, and the Ideas project still opens at its URL (BEH-IDEA-1, BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/board')
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => ({
        ok: true,
        status: 200,
        statusText: 'OK',
        json: async () =>
          path.endsWith('/api/session') ? { required: false, signedIn: true } : { projects: [] },
      })),
    )
    render(<App />)

    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).queryByRole('link', { name: 'Ideas' })).not.toBeInTheDocument()
    expect(within(nav).getAllByRole('link').map((a) => a.textContent)).toEqual(['Inbox'])
    expect(within(await openMenu()).getByRole('link', { name: 'Ideas' })).toHaveAttribute('href', '/projects/ideas')
  })
})

describe('BEH-SPACE-3: each project has its own board, a tap from the global one', () => {
  beforeEach(() => {
    histories = {}
    bells = {}
  })

  it('a board filtered to one project is named for it, and See every project clears the filter', async () => {
    mockApi()
    renderBoard('/board?project=alpha')
    await loaded()

    expect(screen.getByRole('heading', { level: 1, name: 'Board · alpha' })).toBeInTheDocument()
    expect(column('Done').queryByText('B-DONE')).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'See every project' }))

    expect(screen.getByTestId('search').textContent).toBe('')
    expect(screen.getByRole('heading', { level: 1, name: 'Board' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'See every project' })).not.toBeInTheDocument()
    expect(await column('Done').findByText('B-DONE')).toBeInTheDocument()
  })
})

describe('BEH-SPACE-5: the global board still shows every project', () => {
  beforeEach(() => {
    histories = {}
    bells = {}
  })

  it('with no project picked, lists the cards of every project, not one', async () => {
    mockApi()
    renderBoard('/board')
    await loaded()

    expect(screen.getByRole('heading', { level: 1, name: 'Board' })).toBeInTheDocument()
    expect(column('Done').getByText('A-DONE')).toBeInTheDocument()
    expect(await column('Done').findByText('B-DONE')).toBeInTheDocument()
  })
})

/** BEH-NAV-4: opens the top bar's menu and returns its list of pages. */
async function openMenu(): Promise<HTMLElement> {
  fireEvent.click(await screen.findByRole('button', { name: 'Menu' }))
  return screen.getByRole('list', { name: 'Global pages' })
}
