import { useEffect, useState } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import { useFlags } from './flags'
import { useSession } from './session'

type Page = { label: string; to: string; end?: boolean; shown: boolean }

/**
 * BEH-NAV-4: the top bar's menu. A button opens a list of every global page, a dropdown from the button on a wide
 * screen and a full panel on a phone (index.css). The list is the top bar's only other link.
 *
 * BEH-NAV-5: Notifications is listed for the operator alone. Another signed-in user gets no entry, and the page is
 * still reachable by its URL, where the server answers with an empty feed (BEH-USERS-8).
 *
 * A page whose feature is switched off for this group is left out, as its route is (BEH-FLAGS-2).
 */
export default function TopMenu() {
  const { isOn } = useFlags()
  const session = useSession()
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)

  // Going to a page closes the menu, so the page is not left under it.
  useEffect(() => {
    setOpen(false)
  }, [pathname])

  const notOperator = Boolean(session?.accounts && !session.operator)
  const pages: Page[] = [
    { label: 'Epics', to: '/epics', shown: isOn('FEAT-EPICS') },
    { label: 'All Tickets', to: '/board', shown: isOn('FEAT-BOARD') },
    { label: 'Projects', to: '/', end: true, shown: true },
    { label: 'Settings', to: '/settings', shown: true },
    { label: 'Ideas', to: '/projects/ideas', shown: true },
    { label: 'Principles', to: '/principles', shown: true },
    { label: 'Activity', to: '/activity', shown: isOn('FEAT-ACTIVITY') },
    { label: 'Health', to: '/health', shown: isOn('FEAT-HEALTH') },
    { label: 'Chat', to: '/chat', shown: isOn('FEAT-CHAT') },
    { label: 'Chat v2', to: '/chat2', shown: isOn('FEAT-CHAT-V2') },
    { label: 'Notifications', to: '/notifications', shown: !notOperator && isOn('FEAT-NOTIFICATIONS') },
  ]

  return (
    <div className="top-menu-wrap" onKeyDown={(e) => e.key === 'Escape' && setOpen(false)}>
      <button
        type="button"
        className="top-menu-button"
        aria-expanded={open}
        aria-controls="top-menu"
        onClick={() => setOpen((o) => !o)}
      >
        Menu
      </button>
      {open ? (
        <ul id="top-menu" className="top-menu" aria-label="Global pages" onClick={() => setOpen(false)}>
          {pages
            .filter((p) => p.shown)
            .map((p) => (
              <li key={p.to}>
                <NavLink to={p.to} end={p.end}>
                  {p.label}
                </NavLink>
              </li>
            ))}
        </ul>
      ) : null}
    </div>
  )
}
