import { describe, expect, it } from 'vitest'
import { AGENDA_MAX, agendaOf, isEmpty, openingMessage } from './agenda'
import type { AgentRun } from './api/types'

const run = (over: Partial<AgentRun>): AgentRun => ({
  id: 'r',
  project: 'kit',
  model: 'm',
  status: 'succeeded',
  started: '2026-12-07T10:00:00Z',
  ended: '2026-12-07T10:05:00Z',
  inputTokens: 0,
  outputTokens: 0,
  cacheWriteTokens: 0,
  cacheReadTokens: 0,
  costUsd: 0,
  workItem: 'w1',
  stage: 'build',
  ...over,
})

describe('BEH-CHATV2-2: the agenda is built from Kit\'s records, with no model call', () => {
  it('keeps each work item\'s newest ended run in the project since he last talked, newest first', () => {
    const a = agendaOf(
      ['kit', 'kit-ui'],
      [
        run({ workItem: 'old', ended: '2026-12-06T09:00:00Z' }),
        run({ workItem: 'w1', stage: 'spec', ended: '2026-12-07T09:00:00Z' }),
        run({ workItem: 'w1', stage: 'build', status: 'failed', failure: 'test exit 1', ended: '2026-12-07T11:00:00Z' }),
        run({ workItem: 'w2', project: 'kit-ui', ended: '2026-12-07T10:00:00Z' }),
        run({ workItem: 'other', project: 'tracks' }),
        run({ workItem: null }),
        run({ workItem: 'running', ended: null }),
      ],
      '2026-12-07T00:00:00Z',
      [],
    )
    expect(a.worked).toEqual(['w1: build failed (test exit 1)', 'w2: build succeeded'])
  })

  it('takes every ended run when he has never opened it, and lists waiting items in order', () => {
    const a = agendaOf(['kit'], [run({ ended: '2020-01-01T00:00:00Z' })], null, [{ id: 'B-1', title: 'One' }])
    expect(a).toEqual({ worked: ['w1: build succeeded'], waiting: ['B-1 “One”'] })
    expect(isEmpty(a)).toBe(false)
    expect(isEmpty(agendaOf(['kit'], [], null, []))).toBe(true)
  })

  it('lists at most AGENDA_MAX of each kind and counts the rest, so the opening stays small', () => {
    const waiting = Array.from({ length: AGENDA_MAX + 3 }, (_, i) => ({ id: `B-${i}`, title: `t${i}` }))
    const msg = openingMessage('kit', agendaOf(['kit'], [], null, waiting), null)
    expect(msg).toMatch(/- and 3 more/)
    expect(msg).not.toMatch(`B-${AGENDA_MAX}`)
    expect(msg).toMatch(/Kit has run nothing here since/)
    expect(msg).toMatch(/Do not act on any item until he answers/)
  })
})
