import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Button } from '@jemmy8oy-northstar/design-system'
import { chatTurn, dismissNote, fetchNotes, fetchRuns, fetchTriage, leaveNote, setReview } from '../api/client'
import { agendaOf, agendaText, isEmpty, markAgendaSeen, modeSaid, openingLine, openingTell, optionLabel, quickAsk, quickLine, readAgendaSeen, sameAsks, type QuickAsk } from '../agenda'
import type { ReviewState, TriageAction, TriageStatus } from '../api/types'
import { MAX_TEXT, named, splitIds, toMessages, untold, type Choice, type Line } from '../chat'
import { useResource } from '../hooks/useResource'
import ResourceView from '../components/Resource'
import { useWrite } from '../components/useWrite'
import { WriteFeedback } from './BehaviourPage'
import { loadBoard, type Entry } from '../boardLoad'
import { COLUMN_TITLE, columnOf, isIdea, isTrial, projectOf, type Column } from '../board'
import { keyOf, mine, ordered, readSeen, type InboxCard } from '../inbox'


/**
 * BEH-CHAT-1 to BEH-CHAT-4 (his 2026-11-02 12:56Z and 14:12Z notes): a chat with the spec agent about one
 * project at a time. It opens on the project with the top item waiting on him, and that item is already
 * on the page, so he can just start typing: the agent infers whether he is answering it or talking about
 * other work. He changes project by tapping it, or by naming another project in a message. The Inbox and
 * its "Talk it through" stay as they are; this is the same agent, key and daily allowance on a page of
 * its own. The history stays across a project change, and the first message after one says which it is.
 */
export default function Chat({ v2 = false }: { v2?: boolean }) {
  const entries = useResource(loadBoard, [])
  // undefined while asking; null when the server could not say (signed out, or an older server).
  const [status, setStatus] = useState<TriageStatus | null | undefined>(undefined)

  useEffect(() => {
    let live = true
    fetchTriage().then((s) => live && setStatus(s), () => live && setStatus(null))
    return () => {
      live = false
    }
  }, [])

  return status === undefined ? null : !status?.configured ? (
    <>
      <h1>{v2 ? 'Chat v2' : 'Chat'}</h1>
      <p data-testid="chat-off">The spec agent is not switched on here, so there is no one to chat with yet.</p>
    </>
  ) : (
    <ResourceView resource={entries}>{(all) => <Conversation entries={all} status={status} v2={v2} />}</ResourceView>
  )
}

function Conversation({ entries, status, v2 }: { entries: Entry[]; status: TriageStatus; v2: boolean }) {
  // The projects he can talk about: what the board shows as work, so ideas and trials are left out.
  const apps = entries
    .filter((e) => !e.error && !isIdea(e.summary) && !isTrial(e.summary))
    .map((e) => ({ app: e.summary.app, project: projectOf(e.summary) }))
  // Frozen at open, in the Inbox's own order, so marking items off never reshuffles the rest.
  const [queue] = useState(() => ordered<InboxCard>(mine(entries), readSeen()))
  const [handled, setHandled] = useState<ReadonlySet<string>>(new Set())
  // The same set, current inside a write's callback, which may run after other items were marked off.
  const handledNow = useRef<ReadonlySet<string>>(handled)
  const undoing = useRef(new Set<Line>())
  // BEH-CHAT-11 (his 2026-11-03 13:36Z note): one chat per project, so apps sharing a `# kit:project` line
  // (kit, kit-ui, kit-hosted) are talked about in the one chat. Each turn still goes to one app's spec agent:
  // the app of the item in hand, else the project's home app.
  const projectOfApp = (a: string) => apps.find((x) => x.app === a)?.project ?? a
  const projects = [...new Set(apps.map((a) => a.project))]
  const home = (p: string) => (apps.some((a) => a.app === p) ? p : (apps.find((a) => a.project === p)?.app ?? p))
  // BEH-CHAT-15: the ids Kit knows (an epic, feature or behaviour in any project), each to its own page.
  // An id in more than one project goes to the first; one Kit does not know stays plain text.
  const pages = new Map<string, string>()
  for (const e of entries) {
    const at = `/projects/${encodeURIComponent(e.summary.app)}`
    for (const [kind, ids] of [['epics', e.detail?.epics ?? []], ['features', e.detail?.features ?? []], ['behaviours', e.behaviours]] as const) {
      for (const { id } of ids) if (!pages.has(id)) pages.set(id, `${at}/${kind}/${encodeURIComponent(id)}`)
    }
  }
  const linked = (text: string) =>
    splitIds(text, (id) => pages.has(id)).map((p, i) => (typeof p === 'string' ? p : <Link key={i} to={pages.get(p.id)!}>{p.id}</Link>))
  // ?project=x opens on that project (an app's name opens its project), and with &design=1 starts designing it (BEH-SPECAGENT-1).
  const [params] = useSearchParams()
  const askedApp = apps.find((a) => a.app === params.get('project') || a.project === params.get('project'))
  const asked = askedApp?.project
  const first = asked ?? (queue[0] ? projectOfApp(queue[0].app) : undefined) ?? apps[0]?.project ?? ''
  const [project, setProject] = useState(first)
  // The app the chat speaks to when no item is in hand, and where its notes go.
  const app = home(project)
  // The project being designed: while the chat is about it, every turn asks the agent to lead its design.
  const [designing, setDesigning] = useState<string | null>(null)
  const started = useRef(false)
  // The top item is in the thread from the first render rather than an effect later, so it never flashes in.
  // Chat v2 opens on Kit's own line instead, which names the top item and links it (BEH-CHATV2-3).
  const [lines, setLines] = useState<Line[]>(() => {
    const top = queue.find((c) => projectOfApp(c.app) === first)
    return top && !v2 ? [itemLine(top)] : []
  })
  // The same lines, current inside an awaited reply, which may land after he has acted with a button.
  const linesNow = useRef<Line[]>(lines)
  useEffect(() => {
    linesNow.current = lines
  }, [lines])
  // The first message after a project change carries it, so the agent knows which project it is about.
  const [announce, setAnnounce] = useState(true)
  // BEH-CHAT-5: the first line the agent is sent; what came before it stays on the page but costs nothing.
  const [forgotten, setForgotten] = useState(0)
  const [draft, setDraft] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [remaining, setRemaining] = useState(status.remaining)
  const end = useRef<HTMLDivElement>(null)

  useEffect(() => {
    end.current?.scrollIntoView?.({ block: 'end' })
  }, [lines.length, busy])

  // BEH-CHATV2-3 (his kit#1003 19:35Z note): how he chose to take what is waiting on him in Chat v2: a quick
  // run-through, Kit asking each item itself, or talking items through with the agent. Null until he picks one,
  // and while it is null no item is in hand, so what he types is about whatever he has in mind.
  const [mode, setMode] = useState<Mode | null>(null)
  const waiting = queue.filter((c) => !handled.has(keyOf(c)))
  // The item in hand: the top one waiting in any app of this project, on the page with no click (his 14:12Z note).
  // In Chat v2 the mode picks it: quick takes the items he can answer at a glance; talk takes the rest first.
  const focus = (v2 ? inHand(waiting.filter((c) => projectOfApp(c.app) === project), mode) : waiting.find((c) => projectOfApp(c.app) === project)) ?? null
  // The next item waiting in another project; in the Chat that is the top waiting item, as none is in this one.
  const elsewhere = focus ? null : (waiting.find((c) => projectOfApp(c.app) !== project) ?? null)
  // BEH-CHAT-19: the item in hand's board column, read the way the board reads it (its schedule place included).
  const focusColumn = focus ? columnOf(focus.b, entries.find((e) => e.summary.app === focus.app)?.places.get(focus.b.id)) : null

  // His 19:04Z note: the top of his stack is in the thread as soon as it is in hand (on open, after a project
  // switch, after Kit's "Next up", after an undo), unless it is already the latest item there. Not while a
  // reply is on its way, so a message that switched project by naming it is never followed mid-turn by the
  // new project's item; it comes in when the reply lands.
  const focusKey = focus ? keyOf(focus) : null
  // His 2026-12-11 07:55Z note: the box invites another option only when the item in hand was offered named ones.
  const focusAsk = focus?.b.review.state === 'requested' && focus.b.review.note ? quickAsk(focus.b.review.note) : null
  const offersOptions = !!focusAsk && !!(optionLabel(focusAsk.keep, 'keep') || optionLabel(focusAsk.change, 'change'))
  // In Chat v2 the item Kit opened on is in its opening line, not a card of its own, until he moves off it.
  const openedOn = useRef<string | null>(null)
  // The items the agent has been asked to talk through, so each is put to it once.
  const talked = useRef(new Set<string>())
  const approving = useRef(new Set<string>())
  // A choice is tapped renders after its line was written, so it acts through this render's functions, which
  // see the thread as it is now rather than as it was when the line was added.
  const latest = useRef({ approve, change, other, skip, take, talkThrough })
  latest.current = { approve, change, other, skip, take, talkThrough }
  // His kit#1003 18:54Z note: cards asking one decision in the same words are one question (sameAsks).
  const asks = sameAsks(queue.map((c) => ({ key: keyOf(c), note: c.b.review.state === 'requested' ? c.b.review.note : null, scope: projectOfApp(c.app), card: c })))
  /** The waiting cards asking what `card` asks, `card` first; just `card` when it asks nothing others do. */
  const sameAs = (card: InboxCard) => [card, ...(asks.get(keyOf(card)) ?? []).map((a) => a.card).filter((c) => keyOf(c) !== keyOf(card) && !handledNow.current.has(keyOf(c)))]
  useEffect(() => {
    if (busy || !focus) return
    if (openedOn.current !== null) {
      if (focusKey === openedOn.current) return
      openedOn.current = null
    }
    // Chat v2 (his kit#1003 13:40Z note): Kit brings the next item up in its own words, so the chat keeps
    // guiding him; the card is only for when he asks to see it again.
    if (v2) {
      const key = keyOf(focus)
      // His kit#1003 19:35Z note: talking an item through puts it to the agent, which asks it and offers the
      // answers it would suggest as options (BEH-CHAT-10). One reply per item, from the day's allowance.
      if (mode === 'talk') {
        if (!talked.current.has(key)) void talkThrough(focus)
        return
      }
      setLines((ls) => {
        const last = [...ls].reverse().find((l) => (l.from === 'kit' && l.brings) || l.from === 'item')
        const same = last?.from === 'kit' ? last.brings === key : last?.from === 'item' && `${last.app}/${last.id}` === key
        return same ? ls : [...ls, askLine(focus)]
      })
      return
    }
    setLines((ls) => {
      const last = [...ls].reverse().find((l) => l.from === 'item')
      return last?.from === 'item' && last.app === focus.app && last.id === focus.b.id ? ls : [...ls, itemLine(focus)]
    })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [focusKey, busy, mode])

  // A link with &design=1 is a deliberate ask, so the first turn goes once, with no further tap.
  useEffect(() => {
    if (started.current || !asked || params.get('design') !== '1') return
    started.current = true
    design(asked)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // BEH-CHATV2-3 (kit#1003): Chat v2 speaks first, from Kit's agenda for the project it opens on.
  useEffect(() => {
    if (!v2 || started.current || first === '') return
    started.current = true
    void openAgenda(first)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  /**
   * BEH-CHATV2-2/3: the agenda is built here from Kit's runs and his waiting items, and Kit opens from it in
   * its own line, with no model call (his 2026-12-08 kit#1003 note: preloaded, not a ticket). The agent is
   * told the line with his first message, so it carries on from it. An empty agenda gets Kit's fixed line.
   */
  async function openAgenda(p: string) {
    const since = readAgendaSeen(p)
    const at = new Date().toISOString()
    // Runs are the operator's to read; a session that may not read them opens on what is waiting alone.
    const runs = await fetchRuns().then((r) => (Array.isArray(r?.runs) ? r.runs : []), () => [])
    const ofProject = apps.filter((a) => a.project === p).map((a) => a.app)
    const waitingHere = queue.filter((c) => projectOfApp(c.app) === p).map((c) => ({ id: c.b.id, title: c.b.title }))
    // BEH-CHATV2-4: notes answered since, which is how background work started in the chat comes back.
    // A project whose notes cannot be read opens without them rather than not at all.
    const notes = (await Promise.all(ofProject.map((a) => fetchNotes(a).then((r) => (Array.isArray(r?.notes) ? r.notes : []), () => [])))).flat()
    const agenda = agendaOf(ofProject, runs, since, waitingHere, notes)
    if (isEmpty(agenda)) {
      markAgendaSeen(p, at)
      setLines((ls) => [...ls, { from: 'kit', text: `Nothing new on ${label(p)} since we last talked, and nothing is waiting on you here. What's on your mind?`, tell: '' }])
      return
    }
    const text = openingLine(agenda)
    const choices = agenda.waiting.length ? openingChoices() : undefined
    setLines((ls) => [...ls, { from: 'kit', text, tell: openingTell(p, text, since, agendaText(label(p), agenda)), opens: true, choices }])
    markAgendaSeen(p, at)
  }

  /** His pick, shown as his words in the thread; the agent never sees it, as the item it brings up tells it. */
  const picked = (text: string): Line => ({ from: 'user', text, sent: text, app, item: null, local: true })

  /** BEH-CHATV2-3: the ways to take what is waiting, offered on Kit's opening line. */
  function openingChoices(): Choice[] {
    return [
      { label: MODES.quick, pick: () => latest.current.take('quick') },
      { label: MODES.talk, pick: () => latest.current.take('talk') },
      {
        label: 'Something else',
        pick: () => setLines((ls) => [...ls, picked('Something else'), { from: 'kit', text: "Go ahead, what's on your mind?", tell: '' }]),
      },
    ]
  }

  /** He picked how to take what is waiting: the item it brings up comes in by itself. */
  function take(m: Mode) {
    setLines((ls) => [...ls, picked(MODES[m])])
    setMode(m)
  }

  /**
   * BEH-CHATV2-3 (his kit#1003 19:35Z note: "I liked it before where the proposed answers were given as options"):
   * a quick item's answers, one tap each, done by the page with no model call. Talking it through hands it to
   * the agent, whose reply offers the answers it would suggest.
   */
  function quickChoices(card: InboxCard, ask: QuickAsk | null): Choice[] {
    const skipIt = { label: 'Skip for now', pick: () => latest.current.skip(card) }
    const talkIt = { label: 'Talk it through', pick: () => void latest.current.talkThrough(card) }
    // His 2026-12-10 18:53Z note: the note's own two choices are buttons, not prose in the line. His 2026-12-11
    // 07:55Z note: each button names the implementation when the note's words do ("Move it to the menu"), and
    // picking the other reading denies the item with it, so he does not have to type what the button said.
    if (!ask?.keep) return [{ label: 'Approve', pick: () => void latest.current.approve(card) }, skipIt, talkIt]
    const keepIt = optionLabel(ask.keep, 'keep')
    const otherIt = optionLabel(ask.change, 'change')
    return [
      { label: keepIt ?? 'Keep it', pick: () => void latest.current.approve(card) },
      otherIt
        ? { label: otherIt, pick: () => void latest.current.other(card, otherIt) }
        : { label: 'Change it', pick: () => latest.current.change(card, ask.change) },
      skipIt,
      talkIt,
    ]
  }

  /**
   * BEH-CHATV2-3: Kit asking an item in a quick run-through, in its own short words with its choices
   * (quickAsk), saying when the same question is on other cards, as his answer goes to them too.
   */
  function askLine(card: InboxCard, again = false): Line {
    const note = card.b.review.state === 'requested' ? card.b.review.note : null
    const ask = note ? quickAsk(note) : null
    const others = sameAs(card).length - 1
    const also = others > 0 ? ` The same question is on ${others} other card${others === 1 ? '' : 's'}, and your answer goes to ${others === 1 ? 'both' : 'all of them'}.` : ''
    // Asked again, the context is just above, so it is one short line with the same buttons.
    const text = again ? `Back to it: ${ask?.keep ? 'keep it that way?' : (ask?.text ?? quickLine(card.b, null))}` : `${ask ? ask.text : quickLine(card.b, null)}${also}`
    return { from: 'kit', text, tell: inViewTell(card), brings: keyOf(card), choices: quickChoices(card, ask) }
  }

  /** Marks off the other waiting cards asking what `card` asks, and returns them, so they are not asked again. */
  function markSame(card: InboxCard): InboxCard[] {
    const others = sameAs(card).slice(1)
    for (const c of others) mark(c, true)
    return others
  }

  async function approve(card: InboxCard) {
    const key = keyOf(card)
    // A second tap while the first write is on its way would write twice.
    if (handledNow.current.has(key) || approving.current.has(key)) return
    approving.current.add(key)
    const all = sameAs(card)
    const written: InboxCard[] = []
    const restore = async () => {
      for (const { app: a, b } of written) await setReview(a, b.id, b.review.state as ReviewState, b.review.note)
    }
    try {
      for (const c of all) {
        await setReview(c.app, c.b.id, 'approved')
        written.push(c)
      }
      const others = markSame(card)
      done(card, 'approved', async () => {
        await restore()
        for (const c of others) mark(c, false)
      })
    } catch (e) {
      // What was written is put back, so a question never ends half answered.
      await restore().catch(() => undefined)
      setError(`Could not approve it: ${e instanceof Error ? e.message : String(e)}`)
    } finally {
      approving.current.delete(key)
    }
  }

  /** Skips an item for now, with the cards asking the same, so the next question is a new one. */
  function skip(card: InboxCard) {
    // While Keep it is still writing, another choice would answer the same item twice (blind review of kit#1041).
    if (handledNow.current.has(keyOf(card)) || approving.current.has(keyOf(card))) return
    const others = markSame(card)
    done(card, 'skipped', async () => {
      for (const c of others) mark(c, false)
    })
  }

  /**
   * His 18:53Z note: "Change it" asks for what is true instead, in the note's own words where it has them. His
   * next message goes to the agent with the item in hand, told to deny it with his words.
   */
  function change(card: InboxCard, what: string | null) {
    if (handledNow.current.has(keyOf(card)) || approving.current.has(keyOf(card))) return
    const ask = what ? `${what.charAt(0).toUpperCase()}${what.slice(1)}.` : 'What should it be instead?'
    setLines((ls) => [
      ...ls,
      picked('Change it'),
      { from: 'kit', text: ask, tell: `[He chose to change ${card.b.id}: his next message says what is true instead, so call deny_item with his words, unless he asks you something first]` },
    ])
  }

  /**
   * His 2026-12-11 07:55Z note: he picked the other reading the note names, so the item is denied with it as the
   * correction, as if he had typed it, with Undo.
   */
  async function other(card: InboxCard, option: string) {
    if (handledNow.current.has(keyOf(card)) || approving.current.has(keyOf(card))) return
    approving.current.add(keyOf(card))
    setLines((ls) => [...ls, picked(option)])
    try {
      await act({ kind: 'deny', text: option }, card, projectOfApp(card.app))
    } finally {
      approving.current.delete(keyOf(card))
    }
  }

  /**
   * Puts the item to the agent, which asks him it in a line or two and offers its suggested answers. A turn that
   * fails is not retried by itself, which could spend his allowance in a loop; Kit offers to try again.
   */
  async function talkThrough(card: InboxCard) {
    if (approving.current.has(keyOf(card))) return
    talked.current.add(keyOf(card))
    const ok = await send(
      `${inViewTell(card)} [He wants to talk this item through. In a sentence or two, ask him what it needs him to decide, without its id or title, and offer the answers you would suggest with offer_options.]`,
      undefined,
      true,
    )
    if (!ok) {
      setLines((ls) => [
        ...ls,
        { from: 'kit', text: 'I could not reach the agent to talk that one through.', tell: '', choices: [{ label: 'Try again', pick: () => void latest.current.talkThrough(card) }] },
      ])
    }
  }

  if (apps.length === 0) return <p>There are no projects to talk about yet.</p>

  // BEH-CHAT-5: after a project change, what was said before it can be left out of every later turn.
  const lastSwitch = lines.map((l) => l.from).lastIndexOf('switch')
  const canForget = lastSwitch > forgotten && lines.slice(forgotten, lastSwitch).some((l) => l.from === 'user' && !l.local)
  function forget() {
    setForgotten(lastSwitch)
    // The next message says the project again, as the agent no longer sees where it was named.
    setAnnounce(true)
    setLines((ls) => [...ls, { from: 'kit', text: 'The agent no longer sees the chat before this project, so each reply costs less.', tell: '' }])
  }

  // BEH-CHAT-10: the agent's options are live only on its latest line, until he sends anything after it.
  // Kit's own lines and the item coming into the thread do not retire them.
  const lastAgent = lines.map((l) => l.from).lastIndexOf('agent')
  const optionsAt = lines.slice(lastAgent + 1).some((l) => l.from === 'user' || l.from === 'switch') ? -1 : lastAgent
  // BEH-CHATV2-3: Kit's choices, the same way: on its newest line with choices, until anything of his or the
  // agent's follows it.
  // Any later line retires them, Kit's own included: the line saying an item was done ends that item's choices.
  const lastChoices = lines.map((l) => l.from === 'kit' && !!l.choices).lastIndexOf(true)
  const choicesAt = lastChoices === lines.length - 1 ? lastChoices : -1

  const label = (a: string) => {
    const p = apps.find((x) => x.app === a)?.project ?? a
    return p === a ? a : `${p} · ${a}`
  }

  /** Moves the chat to project `p`; a switch line carries the project's name. */
  function pick(p: string) {
    if (p === project) return
    setProject(p)
    setMode(null)
    setLines((ls) => [...ls, { from: 'switch', app: p }])
    setAnnounce(true)
  }

  /**
   * His 17:54Z note: once he has acted on an item, Kit says so in the chat and offers what comes next,
   * the next item or other work, so the conversation carries on rather than going quiet.
   */
  function done(card: InboxCard, how: Acted, undo?: () => Promise<unknown>, words?: string) {
    mark(card, true)
    const rest = queue.filter((c) => !handledNow.current.has(keyOf(c)))
    const next = rest.find((c) => projectOfApp(c.app) === projectOfApp(card.app)) ?? null
    const other = next ? null : (rest[0] ?? null)
    const here = label(projectOfApp(card.app))
    // In Chat v2 Kit's next line brings the next item up and asks it, so this one only says what was done.
    // In a quick run-through, the next quick item; when only items to talk through are left, Kit offers them.
    const nextHere = v2 ? inHand(rest.filter((c) => projectOfApp(c.app) === projectOfApp(card.app)), mode) : next
    const restHere = v2 && !nextHere && !!next
    const then = restHere
      ? "That's the quick ones done. The rest need a word from you."
      : next
      ? v2
        ? ''
        : `Reply to answer the next item, or we can define new spec or discuss ${here}.`
      : other
        ? `Nothing else is waiting in ${here}. The next waiting item is in ${label(projectOfApp(other.app))}, below. Or we can define new spec or discuss ${here}.`
        : `That was the last item waiting on you. We can define new spec or discuss ${here}.`
    // Every action can be taken back (BEH-CHAT-6): the write is reversed, and the item comes back to the chat.
    const back = async () => {
      await undo?.()
      mark(card, false)
    }
    const choices = restHere ? [{ label: MODES.talk, pick: () => latest.current.take('talk') }] : undefined
    setLines((ls) => [...ls, { from: 'kit', text: `${ACTED[how].said} “${card.b.title}”${words ? `: “${words}”` : ''}.${then ? ` ${then}` : ''}`, tell: `[He ${ACTED[how].told} ${card.b.id}]`, undo: back, choices }])
  }

  /** Marks an item off this chat, or brings it back after an undo. */
  function mark(card: InboxCard, off: boolean) {
    const now = new Set(handledNow.current)
    if (off) now.add(keyOf(card))
    else now.delete(keyOf(card))
    handledNow.current = now
    setHandled(now)
  }

  /** Runs a Kit line's undo, says so in the chat, and tells the agent. A refused undo says why. */
  async function undoLine(line: Line & { from: 'kit' }) {
    // A second tap while the first is still undoing would reverse it twice.
    if (undoing.current.has(line)) return
    undoing.current.add(line)
    try {
      await line.undo?.()
      setLines((ls) => [
        ...ls.map((l) => (l === line ? { ...line, undone: true } : l)),
        { from: 'kit', text: `Undone: ${line.text.split('. ')[0]}.`, tell: `[He undid this: ${line.tell}]` },
      ])
    } catch (e) {
      undoing.current.delete(line)
      setError(`Could not undo it: ${e instanceof Error ? e.message : String(e)}`)
    }
  }

  /**
   * BEH-CHAT-6 (his 17:53Z note): the agent asked for something to be done. It is done here with the same
   * writes as the page's buttons, so it is his session acting on his word, and each comes with an Undo.
   */
  async function act(action: TriageAction, card: InboxCard | null, about: string) {
    // A write that was refused is said in the thread and told to the agent, so its words claiming it never
    // stand alone; the error line alone would be cleared by his next message.
    const failed = (e: unknown) => {
      const why = e instanceof Error ? e.message : String(e)
      setError(`The agent could not do that: ${why}`)
      setLines((ls) => [...ls, { from: 'kit', text: `That did not go through, so nothing was done: ${why}`, tell: '[Nothing was done: the write was refused]' }])
    }
    if (action.kind === 'note') {
      // On the project the turn was about, not tied to the item, so it works with none in hand (his 19:04Z note).
      const text = action.text
      const since = Date.now()
      try {
        await leaveNote(about, text, undefined, 'chat').catch(async (e) => {
          if (!(await landed(about, text, since))) throw e
        })
        const shown = text.length > 200 ? `${text.slice(0, 200)}…` : text
        setLines((ls) => [
          ...ls,
          { from: 'kit', text: `Saved as a note on ${label(about)}: “${text}”`, tell: `[Kit saved a note: ${shown}]`, undo: () => dismissAnswer(about, null, text) },
        ])
      } catch (e) {
        failed(e)
      }
      return
    }
    if (action.kind === 'question') {
      // BEH-SPECAGENT-3: on the project's notes, marked for the coding agent, which answers it on the card
      // the question is about when it next works. Undone the way a note is.
      const text = `Question for the coding agent: ${action.text}`
      const since = Date.now()
      try {
        await leaveNote(about, text, undefined, 'chat').catch(async (e) => {
          if (!(await landed(about, text, since))) throw e
        })
        setLines((ls) => [
          ...ls,
          {
            from: 'kit',
            text: `Asked the coding agent on ${label(about)}: “${action.text}” It answers when it next works, on the card the question is about.`,
            tell: `[Kit asked the coding agent: ${action.text.slice(0, 200)}]`,
            undo: () => dismissAnswer(about, null, text),
          },
        ])
      } catch (e) {
        failed(e)
      }
      return
    }
    if (action.kind === 'show') {
      // Again, even when it is already the latest item line: he asked to see it. None in hand, nothing to show.
      if (card && !handledNow.current.has(keyOf(card))) setLines((ls) => [...ls, itemLine(card)])
      else setLines((ls) => [...ls, { from: 'kit', text: 'Nothing is in hand to show.', tell: '[Nothing was in hand to show]' }])
      return
    }
    if (action.kind === 'shownote') {
      // BEH-CHAT-12: read-only, so no Undo. Found by the item id it is on or its time, among the notes of the
      // project's apps (the newest three when an item has more).
      const want = action.text.trim()
      const sibling = apps.filter((a) => a.project === projectOfApp(about)).map((a) => a.app)
      const found = (
        await Promise.all((sibling.includes(about) ? sibling : [about]).map((a) => fetchNotes(a).then(({ notes }) => notes.filter((n) => n.behaviour === want || n.at === want).map((note) => ({ app: a, note })), () => [])))
      ).flat()
      if (found.length === 0) {
        setLines((ls) => [...ls, { from: 'kit', text: `There is no note on ${want}, and none at that time.`, tell: `[No note was found for ${want}]` }])
        return
      }
      setLines((ls) => [
        ...ls,
        ...found.slice(-3).map(({ app: a, note }): Line => ({ from: 'note', app: a, note, tell: `[Kit showed the note from ${note.at}${note.behaviour ? ` on ${note.behaviour}` : ''}]` })),
      ])
      return
    }
    if (action.kind === 'undo') {
      // The live lines, not the turn's: he may have acted with a button while the reply was on its way.
      const last = [...linesNow.current].reverse().find((l): l is Line & { from: 'kit' } => l.from === 'kit' && !!l.undo && !l.undone)
      if (last) await undoLine(last)
      else setLines((ls) => [...ls, { from: 'kit', text: 'There is nothing here to undo.', tell: '[There was nothing to undo]' }])
      return
    }
    // Nothing in hand, or he already dealt with it while the reply was on its way: doing it again would write
    // twice. Either way he is told, so the agent's words never claim something that did not happen.
    if (!card || handledNow.current.has(keyOf(card))) {
      setLines((ls) => [
        ...ls,
        { from: 'kit', text: 'The agent meant to act on an item, but none is in hand any more, so nothing was done.', tell: '[Nothing was done: no item was in hand]' },
      ])
      return
    }
    const { app: on, b } = card
    const restore = () => setReview(on, b.id, b.review.state as ReviewState, b.review.note)
    // His kit#1003 18:54Z note: a verdict goes to every card asking the same question (sameAsks); the undo puts
    // each back. A card that refuses the write is left as it was and the rest still go.
    const toSame = async (state: ReviewState, note?: string) => {
      const others = v2 ? sameAs(card).slice(1) : []
      const written: InboxCard[] = []
      for (const c of others) {
        try {
          await setReview(c.app, c.b.id, state, note)
          written.push(c)
          mark(c, true)
        } catch {
          // Said nowhere but here: the card stays waiting, so it comes up again.
        }
      }
      return async () => {
        await restore()
        for (const c of written) {
          await setReview(c.app, c.b.id, c.b.review.state as ReviewState, c.b.review.note)
          mark(c, false)
        }
      }
    }
    try {
      if (action.kind === 'approve') {
        await setReview(on, b.id, 'approved')
        done(card, 'approved', await toSame('approved'))
      } else if (action.kind === 'deny') {
        await setReview(on, b.id, 'denied', action.text)
        done(card, 'denied', await toSame('denied', action.text))
      } else {
        const text = action.text
        await leaveNote(on, text, b.id, 'chat')
        // BEH-CHAT-13: the line quotes what was posted, in full.
        done(card, 'answered', () => dismissAnswer(on, b.id, text), text)
      }
    } catch (e) {
      failed(e)
    }
  }

  /**
   * BEH-SPECAGENT-1 (kit.notes.md#2026-10-31-1643): the agent takes him through the project's first design,
   * topic by topic, and saves each agreed topic as a note for the coding agent to file as unreviewed spec.
   */
  function design(p: string) {
    setDesigning(p)
    void send(`Let's design ${label(p)} from the start. Please lead, one topic at a time.`, p)
  }

  /**
   * `said` is a message Kit's own buttons send for him; his draft stays in the box. `designed` starts design mode.
   */
  async function send(said?: string, designed?: string, hidden = false): Promise<boolean> {
    const text = (said ?? draft).trim()
    if (text === '' || busy) return false
    // His 19:28Z note: help is answered here, with no model call and no reply spent.
    if (asksHelp(text)) {
      setLines((ls) => [...ls, { from: 'user', text, sent: text, app, item: null, local: true }, helpLine()])
      if (said === undefined) setDraft('')
      return true
    }
    // His kit#1003 19:00Z screenshot: typing how to go through the items picks it, as the button does.
    // After "Change it" his next message is his answer, whatever words it uses.
    const last = lines.at(-1)
    const changing = last !== undefined && 'tell' in last && last.tell.startsWith('[He chose to change')
    const typedMode = v2 && !hidden && said === undefined && !changing ? modeSaid(text) : null
    if (typedMode && waiting.some((c) => projectOfApp(c.app) === project)) {
      setDraft('')
      if (typedMode === mode) {
        // Already going that way: Kit asks the item in hand again rather than nothing happening.
        setLines((ls) => [...ls, picked(text), ...(focus ? [askLine(focus)] : [])])
      } else {
        setLines((ls) => [...ls, picked(text)])
        setMode(typedMode)
      }
      return true
    }
    // Naming another project moves the chat there before the message goes, so it goes with that project.
    // Naming another app of this project is not a move (BEH-CHAT-11).
    // A turn Kit sends for him carries the item's title, which may name a project; it never moves the chat.
    const hit = hidden ? null : named(text, apps, app)
    const to = hit !== null && projectOfApp(hit) !== project ? projectOfApp(hit) : null
    const tell = announce || to !== null
    let before = lines
    if (to !== null) {
      before = [...lines, { from: 'switch', app: to, named: true }]
      setProject(to)
      // A new project starts with no mode picked (BEH-CHATV2-3).
      setMode(null)
    }
    // A message that moves the chat by naming a project was not about the new project's item, which he has
    // not seen yet, so it cannot be posted as the answer to it.
    const item = to !== null ? null : focus
    // The turn goes to the app of the item in hand, else the project's home app (BEH-CHAT-11).
    const about = item?.app ?? home(to ?? project)
    const heads = [...(tell ? [`[Now talking about ${to ?? project}]`] : []), ...untold(before)]
    // His words always go whole; what goes ahead of them is cut to fit the server's limit.
    const sent = heads.length > 0 ? `${heads.join(' ').slice(0, MAX_TEXT - text.length - 1)} ${text}` : text
    const after: Line[] = [...before, { from: 'user', text, sent, app: about, item: item?.b.id ?? null, ...(hidden ? { hidden } : {}) }]
    setLines(after)
    if (said === undefined) setDraft('')
    setBusy(true)
    setError(null)
    // The project is fixed while a reply is awaited: the project picker is disabled.
    try {
      const answer = await chatTurn(about, item?.b.id ?? null, toMessages(after.slice(forgotten), v2), (to ?? project) === (designed ?? designing), v2)
      // The chat takes turns, so a reply that only acted still has a line of its own. Appended, not set:
      // anything Kit said while the reply was on its way stays.
      setLines((ls) => [
        ...ls,
        // His 19:01Z screenshot: a reply of no words read "Done." above "That did not go through". Kit's own line
        // says what was done, so in Chat v2 a wordless reply is kept for the agent's history and not shown (the
        // Chat itself is unchanged, BEH-CHATV2-1).
        { from: 'agent', text: answer.reply || 'Done.', app: about, item: item?.b.id ?? null, options: answer.options, ...(v2 && !answer.reply ? { quiet: true } : {}) },
        // BEH-CHAT-16: a reply the model stopped for length is never shown as if it were whole.
        ...(answer.truncated ? [{ from: 'kit', text: CUT_SHORT, tell: '' } satisfies Line] : []),
      ])
      setAnnounce(false)
      setRemaining(answer.remaining)
      if (answer.action) await act(answer.action, item, about)
      // His 19:01Z note ("also it stopped driving"): in Chat v2, a reply that leaves the item in hand open and
      // offers him nothing to tap ends with Kit asking it again, so the chat keeps leading. Not when the item
      // was acted on (the next one comes in by itself), not after a talk-through turn, whose reply asks it, and not
      // when the reply asks him something, which is his to answer first. Nor when another item is now in hand
      // (the agent's undo brings an earlier one back): that one comes in by itself, and asking both would stack
      // two questions with only the newest one's buttons live. Read from the marks, not this render's focus, as
      // the undo's own render may not have happened yet.
      const stillInHand = item && inHand(queue.filter((c) => !handledNow.current.has(keyOf(c)) && projectOfApp(c.app) === projectOfApp(item.app)), mode)
      if (v2 && item && !hidden && !answer.options?.length && !/\?\s*$/.test(answer.reply ?? '') && stillInHand && keyOf(stillInHand) === keyOf(item)) {
        setLines((ls) => [...ls, askLine(item, true)])
      }
      return true
    } catch (e) {
      // His message goes back in the box, so a failed turn costs him nothing to retry. A switch he made by
      // naming a project stays: that was what he said, whether or not the agent answered.
      setLines(before)
      if (said === undefined) setDraft(text)
      if (to !== null) setAnnounce(true)
      setError(e instanceof Error ? e.message : String(e))
      return false
    } finally {
      setBusy(false)
    }
  }

  return (
    <section aria-label="Chat" data-testid="chat" className="chat">
      <header className="chat-head">
        <h1>{v2 ? 'Chat v2' : 'Chat'}</h1>
        <label className="chat-project">
          <span className="muted">Talking about</span>
          <select aria-label="Project" value={project} onChange={(e) => pick(e.target.value)} disabled={busy}>
            {projects.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
        </label>
        {/* His 19:28Z note: what Kit is, and that the chat changes nothing itself. No model call. */}
        <Button type="button" size="sm" variant="ghost" onClick={() => setLines((ls) => [...ls, helpLine()])} disabled={busy}>
          What can Kit do?
        </Button>
        {designing === project ? (
          <p className="muted" data-testid="chat-designing">
            Designing {label(project)}: the agent leads, and saves each topic you agree as a note.{' '}
            <Button type="button" size="sm" variant="ghost" onClick={() => setDesigning(null)} disabled={busy}>
              Stop designing
            </Button>
          </p>
        ) : (
          <Button type="button" size="sm" variant="ghost" onClick={() => design(project)} disabled={busy}>
            Design this project
          </Button>
        )}
      </header>

      <ol className="chat-thread" aria-label="Messages">
        {lines.map((l, i) =>
          l.from === 'switch' ? (
            <li key={i} className="chat-switch muted" data-from="switch">
              Now talking about {label(l.app)}
              {l.named ? ', as you named it' : ''}.
            </li>
          ) : l.from === 'item' ? (
            <li key={i} className="chat-item" data-from="item">
              <p className="muted chat-focus-lead">Top of your stack in {label(l.app)}</p>
              <p className="chat-focus-title">
                <Link to={`/projects/${encodeURIComponent(l.app)}/behaviours/${encodeURIComponent(l.id)}`}>{l.title}</Link>{' '}
                <span className="muted id">{l.id}</span>
              </p>
              {l.ask && <p className="chat-focus-ask">{linked(l.ask)}</p>}
            </li>
          ) : l.from === 'note' ? (
            // BEH-CHAT-12: a note on request, read-only: its text, its answer and where it came from.
            <li key={i} className="chat-item" data-from="note">
              <p className="muted chat-focus-lead">
                Note in {label(l.app)}, {l.note.at}
                {l.note.behaviour && <> on <span className="id">{linked(l.note.behaviour)}</span></>}
                {l.note.from && `, from ${l.note.from.replace('-', ' ')}`}
              </p>
              {l.note.text && <p className="chat-focus-ask">{linked(l.note.text)}</p>}
              {l.note.thread.filter((t) => t.kind === 'answer').map((t, j) => (
                <p key={j} className="chat-focus-ask">
                  Answer: {linked(t.text)}
                </p>
              ))}
            </li>
          ) : l.from === 'kit' ? (
            <li key={i} className="chat-msg" data-from="kit">
              <span className="sr-only">Kit: </span>
              <div className="chat-bubble">{linked(l.text)}</div>
              {l.choices && i === choicesAt && (
                <div className="chat-actions chat-options" role="group" aria-label="Choices">
                  {l.choices.map((c) => (
                    <Button key={c.label} type="button" size="sm" variant="ghost" onClick={c.pick} disabled={busy}>
                      {c.label}
                    </Button>
                  ))}
                </div>
              )}
              {l.undo && (
                <div className="chat-actions">
                  <Button type="button" size="sm" variant="ghost" onClick={() => void undoLine(l)} disabled={busy || l.undone}>
                    {l.undone ? 'Undone' : 'Undo'}
                  </Button>
                </div>
              )}
            </li>
          ) : (l.from === 'user' && l.hidden) || (l.from === 'agent' && l.quiet) ? null : (
            <li key={i} className="chat-msg" data-from={l.from}>
              <span className="sr-only">{l.from === 'user' ? 'You: ' : 'Spec agent: '}</span>
              <div className="chat-bubble">{linked(l.text)}</div>
              {/* His 13:50Z note: the answers it proposes, one tap each. Only under the newest line, and gone once
                  anything follows it; he can always type his own. */}
              {l.from === 'agent' && l.options && i === optionsAt && (
                <div className="chat-actions chat-options" role="group" aria-label="Suggested answers">
                  {l.options.map((o) => (
                    <Button key={o} type="button" size="sm" variant="ghost" onClick={() => void send(o)} disabled={busy}>
                      {o}
                    </Button>
                  ))}
                </div>
              )}
            </li>
          ),
        )}
        {busy && (
          <li className="chat-msg muted" data-from="agent">
            <div className="chat-bubble">The spec agent is replying…</div>
          </li>
        )}
      </ol>

      <div className="chat-dock">
        {focus ? (
          <Focus
            key={keyOf(focus)}
            card={focus}
            column={focusColumn}
            onDone={(how, undo) => done(focus, how, undo)}
            // His 13:49Z note: the item again at the foot of the chat, with no model call and no reply spent.
            onShow={() => setLines((ls) => [...ls, itemLine(focus)])}
            busy={busy}
          />
        ) : v2 && waiting.some((c) => projectOfApp(c.app) === project) ? (
          // BEH-CHATV2-3: nothing is in hand until he picks how to take what is waiting, or when the quick ones are
          // done and only items to talk through are left; he can pick at any time.
          <div className="chat-focus" data-testid="chat-modes">
            {mode !== 'quick' && (
              <Button type="button" size="sm" variant="ghost" onClick={() => take('quick')} disabled={busy}>
                {MODES.quick}
              </Button>
            )}
            <Button type="button" size="sm" variant="ghost" onClick={() => take('talk')} disabled={busy}>
              {MODES.talk}
            </Button>
          </div>
        ) : (
          <div className="chat-focus muted" data-testid="chat-nothing">
            Nothing is waiting on you in {label(project)}. Ask about it, or describe something new for it.
            {elsewhere && (
              <>
                {' '}
                {/* His 17:50Z note: the project first, so the preview is not read as being about this one. */}
                <Button type="button" size="sm" variant="ghost" onClick={() => pick(projectOfApp(elsewhere.app))} disabled={busy}>
                  <strong>{label(elsewhere.app)}</strong>: next waiting is “{elsewhere.b.title}”
                </Button>
              </>
            )}
          </div>
        )}

        <div className="chat-composer">
          <textarea
            aria-label="Message the spec agent"
            rows={1}
            // His 2026-12-11 07:55Z note: under named choices, "Type to suggest a different option or discuss further".
            placeholder={
              focus
                ? v2 && offersOptions
                  ? 'Type to suggest a different option or discuss further'
                  : `Reply to answer it, or ask about anything in ${label(project)}`
                : `Message about ${label(project)}`
            }
            // Room for what goes ahead of his words (the project, the item in view, what he did), under the server's 4000.
            maxLength={MAX_TEXT - 1000}
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            onKeyDown={(e) => {
              // Enter that finishes a phone keyboard's word or an IME composition is not a send. BEH-CHAT-17: on a
              // touch screen (a coarse main pointer) Enter is a new line and only Send sends.
              if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing && !window.matchMedia?.('(pointer: coarse)')?.matches) {
                e.preventDefault()
                void send()
              }
            }}
          />
          <Button type="button" aria-label="Send" onClick={() => void send()} disabled={busy || draft.trim() === ''}>
            ↑
          </Button>
        </div>
        <p className="chat-foot muted">
          Name another project in a message to talk about it instead.
          {remaining !== null && ` ${remaining} replies left today.`}{' '}
          {/* His 19:04Z note: Kit decides what is worth noting; this only asks it to. On v2 it notes by itself (BEH-CHATV2-5). */}
          {!v2 && (
            <Button
              type="button"
              size="sm"
              variant="ghost"
              onClick={() => void send(`Please add what we have agreed in this chat as a note on ${label(project)}.`)}
              disabled={busy || !lines.some((l) => l.from === 'user' && !l.local)}
            >
              Ask Kit to note this chat
            </Button>
          )}{' '}
          {canForget && (
            <Button type="button" size="sm" variant="ghost" onClick={forget} disabled={busy}>
              Forget the chat before {label(project)}
            </Button>
          )}{' '}
          {/* BEH-NOTE-14 (his 2026-11-02 19:05Z note): notes stay, as the quick brain dump, one tap from here. */}
          <Link to={`/projects/${encodeURIComponent(app)}?tab=notes`}>Notes on {label(app)}</Link>
        </p>
        {error && <p role="alert">{error}</p>}
      </div>
      {/* Below the dock, not in the thread: scrolled to the foot of the page, the newest line sits just
          above the docked box rather than under it. */}
      <div ref={end} aria-hidden="true" className="chat-end" />
    </section>
  )
}

/**
 * BEH-CHATV2-3 (his kit#1003 19:35Z note: "two different modes where we can run through quick easy to address
 * items or have more of a discussion"): a quick run-through takes the items he can answer at a glance (none
 * needing context from him), each asked by Kit; talking through puts each to the agent, those needing context
 * first.
 */
type Mode = 'quick' | 'talk'
const MODES: Record<Mode, string> = { quick: 'Run through quick ones', talk: 'Talk some through' }
const isQuick = (c: InboxCard) => !c.b.needsContext
function inHand(here: InboxCard[], mode: Mode | null): InboxCard | undefined {
  if (mode === null) return undefined
  return mode === 'quick' ? here.find(isQuick) : (here.find((c) => !isQuick(c)) ?? here[0])
}

/** How he acted on an item, and how Kit says it in the chat and to the agent (his 17:54Z note). */
type Acted = 'approved' | 'denied' | 'skipped' | 'answered'
const ACTED: Record<Acted, { said: string; told: string }> = {
  approved: { said: 'Approved', told: 'approved' },
  denied: { said: 'Denied, with your correction:', told: 'denied, with his correction,' },
  skipped: { said: 'Skipped for now:', told: 'skipped, for now,' },
  answered: { said: 'Your answer is posted on', told: 'posted his answer to' },
}

/**
 * Undoes a posted answer, or with no `id` a note on the project (BEH-CHAT-6): dismisses the newest note on
 * the item (or the newest with no behaviour) with exactly those words. Git history keeps it, as for any
 * dismissed note. Refused when it is no longer there to dismiss.
 */
async function dismissAnswer(app: string, id: string | null, text: string): Promise<unknown> {
  const { notes } = await fetchNotes(app)
  // Compared with spacing evened out, as the notes file may rewrap what was posted.
  const flat = (s: string) => s.replace(/\s+/g, ' ').trim()
  const on = (n: { behaviour?: string | null }) => (id === null ? !n.behaviour : n.behaviour === id)
  const index = notes.map((n) => on(n) && flat(n.text) === flat(text)).lastIndexOf(true)
  if (index < 0) throw new Error('the note is no longer among the notes, so there is nothing to dismiss')
  return dismissNote(app, index, notes[index].at)
}

/** How long before the write a found note may be stamped: its time is cut to the minute, and the clocks may differ. */
const LANDED_SKEW_MS = 120_000

/**
 * His kit#1003 19:01Z screenshot: saving a note said "Could not reach Kit", yet the note was saved, and his "Try
 * again" saved it a second time (kit-ui.notes.md, 2026-12-10 19:00Z and 19:01Z). A write whose answer was lost
 * may still have landed, so before it is called failed, the project's notes are read for a note with no item
 * and exactly those words. A note the read cannot find, or a read that fails, leaves the failure standing.
 */
async function landed(app: string, text: string, since: number): Promise<boolean> {
  try {
    const { notes } = await fetchNotes(app)
    const flat = (s: string) => s.replace(/\s+/g, ' ').trim()
    // Only a note saved by this write counts: the same words saved earlier must not stand in for it (blind review of
    // kit#1041). A note's time is to the minute ("2026-12-10 19:00Z"), which Safari will not parse with the space.
    return notes.some((n) => !n.behaviour && flat(n.text) === flat(text) && Date.parse(n.at.replace(' ', 'T')) >= since - LANDED_SKEW_MS)
  } catch {
    return false
  }
}

/** The most of an item's question the agent is told inline; the whole card is in its context anyway. */
const MAX_TOLD = 500

/** The item in the thread, with what the agent is told of it (his 19:04Z note). */
/** What the agent is told about the item in hand. */
function inViewTell(card: InboxCard): string {
  const ask = askOf(card)
  return `[In view now: ${card.b.id} "${card.b.title}"${ask ? `, asking: ${ask.slice(0, MAX_TOLD)}` : ''}]`
}

function itemLine(card: InboxCard): Line {
  return { from: 'item', app: card.app, id: card.b.id, title: card.b.title, ask: askOf(card), tell: inViewTell(card) }
}

/** His 19:28Z note: what Kit is, and that the chat changes nothing itself. */
const HELP =
  "Kit keeps your project's spec. Here you discuss and define it with the spec agent; this chat changes no code. A coding agent works in the background to build what the spec says and keep your app up to date. Kit can: approve, deny (with what is true instead) or answer the top item, each with Undo; undo the last thing done to an item; show an item again; save a note for the coding agent; put a technical question to the coding agent, which answers it when it next works; and read whole spec cards. Kit cannot reorder, pause, schedule or change the priority of items, or edit the spec. Asked for any of those, it leaves a note and the coding agent makes the change. Notes are also a quick brain-dump."
const CUT_SHORT = 'That reply was cut short. Ask me to go on.'
const helpLine = (): Line => ({ from: 'kit', text: HELP, tell: '' })
const asksHelp = (text: string) => /^\/?help$/i.test(text.trim())

/** What an item is asking him, in words. */
function askOf({ b }: InboxCard): string | null {
  return b.review.note && b.review.state === 'requested'
    ? b.review.note
    : b.needsContext
      ? `👤 ${b.needsContext}`
      : b.review.state === 'unreviewed'
        ? 'Proposed, and not reviewed yet: approve it, or say what is true instead.'
        : null
}

/**
 * BEH-CHAT-2/3: the item in hand. The item itself, with what it asks, is in the thread from the moment it is
 * in hand (his 19:04Z note), so here it is only its title and the two buttons: Approve and "Skip to next
 * item" are the Inbox's own writes, and either brings up the next item.
 */
function Focus({
  card,
  column,
  onDone,
  onShow,
  busy,
}: {
  card: InboxCard
  /** The item's board column (BEH-CHAT-19); null when the board shows it in none. */
  column: Column | null
  onDone: (how: Acted, undo?: () => Promise<unknown>) => void
  onShow: () => void
  // While a reply is on its way the agent may act on this item itself, so its buttons wait (BEH-CHAT-6).
  busy: boolean
}) {
  const { app, b } = card
  // The card as loaded is its state before this chat touched it, which is what an undo puts back.
  const { write, run } = useWrite(() => onDone('approved', () => setReview(app, b.id, b.review.state as ReviewState, b.review.note)))
  const saving = write.state === 'saving'

  return (
    <div className="chat-focus" data-testid="chat-in-hand">
      <div className="badges">
        {/* The title and question are in the thread just above; here only which item the buttons act on. */}
        <Link to={`/projects/${encodeURIComponent(app)}/behaviours/${encodeURIComponent(b.id)}`} className="muted id" title={b.title}>
          {b.id}
        </Link>
        {/* BEH-CHAT-19 (his note): the state the board shows for it, in words, next to its id. */}
        {column && <span className="chat-state">{COLUMN_TITLE[column]}</span>}
        <Button type="button" size="sm" onClick={() => run(() => setReview(app, b.id, 'approved'))} disabled={saving || busy}>
          Approve
        </Button>
        {/* His 17:48Z note: "Skip" alone read as dismissing it. It only moves on; the item stays waiting. */}
        <Button type="button" size="sm" variant="ghost" onClick={() => onDone('skipped')} disabled={saving || busy}>
          Skip to next item
        </Button>
        {/* His 13:49Z note: when the item is far up the chat, post it again at the bottom. */}
        <Button type="button" size="sm" variant="ghost" onClick={onShow} disabled={saving || busy}>
          Show again
        </Button>
      </div>
      <WriteFeedback write={write} />
    </div>
  )
}
