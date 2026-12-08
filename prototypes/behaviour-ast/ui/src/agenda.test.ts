import { describe, expect, it } from 'vitest'
import { AGENDA_MAX, AGENDA_NOTE_CHARS, agendaOf, agendaText, isEmpty, openingLine, openingTell, quickLine } from './agenda'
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
    expect(a).toEqual({ worked: ['w1: build succeeded'], waiting: ['B-1 “One”'], answered: [] })
    expect(isEmpty(a)).toBe(false)
    expect(isEmpty(agendaOf(['kit'], [], null, []))).toBe(true)
  })

  it('names at most three worked items and never counts them; the agent is told the agenda in full', () => {
    const runs = Array.from({ length: AGENDA_MAX + 3 }, (_, i) => run({ workItem: `w${i}`, ended: `2026-12-07T10:0${i}:00Z` }))
    const agenda = agendaOf(['kit'], runs, null, [])
    expect(openingLine(agenda)).toBe("Since we last talked I've been working on w7, w6, w5 and more. Nothing is waiting on you. What's on your mind?")
    const full = agendaText('kit', agenda)
    expect(full).toMatch(/^Worked on in kit since he last talked here:\n- w7: build succeeded/)
    expect(full).toMatch(/- and 3 more/)
    expect(openingLine(agendaOf(['kit'], runs.slice(0, 2), null, []))).toMatch(/working on w1 and w0\./)
    expect(openingLine(agendaOf(['kit'], runs.slice(0, 1), null, []))).toMatch(/working on w0\./)
  })

  // His kit#1003 19:35Z note: no count ("They don't really need to know the size of the agenda"), little text, and
  // asking whether to get into it or talk about what he has in mind.
  it('opens in a line with no model call and no count, asking how he wants to take what is waiting', () => {
    const waiting = [{ id: 'B-1', title: 'One' }, { id: 'B-2', title: 'Two' }, { id: 'B-3', title: 'Three' }]
    const line = openingLine(agendaOf(['kit'], [], null, waiting))
    expect(line).toBe('Shall we run through a few quick ones, talk some through, or is there something you want to get into?')
    expect(line).not.toMatch(/\d|B-1|One/)
    expect(agendaText('kit', agendaOf(['kit'], [], null, waiting))).toMatch(/Waiting on him \(3 items\):\n- B-1 “One”/)
  })

  it('tells the agent the line it opened with and the agenda behind it, so it carries on rather than opening again', () => {
    const tell = openingTell('kit', 'Shall we?', '2026-12-07T09:30:00Z', 'Waiting on him (1 item):\n- B-1 “One”')
    expect(tell).toMatch(/^\[Kit opened Chat v2 on kit for him with this message, from its agenda since he last talked here \(2026-12-07 09:30Z\)/)
    expect(tell).toMatch(/act on no item until he answers:\]\nShall we\?\n\[The agenda behind it:\]\nWaiting on him \(1 item\):\n- B-1 “One”$/)
  })
})

describe('BEH-CHATV2-4: what was started in the background comes back on the agenda', () => {
  const note = (at: string, text: string, answers: (string | null)[]) => ({
    at,
    text,
    thread: [{ kind: 'questions' as const, at: '2026-12-01 09:00Z', text: 'q' }, ...answers.map((a) => ({ kind: 'answer' as const, at: a, text: 'a' }))],
  })

  it('lists notes whose newest answer came since he last talked, newest first, and leaves the rest out', () => {
    const a = agendaOf(
      ['kit'],
      [],
      '2026-12-07T00:00:00Z',
      [],
      [
        note('2026-12-06 10:00Z', 'Question for the coding agent: what do others charge?', ['2026-12-07 09:00Z']),
        note('2026-12-06 11:00Z', 'answered before he last talked', ['2026-12-06 12:00Z']),
        note('2026-12-06 12:00Z', 'answered twice, last time today', ['2026-12-06 13:00Z', '2026-12-07 10:00Z']),
        note('2026-12-06 13:00Z', 'not answered yet', []),
        note('2026-12-06 14:00Z', 'an answer with no time', [null]),
      ],
    )
    expect(a.answered).toEqual([
      'note 2026-12-06 12:00Z: answered “answered twice, last time today”',
      'note 2026-12-06 10:00Z: answered “Question for the coding agent: what do others charge?”',
    ])
    expect(isEmpty(a)).toBe(false)
  })

  it('cuts a long note to AGENDA_NOTE_CHARS and names the answers in the opening, so show_note can fetch them', () => {
    const long = 'x'.repeat(AGENDA_NOTE_CHARS + 20)
    const a = agendaOf(['kit'], [], null, [], [note('2026-12-06 10:00Z', long, ['2026-12-07 09:00Z'])])
    expect(a.answered).toEqual([`note 2026-12-06 10:00Z: answered “${'x'.repeat(AGENDA_NOTE_CHARS)}…”`])
    expect(openingLine(a)).toMatch(/^Some background work came back too\./)
    expect(agendaText('kit', a)).toMatch(/Background work that came back:\n- note 2026-12-06 10:00Z: answered/)
    expect(openingTell('kit', 'x', null)).toMatch(/Answered notes show with show_note by their time/)
    expect(openingLine(agendaOf(['kit'], [], null, [{ id: 'B', title: 't' }]))).not.toMatch(/background work/)
  })
})

// His kit#1003 19:35Z note: "maybe the links and the quoted names aren't important. Maybe just the direct question".
describe('quickLine', () => {
  it('is what the item asks, and nothing else', () => {
    expect(quickLine({ title: 'Notifications is his alone' }, 'Approve to keep this reading.')).toBe('Approve to keep this reading.')
  })

  it('asks whether to keep a proposal that asks nothing in words', () => {
    expect(quickLine({ title: 'Runs show as dots' }, null)).toBe('Keep this: “Runs show as dots”?')
  })
})
