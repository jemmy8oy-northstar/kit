import { describe, expect, it } from 'vitest'
import { AGENDA_MAX, AGENDA_NOTE_CHARS, agendaOf, isEmpty, nextLine, openingLine, openingTell } from './agenda'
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

  it('lists at most AGENDA_MAX worked items and counts the rest, so the opening stays small', () => {
    const runs = Array.from({ length: AGENDA_MAX + 3 }, (_, i) => run({ workItem: `w${i}`, ended: `2026-12-07T10:0${i}:00Z` }))
    const line = openingLine('kit', agendaOf(['kit'], runs, null, []), null)
    expect(line).toMatch(/^Since we last talked I worked on 8 items in kit:/)
    expect(line).toMatch(/- and 3 more/)
    expect(line).not.toMatch(/- w0:/)
  })

  // His kit#1003 note (2026-12-08): the first message is Kit's, preloaded, with the tickets linked in it.
  it('opens as a teammate with no model call: the first question with what it asks, then what to discuss next', () => {
    const waiting = [{ id: 'B-1', title: 'One' }, { id: 'B-2', title: 'Two' }, { id: 'B-3', title: 'Three' }]
    const line = openingLine('kit', agendaOf(['kit'], [], null, waiting), 'Approve to keep this reading.')
    expect(line).toBe(
      ['I have 3 questions for you. First, B-1 “One”: Approve to keep this reading.', 'After that I\'d suggest B-2 “Two”.', 'Or tell me what you had in mind instead.'].join('\n'),
    )
    expect(openingLine('kit', agendaOf(['kit'], [], null, waiting.slice(0, 1)), null)).toMatch(/^I have one question for you\. First, B-1 “One”\.\n/)
    expect(openingLine('kit', agendaOf(['kit'], [run({})], null, []), null)).toMatch(/Nothing is waiting on you in kit\./)
  })

  it('tells the agent the line it opened with, so it carries on rather than opening again', () => {
    const tell = openingTell('kit', 'I have one question for you.', '2026-12-07T09:30:00Z')
    expect(tell).toMatch(/^\[Kit opened Chat v2 on kit for him with this message, from its agenda since he last talked here \(2026-12-07 09:30Z\)/)
    expect(tell).toMatch(/act on no item until he answers:\]\nI have one question for you\.$/)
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
    expect(openingLine('kit', a, null)).toMatch(/Background work came back on 1 note:\n- note 2026-12-06 10:00Z: answered/)
    expect(openingTell('kit', 'x', null)).toMatch(/Answered notes show with show_note by their time/)
    expect(openingLine('kit', agendaOf(['kit'], [], null, [{ id: 'B', title: 't' }]), null)).not.toMatch(/Background work/)
  })
})

// His kit#1003 13:40Z note: after one item, Kit guides him to the next in its own words.
describe('nextLine', () => {
  it('names the item, what it asks and how many are left, and offers the ways to answer', () => {
    const line = nextLine({ id: 'BEH-NAV-5', title: 'Notifications is his alone' }, 'Approve to keep this reading.', 3)
    expect(line).toBe('Next, one of 3 left: BEH-NAV-5 “Notifications is his alone”. Approve to keep this reading.\nApprove it, tell me what is true instead, or ask me about it.')
  })

  it('says when it is the last one, and ends the title cleanly when nothing is asked', () => {
    expect(nextLine({ id: 'A-1', title: 't' }, null, 1)).toMatch(/^Last one: A-1 “t”\.\n/)
  })
})
