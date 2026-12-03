import { useState, type FormEvent } from 'react'
import { useParams } from 'react-router-dom'
import { Button, Card } from '@jemmy8oy-northstar/design-system'
import { fetchIntegrations, saveSecret } from '../api/client'
import type { IntegrationsView } from '../api/types'
import { useReloadableResource } from '../hooks/useResource'
import ResourceView from '../components/Resource'
import ProjectNav from '../components/ProjectNav'
import { useSession } from '../components/session'

/**
 * BEH-PROJCONF-1: each project's integrations page, where its user configures secrets such as a
 * database or API key. A secret is write-only: the page lists each one by name, with its key names
 * and when each was last written, and never a value. A saved value leaves the box and is not shown again.
 *
 * Only the operator changes a project's secrets (BEH-USERS-8), so anyone else sees the reason, not the form.
 */
export default function ProjectIntegrations() {
  const { app = '' } = useParams()
  const session = useSession()
  // With accounts off, the one person at this Kit is the operator (as the project's other write pages assume).
  const mayChange = !session?.accounts || Boolean(session.operator)

  // Keyed on the project, so switching project cannot keep this one's saved-value message.
  return (
    <div key={app}>
      <ProjectNav app={app} />
      <h1>Integrations · {app}</h1>
      {mayChange ? (
        <Operator app={app} />
      ) : (
        <p className="muted">Only the operator changes this project&apos;s integrations.</p>
      )}
    </div>
  )
}

function Operator({ app }: { app: string }) {
  const { resource, reload } = useReloadableResource(() => fetchIntegrations(app), [app])
  return (
    <>
      <ResourceView resource={resource}>{(view) => <SecretList view={view} />}</ResourceView>
      <SecretForm app={app} onSaved={reload} />
    </>
  )
}

function SecretList({ view }: { view: IntegrationsView }) {
  return (
    <section>
      <h2>Secrets</h2>
      {view.secrets.length === 0 ? (
        <p className="muted">No secrets yet. Save a value below.</p>
      ) : (
        <ul className="cards">
          {view.secrets.map((s) => (
            <li key={s.name}>
              <Card>
                <h3>{s.name}</h3>
                <ul>
                  {s.keys.map((k) => (
                    <li key={k.name}>
                      <code>{k.name}</code> · last written {new Date(k.lastWritten).toLocaleString()}
                    </li>
                  ))}
                </ul>
              </Card>
            </li>
          ))}
        </ul>
      )}
      <p className="muted">Values are write-only. Kit never shows a saved value again, here or anywhere else.</p>
    </section>
  )
}

type Outcome = { state: 'idle' } | { state: 'saving' } | { state: 'saved'; key: string; secret: string } | { state: 'refused'; message: string }

function SecretForm({ app, onSaved }: { app: string; onSaved: () => void }) {
  const [secret, setSecret] = useState('')
  const [key, setKey] = useState('')
  const [value, setValue] = useState('')
  const [outcome, setOutcome] = useState<Outcome>({ state: 'idle' })

  async function submit(e: FormEvent) {
    e.preventDefault()
    setOutcome({ state: 'saving' })
    try {
      const written = await saveSecret(app, secret.trim(), key.trim(), value)
      // The value leaves the page as soon as the vault has it.
      setValue('')
      setOutcome({ state: 'saved', key: written.key, secret: written.secret })
      onSaved()
    } catch (err) {
      setOutcome({ state: 'refused', message: err instanceof Error ? err.message : String(err) })
    }
  }

  return (
    <section>
      <h2>Save a value</h2>
      <form onSubmit={submit} className="stack">
        <label>
          Secret
          <input value={secret} onChange={(e) => setSecret(e.target.value)} placeholder="stripe" required />
        </label>
        <label>
          Key
          <input value={key} onChange={(e) => setKey(e.target.value)} placeholder="API_KEY" required />
        </label>
        <label>
          Value
          <input type="password" autoComplete="off" value={value} onChange={(e) => setValue(e.target.value)} required />
        </label>
        <Button type="submit" disabled={outcome.state === 'saving'}>
          Save value
        </Button>
      </form>
      {outcome.state === 'saving' ? <p className="muted">Saving…</p> : null}
      {outcome.state === 'saved' ? (
        <p role="status">
          Saved {outcome.key} in {outcome.secret}. The value is not shown again.
        </p>
      ) : null}
      {outcome.state === 'refused' ? <p role="alert">{outcome.message}</p> : null}
    </section>
  )
}
