import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'

// jsdom lays nothing out, so like look.test.ts these read the stylesheet as text and hold the
// rule, not the pixels. The pixels were measured in a real browser when the rules landed
// (2026-10-25): the phone header went from 119px to 93px, and desktop board columns from 144px
// to 240px at 1440px wide.
const here = path.dirname(fileURLToPath(import.meta.url))
const css = fs.readFileSync(path.join(here, '../index.css'), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')

/** The body of the first `selector { ... }` inside the block that starts at `from`. */
function rule(source: string, selector: string, from = 0): string {
  const at = source.indexOf(`${selector} {`, from)
  expect(at, `no rule for ${selector}`).toBeGreaterThanOrEqual(0)
  return source.slice(at, source.indexOf('}', at))
}

describe('layout', () => {
  it('keeps the Inbox and the menu button on the header line on a phone, and hides the tagline (BEH-NAV-2)', () => {
    const phone = css.indexOf('@media (max-width: 40rem)')
    expect(phone).toBeGreaterThanOrEqual(0)
    expect(rule(css, '.app > header > .muted', phone)).toMatch(/display:\s*none/)
    const nav = rule(css, '.app > header > .nav', phone)
    expect(nav).toMatch(/flex:\s*0 0 auto/)
    expect(nav).toMatch(/margin-left:\s*auto/)
    expect(nav).not.toMatch(/flex:\s*1 0 100%/)
  })

  it('at 390px the header holds the title, the Inbox and the menu button on one line (BEH-NAV-4)', () => {
    const phone = css.indexOf('@media (max-width: 40rem)')
    expect(phone).toBeGreaterThanOrEqual(0)
    expect(rule(css, '.app > header', phone)).toMatch(/flex-wrap:\s*nowrap/)
    expect(rule(css, '.app > header > .nav', phone)).toMatch(/flex-wrap:\s*nowrap/)
  })

  it('opens the menu as a dropdown from its button on a wide screen, and as a full panel on a phone at 390px (BEH-NAV-4)', () => {
    expect(rule(css, '.top-menu')).toMatch(/position:\s*absolute/)
    const phone = css.indexOf('@media (max-width: 40rem)', css.indexOf('.top-menu {'))
    expect(phone).toBeGreaterThanOrEqual(0)
    expect(rule(css, '.top-menu', phone)).toMatch(/position:\s*fixed/)
    expect(rule(css, '.top-menu', phone)).toMatch(/inset:\s*0/)
  })

  it('scrolls the project tab row sideways only, with no transform that could move it (BEH-NAV-4)', () => {
    // The project tab row is `.tabs.project-nav`. Its own rule is matched exactly, so the `.tabs` rules
    // (the board's views, the feature tabs) and `.app main > * + .tabs` do not stand in for it.
    const at = css.match(/(?:^|\n)\.project-nav \{[^}]*\}/)
    expect(at, 'no rule for .project-nav').not.toBeNull()
    const nav = at![0]
    expect(nav).toMatch(/overflow-x:\s*auto/)
    expect(nav).toMatch(/overflow-y:\s*hidden/)
    expect(nav).not.toMatch(/overflow-y:\s*(auto|scroll)/)
    expect(nav).not.toMatch(/transform|translate/)
  })

  it('gives the board the whole window, and no column under 15rem on a wide screen (BEH-BOARD-19)', () => {
    expect(rule(css, '.app:has(.board)')).toMatch(/max-width:\s*none/)
    const wide = css.indexOf('@media (min-width: 60rem)', css.indexOf('.board {'))
    expect(rule(css, '.board', wide)).toMatch(/grid-auto-columns:\s*minmax\(15rem,\s*1fr\)/)
    expect(rule(css, '.board')).toMatch(/overflow-x:\s*auto/)
  })
})

describe('the project header line (BEH-NAV-6)', () => {
  it('holds the project name and its tab row on one line, the name first and not wrapping (BEH-NAV-6)', () => {
    const head = rule(css, '.project-head')
    expect(head).toMatch(/display:\s*flex/)
    expect(head).toMatch(/align-items:\s*center/)
    expect(head).toMatch(/flex-wrap:\s*nowrap/)
    expect(rule(css, '.project-head > .project-name')).toMatch(/flex:\s*none/)
    expect(rule(css, '.project-head > .project-nav')).toMatch(/flex:\s*1 1 auto/)
  })

  it('opens the phone menu over the page, not inside the header line (BEH-NAV-6)', () => {
    expect(rule(css, '.project-menu > .project-nav')).toMatch(/position:\s*absolute/)
  })
})
