import { beforeEach, describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import ProjectNav from './ProjectNav'
import { FlagsContext, type Flags } from './flags'
import { SessionContext } from './session'
import { fetchTickets } from '../api/client'
import type { SessionState, Ticket, TicketList } from '../api/types'

vi.mock('../api/client', async (orig) => ({ ...(await orig<typeof import('../api/client')>()), fetchTickets: vi.fn() }))

const flagsOn: Flags = { switches: null, isOn: () => true, reload: () => {} }
const allOn: Flags = { switches: null, isOn: () => true, reload: () => {} }

function ticket(over: Partial<Ticket> = {}): Ticket {
  return {
    slug: 'beh-queue',
    title: 'A migrated ticket',
    state: 'ready',
    priority: 3,
    cards: ['BEH-QUEUE'],
    pullRequest: null,
    blockedBecause: null,
    comments: [],
    ...over,
  }
}

function list(tickets: Ticket[]): TicketList {
  return { on: true, tickets }
}

function nav(path: string) {
  return (
    <FlagsContext.Provider value={flagsOn}>
      <MemoryRouter initialEntries={[path]}>
        <ProjectNav app="demo" />
      </MemoryRouter>
    </FlagsContext.Provider>
  )
}

function renderNav(path: string, session: SessionState | null, flags: Flags = allOn) {
  return render(
    <FlagsContext.Provider value={flags}>
      <SessionContext.Provider value={session}>
        <MemoryRouter initialEntries={[path]}>
          <ProjectNav app="snip-it" />
        </MemoryRouter>
      </SessionContext.Provider>
    </FlagsContext.Provider>,
  )
}

describe('BEH-TICKET-9: a project moves onto the ticket boards', () => {
  beforeEach(() => {
    vi.mocked(fetchTickets).mockReset()
  })

  it('once the tickets of a project are written, its project page no longer links to its behaviour board (BEH-TICKET-9)', async () => {
    vi.mocked(fetchTickets).mockResolvedValue(list([ticket()]))
    render(nav('/projects/demo'))

    expect(screen.getByRole('link', { name: 'Board' })).toBeInTheDocument()
    await waitFor(() => expect(fetchTickets).toHaveBeenCalledWith('demo'))
    await waitFor(() => expect(screen.queryByRole('link', { name: 'Board' })).not.toBeInTheDocument())
  })

  it('a project with no tickets written yet keeps its behaviour board link (BEH-TICKET-9)', async () => {
    vi.mocked(fetchTickets).mockResolvedValue(list([]))
    render(nav('/projects/demo'))

    await waitFor(() => expect(fetchTickets).toHaveBeenCalledWith('demo'))
    await waitFor(() => expect(screen.getByRole('link', { name: 'Board' })).toBeInTheDocument())
  })

  it('a migrated project still has its project page, its settings and its spec pages open (BEH-TICKET-9)', async () => {
    vi.mocked(fetchTickets).mockResolvedValue(list([ticket()]))
    render(nav('/projects/demo/behaviours/BEH-QUEUE'))

    await waitFor(() => expect(screen.queryByRole('link', { name: 'Board' })).not.toBeInTheDocument())
    expect(screen.getByRole('link', { name: 'Overview' })).toHaveAttribute('href', '/projects/demo')
    expect(screen.getByRole('link', { name: 'Overview' })).toHaveAttribute('aria-current', 'page')
    expect(screen.getByRole('link', { name: 'Settings' })).toHaveAttribute('href', '/projects/demo/settings')
  })
})

describe('BEH-NAV-4: the project tab row keeps its tabs and their order when the row moves', () => {
  beforeEach(() => {
    // No tickets written for these projects, so the Board tab stays in the row.
    vi.mocked(fetchTickets).mockResolvedValue(list([]))
  })

  it('shows the project tabs in order, with the current page marked, for a signed-in operator with every flag on (BEH-NAV-4)', () => {
    const operator: SessionState = { required: true, signedIn: true, accounts: true, user: 'a', operator: true }
    const { container } = renderNav('/projects/snip-it/inbox', operator)
    const tabs = within(container.querySelector('nav')!).getAllByRole('link')
    expect(tabs.map((a) => a.textContent)).toEqual([
      'Overview', 'Features', 'Questions', 'Chat', 'Inbox', 'Board', 'Runs', 'Health', 'Notes', 'Schedule', 'Integrations', 'Settings',
    ])
    expect(within(container).getByRole('link', { name: 'Inbox' })).toHaveAttribute('aria-current', 'page')
    expect(within(container).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  })

  it('leaves Runs out for a signed-in non-operator, and the other tabs stay in order (BEH-NAV-4, BEH-USERS-9)', () => {
    const member: SessionState = { required: true, signedIn: true, accounts: true, user: 'b' }
    const { container } = renderNav('/projects/snip-it', member)
    const names = within(container.querySelector('nav')!).getAllByRole('link').map((a) => a.textContent)
    expect(names).toEqual(['Overview', 'Features', 'Questions', 'Chat', 'Inbox', 'Board', 'Health', 'Notes', 'Schedule', 'Integrations', 'Settings'])
    expect(within(container).queryByRole('link', { name: 'Runs' })).toBeNull()
  })
})
