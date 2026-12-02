import { describe, expect, it, vi } from 'vitest'
import { render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import StageTimeline from './StageTimeline'
import Tickets from './Tickets'
import type { Ticket } from '../api/types'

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

const STAGES = ['new', 'ready', 'planned', 'built', 'stopped']

/** The dots drawn in one stage's column of the timeline (BEH-UI-11). */
function dotsIn(container: HTMLElement, stage: string): HTMLElement[] {
  const column = container.querySelector<HTMLElement>(`[data-stage-column="${stage}"]`)
  return column ? [...column.querySelectorAll<HTMLElement>('.stage-dot')] : []
}

describe('StageTimeline', () => {
  it('has one labelled column per pipeline stage, in pipeline order from left to right, and each stage name sits outside the dots (BEH-UI-11)', () => {
    const { container } = render(<StageTimeline tickets={[ticket({ state: 'built' })]} />)

    const columns = [...container.querySelectorAll<HTMLElement>('[data-stage-column]')]
    expect(columns.map((c) => c.dataset.stageColumn)).toEqual(STAGES)
    for (const column of columns) {
      const label = within(column).getByText(column.dataset.stageColumn!, { selector: '.stage-label' })
      expect(label.closest('.stage-dot')).toBeNull()
    }
  })

  it('shows each active work item as one dot in the column of its current stage, coloured by that stage, so two items in one stage give two dots (BEH-UI-11)', () => {
    const { container } = render(
      <StageTimeline
        tickets={[ticket({ slug: 'a', state: 'ready' }), ticket({ slug: 'b', state: 'ready' }), ticket({ slug: 'c', state: 'built' })]}
      />,
    )

    const ready = dotsIn(container, 'ready')
    expect(ready).toHaveLength(2)
    expect(dotsIn(container, 'built')).toHaveLength(1)
    expect(dotsIn(container, 'new')).toHaveLength(0)
    expect(ready.map((d) => d.dataset.slug)).toEqual(['a', 'b'])
    expect(ready[0].className).toBe(ready[1].className)
    expect(ready[0].className).not.toBe(dotsIn(container, 'built')[0].className)
  })

  it('draws dot size and shade the same whatever number of tickets wait at a stage, so pressure is not shown in this step (BEH-UI-11)', () => {
    const one = render(<StageTimeline tickets={[ticket({ slug: 'a', state: 'ready' })]} />)
    const alone = dotsIn(one.container, 'ready')[0]
    const aloneStyle = alone.getAttribute('style')
    const aloneClass = alone.className
    one.unmount()

    const four = render(
      <StageTimeline
        tickets={['a', 'b', 'c', 'd'].map((slug) => ticket({ slug, state: 'ready' }))}
      />,
    )
    const crowded = dotsIn(four.container, 'ready')
    expect(crowded).toHaveLength(4)
    for (const dot of crowded) {
      expect(dot.getAttribute('style')).toBe(aloneStyle)
      expect(dot.className).toBe(aloneClass)
    }
  })

  it('draws no dot for a merged ticket, so a finished item is not drawn (BEH-UI-11)', () => {
    const { container } = render(
      <StageTimeline tickets={[ticket({ slug: 'done', state: 'merged' }), ticket({ slug: 'live', state: 'ready' })]} />,
    )

    const dots = [...container.querySelectorAll<HTMLElement>('.stage-dot')]
    expect(dots.map((d) => d.dataset.slug)).toEqual(['live'])
  })

  it('agrees with the board: each stage has as many dots as the board lists open tickets in that state column (BEH-UI-11)', async () => {
    const tickets = [
      ticket({ slug: 'n1', state: 'new' }),
      ticket({ slug: 'r1', state: 'ready' }),
      ticket({ slug: 'r2', state: 'ready', blockedBecause: 'needs a choice' }),
      ticket({ slug: 'p1', state: 'planned' }),
      ticket({ slug: 'm1', state: 'merged' }),
      ticket({ slug: 's1', state: 'stopped' }),
    ]
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => {
        const body = path.endsWith('/tickets') ? { on: true, tickets } : { features: [], behaviours: [] }
        return { ok: true, status: 200, statusText: 'OK', json: async () => body }
      }),
    )

    const { container } = render(
      <MemoryRouter>
        <Tickets apps={['alpha']} />
        <StageTimeline tickets={tickets} />
      </MemoryRouter>,
    )
    await waitFor(() => expect(container.querySelector('section.tickets')).not.toBeNull())

    for (const stage of STAGES) {
      const onBoard = container.querySelectorAll(`section.ticket-column[data-state="${stage}"] li[data-ticket]`).length
      expect(dotsIn(container, stage)).toHaveLength(onBoard)
    }
  })

  it('with no active work the stages still show and no dot appears (BEH-UI-11)', () => {
    const { container } = render(<StageTimeline tickets={[]} />)

    expect([...container.querySelectorAll<HTMLElement>('[data-stage-column]')].map((c) => c.dataset.stageColumn)).toEqual(STAGES)
    expect(container.querySelectorAll('.stage-dot')).toHaveLength(0)
    expect(screen.getByText('new', { selector: '.stage-label' })).toBeInTheDocument()
  })
})
