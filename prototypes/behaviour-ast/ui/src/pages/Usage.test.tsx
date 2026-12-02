import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import Usage from './Usage'
import type { AgentRun, UserUsage } from '../api/types'

const run: AgentRun = {
  id: 'r1',
  project: 'holiday-planner',
  model: 'claude-sonnet-5-5',
  status: 'finished',
  started: '2026-12-01T09:00:00Z',
  ended: '2026-12-01T09:02:00Z',
  inputTokens: 1000,
  outputTokens: 200,
  cacheWriteTokens: 30,
  cacheReadTokens: 4000,
  costUsd: 0.25,
  stage: 'implement',
  workItem: null,
  failure: null,
}

/** The body GET /api/me/usage gives for one user: their own runs, the totals, and nothing charged before a payment. */
function usageOf(runs: AgentRun[]): UserUsage {
  const sum = (f: (r: AgentRun) => number) => runs.reduce((total, r) => total + f(r), 0)
  return {
    runs,
    inputTokens: sum((r) => r.inputTokens),
    outputTokens: sum((r) => r.outputTokens),
    cacheWriteTokens: sum((r) => r.cacheWriteTokens),
    cacheReadTokens: sum((r) => r.cacheReadTokens),
    costUsd: sum((r) => r.costUsd),
    chargedUsd: 0,
    billing: 'none',
  }
}

function mockUsage(body: UserUsage) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => ({ ok: true, status: 200, statusText: 'OK', json: async () => body })),
  )
}

function renderPage() {
  return render(
    <MemoryRouter>
      <Usage />
    </MemoryRouter>,
  )
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('Usage', () => {
  it('shows the signed-in user own runs and what their tokens cost', async () => {
    mockUsage(usageOf([run]))
    renderPage()

    const table = await screen.findByRole('table')
    const row = within(table).getByText('holiday-planner').closest('tr') as HTMLElement
    expect(within(row).getByText('claude-sonnet-5-5')).toBeTruthy()
    expect(within(row).getByText('$0.25')).toBeTruthy()
    // The totals card and the run's own row both show the run's 5,230 tokens.
    expect(screen.getAllByText('5,230').length).toBe(2)
  })

  it('says nothing is charged yet and that the cost is a bill that comes before any payment', async () => {
    mockUsage(usageOf([run]))
    renderPage()

    expect(await screen.findByText(/Nothing is charged yet/)).toBeTruthy()
    expect(screen.getByText(/bill/)).toBeTruthy()
    expect(screen.getByText('$0.00')).toBeTruthy()
  })
})
