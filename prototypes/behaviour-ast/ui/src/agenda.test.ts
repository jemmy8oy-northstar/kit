import { describe, expect, it } from 'vitest'
import { AGENDA_MAX, AGENDA_NOTE_CHARS, agendaOf, agendaText, isEmpty, modeSaid, openingLine, openingTell, optionLabel, QUICK_CHARS, quickAsk, quickLine, sameAsks } from './agenda'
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

// His kit#1003 2026-12-10 18:53Z note: "atm it is very verbose context and choice all mashed together. A succinct
// context followed by multiple choice buttons would be incredible". The notes below are Kit's own, from kit dev.
describe('BEH-CHATV2-3: a review note is put to him as a short context and its choices', () => {
  const NAV = 'conflict with BEH-NAV-4 (kit.beh): built as the menu reading (top-bar-inbox-and-menu): the top bar holds the Inbox and a menu, and this page keeps its URL and is listed in the menu. Approve to keep this reading; deny to say which pages the top bar keeps, and I rebuild to that'
  const ORCH = 'conflict between this card\'s second assumption and BEH-ORCH-3 and BEH-ORCH-14 in kit-ui.beh: those keep one live run per project, so a triage waits while a build on its project runs. Built the one-run-per-project reading, which is what runs live; the slow-stage clause is not built and not tested. Approve to keep that; deny to say this card is right and I will rebuild triage to start beside a running build'
  const UI6 = 'conflict with BEH-ORCH-16 (built, slice 4), which lists every blocked ticket first across the whole Tickets section; this card builds priority first, blocked within one priority, per state column. Approve to keep this reading; deny to say which is true and I rebuild to it'

  it('leads with what was built, without the conflict ahead of it or the asides in brackets, and asks to keep it', () => {
    expect(quickAsk(NAV)).toEqual({
      text: 'Built as the menu reading: the top bar holds the Inbox and a menu, and this page keeps its URL and is listed in the menu. Keep it that way?',
      keep: 'keep this reading',
      change: 'say which pages the top bar keeps',
    })
    expect(quickAsk(ORCH).text).toBe('Built the one-run-per-project reading, which is what runs live; the slow-stage clause is not built and not tested. Keep it that way?')
    expect(quickAsk(ORCH).change).toBe('say this card is right')
  })

  it('keeps the whole context when nothing says what was built, and never the "Approve to" prose', () => {
    const { text, keep, change } = quickAsk(UI6)
    expect(text).toBe('Conflict with BEH-ORCH-16, which lists every blocked ticket first across the whole Tickets section; this card builds priority first, blocked within one priority, per state column. Keep it that way?')
    expect(text).not.toMatch(/Approve to|deny to|\(/)
    expect([keep, change]).toEqual(['keep this reading', 'say which is true'])
  })

  it('a note of another shape is its own words, with no choices of its own', () => {
    expect(quickAsk('Which colour?')).toEqual({ text: 'Which colour?', keep: null, change: null })
    expect(quickAsk('restate this card (kit-ui.beh) when/then')).toEqual({ text: 'Restate this card when/then.', keep: null, change: null })
  })

  it('a long context is cut at a clause, under the limit', () => {
    const long = `Built ${'a very long reading of it, '.repeat(12)}end. Approve to keep it; deny to say not`
    const { text } = quickAsk(long)
    expect(text.length).toBeLessThanOrEqual(QUICK_CHARS + ' Keep it that way?'.length + 1)
    expect(text).toMatch(/ Keep it that way\?$/)
  })
})

// His kit#1003 2026-12-11 07:55Z note: "Rather than generic options the options could be the implementation suggestions".
describe('BEH-CHATV2-3: a choice that names an implementation is its own button', () => {
  it('names the reading when the note does', () => {
    expect(optionLabel('keep the Inbox button in the top bar', 'keep')).toBe('Keep the Inbox button in the top bar')
    expect(optionLabel('say the Inbox leaves the top bar', 'change')).toBe('The Inbox leaves the top bar')
    expect(optionLabel('say that triage starts beside a running build.', 'change')).toBe('Triage starts beside a running build')
  })

  it('leaves the generic label when the words name nothing, ask him back, or are too long for a button', () => {
    for (const keep of ['keep this reading', 'keep it', 'keep that', 'Keep it that way', 'keep this one', 'keep the current reading', 'keep this as it is', 'proceed', 'settle it'])
      expect(optionLabel(keep, 'keep')).toBeNull()
    for (const change of ['say which pages the top bar keeps', 'say which is true', 'say not', 'say this card is right', 'say what it should be', 'tell me which pages stay', 'ask what it should be', ''])
      expect(optionLabel(change, 'change')).toBeNull()
    expect(optionLabel(null, 'change')).toBeNull()
    expect(optionLabel(`say ${'the Inbox moves '.repeat(6)}`, 'change')).toBeNull()
  })
})

describe('BEH-CHATV2-3: cards asking one decision in the same words are one question', () => {
  it('groups word-for-word notes, and leaves apart notes that only differ or have none', () => {
    const cards = [
      { key: 'a', note: 'same' },
      { key: 'b', note: 'same' },
      { key: 'c', note: 'other, naming a' },
      { key: 'd', note: null },
      { key: 'e', note: null },
    ]
    const g = sameAsks(cards)
    expect(g.get('a')!.map((c) => c.key)).toEqual(['a', 'b'])
    expect(g.get('b')!.map((c) => c.key)).toEqual(['a', 'b'])
    expect(g.get('c')!.map((c) => c.key)).toEqual(['c'])
    expect(g.get('d')!.map((c) => c.key)).toEqual(['d'])
  })

  it('never groups the same words across projects, so an answer in one never writes to another', () => {
    const g = sameAsks([
      { key: 'a', note: 'same', scope: 'kit' },
      { key: 'b', note: 'same', scope: 'tracks' },
      { key: 'c', note: 'same', scope: 'kit' },
    ])
    expect(g.get('a')!.map((c) => c.key)).toEqual(['a', 'c'])
    expect(g.get('b')!.map((c) => c.key)).toEqual(['b'])
  })
})

// His kit#1003 19:00Z screenshot: "Got time for some longer ones" was typed, and the agent asked what was on his mind.
describe('BEH-CHATV2-3: a short message that picks how to go through the items picks it', () => {
  it.each([
    ['Got time for some longer ones', 'talk'],
    ['talk some through', 'talk'],
    ['run through quick ones', 'quick'],
    ['just the quick ones please', 'quick'],
  ])('%s', (said, mode) => expect(modeSaid(said)).toBe(mode))

  it('anything else goes to the agent', () => {
    expect(modeSaid('Thought?')).toBeNull()
    expect(modeSaid('No I kind of feel like building can happen whilst triaging is taking place, longer runs are fine')).toBeNull()
  })

  // A blind review of kit#1041: a word anywhere in a short answer hijacked it, so "Change it" lost his reply.
  it.each([
    'keep the quick add button',
    'I need more time to think',
    'make it a quick action',
    'talk it through',
    'longer runs are fine',
  ])('an answer that only uses the word is not a mode: %s', (said) => expect(modeSaid(said)).toBeNull())

  it.each([
    ['quick', 'quick'],
    ['Longer.', 'talk'],
    ["I've got more time today", 'talk'],
    ['easy ones first', 'quick'],
  ])('a mode said alone or about the items still is: %s', (said, mode) => expect(modeSaid(said)).toBe(mode))
})
