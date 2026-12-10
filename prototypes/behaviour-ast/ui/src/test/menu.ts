import { fireEvent, screen } from '@testing-library/react'

/**
 * BEH-NAV-4: opens the top bar's menu and returns its list of pages. The list is waited for, not read at once: on a
 * loaded CI runner it renders a tick after the click, and a synchronous read failed kit#1011's promotion.
 */
export async function openMenu(): Promise<HTMLElement> {
  fireEvent.click(await screen.findByRole('button', { name: 'Menu' }))
  return screen.findByRole('list', { name: 'Global pages' })
}
