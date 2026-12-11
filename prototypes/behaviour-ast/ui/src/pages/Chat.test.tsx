import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import Chat from './Chat'
import { named, splitIds, toMessages, type Line } from '../chat'
import type { AgentRun, Behaviour } from '../api/types'
import { columnOf, COLUMN_TITLE } from '../board'

function beh(id: string, over: Partial<Behaviour> = {}): Behaviour {
  return {
    id,
    title: `title of ${id}`,
    actor: 'engineer',
    steps: [],
    open: [],
    filled: [],
    source: { origin: 'defined', ref: null },
    review: { state: 'approved', note: null },
    asks: null,
    pending: false,
    layer: 'ui',
    at: 'x.beh:1',
    in: [],
    ...over,
  }
}

// alpha has two items waiting on him; beta has none.
const details: Record<string, Behaviour[]> = {
  alpha: [
    beh('A-ASK', { review: { state: 'requested', note: 'Which colour?' }, priority: 1 }),
    beh('A-NEEDS', { pending: true, needsContext: 'Add the API key', priority: 2 }),
  ],
  beta: [beh('B-DONE')],
}

/** What GET .../notes answers: the notes an undo looks through. */
let notesNow: { at: string; kind: string; behaviour: string | null; resolves: null; text: string; from?: string; thread?: { kind: string; at: string | null; text: string }[] }[] = []

/** Every POST the page made, as [path, body]. */
let posts: [string, { behaviour?: string; messages?: { from: string; text: string }[]; text?: string; from?: string }][] = []
// A POST to a path this matches is refused 403, as a write the server will not make.
let refuse: RegExp | null = null
// What GET /api/runs answers (BEH-CHATV2-2); null is refused, as for a session that may not read runs.
let runsNow: Partial<AgentRun>[] | null = []

function mockApi(
  triage: unknown = { configured: true, model: 'claude-haiku-5-5', remaining: 9 },
  chat?: () => { ok: boolean; status: number; body: unknown } | Promise<{ ok: boolean; status: number; body: unknown }>,
  projects: Record<string, Behaviour[]> = details,
  // An app's `# kit:project` line, for apps grouped into one project (BEH-CHAT-11).
  groups: Record<string, string> = {},
) {
  posts = []
  refuse = null
  notesNow = []
  runsNow = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (path: string, init?: { method?: string; body?: string }) => {
      const ok = { ok: true, status: 200, statusText: 'OK' }
      if (init?.method === 'POST') {
        posts.push([path, JSON.parse(init.body ?? 'null')])
        if (path.endsWith('/chat')) {
          const r = (await chat?.()) ?? { ok: true, status: 200, body: { reply: `reply ${posts.filter(([p]) => p.endsWith('/chat')).length}`, remaining: 8 } }
          return { ok: r.ok, status: r.status, statusText: 'x', json: async () => r.body }
        }
        if (refuse?.test(path)) return { ok: false, status: 403, statusText: 'Forbidden', json: async () => ({ error: 'forbidden', reason: 'not yours to write' }) }
        return { ...ok, json: async () => ({ ok: true }) }
      }
      if (path.endsWith('/api/triage')) return { ...ok, json: async () => triage }
      if (path.endsWith('/api/runs')) return runsNow === null ? { ok: false, status: 403, statusText: 'Forbidden', json: async () => ({}) } : { ...ok, json: async () => ({ capUsd: 1, runs: runsNow }) }
      const rest = decodeURIComponent(path.split('/api/projects/')[1] ?? '')
      if (path.endsWith('/api/session')) return { ...ok, json: async () => ({ required: false, signedIn: true }) }
      if (rest.endsWith('/history')) return { ...ok, json: async () => ({ history: 'none', reason: 'no git', completed: [], added: [] }) }
      if (rest.endsWith('/notes')) return { ...ok, json: async () => ({ notes: notesNow }) }
      if (rest.endsWith('/schedule')) return { ...ok, json: async () => ({ scheduled: [], backlog: [] }) }
      return { ...ok, json: async () => (rest ? { app: rest, behaviours: projects[rest] } : { projects: Object.keys(projects).map((app) => ({ app, goal: 'maintained', ...(groups[app] ? { project: groups[app] } : {}) })) }) }
    }),
  )
}

async function open(v2 = false) {
  render(
    <MemoryRouter>
      <Chat v2={v2} />
    </MemoryRouter>,
  )
  await screen.findByTestId('chat')
}

const box = () => screen.getByLabelText('Message the spec agent') as HTMLTextAreaElement

async function say(text: string, reply: string | RegExp) {
  fireEvent.change(box(), { target: { value: text } })
  fireEvent.click(screen.getByRole('button', { name: 'Send' }))
  await screen.findByText(reply)
}

/** Kit's line whose whole text matches: an item id inside it is a link (BEH-CHAT-15), so its text is in pieces. */
const kitLine = (re: RegExp) =>
  waitFor(() => {
    const line = [...document.querySelectorAll<HTMLElement>('li[data-from="kit"] .chat-bubble')].find((b) => re.test(b.textContent ?? ''))
    if (!line) throw new Error(`no Kit line matches ${re}`)
    return line
  })

const chats = () => posts.filter(([p]) => p.endsWith('/chat'))
const order = () => [...screen.getByLabelText('Messages').querySelectorAll('li[data-from]')].map((li) => li.getAttribute('data-from'))
const inHandId = () => screen.getByTestId('chat-in-hand').querySelector('.id')!.textContent!

afterEach(() => vi.unstubAllGlobals())

describe('BEH-CHAT-1: a Chat page talks about one project at a time', () => {
  it('is not offered when the spec agent is off', async () => {
    mockApi({ configured: false, model: null, remaining: null })
    render(
      <MemoryRouter>
        <Chat />
      </MemoryRouter>,
    )
    await screen.findByTestId('chat-off')
    expect(screen.queryByTestId('chat')).toBeNull()
  })

  it('opens on the project of the top item, and a project change says so, keeps the history, and tells the agent once', async () => {
    mockApi()
    await open()
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('alpha')

    await say('hello', 'reply 1')
    expect(chats()[0][0]).toBe('/api/projects/alpha/chat')
    const first = '[Now talking about alpha] [In view now: A-ASK "title of A-ASK", asking: Which colour?] hello'
    expect(chats()[0][1].messages).toEqual([{ from: 'user', text: first }])

    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    expect(screen.getByText('Now talking about beta.')).toBeTruthy()
    await say('and here?', 'reply 2')
    await say('more', 'reply 3')

    expect(chats()[1][0]).toBe('/api/projects/beta/chat')
    expect(chats()[2][1].messages).toEqual([
      { from: 'user', text: first },
      { from: 'agent', text: 'reply 1' },
      { from: 'user', text: '[Now talking about beta] and here?' },
      { from: 'agent', text: 'reply 2' },
      { from: 'user', text: 'more' },
    ])
    expect(screen.getByText(/8 replies left today/)).toBeTruthy()
  })

  it('naming another project in a message moves the chat there before it is sent', async () => {
    mockApi()
    await open()
    await say('what does beta still need?', 'reply 1')

    expect(screen.getByText('Now talking about beta, as you named it.')).toBeTruthy()
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('beta')
    expect(chats()[0][0]).toBe('/api/projects/beta/chat')
    // alpha's item was already in the thread, so the agent is told it was in view; but it is not this turn's item.
    expect(chats()[0][1].messages).toEqual([
      { from: 'user', text: '[Now talking about beta] [In view now: A-ASK "title of A-ASK", asking: Which colour?] what does beta still need?' },
    ])
    expect(chats()[0][1].behaviour).toBeUndefined()

    await say('ok', 'reply 2')
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: 'ok' })
  })

  it('a message that moves the chat by naming a project is not the answer to the item waiting there', async () => {
    mockApi(undefined, undefined, { ...details, beta: [beh('B-ASK', { review: { state: 'requested', note: 'Which font?' } })] })
    await open()
    expect(inHandId()).toBe('A-ASK')
    await say('same as we did in beta', 'reply 1')

    expect(inHandId()).toBe('B-ASK')
    // He had not seen beta's item when he wrote it, so it did not go with the turn; it follows the reply.
    expect(chats()[0][1].behaviour).toBeUndefined()
    await waitFor(() => expect(order()).toEqual(['item', 'switch', 'user', 'agent', 'item']))

    await say('serif', 'reply 2')
    expect(chats()[1][1].behaviour).toBe('B-ASK')
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: '[In view now: B-ASK "title of B-ASK", asking: Which font?] serif' })
  })

  it('reads a project from a message only when it names one other project, and not the current one', () => {
    const apps = [
      { app: 'kit', project: 'kit' },
      { app: 'kit-ui', project: 'kit' },
      { app: 'tracks', project: 'tracks' },
      { app: 'snip-it', project: 'snip-it' },
    ]
    expect(named('how is Tracks syncing?', apps, 'kit-ui')).toBe('tracks')
    expect(named('add a page to snip-it', apps, 'tracks')).toBe('snip-it')
    // "kit" in a kit-ui chat names its own project, so the chat stays where it is.
    expect(named('kit should show costs', apps, 'kit-ui')).toBeNull()
    expect(named('compare tracks with snip-it', apps, 'kit-ui')).toBeNull()
    expect(named('tracks and kit-ui both', apps, 'kit-ui')).toBeNull()
    // A name inside another word, or a hyphenated one, is not a mention.
    expect(named('the kitchen sink', apps, 'tracks')).toBeNull()
    expect(named('snip-it-two', apps, 'tracks')).toBeNull()
    expect(named('nothing here', apps, 'tracks')).toBeNull()
  })

  it('keeps a long chat inside the server limits, starting and ending with his', () => {
    const lines: Line[] = [{ from: 'switch', app: 'alpha' }]
    for (let i = 0; i < 30; i++)
      lines.push({ from: 'user', text: `q${i}`, sent: `q${i}`, app: 'alpha', item: null }, { from: 'agent', text: 'x'.repeat(5000), app: 'alpha', item: null })
    lines.push({ from: 'user', text: 'last', sent: 'last', app: 'alpha', item: null })

    const sent = toMessages(lines)
    expect(sent).toHaveLength(39)
    expect(sent[0].from).toBe('user')
    expect(sent.at(-1)).toEqual({ from: 'user', text: 'last' })
    expect(Math.max(...sent.map((m) => m.text.length))).toBe(4000)
  })

  it('BEH-CHATV2-6: a long v2 chat folds what no longer fits into one turn of his, carrying its agenda and its notes', () => {
    const undone = { from: 'kit' as const, text: 'x', tell: '[Kit saved a note: taken back]', undone: true }
    const lines: Line[] = [
      { from: 'kit', text: 'I have one question for you.', tell: '[Kit opened Chat v2 on alpha for him with this message, from its agenda: A-ASK]', opens: true },
      { from: 'user', text: 'hi', sent: 'hi', app: 'alpha', item: null },
      { from: 'agent', text: 'hello', app: 'alpha', item: null },
      { from: 'kit', text: 'x', tell: '[Kit saved a note: dots for runs]' },
      undone,
      { from: 'kit', text: 'x', tell: '[Kit asked the coding agent: what do others charge?]' },
      { from: 'kit', text: 'x', tell: '[He approved A-ASK]' },
    ]
    for (let i = 0; i < 30; i++)
      lines.push({ from: 'user', text: `q${i}`, sent: `q${i}`, app: 'alpha', item: null }, { from: 'agent', text: `a${i}`, app: 'alpha', item: null })
    lines.push({ from: 'user', text: 'last', sent: 'last', app: 'alpha', item: null })

    const sent = toMessages(lines, true)
    expect(sent).toHaveLength(39)
    expect(sent.map((m) => m.from)).toEqual(sent.map((_, i) => (i % 2 ? 'agent' : 'user')))
    expect(sent.at(-1)).toEqual({ from: 'user', text: 'last' })
    const fold = sent[0].text
    expect(fold).toMatch(/^\[25 earlier turns of this chat are folded away/)
    expect(fold).toMatch(/The agenda the chat opened on:\n\[Kit opened Chat v2 on alpha for him with this message, from its agenda: A-ASK\]/)
    expect(fold).toMatch(/\[Kit saved a note: dots for runs\]/)
    expect(fold).toMatch(/\[Kit asked the coding agent: what do others charge\?\]/)
    expect(fold).not.toMatch(/taken back|He approved/)
    expect(fold.length).toBeLessThanOrEqual(4000)

    // Short, or not v2: nothing is folded, and v1 keeps its plain window.
    expect(toMessages(lines.slice(0, 9), true)[0]).toEqual({ from: 'user', text: 'hi' })
    expect(toMessages(lines)[0]).toEqual({ from: 'user', text: 'q11' })
  })

  it('BEH-CHATV2-6: a fold that cannot hold every note keeps the newest, within the server\'s limit', () => {
    const lines: Line[] = []
    for (let i = 0; i < 60; i++) {
      lines.push({ from: 'kit', text: 'x', tell: `[Kit saved a note: n${i} ${'y'.repeat(100)}]` })
      lines.push({ from: 'user', text: `q${i}`, sent: `q${i}`, app: 'alpha', item: null }, { from: 'agent', text: `a${i}`, app: 'alpha', item: null })
    }
    lines.push({ from: 'user', text: 'last', sent: 'last', app: 'alpha', item: null })
    const fold = toMessages(lines, true)[0].text
    expect(fold.length).toBeLessThanOrEqual(4000)
    expect(fold).toMatch(/n59 /)
    expect(fold).not.toMatch(/n0 /)
    expect(fold).toMatch(/Saved and started in this chat so far:/)
  })

  it('the project cannot change while a reply is awaited', async () => {
    let answer: (r: { ok: boolean; status: number; body: unknown }) => void = () => {}
    mockApi(undefined, () => new Promise((r) => (answer = r)))
    await open()
    fireEvent.change(box(), { target: { value: 'hello' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))

    await waitFor(() => expect((screen.getByLabelText('Project') as HTMLSelectElement).disabled).toBe(true))
    answer({ ok: true, status: 200, body: { reply: 'done', remaining: 8 } })
    await screen.findByText('done')
    expect((screen.getByLabelText('Project') as HTMLSelectElement).disabled).toBe(false)
  })

  it('Enter sends and Shift+Enter does not', async () => {
    mockApi()
    await open()
    fireEvent.change(box(), { target: { value: 'line one' } })
    fireEvent.keyDown(box(), { key: 'Enter', shiftKey: true })
    expect(chats()).toEqual([])
    fireEvent.keyDown(box(), { key: 'Enter' })
    await screen.findByText('reply 1')
  })

  it('a refused turn shows the reason and puts his message back to retry', async () => {
    mockApi(undefined, () => ({ ok: false, status: 429, body: { error: 'triage-cap-reached', reason: "today's replies are used up" } }))
    await open()
    fireEvent.change(box(), { target: { value: 'hello' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))

    expect((await screen.findByRole('alert')).textContent).toContain("today's replies are used up")
    expect(box().value).toBe('hello')
    expect(screen.queryByText(/^You:/)).toBeNull()
  })
})

describe('BEH-CHAT-2: the chat opens on the top item, with no click to start', () => {
  it('puts the top item and its question in the thread from the start, and opening sends nothing', async () => {
    mockApi()
    await open()
    // His 19:04Z note: in the thread with no message sent; the dock keeps only the title and buttons.
    await waitFor(() => expect(order()).toEqual(['item']))
    expect(screen.getByLabelText('Messages').textContent).toContain('Top of your stack in alpha')
    expect(screen.getAllByText('Which colour?')).toHaveLength(1)
    expect(screen.getByTestId('chat-in-hand').textContent).not.toContain('Which colour?')
    expect(posts).toEqual([])
  })

  it('with nothing waiting in the project, says so and offers the next one elsewhere', async () => {
    mockApi()
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    expect(screen.queryByTestId('chat-in-hand')).toBeNull()
    expect(screen.getByTestId('chat-nothing').textContent).toContain('Nothing is waiting on you in beta')
    // His 17:50Z note: the project comes first, so the preview is not read as being about this one.
    const next = screen.getByRole('button', { name: /next waiting is/ })
    expect(next.textContent).toBe('alpha: next waiting is “title of A-ASK”')
    fireEvent.click(next)
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('alpha')
    expect(screen.getByTestId('chat-in-hand')).toBeTruthy()
    // The item was already in the thread from open and is still the latest, so the switch adds none.
    expect(order()).toEqual(['item', 'switch', 'switch'])
    vi.unstubAllGlobals()
    document.body.innerHTML = ''

    mockApi(undefined, undefined, { beta: [beh('B-DONE')] })
    await open()
    expect(screen.getByTestId('chat-nothing').textContent).not.toContain('next waiting')
  })
})

describe('BEH-NOTE-15: the chat does not show a note\'s origin tag', () => {
  it('CONTROL: an ordinary chat turn shows no "from" tag, even with a note that carries one in the project', async () => {
    mockApi()
    await open()
    notesNow = [{ at: '2026-11-03 13:49Z', kind: 'note', behaviour: 'A-ASK', resolves: null, text: 'Blue.', from: 'chat' }]
    await say('hello', 'reply 1')

    expect(screen.queryByText(/from chat/)).not.toBeInTheDocument()
  })
})

describe('BEH-CHAT-3: an item is answered or marked off from inside the chat', () => {
  it('sends the item in hand with each turn, and the messages carry no post-as-answer buttons', async () => {
    mockApi()
    await open()
    const id = inHandId()

    await say('what is it asking?', 'reply 1')
    expect(chats()[0][1].behaviour).toBe(id)
    // His 19:04Z note: Kit decides what is noted; the per-message buttons are gone.
    expect(screen.queryByRole('button', { name: /Post as my answer|Save as a note/ })).toBeNull()
  })

  it('Approve and Skip mark the item off and bring up the next', async () => {
    mockApi()
    await open()
    const id = inHandId()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    await waitFor(() => expect(inHandId()).not.toBe(id))
    expect(posts.at(-1)?.[0]).toBe(`/api/projects/alpha/behaviours/${id}/review`)

    // His 17:48Z note: "Skip" alone read as dismissing it.
    fireEvent.click(screen.getByRole('button', { name: 'Skip to next item' }))
    expect(screen.queryByTestId('chat-in-hand')).toBeNull()
  })

  it('after he acts on an item, Kit says so in the chat and offers what comes next, and the agent is told', async () => {
    mockApi()
    await open()
    const first = inHandId()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    const kit = await kitLine(/^Approved “.*”\. Reply to answer the next item, or we can define new spec or discuss alpha\.$/)
    expect(kit.closest('li')!.getAttribute('data-from')).toBe('kit')
    // The next item comes into the thread one effect after Kit's line; skipping before it lands can put Kit's
    // second line ahead of it (flaked 1 in 2 under load, 2026-11-07).
    await waitFor(() => expect(order()).toEqual(['item', 'kit', 'item']))

    fireEvent.click(screen.getByRole('button', { name: 'Skip to next item' }))
    await kitLine(/^Skipped for now: “.*”\. That was the last item waiting on you\. We can define new spec or discuss alpha\.$/)
    // The item that came up after Approve is in the thread right after Kit's line.
    expect(order()).toEqual(['item', 'kit', 'item', 'kit'])

    await say('ok, what next?', 'reply 1')
    const second = chats()[0][1].messages!.at(-1)!.text
    // Told in the order he saw it: the item, what he did to it, the next item, what he did to that.
    expect(second).toMatch(
      new RegExp(`^\\[Now talking about alpha\\] \\[In view now: ${first} .*\\] \\[He approved ${first}\\] \\[In view now: A-NEEDS .*\\] \\[He skipped, for now,`),
    )
    expect(second.endsWith(' ok, what next?')).toBe(true)
  })

  it('the item is in the thread before he replies, and the agent reads it there with his next message', async () => {
    mockApi()
    await open()
    const id = inHandId()
    expect(screen.getAllByText('Top of your stack in alpha')).toHaveLength(1)

    await say('which colours are there?', 'reply 1')
    expect(order()).toEqual(['item', 'user', 'agent'])
    expect(screen.getAllByText('Which colour?')).toHaveLength(1)
    expect(chats()[0][1].messages).toEqual([
      { from: 'user', text: `[Now talking about alpha] [In view now: ${id} "title of ${id}", asking: Which colour?] which colours are there?` },
    ])

    await say('blue', 'reply 2')
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: 'blue' })
    expect(screen.getAllByText('Top of your stack in alpha')).toHaveLength(1)
  })

  it('a project switch puts the new project item in the thread after the switch line', async () => {
    mockApi(undefined, undefined, { ...details, beta: [beh('B-ASK', { review: { state: 'requested', note: 'Which font?' } })] })
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    expect(order()).toEqual(['item', 'switch', 'item'])
  })

  it('"Ask Kit to note this chat" sends the canned message as an ordinary turn, once there is something to note', async () => {
    mockApi()
    await open()
    const ask = screen.getByRole('button', { name: 'Ask Kit to note this chat' })
    expect(ask).toHaveProperty('disabled', true)
    await say('blue is the one', 'reply 1')
    fireEvent.click(screen.getByRole('button', { name: 'Ask Kit to note this chat' }))
    await screen.findByText('reply 2')
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: 'Please add what we have agreed in this chat as a note on alpha.' })
  })
})

describe('BEH-CHAT-7: help, with no model call', () => {
  it('the "What can Kit do?" header button puts the help line in the thread with no model call', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'What can Kit do?' }))
    expect(screen.getByText(/this chat changes no code/)).toBeTruthy()
    // The help line says what it cannot do, and offers the note route for it.
    expect(screen.getByText(/cannot reorder, pause, schedule or change the priority of items, or edit the spec/)).toBeTruthy()
    expect(chats()).toEqual([])
  })

  it('a message that is just help or /help puts the help line in the thread with no model call, and the agent is not told', async () => {
    mockApi()
    await open()

    fireEvent.change(box(), { target: { value: ' /Help ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    expect(screen.getAllByText(/this chat changes no code/)).toHaveLength(1)
    expect(order()).toEqual(['item', 'user', 'kit'])
    expect(box().value).toBe('')

    fireEvent.change(box(), { target: { value: 'help' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    expect(screen.getAllByText(/this chat changes no code/)).toHaveLength(2)
    expect(order()).toEqual(['item', 'user', 'kit', 'user', 'kit'])
    expect(chats()).toEqual([])
    // Not a message to the agent: the next real one still carries the item it has not been told of.
    await say('hello', 'reply 1')
    expect(chats()[0][1].messages).toEqual([
      { from: 'user', text: '[Now talking about alpha] [In view now: A-ASK "title of A-ASK", asking: Which colour?] hello' },
    ])
  })

  it('the help line lists what Kit can do and what it cannot', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'What can Kit do?' }))
    const line = screen.getByText(/this chat changes no code/).textContent ?? ''
    expect(line).toContain('Kit can: approve, deny (with what is true instead) or answer the top item')
    expect(line).toContain('undo the last thing done to an item')
    expect(line).toContain('show an item again')
    expect(line).toContain('save a note for the coding agent')
    expect(line).toContain('put a technical question to the coding agent')
    expect(line).toContain('read whole spec cards')
    expect(line).toContain('Kit cannot reorder, pause, schedule or change the priority of items, or edit the spec')
    expect(line).toContain('it leaves a note and the coding agent makes the change')
  })

  it('asked for a change Kit cannot make, it leaves a note for the coding agent and does not post an answer', async () => {
    mockApi(undefined, () => ({
      ok: true,
      status: 200,
      body: { reply: 'I have left that with the coding agent.', remaining: 8, action: { kind: 'note', text: 'Move BEH-A-1 to the top of the schedule.' } },
    }))
    await open()
    await say('put BEH-A-1 first', 'I have left that with the coding agent.')
    await waitFor(() => expect(posts.at(-1)).toEqual([expect.stringMatching(/\/notes$/), { text: 'Move BEH-A-1 to the top of the schedule.', from: 'chat' }]))
    await screen.findByText(/^Saved as a note on /)
    // Only the chat turn and the note: nothing was approved, denied, answered or reordered.
    expect(posts.map(([p]) => p.replace(/^.*\/api\/projects\/[^/]+/, '')).sort()).toEqual(['/chat', '/notes'].sort())
  })
})

describe('BEH-CHAT-6: the chat agent acts on the item itself, and he can undo it', () => {
  const acting = (action: unknown, reply = 'Done it.') => () => ({ ok: true, status: 200, body: { reply, remaining: 8, action } })

  it('approves the item when the agent asks to, says so with an Undo, and the undo puts the review back', async () => {
    mockApi(undefined, acting({ kind: 'approve', text: null }, 'Approved it.'))
    await open()
    expect(inHandId()).toBe('A-ASK')
    await say('yes, approve it', 'Approved it.')

    await waitFor(() => expect(posts.at(-1)).toEqual(['/api/projects/alpha/behaviours/A-ASK/review', { state: 'approved', note: null }]))
    const kit = await kitLine(/^Approved “title of A-ASK”\./)
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))

    fireEvent.click(kit.closest('li')!.querySelector('button')!)
    await kitLine(/^Undone: Approved “title of A-ASK”\.$/)
    expect(posts.at(-1)).toEqual(['/api/projects/alpha/behaviours/A-ASK/review', { state: 'requested', note: 'Which colour?' }])
    expect(inHandId()).toBe('A-ASK')
    expect(screen.getByRole('button', { name: 'Undone' })).toHaveProperty('disabled', true)
  })

  it('denies and answers with his words, and an undone answer is dismissed from the notes', async () => {
    mockApi(undefined, acting({ kind: 'answer', text: 'Blue.' }))
    await open()
    await say('blue', 'Done it.')
    await waitFor(() => expect(posts.at(-1)).toEqual(['/api/projects/alpha/notes', { text: 'Blue.', behaviour: 'A-ASK', from: 'chat' }]))

    notesNow = [
      { at: '2026-11-02 18:00Z', kind: 'note', behaviour: 'A-ASK', resolves: null, text: 'Blue.' },
      { at: '2026-11-02 18:01Z', kind: 'note', behaviour: null, resolves: null, text: 'Blue.' },
    ]
    const kit = await kitLine(/^Your answer is posted on “title of A-ASK”: “Blue\.”\./)
    fireEvent.click(kit.closest('li')!.querySelector('button')!)
    await kitLine(/^Undone: Your answer is posted on/)
    expect(posts.at(-1)).toEqual(['/api/projects/alpha/notes/dismiss', { index: 0, at: '2026-11-02 18:00Z' }])
    vi.unstubAllGlobals()
    document.body.innerHTML = ''

    mockApi(undefined, acting({ kind: 'deny', text: 'It should be green.' }))
    await open()
    await say('no, green', 'Done it.')
    await waitFor(() =>
      expect(posts.at(-1)).toEqual(['/api/projects/alpha/behaviours/A-ASK/review', { state: 'denied', note: 'It should be green.' }]),
    )
    await kitLine(/^Denied, with your correction: “title of A-ASK”\./)
  })

  it('a refused write says so in the thread and tells the agent, so its words do not stand alone', async () => {
    let turn = 0
    mockApi(undefined, () => (++turn === 1 ? acting({ kind: 'approve' }, 'Approved it.')() : { ok: true, status: 200, body: { reply: 'reply 2', remaining: 7 } }))
    await open()
    refuse = /\/review$/
    await say('yes, approve it', 'Approved it.')
    expect(await screen.findByText(/^That did not go through, so nothing was done/)).toBeTruthy()
    // The item is still in hand, and his next message tells the agent nothing was done.
    expect(inHandId()).toBe('A-ASK')
    await say('ok', 'reply 2')
    expect(chats()[1][1].messages!.at(-1)!.text).toContain('[Nothing was done: the write was refused]')
  })

  it('asked to undo, the agent undoes the last thing done here, whoever did it', async () => {
    mockApi(undefined, acting({ kind: 'undo', text: null }, 'Undoing that.'))
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))

    await say('wait, undo that', 'Undoing that.')
    await kitLine(/^Undone: Approved “title of A-ASK”\.$/)
    expect(posts.at(-1)).toEqual(['/api/projects/alpha/behaviours/A-ASK/review', { state: 'requested', note: 'Which colour?' }])
    expect(inHandId()).toBe('A-ASK')
  })

  it('while a reply is on its way his buttons on the item wait, so it is never acted on twice', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((r) => (release = r))
    mockApi(undefined, async () => {
      await gate
      return { ok: true, status: 200, body: { reply: 'Approved it.', remaining: 8, action: { kind: 'approve', text: null } } }
    })
    await open()
    fireEvent.change(box(), { target: { value: 'yes' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    // While the reply is on its way, his buttons on the item wait.
    await waitFor(() => expect(screen.getByRole('button', { name: 'Approve' })).toHaveProperty('disabled', true))
    release()
    await screen.findByText('Approved it.')
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))
    expect(posts.filter(([p]) => p.endsWith('/review'))).toHaveLength(1)
  })

  it('asked to show the item again, puts it back in the thread even though it is the latest there', async () => {
    mockApi(undefined, acting({ kind: 'show', text: null }, 'Here it is.'))
    await open()
    await say('what was it asking?', 'Here it is.')
    await waitFor(() => expect(order()).toEqual(['item', 'user', 'agent', 'item']))
    expect(screen.getAllByText('Which colour?')).toHaveLength(2)
    expect(posts.filter(([p]) => !p.endsWith('/chat'))).toEqual([])
  })

  it('asked to show with nothing in hand, says so', async () => {
    mockApi(undefined, acting({ kind: 'show', text: null }, 'Here.'))
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    await say('show me the top', 'Here.')
    expect(screen.getByText('Nothing is in hand to show.')).toBeTruthy()
  })

  it('saves a note on the project with no behaviour, even with no item in hand, and Undo dismisses that note', async () => {
    mockApi(undefined, acting({ kind: 'note', text: 'The board needs a done column.' }, 'Noted.'))
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    await say('please note that', 'Noted.')
    await waitFor(() => expect(posts.at(-1)).toEqual(['/api/projects/beta/notes', { text: 'The board needs a done column.', from: 'chat' }]))
    const kit = await screen.findByText('Saved as a note on beta: “The board needs a done column.”')

    notesNow = [
      { at: '2026-11-02 18:00Z', kind: 'note', behaviour: null, resolves: null, text: 'The board needs a done column.' },
      { at: '2026-11-02 18:01Z', kind: 'note', behaviour: 'B-DONE', resolves: null, text: 'The board needs a done column.' },
    ]
    fireEvent.click(kit.closest('li')!.querySelector('button')!)
    await screen.findByText(/^Undone: Saved as a note on beta/)
    // The newest with the same words is one on an item; only the project note is the one to dismiss.
    expect(posts.at(-1)).toEqual(['/api/projects/beta/notes/dismiss', { index: 0, at: '2026-11-02 18:00Z' }])
  })

  it('says so when there is nothing to undo, and a reply that only acted still takes its turn', async () => {
    mockApi(undefined, acting({ kind: 'undo', text: null }, ''))
    await open()
    await say('undo', 'Done.')
    expect(screen.getByText('There is nothing here to undo.')).toBeTruthy()
    expect(chats()[0][1].messages).toHaveLength(1)
  })
})

describe('BEH-CHAT-9: Show again reposts the item in hand at the foot of the chat', () => {
  it('puts the item at the bottom with no model call, no write and no reply spent', async () => {
    mockApi()
    await open()
    await say('hello', 'reply 1')
    expect(order()).toEqual(['item', 'user', 'agent'])
    expect(chats()).toHaveLength(1)

    fireEvent.click(screen.getByRole('button', { name: 'Show again' }))
    expect(order()).toEqual(['item', 'user', 'agent', 'item'])
    expect(screen.getAllByText('Which colour?')).toHaveLength(2)
    // Nothing was sent: not to the model, not as a write.
    expect(posts).toHaveLength(1)
    expect(screen.getByText(/8 replies left today/)).toBeTruthy()
    // It is still the same item in hand, and it can be shown again.
    expect(inHandId()).toBe('A-ASK')
    fireEvent.click(screen.getByRole('button', { name: 'Show again' }))
    expect(order()).toEqual(['item', 'user', 'agent', 'item', 'item'])
  })

  it('is told to the agent as the item in view, with his next message', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Show again' }))
    await say('ok', 'reply 1')
    expect(chats()[0][1].messages![0].text).toContain('[In view now: A-ASK "title of A-ASK", asking: Which colour?]')
  })

  it('has nothing to show when nothing is in hand', async () => {
    mockApi()
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    expect(screen.queryByRole('button', { name: 'Show again' })).toBeNull()
  })
})

describe('BEH-CHAT-10: the agent proposes answers to a question as tappable options', () => {
  const asking = (options?: string[]) => () => ({ ok: true, status: 200, body: { reply: 'Is that right?', remaining: 8, options } })
  const suggested = () => [...screen.getByLabelText('Suggested answers').querySelectorAll('button')].map((b) => b.textContent)

  it('shows each option as a button under the question, and tapping one sends it as his message', async () => {
    mockApi(undefined, asking(['Yes', 'No, green']))
    await open()
    await say('hello', 'Is that right?')
    expect(suggested()).toEqual(['Yes', 'No, green'])

    fireEvent.click(screen.getByRole('button', { name: 'No, green' }))
    await waitFor(() => expect(chats()).toHaveLength(2))
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: 'No, green' })
    // His tap is a message like any other: it shows as his, and the buttons are gone once it is sent.
    expect(screen.getAllByText('No, green').length).toBeGreaterThan(0)
    await waitFor(() => expect(screen.getAllByText('Is that right?')).toHaveLength(2))
    expect(screen.queryAllByLabelText('Suggested answers')).toHaveLength(1)
  })

  it('leaves typing free, and sending his own words retires the options', async () => {
    mockApi(undefined, asking(['Yes', 'No']))
    await open()
    await say('hello', 'Is that right?')
    expect(box().disabled).toBe(false)
    fireEvent.change(box(), { target: { value: 'not really' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    // Gone as soon as his message is in the thread, before the next reply lands.
    expect(screen.queryByRole('button', { name: 'Yes' })).toBeNull()
    await waitFor(() => expect(chats()).toHaveLength(2))
    expect(chats()[1][1].messages!.at(-1)).toEqual({ from: 'user', text: 'not really' })
    // The next reply offers its own, under it alone.
    await waitFor(() => expect(screen.getAllByText('Is that right?')).toHaveLength(2))
    expect(screen.getAllByLabelText('Suggested answers')).toHaveLength(1)
  })

  it('shows no buttons when the agent proposed none, and stays after the next item comes into the thread', async () => {
    mockApi(undefined, asking(undefined))
    await open()
    await say('hello', 'Is that right?')
    expect(screen.queryByLabelText('Suggested answers')).toBeNull()

    vi.unstubAllGlobals()
    document.body.innerHTML = ''
    mockApi(undefined, asking(['Yes']))
    await open()
    await say('hello', 'Is that right?')
    fireEvent.click(screen.getByRole('button', { name: 'Show again' }))
    expect(suggested()).toEqual(['Yes'])
  })
})

describe('BEH-CHAT-11: one chat covers every app of a project', () => {
  const grouped = {
    kit: [beh('K-ASK', { review: { state: 'requested', note: 'Which font?' }, priority: 2 })],
    'kit-ui': [beh('U-ASK', { review: { state: 'requested', note: 'Which colour?' }, priority: 1 })],
    beta: [beh('B-DONE')],
  }
  const kitGroup = { kit: 'kit', 'kit-ui': 'kit' }
  const choices = () => [...(screen.getByLabelText('Project') as HTMLSelectElement).options].map((o) => o.value)

  it('lists the project once, and takes its apps’ items in turn with no project change, each turn going to the item’s app', async () => {
    mockApi(undefined, undefined, grouped, kitGroup)
    await open()
    expect(choices()).toEqual(['kit', 'beta'])
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('kit')

    const first = inHandId()
    const appOf = (id: string) => (id === 'U-ASK' ? 'kit-ui' : 'kit')
    await say('yes', 'reply 1')
    expect(chats()[0][0]).toBe(`/api/projects/${appOf(first)}/chat`)
    expect(chats()[0][1].behaviour).toBe(first)

    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    await waitFor(() => expect(inHandId()).not.toBe(first))
    const second = inHandId()
    expect(appOf(second)).not.toBe(appOf(first))
    // Still the one chat: the other app's item came up with no project change.
    expect(order()).not.toContain('switch')
    expect(screen.queryByText(/Next up in/)).toBeNull()

    await say('serif', 'reply 2')
    expect(chats()[1][0]).toBe(`/api/projects/${appOf(second)}/chat`)
    expect(chats()[1][1].behaviour).toBe(second)
    // The whole chat goes with it, whichever app the turn is for.
    expect(chats()[1][1].messages).toHaveLength(3)
  })

  it('with nothing in hand it talks to the project’s home app, and naming another of its apps does not move it', async () => {
    mockApi(undefined, undefined, { kit: [beh('K-DONE')], 'kit-ui': [beh('U-DONE')], beta: [beh('B-ASK', { review: { state: 'requested', note: 'Which?' } })] }, kitGroup)
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'kit' } })
    expect(screen.getByText('Now talking about kit.')).toBeTruthy()
    await say('how is the board built?', 'reply 1')
    expect(chats()[0][0]).toBe('/api/projects/kit/chat')

    await say('and the kit-ui chat page?', 'reply 2')
    expect(screen.queryByText(/as you named it/)).toBeNull()
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('kit')
    expect(chats()[1][0]).toBe('/api/projects/kit/chat')
  })

  it('opens on the project of an app named in the link', async () => {
    mockApi(undefined, undefined, grouped, kitGroup)
    render(
      <MemoryRouter initialEntries={['/chat?project=kit-ui']}>
        <Chat />
      </MemoryRouter>,
    )
    await screen.findByTestId('chat')
    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('kit')
  })
})

describe('BEH-CHAT-5: the chat can drop what came before a project change', () => {
  it('after a project change, Forget leaves the earlier turns out of what is sent, and the project is named again', async () => {
    mockApi()
    await open()
    expect(screen.queryByRole('button', { name: /Forget the chat before/ })).toBeNull()
    await say('hello', 'reply 1')
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    // Nothing to forget before the switch had a message behind it; now there is.
    fireEvent.click(screen.getByRole('button', { name: 'Forget the chat before beta' }))
    expect(screen.getByText('The agent no longer sees the chat before this project, so each reply costs less.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: /Forget the chat before/ })).toBeNull()

    await say('and here?', 'reply 2')
    expect(chats()[1][1].messages).toEqual([{ from: 'user', text: '[Now talking about beta] and here?' }])
    // The earlier lines are still on the page.
    expect(screen.getByText('hello')).toBeTruthy()
  })
})

describe('BEH-SPECAGENT-3: a technical question goes to the coding agent', () => {
  it('leaves the question as a note marked for the coding agent, says so, and can be undone', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'I have asked it.', remaining: 8, action: { kind: 'question', text: 'How is the board sorted?' } } }))
    await open()
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    await say('ask the coding agent how the board is sorted', 'I have asked it.')

    await waitFor(() => expect(posts.some(([p]) => p === '/api/projects/beta/notes')).toBe(true))
    const [, note] = posts.find(([p]) => p === '/api/projects/beta/notes')!
    expect(note.text).toBe('Question for the coding agent: How is the board sorted?')
    expect(note.from).toBe('chat') // BEH-NOTE-15
    expect(screen.getByText(/Asked the coding agent on beta: “How is the board sorted\?” It answers when it next works/)).toBeTruthy()

    notesNow = [{ at: '2026-11-03T12:00:00Z', kind: 'note', behaviour: null, resolves: null, text: 'Question for the coding agent: How is the board sorted?' }]
    fireEvent.click(screen.getByRole('button', { name: 'Undo' }))
    await waitFor(() => expect(posts.some(([p]) => p === '/api/projects/beta/notes/dismiss')).toBe(true))
  })
})

describe('BEH-NOTE-14: notes stay alongside the Chat', () => {
  it("links to the project's notes, and follows the project the chat is about", async () => {
    mockApi()
    await open()
    expect(screen.getByRole('link', { name: 'Notes on alpha' })).toHaveAttribute('href', '/projects/alpha?tab=notes')

    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    expect(screen.getByRole('link', { name: 'Notes on beta' })).toHaveAttribute('href', '/projects/beta?tab=notes')
  })
})

describe('BEH-SPECAGENT-1: a user designs their project in a conversation with the spec agent', () => {
  const designs = () => chats().map(([, b]) => (b as { design?: boolean }).design ?? false)

  it('Design this project asks the agent to lead, and every turn on that project stays in design until he stops it', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Design this project' }))
    await screen.findByText('reply 1')

    expect(chats()[0][0]).toBe('/api/projects/alpha/chat')
    expect(chats()[0][1].messages!.at(-1)!.text).toMatch(/Let's design alpha from the start\. Please lead, one topic at a time\.$/)
    expect(screen.getByTestId('chat-designing').textContent).toMatch(/saves each topic you agree as a note/)

    await say('a game for runners', 'reply 2')
    fireEvent.click(screen.getByRole('button', { name: 'Stop designing' }))
    await say('thanks', 'reply 3')
    expect(designs()).toEqual([true, true, false])
  })

  it('design is for the project being designed: a turn about another project is the ordinary chat', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Design this project' }))
    await screen.findByText('reply 1')
    fireEvent.change(screen.getByLabelText('Project'), { target: { value: 'beta' } })
    await say('and beta?', 'reply 2')

    expect(designs()).toEqual([true, false])
    expect(screen.queryByTestId('chat-designing')).toBeNull()
  })

  it('a link with ?project=x&design=1 opens on that project and starts designing it once', async () => {
    mockApi()
    render(
      <MemoryRouter initialEntries={['/chat?project=beta&design=1']}>
        <Chat />
      </MemoryRouter>,
    )
    await screen.findByText('reply 1')

    expect((screen.getByLabelText('Project') as HTMLSelectElement).value).toBe('beta')
    expect(chats()).toHaveLength(1)
    expect(chats()[0][0]).toBe('/api/projects/beta/chat')
    expect(designs()).toEqual([true])
  })

  it('what the agent saves while designing is a note on the project, which the coding agent files as spec', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Saved the vision.', remaining: 8, action: { kind: 'note', text: 'Vision: runners log a run and see their week.' } } }))
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Design this project' }))
    await screen.findByText('Saved the vision.')

    await waitFor(() => expect(posts.some(([p]) => p === '/api/projects/alpha/notes')).toBe(true))
    const [, note] = posts.find(([p]) => p === '/api/projects/alpha/notes')!
    expect(note.text).toBe('Vision: runners log a run and see their week.')
  })
})

describe('BEH-CHAT-12: the agent shows a note in the thread, read-only', () => {
  const showing = (text: string) => () => ({ ok: true, status: 200, body: { reply: 'Here it is.', remaining: 8, action: { kind: 'shownote', text } } })

  it('puts the note found by its item id into the thread with its text, its answer and its origin, and writes nothing', async () => {
    mockApi(undefined, showing('A-ASK'))
    await open()
    notesNow = [
      { at: '2026-11-03 13:49Z', kind: 'note', behaviour: 'A-ASK', resolves: null, text: 'Blue.', from: 'chat', thread: [{ kind: 'answer', at: null, text: 'Green, in the end.' }] },
      { at: '2026-11-03 13:50Z', kind: 'note', behaviour: 'B-DONE', resolves: null, text: 'Not this one.', thread: [] },
    ]
    await say('what did I answer?', 'Here it is.')

    const card = await waitFor(() => {
      const li = screen.getByLabelText('Messages').querySelector('li[data-from="note"]')
      expect(li).not.toBeNull()
      return li!
    })
    expect(card.textContent).toContain('2026-11-03 13:49Z')
    expect(card.textContent).toContain('Blue.')
    expect(card.textContent).toContain('Answer: Green, in the end.')
    expect(card.textContent).toContain('from chat')
    expect(screen.queryByText(/Not this one/)).toBeNull()
    // Read-only: no Undo, and nothing posted but the chat turn.
    expect(card.querySelector('button')).toBeNull()
    expect(posts.filter(([p]) => !p.endsWith('/chat'))).toEqual([])
  })

  it('finds a note by its time, and says so when there is none', async () => {
    mockApi(undefined, showing('2026-11-03 13:50Z'))
    await open()
    notesNow = [{ at: '2026-11-03 13:50Z', kind: 'note', behaviour: null, resolves: null, text: 'Loose thought.', thread: [] }]
    await say('show that note', 'Here it is.')
    await waitFor(() => expect(screen.getByText('Loose thought.')).toBeTruthy())
    expect(screen.queryByText(/from /)).toBeNull()
    vi.unstubAllGlobals()
    document.body.innerHTML = ''

    mockApi(undefined, showing('B-NOPE'))
    await open()
    await say('show it', 'Here it is.')
    expect(await screen.findByText('There is no note on B-NOPE, and none at that time.')).toBeTruthy()
  })
})

describe('BEH-CHAT-13: the line under an answered card quotes the answer in full', () => {
  it('quotes every word of the answer that was posted', async () => {
    const words = 'Blue for the header, green for the buttons, and keep the old logo until the new one is approved.'
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Posted.', remaining: 8, action: { kind: 'answer', text: words } } }))
    await open()
    await say('post that', 'Posted.')
    await kitLine(new RegExp(`^Your answer is posted on “title of A-ASK”: “${words.replace('.', '\\.')}”\\.`))
  })
})

describe('BEH-CHAT-14: the chat has no next-up-in-Kit section', () => {
  it('after an item is dealt with the next one only comes up in the thread, with no Next up line', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    // The in-hand id can change a render before the new item card lands, so wait for both.
    await waitFor(() => {
      expect(inHandId()).toBe('A-NEEDS')
      expect(order()).toEqual(['item', 'kit', 'item'])
    })
    expect(screen.queryByText(/Next up in/i)).toBeNull()
    expect(screen.getByLabelText('Messages').textContent).not.toContain('Next up')
  })
})

describe('BEH-CHAT-15: an item id Kit knows is a link to that item', () => {
  const href = (name: string) => screen.getByRole('link', { name }).getAttribute('href')

  it('links a known id in the agent’s words, and in an action card, and leaves an unknown id as text', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'It builds on A-NEEDS (and B-DONE), not on Z-MADEUP-9.', remaining: 8 } }))
    await open()
    await say('what does it build on?', /not on Z-MADEUP-9\./)

    expect(href('A-NEEDS')).toBe('/projects/alpha/behaviours/A-NEEDS')
    expect(href('B-DONE')).toBe('/projects/beta/behaviours/B-DONE')
    expect(screen.queryByRole('link', { name: 'Z-MADEUP-9' })).toBeNull()
    expect(screen.getByText(/not on Z-MADEUP-9\./)).toBeTruthy()
  })

  it('links the id in a card the agent shows with show_note', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Here.', remaining: 8, action: { kind: 'shownote', text: 'A-ASK' } } }))
    await open()
    notesNow = [{ at: '2026-11-03 13:49Z', kind: 'note', behaviour: 'A-ASK', resolves: null, text: 'Same as B-DONE.', thread: [] }]
    await say('show it', 'Here.')
    await waitFor(() => expect(href('B-DONE')).toBe('/projects/beta/behaviours/B-DONE'))
  })

  it('links the ids in the question on the item card', async () => {
    mockApi(undefined, undefined, { alpha: [beh('A-ASK', { review: { state: 'requested', note: 'Is this like B-DONE?' } })], beta: [beh('B-DONE')] })
    await open()
    expect(href('B-DONE')).toBe('/projects/beta/behaviours/B-DONE')
  })

  it('splits text around the known ids only', () => {
    const known = (id: string) => id === 'BEH-USERS-5' || id === 'FEAT-CHAT'
    expect(splitIds('See BEH-USERS-5, FEAT-CHAT and BEH-NOPE-1.', known)).toEqual(['See ', { id: 'BEH-USERS-5' }, ', ', { id: 'FEAT-CHAT' }, ' and BEH-NOPE-1.'])
    expect(splitIds('nothing here', known)).toEqual(['nothing here'])
    expect(splitIds('XBEH-USERS-5', known)).toEqual(['XBEH-USERS-5'])
  })
})

describe('BEH-CHAT-16: a reply the model cut short says so', () => {
  it('shows Kit’s line under a reply that stopped for length, and none under a whole one', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'and per-user mem', remaining: 8, truncated: true } }))
    await open()
    await say('explain', 'and per-user mem')
    const line = await screen.findByText('That reply was cut short. Ask me to go on.')
    expect(line.closest('li')!.getAttribute('data-from')).toBe('kit')
    expect(order()).toEqual(['item', 'user', 'agent', 'kit'])
    vi.unstubAllGlobals()
    document.body.innerHTML = ''

    mockApi()
    await open()
    await say('explain', 'reply 1')
    expect(screen.queryByText(/cut short/)).toBeNull()
  })
})

describe('BEH-CHAT-17: Enter sends on a desktop and adds a new line on a phone', () => {
  const pointer = (coarse: boolean) =>
    vi.stubGlobal('matchMedia', (q: string) => ({ matches: coarse && q === '(pointer: coarse)', media: q, addEventListener() {}, removeEventListener() {} }))

  it('on a coarse pointer Enter does not send and the Send button does', async () => {
    mockApi()
    pointer(true)
    await open()
    fireEvent.change(box(), { target: { value: 'line one' } })
    fireEvent.keyDown(box(), { key: 'Enter' })
    expect(chats()).toEqual([])
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await screen.findByText('reply 1')
  })

  it('on a fine pointer Enter sends and Shift+Enter does not', async () => {
    mockApi()
    pointer(false)
    await open()
    fireEvent.change(box(), { target: { value: 'line one' } })
    fireEvent.keyDown(box(), { key: 'Enter', shiftKey: true })
    expect(chats()).toEqual([])
    fireEvent.keyDown(box(), { key: 'Enter' })
    await screen.findByText('reply 1')
  })
})

describe('BEH-KEEP-1: typed input is kept when the pipeline cannot start', () => {
  const CREDITS = "Subscription credits are used up, so the pipeline cannot start."

  it('with typed text in the chat box and credits exhausted, a failed pipeline start leaves the chat text in the box', async () => {
    mockApi(undefined, () => ({ ok: false, status: 402, body: { error: 'credits-exhausted', reason: CREDITS } }))
    await open()
    fireEvent.change(box(), { target: { value: 'keep this chat line' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))

    expect((await screen.findByRole('alert')).textContent).toContain(CREDITS)
    expect(box().value).toBe('keep this chat line')
    expect(screen.queryByText(/^You:/)).toBeNull()
  })

  it('after a failed start the kept chat text is not cleared, sent again, or dropped until he sends it again once the pipeline can run', async () => {
    let credits = false
    mockApi(undefined, () => (credits ? { ok: true, status: 200, body: { reply: 'got it', remaining: 8 } } : { ok: false, status: 402, body: { error: 'credits-exhausted', reason: CREDITS } }))
    await open()
    fireEvent.change(box(), { target: { value: 'kept chat text' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await screen.findByRole('alert')

    // Nothing retries on its own: the text stays put and no second turn goes out.
    await new Promise((r) => setTimeout(r, 50))
    expect(box().value).toBe('kept chat text')
    expect(chats()).toHaveLength(1)

    // Once the pipeline can run, only his next send carries it.
    credits = true
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await screen.findByText('got it')
    expect(chats()).toHaveLength(2)
    expect(chats()[1][1].messages?.at(-1)?.text).toContain('kept chat text')
    expect(box().value).toBe('')
  })
})

describe('BEH-CHAT-19: the chat shows the state of the item it is showing him', () => {
  const hand = () => screen.getByTestId('chat-in-hand')

  it('with an item in hand, the chat-in-hand block shows its board column as text next to its id', async () => {
    mockApi()
    await open()
    const badges = hand().querySelector<HTMLElement>('.badges')!
    expect(within(badges).getByText('A-ASK')).toBeTruthy()
    expect(within(badges).getByText('Review requested')).toBeTruthy()
  })

  it('each column is labelled as the board names it', async () => {
    const cases: [Behaviour, string][] = [
      [beh('C-REVIEW', { review: { state: 'requested', note: 'Look?' } }), 'Review requested'],
      [beh('C-PROP', { source: { origin: 'inferred', ref: null }, review: { state: 'unreviewed', note: null } }), 'Proposed'],
      [beh('C-PAUSED', { pending: true, paused: true }), 'Backlog'],
      [beh('C-NEEDS', { pending: true, needsContext: 'Add the key' }), 'Blocked'],
    ]
    for (const [b, words] of cases) {
      mockApi(undefined, undefined, { solo: [b] })
      const { unmount } = render(
        <MemoryRouter>
          <Chat />
        </MemoryRouter>,
      )
      await screen.findByTestId('chat-in-hand')
      expect(within(hand()).getByText(words)).toBeTruthy()
      unmount()
    }
  })

  it('a pending item with no schedule place reads Queue, and a built one Done, as the board names them', () => {
    // Neither is in hand (the Inbox holds only his moves), so the words come from the board's own column titles.
    expect(columnOf(beh('C-QUEUE', { pending: true }))).toBe('queue')
    expect(COLUMN_TITLE.queue).toBe('Queue')
    expect(columnOf(beh('C-DONE'))).toBe('done')
    expect(COLUMN_TITLE.done).toBe('Done')
  })

  it('Approve in the chat brings up the next item with its own label, with no reload', async () => {
    mockApi()
    await open()
    expect(within(hand()).getByText('Review requested')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))
    expect(within(hand()).getByText('Blocked')).toBeTruthy()
    expect(within(hand()).queryByText('Review requested')).toBeNull()
  })

  it('Undo after Approve puts the previous label back', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Approve' }))
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))
    const kit = await kitLine(/^Approved “title of A-ASK”\./)
    fireEvent.click(kit.closest('li')!.querySelector('button')!)
    await waitFor(() => expect(inHandId()).toBe('A-ASK'))
    expect(within(hand()).getByText('Review requested')).toBeTruthy()
  })

  it('Skip to next item shows the label of the next item in hand, not the skipped one', async () => {
    mockApi()
    await open()
    fireEvent.click(screen.getByRole('button', { name: 'Skip to next item' }))
    await waitFor(() => expect(inHandId()).toBe('A-NEEDS'))
    expect(within(hand()).getByText('Blocked')).toBeTruthy()
    expect(within(hand()).queryByText('Review requested')).toBeNull()
  })

  it('with nothing in hand, no state label is shown', async () => {
    mockApi(undefined, undefined, { beta: [beh('B-DONE')] })
    await open()
    expect(screen.queryByTestId('chat-in-hand')).toBeNull()
    const dock = document.querySelector('.chat-dock')!.textContent ?? ''
    for (const words of ['Review requested', 'Proposed', 'Backlog', 'Queue', 'Blocked', 'In progress', 'Done', 'Denied']) expect(dock).not.toContain(words)
  })

  it('the state is shown as words, so it reads without colour', async () => {
    mockApi()
    await open()
    const label = within(hand()).getByText('Review requested')
    expect(label.textContent).toBe('Review requested')
    expect(label.closest('[aria-hidden="true"]')).toBeNull()
    expect(label.closest('.sr-only')).toBeNull()
  })
})

describe('BEH-CHATV2-1..3: Chat v2 opens the conversation itself, from Kit\'s agenda', () => {
  afterEach(() => localStorage.clear())
  const run = (over: Partial<AgentRun>): Partial<AgentRun> => ({ project: 'alpha', status: 'succeeded', started: '2026-12-07T10:00:00Z', ended: '2026-12-07T10:05:00Z', workItem: 'w1', stage: 'build', ...over })

  // His kit#1003 notes (2026-12-08): the first message is Kit's, preloaded; 19:35Z: no count, little text, and
  // asking whether to get into it, talk things through, or talk about what he has in mind.
  const OPENS = /Shall we run through a few quick ones, talk some through, or is there something you want to get into\?$/
  const choice = (name: string) => within(screen.getByRole('group', { name: 'Choices' })).getByRole('button', { name })

  it('opens on Kit\'s own short line with no model call and no count, offering how to take what is waiting', async () => {
    mockApi()
    runsNow = [run({ workItem: 'chat-agenda' }), run({ project: 'beta', workItem: 'not-here' })]
    await open(true)
    expect(screen.getByRole('heading', { name: 'Chat v2' })).toBeTruthy()
    const line = await kitLine(/^Since we last talked I've been working on chat-agenda\. Shall we/)
    expect(line.textContent).not.toMatch(/not-here|\d|A-ASK/)
    expect(within(line.closest('li')!).getAllByRole('button').map((b) => b.textContent)).toEqual(['Run through quick ones', 'Talk some through', 'Something else'])
    // Nothing is in hand until he picks.
    expect(screen.queryByTestId('chat-in-hand')).toBeNull()
    expect(screen.getByTestId('chat-modes')).toBeTruthy()
    expect(order()).toEqual(['kit'])
    expect(chats()).toEqual([])
    expect(JSON.parse(localStorage.getItem('kit.chatV2Seen')!).alpha).toMatch(/^\d{4}-/)
  })

  it('tells the agent the opening line and the agenda with his first message, which is about no item until he picks one', async () => {
    mockApi()
    runsNow = [run({ workItem: 'chat-agenda' })]
    await open(true)
    await kitLine(OPENS)
    await say('how is the build going?', 'reply 1')
    const [path, body] = chats()[0]
    expect(path).toBe('/api/projects/alpha/chat')
    expect(body.behaviour).toBeUndefined()
    const sent = body.messages!
    expect(sent).toHaveLength(1)
    expect(sent[0].text).toMatch(/^\[Now talking about alpha\] \[Kit opened Chat v2 on alpha for him with this message, from its agenda/)
    expect(sent[0].text).toMatch(/- chat-agenda: build succeeded/)
    expect(sent[0].text).toMatch(/Waiting on him \(2 items\):\n- A-ASK “title of A-ASK”/)
    expect(sent[0].text).toMatch(/how is the build going\?$/)
  })

  it('opens on what is waiting alone when runs cannot be read', async () => {
    mockApi()
    runsNow = null
    await open(true)
    const line = await kitLine(OPENS)
    expect(line.textContent).not.toMatch(/working on/)
  })

  it('"Something else" asks what is on his mind and puts no item in hand', async () => {
    mockApi()
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Something else'))
    await kitLine(/^Go ahead, what's on your mind\?$/)
    expect(screen.queryByTestId('chat-in-hand')).toBeNull()
    expect(chats()).toEqual([])
  })

  // His 19:35Z note: "run through quick easy to address items", "just the direct question", and the answers as options.
  it('a quick run-through asks each quick item in its own words alone, with its answers to tap', async () => {
    mockApi()
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    const ask = await kitLine(/^Which colour\?$/)
    expect(within(ask.closest('li')!).getAllByRole('button').map((b) => b.textContent)).toEqual(['Approve', 'Skip for now', 'Talk it through'])
    expect(order().filter((f) => f === 'item')).toHaveLength(0)
    expect(inHandId()).toBe('A-ASK')
    // A second tap while the first write is on its way writes nothing more.
    const approve = choice('Approve')
    fireEvent.click(approve)
    fireEvent.click(approve)
    // A-NEEDS needs his words, so it is not a quick one: Kit offers to talk it through.
    await kitLine(/^Approved “title of A-ASK”\. That's the quick ones done\. The rest need a word from you\.$/)
    expect(posts.filter(([p, b]) => p.endsWith('/behaviours/A-ASK/review') && (b as { state?: string }).state === 'approved')).toHaveLength(1)
    // Only the newest line's choices are live: the handled item's Approve is gone.
    expect(screen.getAllByRole('group', { name: 'Choices' })).toHaveLength(1)
    expect(choice('Talk some through')).toBeTruthy()
    // And talking through stays one tap away at the foot, even after he types.
    expect(within(screen.getByTestId('chat-modes')).getAllByRole('button').map((b) => b.textContent)).toEqual(['Talk some through'])
    expect(chats()).toEqual([])
  })

  it('a talk-through that fails is not retried by itself, and Kit offers to try again', async () => {
    mockApi(undefined, () => ({ ok: false, status: 429, body: { error: 'limit' } }))
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Talk some through'))
    await kitLine(/^I could not reach the agent to talk that one through\.$/)
    expect(chats()).toHaveLength(1)
    expect(choice('Try again')).toBeTruthy()
    expect(screen.queryByText(/He wants to talk this item through/)).toBeNull()
  })

  it('talking through puts the item to the agent, whose reply offers its suggested answers', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Which key should it use?', remaining: 8, options: ['The live key', 'A test key'] } }))
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Talk some through'))
    await screen.findByText('Which key should it use?')
    const [, body] = chats()[0]
    // The item needing context comes first, and his turn is Kit's, not shown as his words.
    expect(body.behaviour).toBe('A-NEEDS')
    expect(body.messages!.at(-1)!.text).toMatch(/\[In view now: A-NEEDS .*\] \[He wants to talk this item through\..*offer_options\.\]$/)
    expect(screen.queryByText(/He wants to talk this item through/)).toBeNull()
    expect(screen.getByRole('button', { name: 'The live key' })).toBeTruthy()
    expect(chats()).toHaveLength(1)
  })

  it('with nothing on the agenda, says so in Kit\'s own line and spends nothing', async () => {
    mockApi(undefined, undefined, { beta: [beh('B-DONE')] })
    await open(true)
    await kitLine(/Nothing new on beta since we last talked/)
    expect(chats()).toEqual([])
  })

  // His kit#1003 13:40Z note: "After 1 item kit is just showing me rather than guiding me again".
  it('moving off an item, Kit brings the next one up in its own words, not as a card', async () => {
    mockApi(undefined, undefined, { alpha: [beh('A-1', { review: { state: 'requested', note: 'First?' } }), beh('A-2', { review: { state: 'requested', note: 'Second?' } })], beta: [beh('B-DONE')] })
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/^First\?$/)
    fireEvent.click(choice('Skip for now'))
    await kitLine(/^Second\?$/)
    expect(order().filter((f) => f === 'item')).toHaveLength(0)
    expect(order().at(-1)).toBe('kit')
  })

  it('the card still shows when he asks to see the item again', async () => {
    mockApi()
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/^Which colour\?$/)
    fireEvent.click(screen.getByRole('button', { name: 'Show again' }))
    await waitFor(() => expect(order().at(-1)).toBe('item'))
    expect(order().filter((f) => f === 'item')).toHaveLength(1)
  })

  it('BEH-CHATV2-5: every v2 turn asks for auto-notes, a note it saves shows with an Undo, and there is no "Ask Kit to note this chat"', async () => {
    let n = 0
    mockApi(undefined, () => ({ ok: true, status: 200, body: ++n === 1 ? { reply: 'reply 1', remaining: 8 } : { reply: 'Saved that.', remaining: 7, action: { kind: 'note', text: 'Runs show as coloured dots.' } } }))
    runsNow = []
    await open(true)
    await say('hello', 'reply 1')
    expect(screen.queryByRole('button', { name: 'Ask Kit to note this chat' })).toBeNull()
    await say('agreed, dots it is', 'Saved that.')
    expect(chats().map(([, b]) => (b as { v2?: boolean }).v2)).toEqual([true, true])
    const kit = await screen.findByText('Saved as a note on alpha: “Runs show as coloured dots.”')
    expect(within(kit.closest('li')!).getByRole('button', { name: 'Undo' })).toBeTruthy()
  })

  it('BEH-CHATV2-4: a note answered in the background since he last talked opens the chat, with nothing else new', async () => {
    mockApi(undefined, undefined, { beta: [beh('B-DONE')] })
    notesNow = [{ at: '2026-12-06 10:00Z', kind: 'note', behaviour: null, resolves: null, text: 'Question for the coding agent: what do others charge?', from: 'chat', thread: [{ kind: 'answer', at: '2026-12-07 09:00Z', text: 'About £5.' }] }]
    await open(true)
    await kitLine(/^Some background work came back too\. Nothing is waiting on you\. What's on your mind\?$/)
    expect(chats()).toEqual([])
  })

  it('BEH-CHATV2-6: a v2 chat that outgrows the window sends its folded turn first, with the line it opened on', async () => {
    mockApi()
    runsNow = []
    await open(true)
    await kitLine(OPENS)
    for (let i = 1; i <= 21; i++) await say(`m${i}`, `reply ${i}`)
    const sent = chats().at(-1)![1].messages!
    expect(sent).toHaveLength(39)
    expect(sent[0].text).toMatch(/^\[3 earlier turns of this chat are folded away/)
    expect(sent[0].text).toMatch(/Kit opened Chat v2 on alpha/)
  }, 20000)

  it('BEH-CHATV2-5: the Chat itself never asks for auto-notes', async () => {
    mockApi()
    await open()
    await say('hello', 'reply 1')
    expect(chats()[0][1]).not.toHaveProperty('v2')
  })

  it('the Chat itself still sends nothing on open', async () => {
    mockApi()
    runsNow = [run({})]
    await open()
    await screen.findByTestId('chat')
    expect(chats()).toEqual([])
  })
})

// His kit#1003 notes of 2026-12-10, 18:53Z to 19:03Z, each with a screenshot of Chat v2 on his phone.
describe('BEH-CHATV2-3: Chat v2 asks in short, keeps leading, and asks one decision once', () => {
  afterEach(() => localStorage.clear())
  const NOTE = 'conflict with BEH-NAV-4 (kit.beh): built as the menu reading (top-bar-inbox-and-menu): the top bar holds the Inbox and a menu, and this page keeps its URL and is listed in the menu. Approve to keep this reading; deny to say which pages the top bar keeps, and I rebuild to that'
  const OPENS = /Shall we run through a few quick ones/
  const choice = (name: string) => within(screen.getAllByRole('group', { name: 'Choices' }).at(-1)!).getByRole('button', { name })
  const reviews = (state: string) => posts.filter(([p, b]) => p.endsWith('/review') && (b as { state?: string }).state === state).map(([p]) => p.split('/behaviours/')[1].split('/')[0])
  const project = () => ({
    alpha: [
      beh('A-1', { review: { state: 'requested', note: NOTE }, priority: 1 }),
      beh('A-2', { review: { state: 'requested', note: NOTE }, priority: 2 }),
      beh('A-3', { review: { state: 'requested', note: 'Which colour?' }, priority: 3 }),
    ],
    beta: [beh('B-DONE')],
  })

  // 18:53Z: "A succinct context followed by multiple choice buttons".
  it('a quick item is a short context and the note\'s own choices as buttons', async () => {
    mockApi(undefined, undefined, project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    const line = await kitLine(/^Built as the menu reading: the top bar holds the Inbox and a menu, and this page keeps its URL and is listed in the menu\. Keep it that way\?/)
    expect(line.textContent).not.toMatch(/Approve to|deny to|kit\.beh|top-bar-inbox-and-menu|conflict/)
    expect(within(line.closest('li')!).getAllByRole('button').map((b) => b.textContent)).toEqual(['Keep it', 'Change it', 'Skip for now', 'Talk it through'])
    // No named options, so the box does not invite "a different option" (blind review of kit#1048).
    expect(box().getAttribute('placeholder')).not.toMatch(/different option/)
    expect(chats()).toEqual([])
  })

  // 18:54Z: "I'm pretty sure I already actioned that one".
  it('cards with the same question are asked once, and keeping it approves them all, with one Undo for all', async () => {
    mockApi(undefined, undefined, project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/The same question is on 1 other card, and your answer goes to both\.$/)
    fireEvent.click(choice('Keep it'))
    await kitLine(/^Which colour\?$/)
    expect(reviews('approved').sort()).toEqual(['A-1', 'A-2'])
    // The next question is a new one: A-2 is not asked again.
    expect([...document.querySelectorAll('li[data-from="kit"] .chat-bubble')].filter((b) => /menu reading/.test(b.textContent ?? ''))).toHaveLength(1)
    const done = (await kitLine(/^Approved “title of A-1”\.$/)).closest('li')!
    fireEvent.click(within(done).getByRole('button', { name: 'Undo' }))
    await kitLine(/^Undone: Approved/)
    expect(reviews('requested').sort()).toEqual(['A-1', 'A-2'])
  })

  it('"Change it" asks in the note\'s own words, and his answer goes to the agent to deny the item', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: '', remaining: 8, action: { kind: 'deny', text: 'Inbox and Chat stay in the top bar.' } } }), project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/Keep it that way\?/)
    fireEvent.click(choice('Change it'))
    await kitLine(/^Say which pages the top bar keeps\.$/)
    expect(chats()).toEqual([])
    fireEvent.change(box(), { target: { value: 'Inbox and Chat stay in the top bar.' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await kitLine(/^Denied, with your correction: “title of A-1”\./)
    const [, body] = chats()[0]
    expect(body.behaviour).toBe('A-1')
    expect(body.messages!.at(-1)!.text).toMatch(/\[He chose to change A-1: .*deny_item with his words.*\] Inbox and Chat stay in the top bar\.$/)
    // The card asking the same question is denied with the same words.
    expect(posts.filter(([p, b]) => p.endsWith('/A-2/review') && (b as { state?: string }).state === 'denied')).toHaveLength(1)
    // 19:01Z: a reply of no words is not shown as "Done." ahead of Kit's own line.
    expect(screen.queryByText('Done.')).toBeNull()
  })

  // His 2026-12-11 07:55Z note: "Rather than generic options the options could be the implementation suggestions.
  // Eg "Keep the inbox button in the nav bar" "Move it to the menu" Type to suggest a different option or discuss further".
  const NAMED = 'conflict with BEH-NAV-4 (kit.beh): built as BEH-NAV-4: the Inbox is a button in the top bar. Approve to keep the Inbox button in the top bar; deny to say the Inbox moves into the menu, and I rebuild to that'
  const named = () => ({
    alpha: [beh('A-1', { review: { state: 'requested', note: NAMED }, priority: 1 }), beh('A-2', { review: { state: 'requested', note: NAMED }, priority: 2 })],
    beta: [beh('B-DONE')],
  })

  it('the buttons name the implementations, and the input invites another option', async () => {
    mockApi(undefined, undefined, named())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    const line = await kitLine(/^Built as BEH-NAV-4: the Inbox is a button in the top bar\. Keep it that way\?/)
    expect(within(line.closest('li')!).getAllByRole('button').map((b) => b.textContent)).toEqual([
      'Keep the Inbox button in the top bar',
      'The Inbox moves into the menu',
      'Skip for now',
      'Talk it through',
    ])
    expect(box().getAttribute('placeholder')).toBe('Type to suggest a different option or discuss further')
  })

  it('picking the other implementation denies the item with it, with no turn spent, and Undo takes it back', async () => {
    mockApi(undefined, undefined, named())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/Keep it that way\?/)
    fireEvent.click(choice('The Inbox moves into the menu'))
    const done = (await kitLine(/^Denied, with your correction: “title of A-1”\./)).closest('li')!
    const denied = posts.filter(([p, b]) => p.endsWith('/review') && (b as { state?: string }).state === 'denied')
    expect(denied.map(([p]) => p.split('/behaviours/')[1].split('/')[0]).sort()).toEqual(['A-1', 'A-2'])
    expect(denied.every(([, b]) => (b as { note?: string }).note === 'The Inbox moves into the menu')).toBe(true)
    expect(chats()).toEqual([])
    fireEvent.click(within(done).getByRole('button', { name: 'Undo' }))
    await kitLine(/^Undone: Denied/)
    expect(reviews('requested').sort()).toEqual(['A-1', 'A-2'])
  })

  // 19:00Z: he typed "Got time for some longer ones" and the agent asked what was on his mind.
  it('typing how to go through the items picks it, with no turn spent on the words', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Shall it stay in the menu?', remaining: 8, options: ['Yes', 'No'] } }))
    await open(true)
    await kitLine(OPENS)
    fireEvent.change(box(), { target: { value: 'Got time for some longer ones' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await screen.findByText('Shall it stay in the menu?')
    expect(chats()).toHaveLength(1)
    expect(chats()[0][1].messages!.at(-1)!.text).toMatch(/He wants to talk this item through/)
    expect(chats()[0][1].messages!.some((m) => /longer ones/.test(m.text))).toBe(false)
    expect(screen.getByText('Got time for some longer ones')).toBeTruthy()
  })

  // 19:01Z screenshot: "Could not reach Kit", yet the note had been saved, and his "Try again" saved it twice.
  it('a note whose write answered with an error but is among the notes is said as saved; one that is not stays failed', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: '', remaining: 8, action: { kind: 'note', text: 'Stages run in parallel.' } } }))
    runsNow = []
    refuse = /\/notes$/
    // Stamped as the server stamps a note: to the minute, with a space.
    const minute = (ms: number) => new Date(ms).toISOString().slice(0, 16).replace('T', ' ') + 'Z'
    notesNow = [{ at: minute(Date.now()), kind: 'note', behaviour: null, resolves: null, text: 'Stages run in parallel.' }]
    await open(true)
    await kitLine(OPENS)
    fireEvent.change(box(), { target: { value: 'save that' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await kitLine(/^Saved as a note on alpha: “Stages run in parallel\.”$/)
    expect(screen.queryByText(/did not go through/)).toBeNull()
    notesNow = []
    fireEvent.change(box(), { target: { value: 'save it again' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await kitLine(/^That did not go through, so nothing was done/)
  })

  // Blind review of kit#1041: the same words saved earlier stood in for a write that never landed.
  it('a note with the same words saved before this write does not count as this write landing', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: '', remaining: 8, action: { kind: 'note', text: 'Stages run in parallel.' } } }))
    runsNow = []
    refuse = /\/notes$/
    notesNow = [{ at: '2026-12-10 19:00Z', kind: 'note', behaviour: null, resolves: null, text: 'Stages run in parallel.' }]
    await open(true)
    await kitLine(OPENS)
    fireEvent.change(box(), { target: { value: 'save that' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await kitLine(/^That did not go through, so nothing was done/)
  })

  // Blind review of kit#1041: Skip tapped while Keep it was still writing answered the item twice.
  it('another choice tapped while Keep it is still writing does nothing', async () => {
    mockApi(undefined, undefined, project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    const ask = await kitLine(/Keep it that way\?/)
    const buttons = within(ask.closest('li')!)
    fireEvent.click(buttons.getByRole('button', { name: 'Keep it' }))
    fireEvent.click(buttons.getByRole('button', { name: 'Skip for now' }))
    await kitLine(/^Approved “title of A-1”\.$/)
    expect(screen.queryByText(/^Skipped for now:/)).toBeNull()
  })

  // Blind review of kit#1041: after "Change it", his answer used the word "quick" and was taken as picking a mode.
  it('after "Change it" his answer goes to the agent even when it uses a mode word', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: '', remaining: 8, action: { kind: 'deny', text: 'Keep the quick add button.' } } }), project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/Keep it that way\?/)
    fireEvent.click(choice('Change it'))
    await kitLine(/^Say which pages the top bar keeps\.$/)
    fireEvent.change(box(), { target: { value: 'quick ones' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await kitLine(/^Denied, with your correction/)
    expect(chats()[0][1].messages!.at(-1)!.text).toMatch(/\[He chose to change A-1: .*\] quick ones$/)
  })

  // 19:01Z: "also it stopped driving".
  it('a reply that leaves the item open with nothing to tap ends with Kit asking it again', async () => {
    let n = 0
    mockApi(undefined, () => ({ ok: true, status: 200, body: ++n === 1 ? { reply: 'A cap of three is a fine start.', remaining: 8 } : { reply: 'Which do you mean?', remaining: 7 } }), project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/Keep it that way\?/)
    await say('what about a run cap?', 'A cap of three is a fine start.')
    const again = await kitLine(/^Back to it: keep it that way\?$/)
    expect(within(again.closest('li')!).getAllByRole('button').map((b) => b.textContent)).toEqual(['Keep it', 'Change it', 'Skip for now', 'Talk it through'])
    expect(order().at(-1)).toBe('kit')
    // A reply asking him something is his to answer first, so Kit does not ask over it.
    await say('the other thing', 'Which do you mean?')
    expect(order().at(-1)).toBe('agent')
  })

  // Blind review of kit#1044: the agent's undo brought an earlier item back, and Kit asked both it and the old one.
  it('a reply whose undo brings an earlier item back asks only that one, not the item the turn was about', async () => {
    mockApi(undefined, () => ({ ok: true, status: 200, body: { reply: 'Undone.', remaining: 8, action: { kind: 'undo' } } }), project())
    await open(true)
    await kitLine(OPENS)
    fireEvent.click(choice('Run through quick ones'))
    await kitLine(/Keep it that way\?/)
    fireEvent.click(choice('Keep it'))
    await kitLine(/^Which colour\?$/)
    await say('undo that', 'Undone.')
    await kitLine(/^Undone: Approved/)
    await waitFor(() => expect(within(screen.getAllByRole('group', { name: 'Choices' }).at(-1)!.closest('li')!).getByText(/Keep it that way\?/)).toBeTruthy())
    expect(screen.queryByText(/^Back to it:/)).toBeNull()
    expect(reviews('requested').sort()).toEqual(['A-1', 'A-2'])
  })
})
