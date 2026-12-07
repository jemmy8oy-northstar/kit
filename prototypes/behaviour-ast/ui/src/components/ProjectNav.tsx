import { useEffect, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { Badge } from '@jemmy8oy-northstar/design-system'
import { loadTickets } from '../tickets'
import { useFlags } from './flags'
import { useSession } from './session'
import { useReloadableResource } from '../hooks/useResource'
import { filesOf } from '../projectFiles'
import { waitingOn } from '../asks'

/** The project page's tabs (BEH-FEAT-6, BEH-FEAT-7): each is the project page with `?tab=`. */
const PAGE_TABS = ['features', 'questions', 'notes', 'schedule', 'principles', 'architecture']

type Entry = { label: string; to: string; current: boolean; count?: { n: number; tone: 'warning' | 'neutral' } }

/**
 * BEH-SPACE-6 (claude-code-bot#151): one tab bar for a project's pages, as on GitHub, so its runs,
 * inbox and settings are reachable from each other. Visibility follows the links it replaced:
 * Chat, Inbox and Board when their feature is on; Runs not for a signed-in non-operator (BEH-USERS-9).
 *
 * The project page's own tabs are entries here too, so the page has no tab row of its own
 * (BEH-SPACE-6, BEH-FEAT-6): Features and Questions always; Notes and Schedule; Principles and
 * Architecture only for a project that has principles or decisions (BEH-FEAT-7, BEH-ARCH-1).
 * `open` is the number of open notes, once the project page has read them (BEH-FEAT-7).
 * BEH-TICKET-9: the Board tab goes once the project's tickets are written, as the ticket board replaces it;
 * the project page and its spec pages stay. A project whose tickets cannot be read keeps the tab.
 */
export default function ProjectNav({ app, open, heading }: { app: string; open?: number | null; heading?: boolean }) {
  const flags = useFlags()
  const session = useSession()
  const { pathname, search } = useLocation()
  const { resource } = useReloadableResource(() => filesOf(app), [app])
  const files = resource.state === 'ready' ? resource.value : []
  const principles = files.some((f) => (f.principles?.length ?? 0) > 0)
  const decisions = files.some((f) => (f.decisions?.length ?? 0) > 0)
  const waiting = files.length ? waitingOn(files) : 0
  const [migrated, setMigrated] = useState(false)

  useEffect(() => {
    let live = true
    loadTickets(app)
      .then((list) => {
        if (live) setMigrated((list?.tickets.length ?? 0) > 0)
      })
      .catch(() => {})
    return () => {
      live = false
    }
  }, [app])

  const name = encodeURIComponent(app)
  const base = `/projects/${name}`
  // BEH-NAV-4: a behaviour, feature or epic page is part of the project's spec, so Overview is the tab it sits under.
  const onSpec = /^\/projects\/[^/]+\/(features|behaviours|epics)\//.test(pathname)
  // Which of the project page's own tabs is on screen; with none picked, or one the project lacks, it is the overview.
  const asked = new URLSearchParams(search).get('tab')
  const present = ['features', 'questions', 'notes', 'schedule', ...(principles ? ['principles'] : []), ...(decisions ? ['architecture'] : [])]
  const here = pathname === base ? (asked && PAGE_TABS.includes(asked) && present.includes(asked) ? asked : 'overview') : null
  const page = (tab: string) => ({ to: `${base}?tab=${tab}`, current: here === tab })

  const tabs: Entry[] = [
    { label: 'Overview', to: base, current: here === 'overview' || onSpec },
    { label: 'Features', ...page('features') },
    { label: 'Questions', ...page('questions'), count: waiting > 0 ? { n: waiting, tone: 'warning' } : undefined },
    ...(flags.isOn('FEAT-CHAT') ? [{ label: 'Chat', to: `/chat?project=${name}`, current: pathname === '/chat' }] : []),
    ...(flags.isOn('FEAT-INBOX') ? [{ label: 'Inbox', to: `${base}/inbox`, current: pathname === `${base}/inbox` }] : []),
    ...(flags.isOn('FEAT-BOARD') && !migrated ? [{ label: 'Board', to: `/board?project=${name}`, current: pathname === '/board' }] : []),
    // BEH-NAV-7: the project's tickets, as the ticket board orders them (ticketColumns), for this project alone.
    ...(flags.isOn('FEAT-BOARD') ? [{ label: 'Tickets', to: `${base}/tickets`, current: pathname === `${base}/tickets` }] : []),
    ...(!(session?.accounts && !session.operator)
      ? [{ label: 'Runs', to: `${base}/runs`, current: pathname === `${base}/runs` }]
      : []),
    ...(flags.isOn('FEAT-HEALTH') ? [{ label: 'Health', to: `${base}/health`, current: pathname === `${base}/health` }] : []),
    { label: 'Notes', ...page('notes'), count: open ? { n: open, tone: 'neutral' } : undefined },
    { label: 'Schedule', ...page('schedule') },
    ...(principles ? [{ label: 'Principles', ...page('principles') }] : []),
    ...(decisions ? [{ label: 'Architecture', ...page('architecture') }] : []),
    // BEH-PROJCONF-1: each project's integrations page, where its secrets are configured.
    { label: 'Integrations', to: `${base}/integrations`, current: pathname === `${base}/integrations` },
    { label: 'Settings', to: `${base}/settings`, current: pathname === `${base}/settings` },
  ]

  const list = (
    <nav className="tabs project-nav" aria-label="This project">
      {tabs.map((t) => (
        <Link key={t.label} to={t.to} aria-current={t.current ? 'page' : undefined}>
          {t.label}
          {t.count ? (
            <>
              {' '}
              <Badge tone={t.count.tone}>{t.count.n}</Badge>
            </>
          ) : null}
        </Link>
      ))}
    </nav>
  )

  // BEH-NAV-6: the name is at the left of the tab row, on the same line; on a phone the tabs fold into one menu.
  const phone = usePhone()
  return (
    <div className="project-head">
      {heading ? <h1 className="project-name">{app}</h1> : <span className="project-name">{app}</span>}
      {phone ? <ProjectMenu>{list}</ProjectMenu> : list}
    </div>
  )
}

/** BEH-NAV-6: a phone's narrow width, where the project's tabs fold into one menu button. */
const PHONE = '(max-width: 40rem)'

function usePhone(): boolean {
  const query = () => (typeof window.matchMedia === 'function' ? window.matchMedia(PHONE) : null)
  const [phone, setPhone] = useState(() => !!query()?.matches)
  useEffect(() => {
    const media = query()
    if (!media) return
    const onChange = () => setPhone(media.matches)
    media.addEventListener?.('change', onChange)
    return () => media.removeEventListener?.('change', onChange)
  }, [])
  return phone
}

/** BEH-NAV-6: the one button beside the name on a phone; opened, it holds the same tabs, with the current one marked. */
function ProjectMenu({ children }: { children: React.ReactNode }) {
  const [open, setOpen] = useState(false)
  return (
    <div className="project-menu">
      <button type="button" aria-label="Project menu" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        Menu
      </button>
      {open && children}
    </div>
  )
}
