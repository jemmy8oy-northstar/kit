import { describe, expect, it } from 'vitest'
import { render, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import ProjectNav from './ProjectNav'
import { FlagsContext, type Flags } from './flags'
import { SessionContext } from './session'
import type { SessionState } from '../api/types'

const allOn: Flags = { switches: null, isOn: () => true, reload: () => {} }

function renderNav(path: string, session: SessionState | null, flags: Flags = allOn) {
  return render(
    <FlagsContext.Provider value={flags}>
      <SessionContext.Provider value={session}>
        <MemoryRouter initialEntries={[path]}>
          <ProjectNav app="snip-it" />
        </MemoryRouter>
      </SessionContext.Provider>
    </FlagsContext.Provider>,
  )
}

describe('BEH-NAV-4: the project tab row keeps its tabs and their order when the row moves', () => {
  it('shows the eight tabs in order, with the current page marked, for a signed-in operator with every flag on (BEH-NAV-4)', () => {
    const operator: SessionState = { required: true, signedIn: true, accounts: true, user: 'a', operator: true }
    const { container } = renderNav('/projects/snip-it/inbox', operator)
    const tabs = within(container.querySelector('nav')!).getAllByRole('link')
    expect(tabs.map((a) => a.textContent)).toEqual(['Overview', 'Chat', 'Inbox', 'Board', 'Runs', 'Health', 'Notes', 'Settings'])
    expect(within(container).getByRole('link', { name: 'Inbox' })).toHaveAttribute('aria-current', 'page')
    expect(within(container).getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  })

  it('leaves Runs out for a signed-in non-operator, and the other seven tabs stay in order (BEH-NAV-4, BEH-USERS-9)', () => {
    const member: SessionState = { required: true, signedIn: true, accounts: true, user: 'b' }
    const { container } = renderNav('/projects/snip-it', member)
    const names = within(container.querySelector('nav')!).getAllByRole('link').map((a) => a.textContent)
    expect(names).toEqual(['Overview', 'Chat', 'Inbox', 'Board', 'Health', 'Notes', 'Settings'])
    expect(within(container).queryByRole('link', { name: 'Runs' })).toBeNull()
  })
})
