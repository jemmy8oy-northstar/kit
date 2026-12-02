import { describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import Project from './Project'
import { noNotes } from '../test/noNotes'
import snipIt from '../test/fixtures/project-snip-it.json'
import type { Ticket } from '../api/types'

const ready: Ticket = {
  slug: 'ready-one',
  title: 'Ready one',
  state: 'ready',
  priority: 2,
  cards: [],
  pullRequest: null,
  blockedBecause: null,
  comments: [],
}

describe('the project home timeline', () => {
  it('shows the stage timeline on the project home when work is running, and asks for that project tickets only (BEH-UI-11)', async () => {
    const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
      const body = url.includes('/tickets') ? { on: true, tickets: [ready] } : snipIt
      return noNotes(url, init) ?? { ok: true, status: 200, statusText: 'OK', json: async () => body }
    })
    vi.stubGlobal('fetch', fetchMock)

    const { container } = render(
      <MemoryRouter initialEntries={['/projects/snip-it']}>
        <Routes>
          <Route path="/projects/:app" element={<Project />} />
        </Routes>
      </MemoryRouter>,
    )

    expect(await screen.findByRole('heading', { name: 'snip-it', level: 1 })).toBeInTheDocument()
    expect(await screen.findByText('ready', { selector: '.stage-label' })).toBeInTheDocument()
    const dots = container.querySelectorAll('[data-stage-column="ready"] .stage-dot')
    expect(dots).toHaveLength(1)

    const ticketReads = fetchMock.mock.calls.map((c) => c[0]).filter((u) => u.includes('/tickets'))
    expect(ticketReads).toHaveLength(1)
    expect(ticketReads[0].endsWith('/api/projects/snip-it/tickets')).toBe(true)
  })
})
