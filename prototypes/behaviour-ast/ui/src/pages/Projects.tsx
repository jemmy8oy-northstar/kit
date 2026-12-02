import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Badge, Card } from '@jemmy8oy-northstar/design-system'
import { fetchGitHubHealth, fetchLovableRepos, fetchProjects } from '../api/client'
import { useResource } from '../hooks/useResource'
import type { GitHubProject, ProjectDetail, ProjectSummary, SessionState } from '../api/types'
import CoverageBadge from '../components/CoverageBadge'
import Count from '../components/Count'
import WorkingTowards from '../components/WorkingTowards'
import { filesOf } from '../projectFiles'
import { goalOf } from '../goal'
import ResourceView from '../components/Resource'
import { useSession } from '../components/session'
import { useFlags } from '../components/flags'
import Tour from '../components/Tour'
import { tourSeen } from '../components/tourStore'
import { byProject } from '../features'
import { isIdea } from '../board'

/** Step 1 of his loop: see the projects Kit knows about. */
export default function Projects() {
  const projects = useResource(fetchProjects, [])
  const [filter, setFilter] = useState('')
  const session = useSession()
  const inboxOn = useFlags().isOn('FEAT-INBOX')
  // BEH-WELCOME-1: a user, not the operator, whose GitHub is not connected yet has nothing to list,
  // so the page is their first step: connecting it.
  const welcome = !!session?.accounts && !session.operator && !session.gitHub
  // BEH-TOUR-1: once, on a signed-in user's first visit; never without accounts info.
  const [tourDone, setTourDone] = useState(false)
  const showTour = !!session?.accounts && session.signedIn && !tourDone && !tourSeen()

  return (
    <>
      {showTour && <Tour onClose={() => setTourDone(true)} />}
      <h1>Projects</h1>
      {welcome ? (
        <Welcome session={session!} />
      ) : session?.accounts && !session.operator ? (
        <p className="muted">Your Kit projects: the repos in your GitHub that carry a <code>.beh</code> file.</p>
      ) : (
        <p className="muted">
          Every behaviour corpus Kit can read. Counts come from the corpus itself;
          coverage needs the app's repository, which the read API is not given by
          default.
        </p>
      )}
      {/* BEH-SPACE-5: the Inbox across every project is no longer in the main navigation; each project has its own. */}
      {inboxOn && !welcome && (
        <p>
          <Link to="/inbox">Inbox across every project</Link>
        </p>
      )}

      <ResourceView resource={projects}>
        {({ projects: rows, gitHub, gitHubError }) => {
          // Ideas have their own page in the nav, and are not projects yet (kit#284 slice 4).
          const groups = byProject(rows.filter((r) => !isIdea(r)))
          // BEH-NAV-8: the filter narrows the rows by project name, ignoring case; an empty filter shows every row.
          const needle = filter.trim().toLowerCase()
          const shown = needle ? groups.filter((g) => g.project.toLowerCase().includes(needle)) : groups
          return (
            <>
              {groups.length > 0 && (
                <>
                  <input
                    className="project-filter"
                    aria-label="Filter projects"
                    placeholder="Filter by name"
                    value={filter}
                    onChange={(e) => setFilter(e.target.value)}
                  />
                  {shown.length === 0 && <p className="muted">No project is called “{filter.trim()}”.</p>}
                </>
              )}
              <ul className="project-list" aria-label="Project list">
                {shown.map((g) =>
                  // BEH-FEAT-4: one file that is its own project reads as it always did.
                  g.files.length === 1 && g.files[0].app === g.project ? (
                    <li key={g.project} className="project-row">
                      <ProjectRow project={g.files[0]} />
                    </li>
                  ) : (
                    <li key={g.project} className="project-row">
                      <ProjectGroup project={g.project} files={g.files} />
                    </li>
                  ),
                )}
              </ul>
              <GitHubProjects projects={gitHub} error={gitHubError} />
            </>
          )
        }}
      </ResourceView>
      {session?.gitHub && <OnboardLovable />}
    </>
  )
}

/**
 * BEH-LOVABLE-1: onboard an existing app built in Lovable. The source is a repo in the user's own GitHub that
 * Lovable's sync has written to; the server has already left out repos the user does not own and repos Kit
 * already has a corpus for. Each choice links to its repo for now: the first spec comes in the next slice.
 */
function OnboardLovable() {
  const found = useResource(fetchLovableRepos, [])
  return (
    <>
      <h2>Onboard a Lovable app</h2>
      <p className="muted">Bring an app built in Lovable onto Kit, starting from its repo in your GitHub.</p>
      {found.state === 'loading' ? (
        <p className="muted">Looking for Lovable repos in your GitHub…</p>
      ) : found.state === 'error' ? (
        <p role="alert">Your Lovable repos could not be read: {found.message}</p>
      ) : found.value.gitHubError ? (
        <p role="alert">Your Lovable repos could not be read: {found.value.gitHubError}</p>
      ) : (found.value.repos ?? []).length === 0 ? (
        <p className="muted">
          No Lovable repo was found in the GitHub connected to Kit. Lovable&apos;s GitHub sync must be on for the app.
        </p>
      ) : (
        <ul className="cards" aria-label="Lovable repo list">
          {found.value.repos.map((r) => (
            <li key={r.fullName}>
              <Card>
                <h3>
                  <a href={r.htmlUrl} target="_blank" rel="noreferrer">
                    {r.fullName}
                  </a>
                </h3>
                <p className="muted">Kit&apos;s first spec of this app comes next.</p>
              </Card>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}

/**
 * BEH-WELCOME-1 (kit.notes.md#2026-10-31-1643): the first visit's order. Connect GitHub first; then the
 * user's Kit projects are listed here, or, when there are none, they are offered a new one.
 */
function Welcome({ session }: { session: SessionState }) {
  return (
    <Card>
      <h2>Welcome to Kit</h2>
      <ol data-testid="welcome-steps">
        <li>
          {session.gitHubInstall ? (
            <a href={session.gitHubInstall}>Connect your GitHub</a>
          ) : (
            <>Connect your GitHub (this Kit cannot connect one yet)</>
          )}
          {session.gitHubAuthorize ? (
            <>
              {' '}· <a href={session.gitHubAuthorize}>Already installed? Connect it</a>
            </>
          ) : null}
          , so Kit can see your repos.
        </li>
        <li>Your Kit projects appear here, the repos with a <code>.beh</code> file.</li>
        <li>If you have none yet, Kit offers to start a new one.</li>
      </ol>
    </Card>
  )
}

/**
 * BEH-USERS-2: the repos in the signed-in user's own GitHub that carry a corpus. They have no
 * page here yet, so each links to its repo on GitHub. A GitHub that could not be read is said,
 * never shown as an empty list.
 */
function GitHubProjects({ projects, error }: { projects?: GitHubProject[]; error?: string }) {
  if (error) {
    return <p role="alert">Your GitHub projects could not be read: {error}</p>
  }
  if (!projects) return null
  if (projects.length === 0) {
    return (
      <>
        <p className="muted">
          Kit is connected to your GitHub, but none of the repos it can see carries a <code>.beh</code> file yet.
        </p>
        <NewProject />
      </>
    )
  }
  return (
    <>
      <h2>From your GitHub</h2>
      <ul className="cards" aria-label="GitHub project list">
        {projects.map((p) => (
          <li key={p.fullName}>
            <Card>
              <h3>
                <a href={p.url} target="_blank" rel="noreferrer">
                  {p.fullName}
                </a>
              </h3>
              <p className="muted">{p.corpus.join(', ')}</p>
              <GitHubHealth fullName={p.fullName} />
            </Card>
          </li>
        ))}
      </ul>
      <NewProject />
    </>
  )
}

/**
 * BEH-WELCOME-1: the repo's test health, asked per row so a slow repo never holds up the list. A read
 * that failed is "not measured" with its reason, as every coverage badge is: never a zero.
 */
function GitHubHealth({ fullName }: { fullName: string }) {
  const health = useResource(() => fetchGitHubHealth(fullName), [fullName])
  if (health.state === 'loading') return <p className="muted">Reading its test health…</p>
  return (
    <div className="badges" data-testid="github-health">
      <CoverageBadge coverage={health.state === 'ready' ? health.value : { available: false, reason: health.message }} />
    </div>
  )
}

/** A repo name GitHub accepts: whitespace runs become `-`, anything outside [A-Za-z0-9._-] is dropped. */
function repoName(raw: string): string {
  return raw.trim().replace(/\s+/g, '-').replace(/[^A-Za-z0-9._-]/g, '')
}

/** The first `.beh` file of a new project (BEH-USERS-3). */
function starterCorpus(name: string): string {
  return (
    `# ${name}, described in Kit.\n#\n` +
    `# Kit lists this repo once this file is on its default branch. Replace the behaviour below with your own.\n\n` +
    `behaviour BEH-START-1 "Someone opens ${name}"\n  pending\n  actor user\n  when opens page:Home\n  then sees region:Main\n`
  )
}

/**
 * BEH-USERS-3: a new project is a new repo in the user's own GitHub. Kit holds an installation,
 * never a user token, and an installation cannot create a repo in a personal account, so Kit
 * hands over two github.com links with the name filled in and the install picks the repo up.
 */
function NewProject() {
  const account = useSession()?.gitHub
  const [raw, setRaw] = useState('')
  const name = repoName(raw)
  // One pending behaviour, not comments alone: Kit reads a corpus of zero behaviours as one it cannot look at.
  const starter = starterCorpus(name)
  const create = `https://github.com/new?name=${encodeURIComponent(name)}&description=${encodeURIComponent('A Kit project')}`
  const addFile =
    `https://github.com/${encodeURIComponent(account ?? '')}/${encodeURIComponent(name)}/new/main` +
    `?filename=${encodeURIComponent(`behaviours/${name}.beh`)}&value=${encodeURIComponent(starter)}`
  // An anchor with no href is how a link is disabled: it is not focusable and does not navigate.
  const link = (href: string, text: string) => (
    <a href={name ? href : undefined} aria-disabled={!name} target="_blank" rel="noreferrer">
      {text}
    </a>
  )
  return (
    <>
      <h2>Start a new project</h2>
      <label>
        Project name <input value={raw} onChange={(e) => setRaw(e.target.value)} />
      </label>
      <ol>
        <li>{link(create, 'Create the repo on GitHub')}</li>
        {account && <li>{link(addFile, 'Add its first behaviour file')}</li>}
      </ol>
      <p className="muted">
        If your install of Kit&apos;s App only reaches selected repositories, add the new repo to it. The repo
        appears here once that file is on its default branch.
      </p>
    </>
  )
}

/**
 * Files that name one project with `# kit:project` (kit#237): one card with one link, to the
 * project's one page (BEH-FEAT-4, kit#246). He found a sub-card per file confusing — the files
 * are how the corpus is stored, not something he works in — so none is listed here.
 */
function ProjectGroup({ project, files }: { project: string; files: ProjectSummary[] }) {
  const sum = (n: (f: ProjectSummary) => number | undefined) => files.reduce((t, f) => t + (n(f) ?? 0), 0)
  const broken = files.filter((f) => f.error)
  const conflicts = sum((f) => f.conflicts)
  const unreviewed = sum((f) => f.unreviewed)
  return (
    <>
      <div className="project-line">
        <h2>
          <Link to={`/projects/${encodeURIComponent(project)}`}>{project}</Link>
        </h2>
        <ProjectGoal app={project} />
      </div>
      <div className="badges">
        <Count n={sum((f) => f.behaviours)} one="behaviour" tone="primary" />
        {conflicts ? <Count n={conflicts} one="conflict" tone="warning" /> : null}
        {unreviewed ? <Badge tone="warning">{unreviewed} unreviewed</Badge> : null}
      </div>
      {/* A file that will not parse is still said, never summed in as zero. */}
      {broken.map((f) => (
        <p role="alert" key={f.app}>
          {f.app}: {f.error}
        </p>
      ))}
    </>
  )
}

/**
 * BEH-NAV-8, BEH-NARR-1: a project's goal beside its name in the list, as its project page says it. The project's files are
 * read for this row alone, so a project that cannot be read shows no goal rather than failing the list.
 */
function ProjectGoal({ app }: { app: string }) {
  const files = useResource(readGoalFiles(app), [app])
  return files.state === 'ready' ? <WorkingTowards files={files.value} /> : null
}

/** The files of one project, read through goalOf so that a file which will not read fails this row alone. */
function readGoalFiles(app: string): () => Promise<ProjectDetail[]> {
  return async () => {
    const files = await filesOf(app)
    goalOf(files)
    return files
  }
}

function ProjectRow({ project }: { project: ProjectSummary }) {
  // A corpus that will not parse is a state of the world, not a project with
  // nothing in it. ui.js reports it as an error and the row says so, rather
  // than showing a plausible-looking "0 behaviours".
  if (project.error) {
    return (
      <>
        <div className="project-line">
          <h2>{project.app}</h2>
          <Badge tone="danger">corpus will not parse</Badge>
        </div>
        <p role="alert">{project.error}</p>
      </>
    )
  }

  return (
    <>
      <div className="project-line">
        <h2>
          <Link to={`/projects/${encodeURIComponent(project.app)}`}>{project.app}</Link>
        </h2>
        <ProjectGoal app={project.app} />
      </div>
      <p className="muted">{project.corpus}</p>
      <div className="badges">
        {/* A trial corpus describes an app that does not exist. It belongs in
            the list — hiding it would make the list lie about what corpora Kit
            reads — but a 0% score against a real app and a 0% score against
            nothing mean opposite things, so the row has to say which. `neutral`
            because this is a fact about the corpus, not an alarm. */}
        {project.notReal ? (
          <Badge tone="neutral" title="This corpus describes an app that does not exist — a trial, not a project">
            trial — no app
          </Badge>
        ) : null}
        {/* Same reasoning, different axis. This corpus describes an app that
            DOES exist and is already in the list under its own corpus, so
            `notReal` is false of it and would be a lie. Without a marker the
            trial and its subject read as two equal projects. Neutral for the
            same reason: a fact about the corpus, not an alarm. */}
        {project.duplicateOf ? (
          <Badge
            tone="neutral"
            title={`A second corpus for ${project.duplicateOf}, written forwards from a brief — not a separate project`}
          >
            trial — spec for {project.duplicateOf}
          </Badge>
        ) : null}
        <Count n={project.behaviours ?? 0} one="behaviour" tone="primary" />
        <CoverageBadge coverage={project.coverage} />
        {project.conflicts ? (
          <Count n={project.conflicts} one="conflict" tone="warning" />
        ) : null}
        {project.unreviewed ? (
          <Badge tone="warning">{project.unreviewed} unreviewed</Badge>
        ) : null}
      </div>
    </>
  )
}
