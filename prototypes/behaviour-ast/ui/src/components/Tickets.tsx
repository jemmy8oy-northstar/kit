import { Fragment, useState } from 'react'
import { Link } from 'react-router-dom'
import { Badge, Button, Card } from '@jemmy8oy-northstar/design-system'
import { ApiError, fetchProject, replyOnTicket } from '../api/client'
import { useReloadableResource, useResource } from '../hooks/useResource'
import { featuresOfTicket, loadProjectTickets, MAX_REPLY, openTickets, ticketColumns } from '../tickets'
import { hueOf } from '../board'
import type { Behaviour } from '../api/types'
import ResourceView from './Resource'

/** The project's specs, for the features a ticket touches; none for someone the project is refused to. */
async function loadSpecs(app: string): Promise<Behaviour[]> {
  try {
    return (await fetchProject(app)).behaviours ?? []
  } catch (e) {
    if (e instanceof ApiError && (e.status === 401 || e.status === 403 || e.status === 404)) return []
    throw e
  }
}

/** Each named project's specs, for the features its tickets touch. */
async function loadAllSpecs(apps: string[]): Promise<Map<string, Behaviour[]>> {
  return new Map(await Promise.all(apps.map(async (app) => [app, await loadSpecs(app)] as const)))
}

/** BEH-ORCH-16 slice 3: his answer to what blocked a ticket, which wakes the first agent on it. */
function ReplyForm({ app, slug, onSent }: { app: string; slug: string; onSent: () => void }) {
  const [draft, setDraft] = useState('')
  const [state, setState] = useState<{ sending: boolean; said?: string; error?: string }>({ sending: false })

  async function send() {
    setState({ sending: true })
    try {
      const { woke } = await replyOnTicket(app, slug, draft.trim())
      setDraft('')
      setState({ sending: false, said: woke ? 'Sent. The first agent reads it next and updates the ticket.' : 'Added to the thread.' })
      onSent()
    } catch (e) {
      setState({ sending: false, error: e instanceof Error ? e.message : String(e) })
    }
  }

  return (
    <form
      className="ticket-reply"
      onSubmit={(e) => {
        e.preventDefault()
        if (draft.trim()) void send()
      }}
    >
      <textarea aria-label={`Reply on ${slug}`} rows={2} maxLength={MAX_REPLY} value={draft} onChange={(e) => setDraft(e.target.value)} />
      <Button type="submit" size="sm" disabled={state.sending || !draft.trim()}>
        Reply
      </Button>
      {state.said && <p role="status">{state.said}</p>}
      {state.error && <p role="alert">{state.error}</p>}
    </form>
  )
}

/**
 * The ticket board (BEH-ORCH-16, BEH-TICKET-6): the open tickets of the projects named, in their state columns, where
 * Kit asks its questions. With more than one project, each ticket says whose it is. The operator's only: anyone else
 * is refused, and sees nothing. A blocked ticket takes his reply under its thread (slice 3).
 */
export default function Tickets({ apps, tab = false }: { apps: string[]; tab?: boolean }) {
  // BEH-NAV-7: a project's Tickets tab sits under the project's own heading, so its headings are h4 and add no h2 or h3.
  const Heading = tab ? 'h4' : 'h2'
  const CardTitle = tab ? 'h4' : 'h3'
  const key = apps.join(',')
  const { resource, reload } = useReloadableResource(() => loadProjectTickets(apps), [key])
  // BEH-TICKET-7: the features a ticket touches come from each project's specs, read once for the board.
  const detail = useResource(() => loadAllSpecs(apps), [key])
  const specs = detail.state === 'ready' ? detail.value : new Map<string, Behaviour[]>()
  const many = apps.length > 1
  return (
    <ResourceView resource={resource}>
      {({ on, tickets }) => {
        // No project here runs the pipeline, or none is shown to this user: no section.
        if (!on) return null
        const open = openTickets(tickets)
        const columns = ticketColumns(tickets)
        return (
          <section aria-labelledby="board-tickets" className="tickets">
            <Heading id="board-tickets">
              Tickets <span className="board-count">{open.length}</span>
            </Heading>
            {open.length === 0 && <p className="muted">No open tickets.</p>}
            {/* BEH-UI-6: the state columns sit side by side in the spec board's .board row, each headed with its count. */}
            <div className="board">
              {columns.map((column) => (
                <section key={column.state} aria-label={column.state} data-state={column.state} className="ticket-column">
                  <h4>
                    {column.state} <span className="board-count">{column.tickets.length}</span>
                  </h4>
                  <ul className="cards">
                    {column.tickets.map((t) => (
                      <li key={`${t.app}/${t.slug}`} data-ticket={t.slug}>
                        <Card className={many ? `board-card hue-${hueOf(t.app)}` : 'board-card'}>
                          <CardTitle>
                            {t.title} <span className="muted id">{t.slug}</span>
                          </CardTitle>
                          {t.blockedBecause && <p data-testid="blocked-because">👤 {t.blockedBecause}</p>}
                          {t.waitingOn && t.waitingOn.length > 0 && (
                            <p data-testid="waiting-on">Waits on {t.waitingOn.join(', ')}</p>
                          )}
                          <div className="badges">
                            {t.blockedBecause && <Badge tone="warning">🚧 blocked</Badge>}
                            {t.waitingOn && t.waitingOn.length > 0 && <Badge tone="neutral">⏳ waiting</Badge>}
                            <Badge tone="neutral">{t.state}</Badge>
                            <Badge tone={t.priority === 1 ? 'danger' : 'neutral'}>P{t.priority}</Badge>
                          </div>
                          {featuresOfTicket(t, specs.get(t.app) ?? []).length > 0 && (
                            <p aria-label="Features touched">
                              {featuresOfTicket(t, specs.get(t.app) ?? []).map((id, i) => (
                                <Fragment key={id}>
                                  {i > 0 && ', '}
                                  <span>{id}</span>
                                </Fragment>
                              ))}
                            </p>
                          )}
                          {/* BEH-TICKET-1: the behaviours the ticket changes, as the ticket's own list. */}
                          {t.cards.length > 0 && (
                            <ul aria-label="Specs touched" className="ticket-specs">
                              {t.cards.map((id) => (
                                <li key={id}>
                                  <Link to={`/projects/${encodeURIComponent(t.app)}/behaviours/${encodeURIComponent(id)}`}>{id}</Link>
                                </li>
                              ))}
                            </ul>
                          )}
                          {many && <p className="muted">{t.app}</p>}
                          {t.pullRequest?.startsWith('https://') && (
                            <p>
                              <a href={t.pullRequest}>Pull request</a>
                            </p>
                          )}
                          {t.comments.length > 0 && (
                            <details open={!!t.blockedBecause}>
                              <summary>
                                {t.comments.length} comment{t.comments.length === 1 ? '' : 's'}
                              </summary>
                              <ol className="ticket-thread">
                                {t.comments.map((c, i) => (
                                  <li key={i}>
                                    <strong>{c.author}</strong>{' '}
                                    <time className="muted" dateTime={c.at}>
                                      {c.at.slice(0, 16).replace('T', ' ')} UTC
                                    </time>
                                    <p>{c.body}</p>
                                  </li>
                                ))}
                              </ol>
                            </details>
                          )}
                          {t.blockedBecause && <ReplyForm app={t.app} slug={t.slug} onSent={reload} />}
                        </Card>
                      </li>
                    ))}
                  </ul>
                </section>
              ))}
            </div>
          </section>
        )
      }}
    </ResourceView>
  )
}
