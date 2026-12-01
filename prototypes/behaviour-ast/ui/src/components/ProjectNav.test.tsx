import { beforeEach, describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import ProjectNav from './ProjectNav'
import { FlagsContext, type Flags } from './flags'
import { fetchTickets } from '../api/client'
import type { Ticket, TicketList } from '../api/types'

vi.mock('../api/client', async (orig) => ({ ...(await orig<typeof import('../api/client')>()), fetchTickets: vi.fn() }))

const flagsOn: Flags = { switches: null, isOn: () => true, reload: () => {} }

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
