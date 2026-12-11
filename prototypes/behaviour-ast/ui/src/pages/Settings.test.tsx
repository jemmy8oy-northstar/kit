import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import SignIn from '../components/SignIn'
import Settings, { GitHubReturn, ProjectSettings } from './Settings'
import { githubNavigation } from '../components/githubNavigation'

/**
 * BEH-USERS-1 / BEH-USERS-8: user accounts in the browser.
 *
 * What the server cannot see: with accounts OFF the page must be the Kit it
 * always was (no user-name field, a body of exactly `{ password }`, no account
 * area), and with them ON the right form must reach the right person.
 */

type Posted = { path: string; body: unknown }

/** A session that answers GET with `sessions` in turn (last one repeats) and records every POST. */
function server(sessions: unknown[], reply?: { status: number; body: unknown }, projects: unknown[] = [], order: string[] = ['health'], wake: string | null = null) {
  const posted: Posted[] = []
  let gets = 0
  const fn = vi.fn((path: string, init?: RequestInit) => {
    if (init?.method === 'POST') {
      const sent = JSON.parse(init.body as string)
      posted.push({ path, body: sent })
      const r = reply ?? { status: 200, body: { ok: true, signedIn: true, user: 'sam' } }
      if (path === '/api/settings/wake' && r.status < 400) wake = '2026-11-07T02:15:00Z'
      if (path === '/api/settings/idle' && r.status < 400) order = sent.order
      return Promise.resolve({
        ok: r.status < 400, status: r.status, json: () => Promise.resolve(r.body),
      } as Response)
    }
    if (path === '/api/session') {
      const s = sessions[Math.min(gets++, sessions.length - 1)]
      return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve(s) } as Response)
    }
    if (path === '/api/projects') {
      return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve({ projects }) } as Response)
    }
    if (path === '/api/settings/idle') {
      return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve({ idle: order[0] ?? 'idle', order }) } as Response)
    }
    if (path === '/api/settings/wake') {
      return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve({ requested: wake }) } as Response)
    }
    throw new Error(`unexpected fetch to ${path}`)
  })
  return { fn, posted }
}

afterEach(() => { vi.unstubAllGlobals() })

const app = (
  <>
    <MemoryRouter><Settings /></MemoryRouter>
    <p>the corpus</p>
  </>
)

// BEH-SPACE-5: a project's configuration lives on that project's own settings page, not the global one.
const projectPage = (
  <MemoryRouter initialEntries={['/projects/snip-it/settings']}>
    <Routes>
      <Route path="/projects/:app/settings" element={<ProjectSettings />} />
    </Routes>
  </MemoryRouter>
)

describe('sign-in with accounts', () => {
  it('has no user name field and sends only { password } when accounts are off', async () => {
    const s = server([{ required: true, signedIn: false }])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'pw' } })
    expect(screen.queryByLabelText('User name')).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(await screen.findByText('the corpus')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/session', body: { password: 'pw' } }])
    expect(screen.queryByText(/Signed in as/)).not.toBeInTheDocument()
  })

  it('shows a user name field and sends { username, password } when accounts are on', async () => {
    const s = server([
      { required: true, signedIn: false, accounts: true },
      { required: true, signedIn: true, accounts: true, user: 'sam' },
    ])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    const name = await screen.findByLabelText('User name')
    expect(name).toHaveAttribute('autocomplete', 'username')
    fireEvent.change(name, { target: { value: 'sam' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'a-long-password' } })
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(await screen.findByText('the corpus')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/session', body: { username: 'sam', password: 'a-long-password' } }])
    expect(screen.getByText('Signed in as sam')).toBeInTheDocument()
  })

  it('leaves the user name optional: empty sends { password } (the operator)', async () => {
    const s = server([
      { required: true, signedIn: false, accounts: true },
      { required: true, signedIn: true, accounts: true, user: 'james', operator: true },
    ])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'pw' } })
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(await screen.findByText('the corpus')).toBeInTheDocument()
    expect(s.posted[0].body).toEqual({ password: 'pw' })
  })
})

describe('Settings page (BEH-SETTINGS-1)', () => {
  it('says this Kit has no accounts when they are off, even when signed in', async () => {
    vi.stubGlobal('fetch', server([{ required: false, signedIn: true }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Settings' })).toBeInTheDocument()
    expect(screen.getByText(/has no user accounts/)).toBeInTheDocument()
    expect(screen.queryByText(/Signed in as/)).not.toBeInTheDocument()
  })

  it('tells the operator Kit runs on its own GitHub App', async () => {
    vi.stubGlobal('fetch', server([
      { required: true, signedIn: true, accounts: true, user: 'james', operator: true },
    ]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'GitHub' })).toBeInTheDocument()
    expect(screen.getByText(/through its own GitHub App/)).toBeInTheDocument()
  })

  it('sends a GitHub return that lands elsewhere on to Settings, query intact', async () => {
    vi.stubGlobal('fetch', server([{ required: false, signedIn: true }]).fn)
    render(
      <MemoryRouter initialEntries={['/?installation_id=42&setup_action=install']}>
        <GitHubReturn />
        <Routes>
          <Route path="/" element={<p>the projects</p>} />
          <Route path="/settings" element={<Probe />} />
        </Routes>
      </MemoryRouter>,
    )
    expect(await screen.findByText('/settings?installation_id=42&setup_action=install')).toBeInTheDocument()
  })

  it('leaves every other page where it is', () => {
    render(
      <MemoryRouter initialEntries={['/board?app=kit']}>
        <GitHubReturn />
        <Routes><Route path="/board" element={<p>the board</p>} /></Routes>
      </MemoryRouter>,
    )
    expect(screen.getByText('the board')).toBeInTheDocument()
  })
})

function Probe() {
  const { pathname, search } = useLocation()
  return <p>{pathname + search}</p>
}

describe('Account area', () => {

  it('offers only "Add a user" to the operator', async () => {
    vi.stubGlobal('fetch', server([
      { required: true, signedIn: true, accounts: true, user: 'james', operator: true },
    ]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Signed in as james')).toBeInTheDocument()
    expect(screen.getByLabelText('User name')).toBeInTheDocument()
    expect(screen.queryByLabelText('Current password')).not.toBeInTheDocument()
  })

  it('offers only "Change password" to anyone else', async () => {
    vi.stubGlobal('fetch', server([
      { required: true, signedIn: true, accounts: true, user: 'sam' },
    ]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Signed in as sam')).toBeInTheDocument()
    expect(screen.getByLabelText('Current password')).toBeInTheDocument()
    expect(screen.queryByText('Add a user')).not.toBeInTheDocument()
  })

  it('posts the change-password body and says so', async () => {
    const s = server([{ required: true, signedIn: true, accounts: true, user: 'sam' }],
      { status: 200, body: { ok: true, user: 'sam' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('Current password'), { target: { value: 'old-old-old-old' } })
    fireEvent.change(screen.getByLabelText('New password'), { target: { value: 'new-new-new-new' } })
    fireEvent.click(screen.getByRole('button', { name: 'Change password' }))
    expect(await screen.findByText('Password changed.')).toBeInTheDocument()
    expect(s.posted).toEqual([{
      path: '/api/session/password', body: { current: 'old-old-old-old', next: 'new-new-new-new' },
    }])
  })

  it('shows the server reason when the password change is refused', async () => {
    const s = server([{ required: true, signedIn: true, accounts: true, user: 'sam' }],
      { status: 400, body: { error: 'bad-new-password', reason: 'a password needs at least 12 characters' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('Current password'), { target: { value: 'x' } })
    fireEvent.change(screen.getByLabelText('New password'), { target: { value: 'short' } })
    fireEvent.click(screen.getByRole('button', { name: 'Change password' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('a password needs at least 12 characters')
  })

  it('posts the add-user body and says who was added', async () => {
    const s = server([{ required: true, signedIn: true, accounts: true, user: 'james', operator: true }],
      { status: 201, body: { ok: true, user: 'ana' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('User name'), { target: { value: 'ana' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'twelve-chars-ok' } })
    fireEvent.click(screen.getByRole('button', { name: 'Add user' }))
    expect(await screen.findByText('Added ana.')).toBeInTheDocument()
    expect(s.posted).toEqual([{
      path: '/api/users', body: { username: 'ana', password: 'twelve-chars-ok' },
    }])
  })

  it('shows the server reason when adding a user is refused', async () => {
    const s = server([{ required: true, signedIn: true, accounts: true, user: 'james', operator: true }],
      { status: 409, body: { error: 'user-exists', reason: 'there is already a user called ana' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.change(await screen.findByLabelText('User name'), { target: { value: 'ana' } })
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'twelve-chars-ok' } })
    fireEvent.click(screen.getByRole('button', { name: 'Add user' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('there is already a user called ana')
  })
})

describe('Promotion to main (BEH-SETTINGS-4)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', promote: 'self' },
    { app: 'kit-ui', project: 'kit' },
    { app: 'snip-it', project: 'snip-it' },
    { app: 'ideas', project: 'ideas', idea: true },
    { app: 'longlist', project: 'longlist', notReal: true },
  ]

  it("shows the operator this project's switch only, off where the grant is not", async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Promotion to main' })).toBeInTheDocument()
    expect(await screen.findByRole('checkbox', { name: 'snip-it' })).not.toBeChecked()
    // BEH-SPACE-5: another project's switch is not on this project's page.
    expect(screen.queryByRole('checkbox', { name: 'kit' })).not.toBeInTheDocument()
    // A second file of a project, an idea and a trial are not projects to grant.
    expect(screen.queryByRole('checkbox', { name: 'kit-ui' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: 'ideas' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: 'longlist' })).not.toBeInTheDocument()
    expect(screen.getByText(/nothing already on main changes/)).toBeInTheDocument()
    expect(screen.getByText(/New projects start off/)).toBeInTheDocument()
  })

  it('posts the named state when a switch is flipped, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.click(await screen.findByRole('checkbox', { name: 'snip-it' }))
    expect(await screen.findByText('The agent may now promote snip-it to main.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/promote', body: { promote: true } }])
  })

  it('shows the server reason when the change is refused', async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.click(await screen.findByRole('checkbox', { name: 'snip-it' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })

  it('does not show the section to anyone but the operator', async () => {
    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'sam' }], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Settings · snip-it' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Promotion to main' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()
  })
})

describe('Pipeline switch (BEH-ORCH-15)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', pipeline: true },
    { app: 'snip-it', project: 'snip-it', pipeline: false },
    { app: 'on-already', project: 'on-already', pipeline: true },
  ]

  it("shows this project's switch, off where the pipeline is", async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Pipeline' })).toBeInTheDocument()
    expect(await screen.findByRole('switch', { name: 'snip-it: pipeline' })).not.toBeChecked()
    expect(screen.queryByRole('switch', { name: 'kit: pipeline' })).not.toBeInTheDocument()
    expect(screen.getByText(/Kit's agents triage, build and merge this project's work/)).toBeInTheDocument()
  })

  it('posts the named state when the switch is flipped, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.click(await screen.findByRole('switch', { name: 'snip-it: pipeline' }))
    expect(await screen.findByText('The pipeline is now on for snip-it.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/pipeline', body: { pipeline: true } }])
  })

  it("shows the server reason when the pipeline switch can't be changed", async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.click(await screen.findByRole('switch', { name: 'snip-it: pipeline' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })
})

describe('Scheduled review (BEH-ORCH-13)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', reviewCadence: 'weekly' },
    { app: 'snip-it', project: 'snip-it' },
  ]

  it('BEH-ORCH-13: opening the settings page (KitSettings) shows the scheduled review row in KitMain, with this project\'s own cadence, off for a new project', async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Scheduled review' })).toBeInTheDocument()
    const select = await screen.findByRole('combobox', { name: 'snip-it: scheduled review' })
    expect(select).toHaveValue('off')
    expect(screen.queryByRole('combobox', { name: 'kit: scheduled review' })).not.toBeInTheDocument()
    expect(Array.from((select as HTMLSelectElement).options).map((o) => o.text)).toEqual(['Off', 'Daily', 'Every two days', 'Weekly'])
  })

  it('BEH-ORCH-13: choosing a cadence posts it for that project alone, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.change(await screen.findByRole('combobox', { name: 'snip-it: scheduled review' }), { target: { value: 'every-two-days' } })
    expect(await screen.findByText('A stronger model will now review snip-it every two days.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/review', body: { cadence: 'every-two-days' } }])
  })
})

describe('Security agent (BEH-SECAGENT-1)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', securityAudit: true },
    { app: 'snip-it', project: 'snip-it' },
  ]

  it('BEH-SECAGENT-1: the security agent is off by default, so a fresh project\'s settings show it switched off and post nothing on opening', async () => {
    const s = server([james], undefined, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    const row = await screen.findByRole('switch', { name: 'snip-it: security agent' })
    expect(row).not.toBeChecked()
    expect(screen.queryByRole('switch', { name: 'kit: security agent' })).not.toBeInTheDocument()
    expect(s.posted).toEqual([])
  })

  it('BEH-SECAGENT-1: switching the security agent on posts it for that project and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.click(await screen.findByRole('switch', { name: 'snip-it: security agent' }))
    expect(await screen.findByText('The security agent is now on for snip-it.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/security', body: { on: true } }])
  })

  it('BEH-SECAGENT-1: switching the security agent off again posts it off for that project and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, [{ app: 'kit', project: 'kit' }, { app: 'snip-it', project: 'snip-it', securityAudit: true }])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('switch', { name: 'snip-it: security agent' })).toBeChecked()
    fireEvent.click(screen.getByRole('switch', { name: 'snip-it: security agent' }))
    expect(await screen.findByText('The security agent is now off for snip-it.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/security', body: { on: false } }])
  })

  it('BEH-SECAGENT-1: with the agent on or off, no audit runs and no ticket is filed: a switch reaches only the security route', async () => {
    const reached = new Set<string>()
    const posted: unknown[] = []
    for (const [projectRows, said] of [
      [projects, 'The security agent is now on for snip-it.'],
      [[{ app: 'kit', project: 'kit' }, { app: 'snip-it', project: 'snip-it', securityAudit: true }], 'The security agent is now off for snip-it.'],
    ] as const) {
      const s = server([james], { status: 200, body: { app: 'snip-it' } }, [...projectRows])
      vi.stubGlobal('fetch', s.fn)
      const { unmount } = render(<SignIn>{projectPage}</SignIn>)
      fireEvent.click(await screen.findByRole('switch', { name: 'snip-it: security agent' }))
      expect(await screen.findByText(said)).toBeInTheDocument()
      s.fn.mock.calls.forEach((call) => reached.add(call[0] as string))
      posted.push(...s.posted)
      unmount()
    }
    // The project page's own reads (its project and its ticket board, a GET) and the one security route: no audit route,
    // and no route that files a ticket, is reached by switching the agent on or off.
    expect([...reached].sort()).toEqual([
      '/api/projects', '/api/projects/snip-it', '/api/projects/snip-it/security', '/api/projects/snip-it/tickets', '/api/session',
    ])
    expect(posted).toEqual([
      { path: '/api/projects/snip-it/security', body: { on: true } },
      { path: '/api/projects/snip-it/security', body: { on: false } },
    ])
  })
})

describe('When specs conflict (BEH-CONFLICT-2)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', onConflict: 'wait' },
    { app: 'kit-ui', project: 'kit' },
    { app: 'snip-it', project: 'snip-it' },
    { app: 'ideas', project: 'ideas', idea: true },
  ]

  it("shows the operator this project's choice only, build anyway unless the project says otherwise", async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'When specs conflict' })).toBeInTheDocument()
    expect(await screen.findByRole('combobox', { name: 'snip-it: when specs conflict' })).toHaveValue('build')
    // BEH-SPACE-5: kit's own choice ("wait") is kit's page's, not this one.
    expect(screen.queryByRole('combobox', { name: 'kit: when specs conflict' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'kit-ui: when specs conflict' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'ideas: when specs conflict' })).not.toBeInTheDocument()
    const options = within(screen.getByRole('combobox', { name: 'snip-it: when specs conflict' })).getAllByRole('option').map((o) => o.textContent)
    expect(options).toEqual(['Build anyway, I confirm when approving', 'Ask me first', 'Wait until I resolve it'])
  })

  it('posts the named mode when a choice is made, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.change(await screen.findByRole('combobox', { name: 'snip-it: when specs conflict' }), { target: { value: 'ask' } })
    expect(await screen.findByText(/snip-it's specs conflict, the agent will now ask you first/)).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/conflicts', body: { mode: 'ask' } }])
  })

  it('shows the server reason when the conflict choice is refused', async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.change(await screen.findByRole('combobox', { name: 'snip-it: when specs conflict' }), { target: { value: 'wait' } })
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })

  it('does not show the conflict section to anyone but the operator', async () => {
    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'sam' }], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Settings · snip-it' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'When specs conflict' })).not.toBeInTheDocument()
  })
})

describe('How involved you are (BEH-ARCH-3)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', depth: 'goals' },
    { app: 'kit-ui', project: 'kit' },
    { app: 'snip-it', project: 'snip-it' },
    { app: 'ideas', project: 'ideas', idea: true },
  ]

  it("shows the operator this project's depth choice only, behaviours unless the project says otherwise", async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'How involved you are' })).toBeInTheDocument()
    expect(await screen.findByRole('combobox', { name: 'snip-it: how involved you are' })).toHaveValue('behaviours')
    // BEH-SPACE-5: kit's own choice ("goals") is kit's page's, not this one.
    expect(screen.queryByRole('combobox', { name: 'kit: how involved you are' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'kit-ui: how involved you are' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'ideas: how involved you are' })).not.toBeInTheDocument()
    const options = within(screen.getByRole('combobox', { name: 'snip-it: how involved you are' })).getAllByRole('option').map((o) => o.textContent)
    expect(options).toEqual([
      'Goals only: Kit decides the behaviours',
      'Behaviours: you decide what it does (default)',
      'Behaviours and architecture: you also decide how it is built',
    ])
  })

  it('posts the named depth when a choice is made, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'snip-it' } }, projects)
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.change(await screen.findByRole('combobox', { name: 'snip-it: how involved you are' }), { target: { value: 'architecture' } })
    expect(await screen.findByText(/For snip-it, Kit will now ask you about how the app is built as well as what it does/)).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/snip-it/depth', body: { mode: 'architecture' } }])
  })

  it('shows the server reason when the depth choice is refused', async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    fireEvent.change(await screen.findByRole('combobox', { name: 'snip-it: how involved you are' }), { target: { value: 'goals' } })
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })

  it('does not show the depth section to anyone but the operator', async () => {
    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'sam' }], undefined, projects).fn)
    render(<SignIn>{projectPage}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Settings · snip-it' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'How involved you are' })).not.toBeInTheDocument()
  })
})

describe('BEH-SPACE-5: global Settings holds nothing that belongs to one project', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const projects = [
    { app: 'kit', project: 'kit', promote: 'self', onConflict: 'wait', depth: 'goals' },
    { app: 'snip-it', project: 'snip-it' },
  ]

  it('shows no per-project switch on the global page, and keeps the global settings', async () => {
    vi.stubGlobal('fetch', server([james], undefined, projects).fn)
    render(<SignIn>{app}</SignIn>)

    expect(await screen.findByRole('heading', { name: 'Wake the agent' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Promotion to main' })).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'When specs conflict' })).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'How involved you are' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: 'kit' })).not.toBeInTheDocument()
    expect(screen.queryByRole('combobox', { name: 'kit: when specs conflict' })).not.toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Tour' })).toBeInTheDocument()
  })
})

describe('Idle work order (BEH-SETTINGS-6)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
  const items = async () => (await screen.findAllByRole('listitem')).map((li) => within(li).getByRole('checkbox').closest('label')!.textContent!.trim())

  it('shows the operator the idle work with the default switched on, and says asked-for work is always built', async () => {
    vi.stubGlobal('fetch', server([james]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'When nothing is asked of the agent' })).toBeInTheDocument()
    expect(await screen.findByRole('checkbox', { name: 'Work on test health' })).toBeChecked()
    expect(screen.getByRole('checkbox', { name: 'Suggest ideas' })).not.toBeChecked()
    expect(screen.getByText(/Work you have asked for is always built/)).toBeInTheDocument()
    expect(screen.getByText(/with everything off it sleeps until asked/)).toBeInTheDocument()
  })

  it('lists the switched-on items in the server order, then the switched-off ones', async () => {
    vi.stubGlobal('fetch', server([james], undefined, [], ['ideas', 'health']).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await items()).toEqual(['Suggest ideas', 'Work on test health'])
    expect(screen.getByRole('checkbox', { name: 'Suggest ideas' })).toBeChecked()
    expect(screen.getByRole('checkbox', { name: 'Work on test health' })).toBeChecked()
  })

  it('puts a switched-off item last and offers it no moves', async () => {
    vi.stubGlobal('fetch', server([james], undefined, [], ['ideas']).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await items()).toEqual(['Suggest ideas', 'Work on test health'])
    expect(screen.getByRole('checkbox', { name: 'Work on test health' })).not.toBeChecked()
    expect(screen.getByRole('button', { name: 'Move Work on test health up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Work on test health down' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Suggest ideas up' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Move Suggest ideas down' })).toBeDisabled()
  })

  it('posts the new order when an item is switched on, and says so', async () => {
    const s = server([james], { status: 200, body: { app: 'kit' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Suggest ideas' }))
    expect(await screen.findByText(/the agent will now: work on test health, then suggest ideas\./)).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/settings/idle', body: { order: ['health', 'ideas'] } }])
    await waitFor(async () => expect(await screen.findByRole('checkbox', { name: 'Suggest ideas' })).toBeChecked())
  })

  it('posts the reordered list when an item is moved down, and shows it moved', async () => {
    const s = server([james], { status: 200, body: { app: 'kit' } }, [], ['health', 'ideas'])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('button', { name: 'Move Work on test health down' }))
    expect(await screen.findByText(/the agent will now: suggest ideas, then work on test health\./)).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/settings/idle', body: { order: ['ideas', 'health'] } }])
    await waitFor(async () => expect(await items()).toEqual(['Suggest ideas', 'Work on test health']))
  })

  it('says the agent sleeps until asked when the last item is switched off', async () => {
    const s = server([james], { status: 200, body: { app: 'kit' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Work on test health' }))
    expect(await screen.findByText(/the agent will now: sleep until asked\./)).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/settings/idle', body: { order: [] } }])
    await waitFor(async () => expect(await screen.findByRole('checkbox', { name: 'Work on test health' })).not.toBeChecked())
  })

  it('shows the server reason when the idle order is refused', async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }).fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Suggest ideas' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })

  it('does not show the choice to anyone but the operator', async () => {
    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'sam' }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Signed in as sam')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'When nothing is asked of the agent' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: 'Suggest ideas' })).not.toBeInTheDocument()
  })
})

describe('Wake the agent (BEH-SETTINGS-7)', () => {
  const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }

  it('shows the operator the button, never asked, and when the agent wakes', async () => {
    vi.stubGlobal('fetch', server([james]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('heading', { name: 'Wake the agent' })).toBeInTheDocument()
    expect(await screen.findByText('Never asked')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Wake the agent' })).toBeEnabled()
    expect(screen.getByText('The agent wakes at its next look, within about 5 minutes, unless you have paused it.')).toBeInTheDocument()
  })

  it('shows the last time he asked', async () => {
    vi.stubGlobal('fetch', server([james], undefined, [], ['health'], '2026-11-07T02:15:00Z').fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText(/^Last asked: /)).toBeInTheDocument()
    expect(screen.queryByText('Never asked')).not.toBeInTheDocument()
  })

  it('posts the wake request when the button is pressed, says so, and shows the new time', async () => {
    const s = server([james], { status: 200, body: { app: 'kit' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('button', { name: 'Wake the agent' }))
    expect(await screen.findByText('Asked. The agent will wake at its next look.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/settings/wake', body: null }])
    expect(await screen.findByText(/^Last asked: /)).toBeInTheDocument()
  })

  it('shows the server reason when the request is refused', async () => {
    vi.stubGlobal('fetch', server([james], { status: 403, body: { error: 'not-yours', reason: 'not yours to change' } }).fn)
    render(<SignIn>{app}</SignIn>)
    fireEvent.click(await screen.findByRole('button', { name: 'Wake the agent' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('not yours to change')
  })

  it('does not show the button to anyone but the operator', async () => {
    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'sam' }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Signed in as sam')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Wake the agent' })).not.toBeInTheDocument()
  })
})

describe('Connect your GitHub (BEH-USERS-1)', () => {
  const sam = {
    required: true, signedIn: true, accounts: true, user: 'sam',
    gitHubInstall: 'https://github.com/apps/kit/installations/new',
    gitHubAuthorize: 'https://github.com/login/oauth/authorize?client_id=c&state=1.ab',
  }

  afterEach(() => {
    vi.restoreAllMocks()
    window.history.replaceState(null, '', '/')
  })

  it('offers a user the install link, and the operator nothing', async () => {
    vi.stubGlobal('fetch', server([sam]).fn)
    const { unmount } = render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('link', { name: 'Connect your GitHub' })).toHaveAttribute('href', sam.gitHubInstall)
    // An account that already has the App cannot install it again, so it authorises directly.
    expect(screen.getByRole('link', { name: 'Already installed? Connect it' })).toHaveAttribute('href', sam.gitHubAuthorize)
    unmount()

    vi.stubGlobal('fetch', server([{ required: true, signedIn: true, accounts: true, user: 'james', operator: true }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Signed in as james')).toBeInTheDocument()
    expect(screen.queryByText('Connect your GitHub')).not.toBeInTheDocument()
  })

  // BEH-SETTINGS-3: once the server offers him the install link, he connects his personal GitHub.
  it('offers the operator his personal GitHub, and names it once connected', async () => {
    const james = { required: true, signedIn: true, accounts: true, user: 'james', operator: true, gitHubInstall: sam.gitHubInstall, gitHubAuthorize: sam.gitHubAuthorize }
    vi.stubGlobal('fetch', server([james]).fn)
    const { unmount } = render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('link', { name: 'Connect your personal GitHub' })).toHaveAttribute('href', sam.gitHubInstall)
    expect(screen.getByRole('link', { name: 'Already installed? Connect it' })).toHaveAttribute('href', sam.gitHubAuthorize)
    expect(screen.getByLabelText('User name')).toBeInTheDocument()
    unmount()

    vi.stubGlobal('fetch', server([{ ...james, gitHub: 'james-gh' }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('james-gh')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Connect your personal GitHub' })).not.toBeInTheDocument()
  })

  it('names the account once connected', async () => {
    vi.stubGlobal('fetch', server([{ ...sam, gitHub: 'sam-gh' }]).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('sam-gh')).toBeInTheDocument()
    expect(screen.queryByText('Connect your GitHub')).not.toBeInTheDocument()
    // BEH-USERS-10: their GitHub is how they sign in now, so there is no password to change.
    expect(screen.queryByLabelText('Current password')).not.toBeInTheDocument()
  })

  it('sends the install redirect straight on to authorise, posting nothing', async () => {
    const to = vi.spyOn(githubNavigation, 'to').mockImplementation(() => {})
    window.history.replaceState(null, '', '/?installation_id=42&setup_action=install')
    const s = server([sam])
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByText('Connecting your GitHub…')).toBeInTheDocument()
    // The text renders a commit before the effect that navigates: wait for it, or a
    // slow runner asserts first and the late effect calls the restored, real `to`.
    await vi.waitFor(() => expect(to).toHaveBeenCalledWith(sam.gitHubAuthorize))
    expect(s.posted).toEqual([])
  })

  it('hands the code and state to the server, then reloads without them', async () => {
    const reload = vi.spyOn(githubNavigation, 'reload').mockImplementation(() => {})
    window.history.replaceState(null, '', '/?code=c0de&state=1.ab&installation_id=42')
    const s = server([sam], { status: 200, body: { ...sam, gitHub: 'sam-gh' } })
    vi.stubGlobal('fetch', s.fn)
    render(<SignIn>{app}</SignIn>)
    await vi.waitFor(() => expect(reload).toHaveBeenCalled())
    // The redirect's installation_id is never sent: anyone can type one.
    expect(s.posted).toEqual([{ path: '/api/github/connected', body: { code: 'c0de', state: '1.ab' } }])
  })

  it('shows the server reason when the connection is refused, and drops the spent code from the URL', async () => {
    window.history.replaceState(null, '', '/?code=c0de&state=1.ab')
    vi.stubGlobal('fetch', server([sam], { status: 403, body: { error: 'bad-state', reason: 'connect again' } }).fn)
    render(<SignIn>{app}</SignIn>)
    expect(await screen.findByRole('alert')).toHaveTextContent('connect again')
    expect(window.location.search).toBe('')
  })
})
