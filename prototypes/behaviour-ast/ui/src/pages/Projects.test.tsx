import fs from 'node:fs'
import path from 'node:path'
import { describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import Projects from './Projects'
import { SessionContext } from '../components/session'
import WorkingTowards from '../components/WorkingTowards'
import { noNotes } from '../test/noNotes'
import { KIT_SPEC } from '../test/kitSpec'
import type { ProjectDetail, SessionState } from '../api/types'
import projectsFixture from '../test/fixtures/projects.json'
import snipIt from '../test/fixtures/project-snip-it.json'

function mockFetch(body: unknown, init: { ok?: boolean; status?: number } = {}) {
  const ok = init.ok ?? true
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => ({
      ok,
      status: init.status ?? (ok ? 200 : 500),
      statusText: ok ? 'OK' : 'Server Error',
      json: async () => body,
    })),
  )
}

const user = { type: async (el: HTMLElement, text: string) => fireEvent.change(el, { target: { value: text } }) }

function renderProjects(session: SessionState | null = null) {
  return render(
    <SessionContext.Provider value={session}>
      <MemoryRouter>
        <Projects />
      </MemoryRouter>
    </SessionContext.Provider>,
  )
}

describe('Projects', () => {
  it('lists every corpus the read API returned', async () => {
    mockFetch(projectsFixture)
    renderProjects()

    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    for (const p of projectsFixture.projects) {
      expect(screen.getByRole('link', { name: p.app })).toBeInTheDocument()
    }
  })

  it('leaves the Ideas file off the project list: ideas are not projects yet (BEH-IDEA-1)', async () => {
    mockFetch({ projects: [...projectsFixture.projects, { ...projectsFixture.projects[0], app: 'ideas', project: 'ideas', idea: true }] })
    renderProjects()

    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'ideas' })).not.toBeInTheDocument()
  })

  it('marks a trial corpus, so an invented app is not shown as a project', async () => {
    // Every notReal corpus must appear in the list (hiding one would make the
    // list lie about what Kit reads) AND be distinguishable, because 0% against
    // a real app and 0% against an app that does not exist mean opposite things
    // (claude-code-bot#92).
    //
    // ⚠️ This asserted `toHaveLength(1)` until `longlist.beh` became the second
    // trial on 2026-09-24. The count was never the claim — it is a property of
    // the corpus DIRECTORY, so pinning it made adding a trial corpus look like a
    // UI regression. Asserting one badge PER trial keeps it red-capable (drop
    // the badge and the two numbers diverge) without coupling it to how many
    // trials happen to exist. The `>= 1` is what stops it passing vacuously if
    // the fixture ever carries none.
    mockFetch(projectsFixture)
    renderProjects()

    const trials = projectsFixture.projects.filter((p) => p.notReal)
    expect(trials.length).toBeGreaterThanOrEqual(1)
    for (const trial of trials) {
      expect(await screen.findByRole('link', { name: trial.app })).toBeInTheDocument()
    }
    expect(screen.getAllByText(/trial — no app/)).toHaveLength(trials.length)
  })

  it('marks a duplicate corpus with the app it specifies, not just "trial"', async () => {
    // The third axis (claude-code-bot#92). These corpora describe an app that
    // DOES exist, so `notReal` is false of them and the badge above cannot
    // carry them — without their own marker the list would show a spec written
    // forwards and the project it was written against as two equal projects.
    // The badge names the subject because "which one is the real project" is
    // the only question a reader has on seeing two rows for one app.
    mockFetch(projectsFixture)
    renderProjects()

    const dups = projectsFixture.projects.filter((p) => p.duplicateOf)
    expect(dups.length).toBeGreaterThan(0)
    for (const d of dups) {
      expect(await screen.findByRole('link', { name: d.app })).toBeInTheDocument()
      // The subject must be present in the row, or the marker is a bare flag.
      expect(d.duplicateOf).toBeTruthy()
    }
    expect(screen.getAllByText(/trial — spec for james-habits-app/)).toHaveLength(dups.length)
  })

  it('CONTROL: a real corpus carries no duplicate marker', async () => {
    mockFetch({ projects: projectsFixture.projects.filter((p) => !p.duplicateOf) })
    renderProjects()

    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByText(/trial — spec for/)).not.toBeInTheDocument()
  })

  it('CONTROL: a real corpus carries no trial marker', async () => {
    // Otherwise the badge could be rendering on every row and the test above
    // would still pass on the count alone.
    mockFetch({ projects: projectsFixture.projects.filter((p) => !p.notReal) })
    renderProjects()

    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByText(/trial — no app/)).not.toBeInTheDocument()
  })

  it('renders unavailable coverage as "not measured" and never as a zero', async () => {
    // The load-bearing assertion of this whole page. Every fixture project has
    // coverage.available === false, which is what the real API sends when it
    // was given no --repo. Rendering that as 0 would report five untested apps.
    mockFetch(projectsFixture)
    renderProjects()

    const badges = await screen.findAllByText('not measured')
    expect(badges).toHaveLength(projectsFixture.projects.length)
    expect(screen.queryByText(/0\/0 covered/)).not.toBeInTheDocument()
    expect(screen.queryByText(/0 covered/)).not.toBeInTheDocument()
  })

  it('carries the reason coverage was unavailable, rather than swallowing it', async () => {
    mockFetch(projectsFixture)
    renderProjects()

    const badge = (await screen.findAllByText('not measured'))[0]
    expect(badge).toHaveAttribute('title', projectsFixture.projects[0].coverage.reason)
  })

  it('pluralises its counts — "1 conflicts" reads like a bug in the tool', async () => {
    mockFetch(projectsFixture)
    renderProjects()

    // james-habits-app has exactly one conflict in the real corpus.
    expect(await screen.findByText('1 conflict')).toBeInTheDocument()
    expect(screen.queryByText('1 conflicts')).not.toBeInTheDocument()
    expect(screen.getByText('23 behaviours')).toBeInTheDocument()
  })

  it('reports a corpus that will not parse as an error, not as zero behaviours', async () => {
    mockFetch({
      projects: [{ app: 'broken', error: 'broken.beh:3 — expected a verb' }],
    })
    renderProjects()

    expect(await screen.findByText('corpus will not parse')).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent('expected a verb')
    // It must NOT look like a project you can open and read.
    expect(screen.queryByRole('link', { name: 'broken' })).not.toBeInTheDocument()
  })

  it('BEH-USERS-2: lists the repos in a user’s own GitHub, each linking to the repo', async () => {
    mockFetch({
      projects: [],
      gitHub: [{ name: 'snip-it', fullName: 'ann-gh/snip-it', url: 'https://github.com/ann-gh/snip-it', corpus: ['behaviours/snip-it.beh'] }],
    })
    renderProjects()

    const link = await screen.findByRole('link', { name: 'ann-gh/snip-it' })
    expect(link).toHaveAttribute('href', 'https://github.com/ann-gh/snip-it')
    expect(screen.getByText('behaviours/snip-it.beh')).toBeInTheDocument()
  })

  it('BEH-USERS-2: says so when GitHub could not be read, and does not show an empty list', async () => {
    mockFetch({ projects: [], gitHubError: 'GitHub answered 503 when listing your repositories' })
    renderProjects()

    expect(await screen.findByRole('alert')).toHaveTextContent('GitHub answered 503 when listing your repositories')
    expect(screen.queryByText(/none of the repos/)).not.toBeInTheDocument()
  })

  it('BEH-USERS-2: a connected GitHub with no corpus says so, and a list without the field shows no section', async () => {
    mockFetch({ projects: [], gitHub: [] })
    const { unmount } = renderProjects()
    expect(await screen.findByText(/none of the repos it can see carries a/)).toBeInTheDocument()
    unmount()

    mockFetch(projectsFixture)
    renderProjects()
    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByText('From your GitHub')).not.toBeInTheDocument()
    expect(screen.queryByText(/none of the repos/)).not.toBeInTheDocument()
  })

  it('BEH-USERS-3: the links carry the normalised name and the account, and are shown for an empty list', async () => {
    mockFetch({ projects: [], gitHub: [] })
    renderProjects({ gitHub: 'ann-gh' } as SessionState)

    await user.type(await screen.findByLabelText('Project name'), '  my app!  ')
    const create = screen.getByRole('link', { name: 'Create the repo on GitHub' })
    expect(create).toHaveAttribute('href', 'https://github.com/new?name=my-app&description=A%20Kit%20project')
    expect(create).toHaveAttribute('target', '_blank')
    expect(create).toHaveAttribute('rel', 'noreferrer')
    const starter =
      '# my-app, described in Kit.\n#\n# Kit lists this repo once this file is on its default branch. Replace the behaviour below with your own.\n\n' +
      'behaviour BEH-START-1 "Someone opens my-app"\n  pending\n  actor user\n  when opens page:Home\n  then sees region:Main\n'
    expect(screen.getByRole('link', { name: 'Add its first behaviour file' })).toHaveAttribute(
      'href',
      `https://github.com/ann-gh/my-app/new/main?filename=${encodeURIComponent('behaviours/my-app.beh')}&value=${encodeURIComponent(starter)}`,
    )
  })

  it('BEH-USERS-3: the links are absent while the name is empty', async () => {
    mockFetch({ projects: [], gitHub: [] })
    renderProjects({ gitHub: 'ann-gh' } as SessionState)

    await screen.findByLabelText('Project name')
    expect(screen.queryByRole('link', { name: 'Create the repo on GitHub' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Add its first behaviour file' })).not.toBeInTheDocument()
    await user.type(screen.getByLabelText('Project name'), '!!')
    expect(screen.queryByRole('link', { name: 'Create the repo on GitHub' })).not.toBeInTheDocument()
  })

  it('BEH-USERS-3: without a connected account only the first step shows', async () => {
    mockFetch({ projects: [], gitHub: [] })
    renderProjects(null)

    await user.type(await screen.findByLabelText('Project name'), 'x')
    expect(screen.getByRole('link', { name: 'Create the repo on GitHub' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Add its first behaviour file' })).not.toBeInTheDocument()
  })

  it('BEH-USERS-3: the form shows beside a non-empty list, and not for the operator or a GitHub that could not be read', async () => {
    mockFetch({
      projects: [],
      gitHub: [{ name: 'snip-it', fullName: 'ann-gh/snip-it', url: 'https://github.com/ann-gh/snip-it', corpus: ['behaviours/snip-it.beh'] }],
    })
    const first = renderProjects({ gitHub: 'ann-gh' } as SessionState)
    expect(await screen.findByLabelText('Project name')).toBeInTheDocument()
    first.unmount()

    mockFetch(projectsFixture)
    const operator = renderProjects()
    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Project name')).not.toBeInTheDocument()
    operator.unmount()

    mockFetch({ projects: [], gitHubError: 'GitHub answered 503' })
    renderProjects()
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(screen.queryByLabelText('Project name')).not.toBeInTheDocument()
  })

  it('shows a reachable-server message when the read API is not running', async () => {
    // The commonest failure for a local tool, and the one an empty list would
    // disguise as "Kit knows about no projects".
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        throw new TypeError('fetch failed')
      }),
    )
    renderProjects()

    expect(await screen.findByRole('alert')).toHaveTextContent('dotnet run --project backend/Balenthiran.Kit.WebApi')
  })

  it('shows the server’s own reason on a non-OK response', async () => {
    mockFetch({ error: 'no-such-route', reason: 'nothing is served at /api/projects' }, {
      ok: false,
      status: 404,
    })
    renderProjects()

    expect(await screen.findByRole('alert')).toHaveTextContent('nothing is served at /api/projects')
  })
})

describe('BEH-WELCOME-1: a new user connects their GitHub, then sees their projects or is offered a new one', () => {
  const ann = { required: true, signedIn: true, accounts: true, user: 'ann' } as SessionState

  it('a user with no GitHub connected is welcomed with connecting it as the first step', async () => {
    mockFetch({ projects: [] })
    renderProjects({ ...ann, gitHubInstall: 'https://github.com/apps/kit/installations/new', gitHubAuthorize: 'https://github.com/login/oauth/authorize?s=1' })

    const steps = await screen.findByTestId('welcome-steps')
    expect(screen.getByRole('heading', { name: 'Welcome to Kit' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Connect your GitHub' })).toHaveAttribute('href', 'https://github.com/apps/kit/installations/new')
    expect(screen.getByRole('link', { name: 'Already installed? Connect it' })).toHaveAttribute('href', 'https://github.com/login/oauth/authorize?s=1')
    expect([...steps.querySelectorAll('li')].map((li) => li.textContent)).toEqual([
      expect.stringMatching(/^Connect your GitHub/),
      expect.stringMatching(/Kit projects appear here/),
      expect.stringMatching(/offers to start a new one/),
    ])
    // The operator's wording about every corpus is not theirs.
    expect(screen.queryByText(/Every behaviour corpus Kit can read/)).not.toBeInTheDocument()
  })

  it('once connected, the welcome is gone: their projects are listed, or with none a new one is offered', async () => {
    mockFetch({ projects: [], gitHub: [] })
    const { unmount } = renderProjects({ ...ann, gitHub: 'ann-gh' })
    expect(await screen.findByRole('heading', { name: 'Start a new project' })).toBeInTheDocument()
    expect(screen.queryByTestId('welcome-steps')).not.toBeInTheDocument()
    unmount()

    mockFetch({ projects: [], gitHub: [{ name: 'app', fullName: 'ann-gh/app', url: 'https://github.com/ann-gh/app', corpus: ['behaviours/app.beh'] }] })
    renderProjects({ ...ann, gitHub: 'ann-gh' })
    expect(await screen.findByRole('link', { name: 'ann-gh/app' })).toBeInTheDocument()
    expect(screen.getByText(/Your Kit projects/)).toBeInTheDocument()
  })

  it('each of their projects shows its test health, and one that could not be read says why, never zero', async () => {
    const asked: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => {
        asked.push(path)
        const body = path.endsWith('/ann-gh/app/health')
          ? { available: true, covered: 3, uncovered: 1 }
          : path.endsWith('/ann-gh/new/health')
            ? { available: false, covered: null, uncovered: null, reason: 'no behaviours/new.tests.json mapping' }
            : {
                projects: [],
                gitHub: [
                  { name: 'app', fullName: 'ann-gh/app', url: 'https://github.com/ann-gh/app', corpus: ['behaviours/app.beh'] },
                  { name: 'new', fullName: 'ann-gh/new', url: 'https://github.com/ann-gh/new', corpus: ['behaviours/new.beh'] },
                ],
              }
        return { ok: true, status: 200, statusText: 'OK', json: async () => body }
      }),
    )
    renderProjects({ ...ann, gitHub: 'ann-gh' })

    expect(await screen.findByText('3/4 covered')).toBeInTheDocument()
    expect(await screen.findByTitle('no behaviours/new.tests.json mapping')).toHaveTextContent('not measured')
    expect(asked).toContain('/api/github/ann-gh/app/health')
    expect(asked).toContain('/api/github/ann-gh/new/health')
  })

  it('the operator is never shown the welcome, connected or not', async () => {
    mockFetch(projectsFixture)
    renderProjects({ ...ann, operator: true })
    expect(await screen.findByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.queryByTestId('welcome-steps')).not.toBeInTheDocument()
    expect(screen.getByText(/Every behaviour corpus Kit can read/)).toBeInTheDocument()
  })
})

describe('BEH-LOVABLE-1: a user can onboard an existing app built in Lovable onto Kit', () => {
  const ann = { required: true, signedIn: true, accounts: true, user: 'ann', gitHub: 'ann-gh' } as SessionState

  /** The projects list and the Lovable list answer separately, as the two routes do; every path asked is kept. */
  function mockRoutes(lovable: unknown) {
    const asked: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => {
        asked.push(path)
        const body = path.startsWith('/api/github/lovable-repos') ? lovable : { projects: [], gitHub: [] }
        return { ok: true, status: 200, statusText: 'OK', json: async () => body }
      }),
    )
    return asked
  }

  const repo = { fullName: 'ann-gh/todo-app', htmlUrl: 'https://github.com/ann-gh/todo-app', pushedAt: '2026-11-01T10:00:00Z' }

  it('BEH-LOVABLE-1: opening the projects page (KitProjects) shows the onboarding entry in KitMain', async () => {
    const asked = mockRoutes({ repos: [repo] })
    renderProjects(ann)

    expect(await screen.findByRole('heading', { name: 'Onboard a Lovable app' })).toBeInTheDocument()
    const link = await screen.findByRole('link', { name: 'ann-gh/todo-app' })
    expect(link).toHaveAttribute('href', 'https://github.com/ann-gh/todo-app')
    expect(screen.getByText(/first spec of this app comes next/)).toBeInTheDocument()
    expect(asked).toContain('/api/github/lovable-repos')
  })

  it("BEH-LOVABLE-1: with no Lovable repo found, the entry says so and that Lovable's GitHub sync must be on", async () => {
    mockRoutes({ repos: [] })
    renderProjects(ann)

    expect(await screen.findByText(/No Lovable repo was found/)).toHaveTextContent(/GitHub sync must be on/)
    expect(screen.queryByRole('list', { name: 'Lovable repo list' })).not.toBeInTheDocument()
  })

  it('BEH-LOVABLE-1: a GitHub that could not be read is said, never shown as no Lovable repo', async () => {
    mockRoutes({ repos: [], gitHubError: 'GitHub answered 503 when listing your repositories' })
    renderProjects(ann)

    expect(await screen.findByRole('alert')).toHaveTextContent('GitHub answered 503 when listing your repositories')
    expect(screen.queryByText(/No Lovable repo was found/)).not.toBeInTheDocument()
  })

  it('BEH-LOVABLE-1: the onboarding source is a GitHub repo the user owns; a Lovable export file is not accepted', async () => {
    mockRoutes({ repos: [repo] })
    const { container } = renderProjects(ann)

    await screen.findByRole('link', { name: 'ann-gh/todo-app' })
    expect(container.querySelector('input[type="file"]')).toBeNull()
    // The choices are repos, each a link to its repo on github.com; nothing else is offered as a source.
    const choices = within(screen.getByRole('list', { name: 'Lovable repo list' })).getAllByRole('link')
    expect(choices.map((a) => a.getAttribute('href'))).toEqual(['https://github.com/ann-gh/todo-app'])
  })

  it('BEH-LOVABLE-1: a repo the user does not own is refused as an onboarding source', async () => {
    // The refusal is the server's (xunit: BEH_LOVABLE_1_a_repo_owned_by_someone_else_is_refused_and_never_read):
    // the owner is the account Kit's installation is on. What the page owns is that it offers no way round it:
    // it asks one route with no owner or repo in the request, and has no field to type a repo into.
    const asked = mockRoutes({ repos: [repo] })
    renderProjects(ann)

    await screen.findByRole('link', { name: 'ann-gh/todo-app' })
    expect(asked.filter((p) => p.includes('lovable'))).toEqual(['/api/github/lovable-repos'])
    expect(screen.queryByRole('textbox', { name: /repo/i })).not.toBeInTheDocument()
    expect(screen.queryByText('other-gh/their-app')).not.toBeInTheDocument()
  })

  it('BEH-LOVABLE-1: a non-Lovable repo or other tech stack is not offered in this slice', async () => {
    // The page lists exactly what the Lovable route returned, and not the user's other repos, which the projects route knows.
    vi.stubGlobal(
      'fetch',
      vi.fn(async (path: string) => {
        const body = path.startsWith('/api/github/lovable-repos')
          ? { repos: [repo] }
          : { projects: [], gitHub: [{ name: 'plain', fullName: 'ann-gh/plain', url: 'https://github.com/ann-gh/plain', corpus: ['a.beh'] }] }
        return { ok: true, status: 200, statusText: 'OK', json: async () => body }
      }),
    )
    renderProjects(ann)

    const list = await screen.findByRole('list', { name: 'Lovable repo list' })
    expect(within(list).getAllByRole('listitem')).toHaveLength(1)
    expect(within(list).queryByText('ann-gh/plain')).not.toBeInTheDocument()
    expect(screen.queryByText(/React|Vue|Angular|Next\.js|Rails/)).not.toBeInTheDocument()
  })

  it('BEH-LOVABLE-1: the entry is not shown before a GitHub is connected', async () => {
    mockRoutes({ repos: [repo] })
    renderProjects({ ...ann, gitHub: undefined })

    expect(await screen.findByTestId('welcome-steps')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Onboard a Lovable app' })).not.toBeInTheDocument()
  })
})

describe('BEH-FEAT-4: the three files of kit are one project', () => {
  // The three files became one feature tree under .kit/ (claude-code-bot#151); its project.kit still names the
  // project, so the tree is the kit card and nothing else is.
  it('.kit/project.kit names the kit project', () => {
    expect(fs.readFileSync(path.join(KIT_SPEC, 'project.kit'), 'utf8')).toMatch(/^# kit:project kit\s*$/m)
  })

  it('lists the three files as one kit card, linking to the one kit page', async () => {
    const file = (app: string) => ({ ...projectsFixture.projects[0], app, project: 'kit' })
    mockFetch({ projects: [file('kit'), file('kit-ui'), file('kit-hosted'), { ...projectsFixture.projects[0], app: 'snip-it', project: 'snip-it' }] })
    renderProjects()

    const card = (await screen.findByRole('heading', { name: 'kit', level: 2 })).closest('li')!
    expect(within(card).getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual(['/projects/kit'])
    expect(screen.queryByRole('link', { name: 'kit-ui' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'kit-hosted' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'snip-it' })).toBeInTheDocument()
    expect(screen.getAllByRole('heading', { level: 2 })).toHaveLength(2)
  })
})

describe('BEH-NARR-1: the projects page leads each project with what it is working towards', () => {
  // Answer each read by its path, so the list and each project's own detail can differ.
  function routeFetch(routes: Record<string, unknown>) {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init?: RequestInit) => {
        const notes = noNotes(url, init)
        if (notes) return notes
        const hit = Object.keys(routes).find((path) => url.endsWith(path))
        return hit
          ? { ok: true, status: 200, statusText: 'OK', json: async () => routes[hit] }
          : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
      }),
    )
  }

  const row = projectsFixture.projects.find((p) => p.app === 'snip-it')!
  const ids = snipIt.behaviours.map((b) => b.id)
  // Two behaviours pending under one open epic: the goal, 6 of 8 built.
  const goalBody = {
    ...snipIt,
    epics: [{ id: 'EPIC-GO', title: 'Ship the editor', at: 'x:1' }],
    features: [{ id: 'FEAT-GO', title: 'Editor', in: [], at: 'x:1', epics: ['EPIC-GO'] }],
    behaviours: snipIt.behaviours.map((b, i) => ({ ...b, in: ['FEAT-GO'], pending: i < 2 })),
  }

  it('BEH-NARR-1: each project row names its goal epic as a link, after its name and before its corpus and counts', async () => {
    routeFetch({ '/api/projects': { projects: [row] }, '/api/projects/snip-it': goalBody })
    renderProjects()

    const link = await screen.findByRole('link', { name: 'Ship the editor' })
    expect(link).toHaveAttribute('href', '/projects/snip-it/epics/EPIC-GO')
    const lead = link.closest('p')!
    expect(lead).toHaveTextContent(`Working towards: Ship the editor ${ids.length - 2} of ${ids.length} behaviours built`)

    const name = screen.getByRole('heading', { name: 'snip-it', level: 2 })
    const corpus = screen.getByText(row.corpus!)
    const counts = screen.getByText(`${ids.length} behaviours`)
    expect(name.compareDocumentPosition(lead) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(lead.compareDocumentPosition(corpus) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(lead.compareDocumentPosition(counts) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('BEH-NARR-1: the goal on the projects page is the one the project page shows, text and link alike', async () => {
    routeFetch({ '/api/projects': { projects: [row] }, '/api/projects/snip-it': goalBody })
    renderProjects()

    const shown = (await screen.findByRole('link', { name: 'Ship the editor' })).closest('p')!
    const projectPage = render(
      <MemoryRouter>
        <WorkingTowards files={[goalBody as unknown as ProjectDetail]} />
      </MemoryRouter>,
    )
    expect(projectPage.container.textContent).toBe(shown.textContent)
    expect(within(projectPage.container).getByRole('link', { name: 'Ship the editor' })).toHaveAttribute(
      'href',
      shown.querySelector('a')!.getAttribute('href'),
    )
  })

  it('BEH-NARR-1: the projects page skips an epic its title parks out of scope, as the project page does', async () => {
    const body = {
      ...snipIt,
      epics: [
        { id: 'EPIC-OUT', title: 'Later, out of scope', at: 'x:1' },
        { id: 'EPIC-GO', title: 'Ship the editor', at: 'x:2' },
      ],
      features: [
        { id: 'FEAT-OUT', title: 'Later', in: [], at: 'x:1', epics: ['EPIC-OUT'] },
        { id: 'FEAT-GO', title: 'Editor', in: [], at: 'x:2', epics: ['EPIC-GO'] },
      ],
      behaviours: snipIt.behaviours.map((b, i) => ({ ...b, in: [i < 4 ? 'FEAT-OUT' : 'FEAT-GO'], pending: true })),
    }
    routeFetch({ '/api/projects': { projects: [row] }, '/api/projects/snip-it': body })
    renderProjects()

    expect(await screen.findByRole('link', { name: 'Ship the editor' })).toHaveAttribute('href', '/projects/snip-it/epics/EPIC-GO')
    expect(screen.queryByRole('link', { name: 'Later, out of scope' })).not.toBeInTheDocument()
  })

  it('BEH-NARR-1: a project with no epic shows no working-towards line on the projects page', async () => {
    routeFetch({ '/api/projects': { projects: [row] }, '/api/projects/snip-it': snipIt })
    renderProjects()

    await screen.findByRole('heading', { name: 'snip-it', level: 2 })
    await waitFor(() => expect(fetch).toHaveBeenCalledWith(expect.stringContaining('/api/projects/snip-it')))
    expect(screen.queryByText(/Working towards/)).not.toBeInTheDocument()
  })
})

/** Answers the project list and each project's own read; any other path is refused, as the server would. */
function stubRoutes(rows: unknown[], details: Record<string, unknown>) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (path: string) => {
      const one = /^\/api\/projects\/([^/]+)$/.exec(path)
      const body = path === '/api/projects' ? { projects: rows } : one ? details[decodeURIComponent(one[1])] : undefined
      return body
        ? { ok: true, status: 200, statusText: 'OK', json: async () => body }
        : { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ error: 'no-such-route' }) }
    }),
  )
}

/** The snip-it corpus with one open goal epic: the first of its behaviours is built, the rest are pending. */
function snipWithGoal() {
  return {
    ...snipIt,
    epics: [{ id: 'EPIC-GO', title: 'Ship the editor', at: 'x:1' }],
    features: [{ id: 'FEAT-GO', title: 'Editor', in: [], at: 'x:1', epics: ['EPIC-GO'] }],
    behaviours: snipIt.behaviours.map((b, i) => ({ ...b, in: ['FEAT-GO'], pending: i > 0 })),
  }
}

describe('BEH-NAV-8: the projects list shows each project as a compact row', () => {
  it('each project is one row holding its name first, with its goal line beside it, and no card markup (BEH-NAV-8)', async () => {
    stubRoutes(projectsFixture.projects, { 'snip-it': snipWithGoal() })
    renderProjects()

    const list = await screen.findByRole('list', { name: 'Project list' })
    const row = within(list).getByRole('link', { name: 'snip-it' }).closest('li') as HTMLElement
    expect(row).toHaveClass('project-row')
    expect(within(list).getAllByRole('listitem')).toHaveLength(projectsFixture.projects.length)
    expect(row.querySelector('.card, [class*="card" i]')).toBeNull()
    const line = row.querySelector('.project-line') as HTMLElement
    expect(line.firstElementChild!.tagName).toBe('H2')
    expect(line.firstElementChild!.querySelector('a')).toHaveTextContent('snip-it')
    expect(await within(line).findByRole('link', { name: 'Ship the editor' })).toBeInTheDocument()
  })

  it('typing in the filter narrows the rows by project name, ignoring case; clearing it restores every row; a name that matches nothing says so (BEH-NAV-8)', async () => {
    stubRoutes(projectsFixture.projects, {})
    renderProjects()

    const list = await screen.findByRole('list', { name: 'Project list' })
    const filter = screen.getByRole('textbox', { name: 'Filter projects' })
    fireEvent.change(filter, { target: { value: 'SNIP' } })
    const shown = within(list).getAllByRole('listitem')
    expect(shown).toHaveLength(1)
    expect(shown[0]).toHaveTextContent('snip-it')

    fireEvent.change(filter, { target: { value: '' } })
    expect(within(list).getAllByRole('listitem')).toHaveLength(projectsFixture.projects.length)

    fireEvent.change(filter, { target: { value: 'zzz-no-such' } })
    expect(within(list).queryAllByRole('listitem')).toHaveLength(0)
    expect(screen.getByText(/No project is called/)).toHaveTextContent('zzz-no-such')
  })

  it("BEH-NAV-8: the opening page's projects content still shows each project's goal (BEH-NARR-1), unchanged by the row layout", async () => {
    stubRoutes(projectsFixture.projects, { 'snip-it': snipWithGoal() })
    renderProjects()

    const list = await screen.findByRole('list', { name: 'Project list' })
    const line = (within(list).getByRole('link', { name: 'snip-it' }).closest('li') as HTMLElement).querySelector('.project-line') as HTMLElement
    expect(await within(line).findByRole('link', { name: 'Ship the editor' })).toHaveAttribute('href', '/projects/snip-it/epics/EPIC-GO')
    expect(within(line).getByText(/Working towards:/)).toBeInTheDocument()
  })
})
