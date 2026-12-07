import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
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
      'Overview', 'Features', 'Questions', 'Chat', 'Inbox', 'Board', 'Tickets', 'Runs', 'Health', 'Notes', 'Schedule', 'Integrations', 'Settings',
    ])
    expect(within(container).getByRole('link', { name: 'Inbox' })).toHaveAttribute('aria-current', 'page')
    expect(within(container).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  })

  it('leaves Runs out for a signed-in non-operator, and the other tabs stay in order (BEH-NAV-4, BEH-USERS-9)', () => {
    const member: SessionState = { required: true, signedIn: true, accounts: true, user: 'b' }
    const { container } = renderNav('/projects/snip-it', member)
    const names = within(container.querySelector('nav')!).getAllByRole('link').map((a) => a.textContent)
    expect(names).toEqual(['Overview', 'Features', 'Questions', 'Chat', 'Inbox', 'Board', 'Tickets', 'Health', 'Notes', 'Schedule', 'Integrations', 'Settings'])
    expect(within(container).queryByRole('link', { name: 'Runs' })).toBeNull()
  })
})

describe('BEH-NAV-6: the project name sits on the same line as its tabs', () => {
  beforeEach(() => {
    vi.mocked(fetchTickets).mockResolvedValue(list([]))
    vi.stubGlobal('matchMedia', (q: string) => ({ matches: false, media: q, addEventListener() {}, removeEventListener() {} }))
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('at desktop width the project name and the tab row render on one header line, the name at the left of the tabs (BEH-NAV-6)', () => {
    const { container } = renderNav('/projects/snip-it', null)
    const head = container.querySelector('.project-head')
    expect(head, 'no header line for the project').not.toBeNull()
    const name = head!.querySelector('.project-name')
    const tabs = head!.querySelector('nav')
    expect(name).toHaveTextContent('snip-it')
    expect(tabs).not.toBeNull()
    // The name comes first on the line, and the tab row follows it.
    expect(name!.compareDocumentPosition(tabs!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(name!.nextElementSibling).toBe(tabs)
  })

  it('at phone width the tabs are replaced by one menu button beside the name; opening it lists the same tabs as BEH-NAV-4, and the active tab is marked in it (BEH-NAV-6)', () => {
    vi.stubGlobal('matchMedia', (q: string) => ({ matches: q === '(max-width: 40rem)', media: q, addEventListener() {}, removeEventListener() {} }))
    const operator: SessionState = { required: true, signedIn: true, accounts: true, user: 'a', operator: true }
    const { container } = renderNav('/projects/snip-it/inbox', operator)
    const head = container.querySelector('.project-head') as HTMLElement
    expect(within(head).queryByRole('navigation', { name: 'This project' })).toBeNull()
    const menu = within(head).getByRole('button', { name: 'Project menu' })
    expect(head.querySelector('.project-name')!.nextElementSibling).toBe(head.querySelector('.project-menu'))

    fireEvent.click(menu)
    const listed = within(head).getByRole('navigation', { name: 'This project' })
    expect(within(listed).getAllByRole('link').map((a) => a.textContent)).toEqual([
      'Overview', 'Features', 'Questions', 'Chat', 'Inbox', 'Board', 'Tickets', 'Runs', 'Health', 'Notes', 'Schedule', 'Integrations', 'Settings',
    ])
    expect(within(listed).getByRole('link', { name: 'Inbox' })).toHaveAttribute('aria-current', 'page')
  })
})

describe('BEH-NAV-7: the project tab row has a Tickets tab', () => {
  beforeEach(() => {
    vi.mocked(fetchTickets).mockResolvedValue(list([]))
  })

  it('links the Tickets tab to the project, and marks it when the tickets page is open (BEH-NAV-7)', () => {
    const { container } = renderNav('/projects/snip-it/tickets', null)
    const tab = within(container.querySelector('nav')!).getByRole('link', { name: 'Tickets' })
    expect(tab).toHaveAttribute('href', '/projects/snip-it/tickets')
    expect(tab).toHaveAttribute('aria-current', 'page')
  })
})
