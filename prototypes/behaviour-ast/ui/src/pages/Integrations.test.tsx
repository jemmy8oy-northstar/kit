import { describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import SignIn from '../components/SignIn'
import ProjectIntegrations from './Integrations'
import type { IntegrationsView } from '../api/types'

/**
 * BEH-PROJCONF-1: a project's integrations page. The page lists secrets by name, key names and when
 * each was written; it never shows a value, and a saved value leaves the box and is not shown again.
 */

const VALUE = 'sk_live_0123456789-never-shown'
const operator = { required: true, signedIn: true, accounts: true, user: 'james', operator: true }
const member = { required: true, signedIn: true, accounts: true, user: 'ann' }

const kitSecrets: IntegrationsView = {
  app: 'kit',
  secrets: [{ name: 'stripe', keys: [{ name: 'API_KEY', lastWritten: '2026-12-01T09:30:00Z' }] }],
}

/** Answers the session, the project's integrations and its saves; records every POST. */
function server(session: unknown, byApp: Record<string, IntegrationsView>) {
  const posted: { path: string; body: unknown }[] = []
  const fn = vi.fn(async (path: string, init?: RequestInit) => {
    const ok = (body: unknown) => ({ ok: true, status: 200, statusText: 'OK', json: async () => body })
    if (path === '/api/session') return ok(session)
    if (init?.method === 'POST') {
      const sent = JSON.parse(init.body as string) as { secret: string; key: string }
      posted.push({ path, body: JSON.parse(init.body as string) })
      const app = path.split('/')[3]
      return ok({ app, secret: sent.secret, key: sent.key, written: true })
    }
    const match = /^\/api\/projects\/([^/]+)\/integrations$/.exec(path)
    if (match) return ok(byApp[match[1]] ?? { app: match[1], secrets: [] })
    return { ok: false, status: 404, statusText: 'Not Found', json: async () => ({ reason: `no ${path}` }) }
  })
  return { fn, posted }
}

function page(app: string) {
  return (
    <SignIn>
      <MemoryRouter initialEntries={[`/projects/${app}/integrations`]}>
        <Routes>
          <Route path="/projects/:app/integrations" element={<ProjectIntegrations />} />
        </Routes>
      </MemoryRouter>
    </SignIn>
  )
}

describe('the integrations page (BEH-PROJCONF-1)', () => {
  it('BEH-PROJCONF-1: opening a project\'s integrations page (KitIntegrations) shows its secrets in KitMain, with each key name and when it was written', async () => {
    vi.stubGlobal('fetch', server(operator, { kit: kitSecrets }).fn)
    render(page('kit'))

    expect(await screen.findByRole('heading', { name: 'Integrations · kit', level: 1 })).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'stripe' })).toBeInTheDocument()
    expect(screen.getByText('API_KEY')).toBeInTheDocument()
    expect(screen.getByText(/last written/)).toBeInTheDocument()
  })

  it('BEH-PROJCONF-1: a saved value is posted to this project\'s secret and never appears on the page again', async () => {
    const s = server(operator, { kit: kitSecrets })
    vi.stubGlobal('fetch', s.fn)
    render(page('kit'))

    fireEvent.change(await screen.findByLabelText('Secret'), { target: { value: 'stripe' } })
    fireEvent.change(screen.getByLabelText('Key'), { target: { value: 'API_KEY' } })
    fireEvent.change(screen.getByLabelText('Value'), { target: { value: VALUE } })
    fireEvent.click(screen.getByRole('button', { name: 'Save value' }))

    expect(await screen.findByText('Saved API_KEY in stripe. The value is not shown again.')).toBeInTheDocument()
    expect(s.posted).toEqual([{ path: '/api/projects/kit/secrets', body: { secret: 'stripe', key: 'API_KEY', value: VALUE } }])
    expect(screen.getByLabelText('Value')).toHaveValue('')
    expect(document.body.textContent ?? '').not.toContain(VALUE)
  })

  it('BEH-PROJCONF-1: a project\'s secrets are listed on its own page and not on another project\'s', async () => {
    vi.stubGlobal('fetch', server(operator, { kit: kitSecrets }).fn)
    render(page('snip-it'))

    expect(await screen.findByText('No secrets yet. Save a value below.')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'stripe' })).not.toBeInTheDocument()
  })

  it('BEH-PROJCONF-1: a signed-in non-operator is told only the operator changes integrations, and is shown no form or secret (BEH-USERS-8)', async () => {
    const s = server(member, { kit: kitSecrets })
    vi.stubGlobal('fetch', s.fn)
    render(page('kit'))

    expect(await screen.findByText("Only the operator changes this project's integrations.")).toBeInTheDocument()
    expect(screen.queryByLabelText('Value')).not.toBeInTheDocument()
    await waitFor(() => expect(s.fn.mock.calls.map((c) => c[0])).not.toContain('/api/projects/kit/integrations'))
  })

  it('BEH-PROJCONF-2: the project\'s integrations page offers no way to turn on production migrations, whether or not a production database is configured', async () => {
    const withDatabase: IntegrationsView = {
      app: 'kit',
      secrets: [{ name: 'production-db', keys: [{ name: 'DATABASE_URL', lastWritten: '2026-12-01T09:30:00Z' }] }],
    }
    for (const view of [{ app: 'kit', secrets: [] }, withDatabase] as IntegrationsView[]) {
      vi.stubGlobal('fetch', server(operator, { kit: view }).fn)
      const { unmount } = render(page('kit'))

      expect(await screen.findByRole('heading', { name: 'Integrations · kit', level: 1 })).toBeInTheDocument()
      if (view.secrets.length > 0) expect(await screen.findByRole('heading', { name: 'production-db' })).toBeInTheDocument()
      expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()
      expect(screen.queryByRole('switch')).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: /migrat/i })).not.toBeInTheDocument()
      expect(screen.queryByLabelText(/migrat/i)).not.toBeInTheDocument()
      expect(document.body.textContent ?? '').not.toMatch(/migrat/i)
      unmount()
    }
  })
})
