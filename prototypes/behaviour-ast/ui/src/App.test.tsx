import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import App from './App'
import { noNotes } from './test/noNotes'
import projectsFixture from './test/fixtures/projects.json'
import snipIt from './test/fixtures/project-snip-it.json'

/**
 * The router's `basename` — kit#49, rule 8.
 *
 * This is the third reader of one value (the other two are vite's `base`, which
 * rewrites the asset URLs, and the API client's prefix). It is tested separately
 * because its failure is the one that looks like nothing is wrong: without a
 * basename every `<Link to="/">` points at the HOST root, and on the shared host
 * Kit is deployed to, the host root is a DIFFERENT APP that answers 200. Pressing
 * "Kit" in the header would quietly leave Kit for the portfolio.
 *
 * No status code anywhere reports that, which is why it is asserted on the `href`
 * the router actually renders rather than on a navigation.
 */

// Answers whatever path the client asks for, so the assertions below are about
// routing and not about the fetch. It also records the paths, which is how the
// prefix reaching the client is observed in the same render as the basename.
function stubServer() {
  const asked: string[] = []
  vi.stubGlobal('fetch', vi.fn((path: string) => {
    asked.push(path)
    const body = path.endsWith('/api/session')
      ? { required: false, signedIn: true }
      : { projects: [] }
    return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve(body) } as Response)
  }))
  return asked
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
  window.history.pushState({}, '', '/')
})

describe('the router under a path prefix', () => {
  it('keeps every link inside Kit when it is served under /kit', async () => {
    // jsdom's location has to be under the prefix too, or react-router correctly
    // refuses to match and renders nothing — which would make this test pass for
    // the wrong reason if it asserted only "no link to /".
    window.history.pushState({}, '', '/kit/')
    vi.stubEnv('BASE_URL', '/kit/')
    const asked = stubServer()

    render(<App />)

    const brand = await screen.findByRole('link', { name: 'Kit' })
    // `/kit` and not `/kit/`: the basename has its trailing slash stripped, for
    // the reason the next test exists. Either spelling navigates, and this is the
    // one the router now emits.
    expect(brand.getAttribute('href')).toBe('/kit')
    // And the same value reached the client in the same render, which is the
    // seam: a basename that worked while the fetches went to the root would be a
    // page that draws and cannot load anything.
    await waitFor(() => expect(asked).toContain('/kit/api/projects'))
  })

  it('🔴 renders at /kit with NO trailing slash — the URL he actually types', async () => {
    // This is the case a real browser caught and the whole server-side suite
    // could not. `BASE_URL` is `/kit/`; react-router matches a basename by
    // `startsWith`, so `/kit/` does not match the location `/kit` and the router
    // renders NOTHING. The symptom was a white page in which the shell, both
    // hashed assets and every API call returned 200 — the server and the bundle
    // were each correct, and only the router had silently declined to match.
    //
    // It is a separate test rather than a tweak to the one above because the two
    // spellings are two different inputs, and the one that was broken is the one
    // a person types ([[feed-it-the-extreme-case]]).
    window.history.pushState({}, '', '/kit')
    vi.stubEnv('BASE_URL', '/kit/')
    stubServer()

    render(<App />)

    // The heading, not the brand link: a router that fails to match still renders
    // the chrome around the <Routes>, so asserting on the header would have
    // passed against the white page.
    expect(await screen.findByRole('heading', { name: 'Projects' })).toBeInTheDocument()
  })

  it('CONTROL: with no prefix the brand link is the root, exactly as it was', async () => {
    // The unset case is the local tool, and it must be untouched. Without this
    // the test above would also pass on a version that hardcoded '/kit/'.
    vi.stubEnv('BASE_URL', '/')
    const asked = stubServer()

    render(<App />)

    const brand = await screen.findByRole('link', { name: 'Kit' })
    expect(brand.getAttribute('href')).toBe('/')
    await waitFor(() => expect(asked).toContain('/api/projects'))
  })
})

describe('BEH-NAV-1: every page carries the navbar', () => {
  // One of each page the card names: the project list, the board, a project, a feature and a behaviour.
  const pages: [string, string][] = [
    ['the project list', '/'],
    ['the board', '/board'],
    ['a project', '/projects/snip-it'],
    ['a feature', '/projects/snip-it/features/FEAT-APP'],
    ['a behaviour', `/projects/snip-it/behaviours/${snipIt.behaviours[0].id}`],
  ]

  it.each(pages)('%s renders the navbar, with the Inbox and the menu in it, and the board and the projects in the menu', async (_name, path) => {
    window.history.pushState({}, '', path)
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const notes = noNotes(url, init)
        if (notes) return notes
        const body = url.endsWith('/api/session')
          ? { required: false, signedIn: true }
          : url.endsWith('/api/projects')
            ? projectsFixture
            : url.endsWith('/api/projects/snip-it')
              ? snipIt
              : null
        return body
          ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
          : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
      }),
    )

    render(<App />)

    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).getByRole('link', { name: 'Inbox' })).toBeInTheDocument()
    const menu = await openMenu()
    expect(within(menu).getByRole('link', { name: 'All Tickets' })).toBeInTheDocument()
    expect(within(menu).getByRole('link', { name: 'Projects' })).toBeInTheDocument()
  })
})

/** The server for the navbar and board tests below: the session, the project list, and one project's detail. */
function stubKitServer(detail: object = snipIt) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init?: RequestInit) => {
      const notes = noNotes(url, init)
      if (notes) return notes
      const body = url.endsWith('/api/session')
        ? { required: false, signedIn: true }
        : url.endsWith('/api/projects')
          ? projectsFixture
          : url.endsWith('/api/projects/snip-it')
            ? detail
            : url.endsWith('/tickets')
              ? { on: true, tickets: [] }
              : null
      return body
        ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
        : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
    }),
  )
}

describe('BEH-TICKET-6: the navbar and the boards show only the epic board and the ticket board', () => {
  it('the global menu links to the epic board and the ticket board, and neither the feature board nor the spec board is in it (BEH-TICKET-6)', async () => {
    window.history.pushState({}, '', '/board')
    stubKitServer()
    render(<App />)
    const menu = await openMenu()
    expect(within(menu).getByRole('link', { name: 'Epics' })).toHaveAttribute('href', '/epics')
    expect(within(menu).getByRole('link', { name: 'All Tickets' })).toHaveAttribute('href', '/board')
    expect(within(menu).queryByRole('link', { name: 'Features' })).not.toBeInTheDocument()
    expect(within(menu).queryByRole('link', { name: 'Stages' })).not.toBeInTheDocument()
    expect(within(menu).queryByRole('link', { name: 'Board' })).not.toBeInTheDocument()
  })

  it('the board switch offers the epic board and the ticket board and no feature or spec view (BEH-TICKET-6)', async () => {
    window.history.pushState({}, '', '/board')
    stubKitServer()
    render(<App />)
    const views = await screen.findByRole('navigation', { name: 'Board view' })
    expect(within(views).getAllByRole('link').map((a) => a.textContent)).toEqual(['Epics', 'Tickets'])
    expect(within(views).getByRole('link', { name: 'Tickets' })).toHaveAttribute('aria-current', 'page')
  })

  it('BEH-EPIC-4 is its own page: /epics opens the epic board, with no switch option standing for it (BEH-TICKET-6)', async () => {
    window.history.pushState({}, '', '/epics')
    stubKitServer()
    render(<App />)
    expect(await screen.findByRole('region', { name: 'Epics' })).toBeInTheDocument()
    const views = screen.getByRole('navigation', { name: 'Board view' })
    expect(within(views).getByRole('link', { name: 'Epics' })).toHaveAttribute('aria-current', 'page')
    expect(within(await openMenu()).getByRole('link', { name: 'Epics' })).toHaveAttribute('aria-current', 'page')
  })

  it('a spec a ticket names still has its page, opened by its id (BEH-TICKET-6)', async () => {
    const spec = snipIt.behaviours[0]
    window.history.pushState({}, '', `/projects/snip-it/behaviours/${spec.id}`)
    stubKitServer()
    render(<App />)
    expect(await screen.findByRole('heading', { level: 1, name: spec.title })).toBeInTheDocument()
  })

  it("a ticket's feature page still opens from its feature branch (BEH-TICKET-6)", async () => {
    window.history.pushState({}, '', '/projects/snip-it/features/FEAT-APP')
    stubKitServer({ ...snipIt, features: [{ id: 'FEAT-APP', title: 'The app feature', in: [], at: 'snip-it.beh:1' }] })
    render(<App />)
    expect(await screen.findByRole('heading', { level: 1, name: 'The app feature' })).toBeInTheDocument()
  })

  it('the feature and spec pages stay reachable by their own URLs after the boards leave the top bar (BEH-TICKET-6)', async () => {
    window.history.pushState({}, '', `/projects/snip-it/behaviours/${snipIt.behaviours[0].id}`)
    stubKitServer()
    render(<App />)
    expect(await screen.findByRole('heading', { level: 1, name: snipIt.behaviours[0].title })).toBeInTheDocument()
  })
})

describe('BEH-TICKET-1: the navbar and the board page show no feature board', () => {
  it('the board page keeps its ticket view and the navbar has no Features link (BEH-TICKET-1)', async () => {
    window.history.pushState({}, '', '/board?project=snip-it')
    stubKitServer()
    render(<App />)
    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).queryByRole('link', { name: 'Features' })).not.toBeInTheDocument()
    const views = screen.getByRole('navigation', { name: 'Board view' })
    expect(within(views).queryByRole('link', { name: 'Features' })).not.toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: /^Tickets/ })).toBeInTheDocument()
  })
})

describe('BEH-SPACE-5: the main navigation keeps only the global places above projects', () => {
  // The same stub as BEH-NAV-1: the project list and the session answer, and the flags cannot be read,
  // so every entry is shown. What is asserted is which entries are in the bar, not whether they are on.
  function stubAll() {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const notes = noNotes(url, init)
        if (notes) return notes
        const body = url.endsWith('/api/session')
          ? { required: false, signedIn: true }
          : url.endsWith('/api/projects')
            ? projectsFixture
            : null
        return body
          ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
          : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
      }),
    )
  }

  it('BEH-SPACE-5 keeps Projects and Settings in the menu, the Inbox in the top bar (BEH-NAV-4), and no Runs link (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/')
    stubAll()
    render(<App />)

    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).getByRole('link', { name: 'Inbox' })).toHaveAttribute('href', '/inbox')
    const menu = await openMenu()
    expect(within(menu).getByRole('link', { name: 'Projects' })).toHaveAttribute('href', '/')
    expect(within(menu).getByRole('link', { name: 'Settings' })).toHaveAttribute('href', '/settings')
    expect(within(nav).queryByRole('link', { name: 'Runs' })).not.toBeInTheDocument()
    expect(within(menu).queryByRole('link', { name: 'Runs' })).not.toBeInTheDocument()
  })

  it('BEH-SPACE-5 reaches the all-projects Inbox from the entry page as well as the top bar (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/')
    stubAll()
    render(<App />)

    expect(await screen.findByRole('link', { name: 'Inbox across every project' })).toHaveAttribute('href', '/inbox')
  })

  async function expectTabBar(page: string, current: string) {
    window.history.pushState({}, '', `/projects/snip-it/${page}`)
    // BEH-SPACE-6: the bar holds the project's own tabs, Principles included for a project that has some.
    stubKitServer({ ...snipIt, principles: [{ name: 'Readability', text: 'a human can read it', global: false, at: 'x:1' }] })
    render(<App />)

    const nav = await screen.findByRole('navigation', { name: 'This project' })
    for (const name of ['Overview', 'Features', 'Questions', 'Inbox', 'Runs', 'Notes', 'Schedule', 'Settings']) {
      expect(within(nav).getByRole('link', { name })).toBeInTheDocument()
    }
    expect(await within(nav).findByRole('link', { name: 'Principles' })).toBeInTheDocument()
    expect(within(nav).getByRole('link', { name: 'Overview' })).toHaveAttribute('href', '/projects/snip-it')
    expect(within(nav).getByRole('link', { name: 'Runs' })).toHaveAttribute('href', '/projects/snip-it/runs')
    expect(within(nav).getByRole('link', { name: current })).toHaveAttribute('aria-current', 'page')
    expect(within(nav).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  }

  it('BEH-SPACE-6 the project runs page carries the project tab bar, with that page current', () => expectTabBar('runs', 'Runs'))
  it('BEH-SPACE-6 the project inbox page carries the project tab bar, with that page current', () => expectTabBar('inbox', 'Inbox'))
  it('BEH-SPACE-6 the project settings page carries the project tab bar, with that page current', () => expectTabBar('settings', 'Settings'))
})

describe('BEH-NAV-4: the top bar holds the Inbox and a menu, and a project has its own tab row', () => {
  it('on the board, the top bar holds only the Inbox and a menu button, with no Epics, Tickets, Projects or Settings button in it (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/board')
    stubKitServer()
    render(<App />)
    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).getAllByRole('link').map((a) => a.textContent)).toEqual(['Inbox'])
    expect(within(nav).getByRole('button', { name: 'Menu' })).toBeInTheDocument()
    for (const name of ['Epics', 'Tickets', 'Projects', 'Settings']) {
      expect(within(nav).queryByRole('button', { name })).not.toBeInTheDocument()
    }
  })

  it('the menu button opens the menu, and the menu lists Epics, All Tickets, Projects, Settings, Ideas, Principles, Activity, Health and Chat, each linking to its own page (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/epics')
    stubKitServer()
    render(<App />)
    const button = await screen.findByRole('button', { name: 'Menu' })
    expect(button).toHaveAttribute('aria-expanded', 'false')
    const menu = await openMenu()
    expect(button).toHaveAttribute('aria-expanded', 'true')
    const pages: [string, string][] = [
      ['Epics', '/epics'],
      ['All Tickets', '/board'],
      ['Projects', '/'],
      ['Settings', '/settings'],
      ['Ideas', '/projects/ideas'],
      ['Principles', '/principles'],
      ['Activity', '/activity'],
      ['Health', '/health'],
      ['Chat', '/chat'],
    ]
    for (const [name, href] of pages) expect(within(menu).getByRole('link', { name })).toHaveAttribute('href', href)
  })

  it('under a project the project tab row (Overview, Chat, Inbox, Board, Runs, Health, Notes, Settings) is unchanged and sits beneath the top bar, and the menu does not replace it (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/projects/snip-it')
    stubKitServer()
    render(<App />)
    const tabs = await screen.findByRole('navigation', { name: 'This project' })
    for (const name of ['Overview', 'Chat', 'Inbox', 'Board', 'Runs', 'Health', 'Notes', 'Settings']) {
      expect(within(tabs).getByRole('link', { name })).toBeInTheDocument()
    }
    expect(document.querySelector('header')!.compareDocumentPosition(tabs) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(within(screen.getByRole('navigation', { name: 'Main' })).getByRole('button', { name: 'Menu' })).toBeInTheDocument()
  })

  it('opening a project shows its views as a tab row beneath the top bar, and the tab for the current page is marked active (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/projects/snip-it/inbox')
    stubKitServer()
    render(<App />)
    const tabs = await screen.findByRole('navigation', { name: 'This project' })
    expect(tabs.closest('header')).toBeNull()
    expect(document.querySelector('header')!.compareDocumentPosition(tabs) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(within(tabs).getByRole('link', { name: 'Inbox' })).toHaveAttribute('aria-current', 'page')
    expect(within(tabs).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  })

  it('the tab row appears on every page under a project (spec, notes, chat, runs, health, settings), and every tab stays inside that project (BEH-NAV-4)', async () => {
    const feature = { id: 'FEAT-APP', title: 'The app feature', in: [], at: 'snip-it.beh:1' }
    const pages: [string, string][] = [
      [`/projects/snip-it/features/${feature.id}`, 'Overview'],
      ['/projects/snip-it?tab=notes', 'Notes'],
      ['/chat?project=snip-it', 'Chat'],
      ['/projects/snip-it/runs', 'Runs'],
      ['/projects/snip-it/health', 'Health'],
      ['/projects/snip-it/settings', 'Settings'],
    ]
    for (const [path, current] of pages) {
      window.history.pushState({}, '', path)
      stubKitServer({ ...snipIt, features: [feature] })
      const { unmount } = render(<App />)
      const tabs = await screen.findByRole('navigation', { name: 'This project' })
      for (const link of within(tabs).getAllByRole('link')) expect(link.getAttribute('href'), path).toMatch(/snip-it/)
      expect(within(tabs).getByRole('link', { name: current }), path).toHaveAttribute('aria-current', 'page')
      unmount()
    }
  })

  it('the project tab row changes only the layout: the project page keeps its heading, its tab row and its behaviours (BEH-NAV-4)', async () => {
    window.history.pushState({}, '', '/projects/snip-it')
    stubKitServer()
    render(<App />)
    expect(await screen.findByRole('heading', { level: 1, name: 'snip-it' })).toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: 'This project' })).toBeInTheDocument()
    expect((await screen.findAllByText(snipIt.behaviours[0].title)).length).toBeGreaterThan(0)
  })
})

/** BEH-NAV-5: the operator, and a signed-in user who is not. The server answers the feed by who asks (BEH-USERS-8). */
const OPERATOR_MESSAGE = 'Woke to build the top bar'
const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
const ann = { required: true, signedIn: true, accounts: true, user: 'ann' }

function stubSignedIn(session: object) {
  const operator = 'operator' in session
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init?: RequestInit) => {
      const notes = noNotes(url, init)
      if (notes) return notes
      const body = url.endsWith('/api/session')
        ? session
        : url.endsWith('/api/projects')
          ? projectsFixture
          : url.endsWith('/api/notifications')
            ? {
                entries: operator ? [{ at: '2026-12-01T23:00:00Z', kind: 'wake', text: OPERATOR_MESSAGE }] : [],
                skipped: 0,
                reason: null,
              }
            : null
      return body
        ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
        : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
    }),
  )
}

/** BEH-NAV-4: opens the top bar's menu and returns its list of pages. */
async function openMenu(): Promise<HTMLElement> {
  fireEvent.click(await screen.findByRole('button', { name: 'Menu' }))
  return screen.getByRole('list', { name: 'Global pages' })
}

describe('BEH-NAV-5: Notifications is a menu entry for him alone', () => {
  it('the operator sees a Notifications entry in the menu, and it opens the notifications page (BEH-NAV-5)', async () => {
    window.history.pushState({}, '', '/')
    stubSignedIn(james)
    render(<App />)
    const menu = await openMenu()
    const entry = within(menu).getByRole('link', { name: 'Notifications' })
    expect(entry).toHaveAttribute('href', '/notifications')
    fireEvent.click(entry)
    expect(await screen.findByRole('heading', { name: 'Notifications' })).toBeInTheDocument()
    expect(await screen.findByText(OPERATOR_MESSAGE)).toBeInTheDocument()
  })

  it('a signed-in user who is not the operator sees no Notifications entry in the menu, and opening /notifications directly shows an empty feed and never the messages of the operator (BEH-NAV-5)', async () => {
    window.history.pushState({}, '', '/')
    stubSignedIn(ann)
    const { unmount } = render(<App />)
    const menu = await openMenu()
    expect(within(menu).queryByRole('link', { name: 'Notifications' })).not.toBeInTheDocument()
    unmount()

    window.history.pushState({}, '', '/notifications')
    stubSignedIn(ann)
    render(<App />)
    expect(await screen.findByText('The agent has not said anything yet.')).toBeInTheDocument()
    expect(screen.queryByText(OPERATOR_MESSAGE)).not.toBeInTheDocument()
  })

  it('Notifications is not a button in the top bar for any user (BEH-NAV-5)', async () => {
    for (const session of [james, ann]) {
      window.history.pushState({}, '', '/')
      stubSignedIn(session)
      const { unmount } = render(<App />)
      const nav = await screen.findByRole('navigation', { name: 'Main' })
      expect(within(nav).queryByRole('button', { name: 'Notifications' })).not.toBeInTheDocument()
      expect(within(nav).queryByRole('link', { name: 'Notifications' })).not.toBeInTheDocument()
      unmount()
    }
    })
  })

describe('BEH-NAV-1: Kit opens on the projects page', () => {
  // The project list, the session and the flags answer; every other read is a 404, so the page under test is the only one filled.
  function stubSite() {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const notes = noNotes(url, init)
        if (notes) return notes
        const body = url.endsWith('/api/session')
          ? { required: false, signedIn: true }
          : url.endsWith('/api/projects')
            ? projectsFixture
            : url.endsWith('/api/projects/snip-it')
              ? snipIt
              : null
        return body
          ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
          : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
      }),
    )
  }

  it('BEH-NAV-1: at / shows the projects page with the navbar, and marks Projects as the view you are on', async () => {
    window.history.pushState({}, '', '/')
    stubSite()
    render(<App />)

    expect(await screen.findByRole('heading', { name: 'Projects', level: 1 })).toBeInTheDocument()
    const nav = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(nav).getByRole('button', { name: 'Menu' })).toBeInTheDocument()
    const menu = await openMenu()
    expect(within(menu).getByRole('link', { name: 'Projects' })).toHaveAttribute('aria-current', 'page')
    expect(within(menu).getByRole('link', { name: 'All Tickets' })).not.toHaveAttribute('aria-current')
  })

  it('BEH-NAV-1: the navbar board link opens the board from the projects page', async () => {
    window.history.pushState({}, '', '/')
    stubSite()
    render(<App />)

    await screen.findByRole('heading', { name: 'Projects', level: 1 })
    const menu = await openMenu()
    fireEvent.click(within(menu).getByRole('link', { name: 'All Tickets' }))
    expect(await screen.findByRole('heading', { name: /^Board/, level: 1 })).toBeInTheDocument()
    expect(window.location.pathname).toBe('/board')
  })
})

describe('BEH-NAV-6: the project name shares the tab row line, and the top bar stays global', () => {
  it('the top bar still holds only the Inbox and the menu, and no global page moves into the project header line (BEH-NAV-6)', async () => {
    window.history.pushState({}, '', '/projects/snip-it/inbox')
    stubKitServer()
    render(<App />)
    const bar = await screen.findByRole('navigation', { name: 'Main' })
    expect(within(bar).getAllByRole('link').map((a) => a.textContent)).toEqual(['Inbox'])
    expect(within(bar).getByRole('button', { name: 'Menu' })).toBeInTheDocument()
    const head = (await screen.findByRole('navigation', { name: 'This project' })).closest('.project-head') as HTMLElement
    expect(head).not.toBeNull()
    // The header line holds the project's own tabs; the global Settings is not one of them, the project's is.
    for (const name of ['Epics', 'Projects']) expect(within(head).queryByRole('link', { name })).toBeNull()
    expect(within(head).getByRole('link', { name: 'Settings' })).toHaveAttribute('href', '/projects/snip-it/settings')
    expect(within(head).getByRole('link', { name: 'Tickets' })).toHaveAttribute('href', '/projects/snip-it/tickets')
    expect(within(head).getByText('snip-it', { selector: '.project-name' })).toBeInTheDocument()
  })
})

describe("BEH-NAV-7: a project's Tickets tab opens that project's tickets under its tab row", () => {
  it('the Tickets tab is marked on its page, and the page holds the project tickets (BEH-NAV-7)', async () => {
    window.history.pushState({}, '', '/projects/snip-it/tickets')
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const notes = noNotes(url, init)
        if (notes) return notes
        const body = url.endsWith('/api/session')
          ? { required: false, signedIn: true }
          : url.endsWith('/api/projects')
            ? projectsFixture
            : url.endsWith('/api/projects/snip-it')
              ? snipIt
              : url.endsWith('/api/projects/snip-it/tickets')
                ? { on: true, tickets: [{ slug: 'snip-one', title: 'Snip one', state: 'ready', priority: 1, cards: [], pullRequest: null, blockedBecause: null, comments: [] }] }
                : null
        return body
          ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
          : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
      }),
    )
    render(<App />)
    const tabs = await screen.findByRole('navigation', { name: 'This project' })
    expect(within(tabs).getByRole('link', { name: 'Tickets' })).toHaveAttribute('aria-current', 'page')
    expect(await screen.findByText('Snip one')).toBeInTheDocument()
    expect(document.querySelector('main')!.querySelectorAll('h2, h3')).toHaveLength(0)
  })
})
