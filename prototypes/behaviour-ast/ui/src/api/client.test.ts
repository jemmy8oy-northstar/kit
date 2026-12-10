import { describe, expect, it, vi } from 'vitest'
import { ApiError, addBehaviour, addBinding, addStep, fetchProject, setReview } from './client'
import contract from '../test/fixtures/write-contract.json'
import type { ReviewState } from './types'

type Recorded = { url: string; init: RequestInit }

function recorder(response: { ok: boolean; status: number; body: unknown }) {
  const calls: Recorded[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit) => {
      calls.push({ url, init })
      return {
        ok: response.ok,
        status: response.status,
        statusText: 'x',
        json: async () => response.body,
      }
    }),
  )
  return calls
}

const ok = (body: unknown) => ({ ok: true, status: 200, body })

function invoke(req: (typeof contract.requests)[number]) {
  const { fn, args } = req.call
  if (fn === 'addStep') {
    const [app, id, step] = args as [string, string, string]
    return addStep(app, id, step)
  }
  if (fn === 'setReview') {
    const [app, id, state, note] = args as [string, string, ReviewState, string | undefined]
    // `note` is absent from the fixture args for an approval, and the client
    // turns that into an explicit `null` in the body — which the contract
    // asserts, so the two spellings cannot drift apart.
    return setReview(app, id, state, note ?? null)
  }
  if (fn === 'addBinding') {
    const [app, noun, binding] = args as [string, string, Record<string, unknown>]
    return addBinding(app, noun, binding)
  }
  if (fn === 'addBehaviour') {
    const [app, behaviour] = args as [string, Parameters<typeof addBehaviour>[1]]
    return addBehaviour(app, behaviour)
  }
  // Named, never defaulted. This used to fall through to `addBehaviour`, so a
  // fixture naming a function nobody had written here would have been tested
  // against the wrong client call and passed.
  throw new Error(`the contract calls ${fn}, which this test does not know how to invoke`)
}

describe('the write contract, from the client side', () => {
  // Half of a two-sided pin that is now ONE-sided. kit.test.js used to send these
  // same literals down a real socket into the Node server and assert the file on
  // disk; that server is deleted (kit#153) and the C# server's answers are held by
  // the writes golden, not by these literals. This half asserts the client is what
  // produces them, and src/test/contract.test.ts pins the paths to what the client builds.
  for (const req of contract.requests) {
    it(`sends ${req.method} ${req.path} — ${req.what}`, async () => {
      const calls = recorder(
        req.expect.status === 200
          ? ok({ ok: true, app: 'x', behaviour: 'y', file: 'f', committed: false, note: 'n' })
          : { ok: false, status: req.expect.status, body: { reason: 'refused' } },
      )

      await invoke(req).catch(() => undefined) // a 409 rejects; the request still went out

      expect(calls).toHaveLength(1)
      expect(calls[0].url).toBe(req.path)
      expect(calls[0].init.method).toBe(req.method)
      expect(JSON.parse(String(calls[0].init.body))).toEqual(req.body)
    })
  }

  it('declares a content-type the server will parse, on every write', async () => {
    // Not decoration. `ui.js` reads a JSON body, and — separately — its Origin
    // check is what stops a cross-origin write, precisely BECAUSE a `text/plain`
    // POST is a CORS simple request an attacker can send with no preflight. The
    // header here is about the server parsing us; it is not the defence, and a
    // test that treated it as one would be measuring the wrong thing.
    const calls = recorder(ok({ ok: true, app: 'a', behaviour: 'B', file: 'f', committed: false, note: 'n' }))
    await addStep('gamma', 'BEH-G', 'then sees region:Main')

    const headers = calls[0].init.headers as Record<string, string>
    expect(headers['content-type']).toBe('application/json')
  })
})

describe('the read contract, from the client side', () => {
  // Added because `mutate-ui.js` removed `encodeURIComponent` from
  // `fetchProject` and all 59 tests stayed green. The write paths were already
  // safe — the fixture drives `two words` through `addStep` on both sides — and
  // the single GET the client builds was pinned by nobody.
  //
  // Deliberately driven from the same `contract.reads` that src/test/contract.test.ts
  // checks (and the deleted kit.test.js once drove into a real socket). Asserting the URL against a literal typed HERE would be the
  // mock proving itself, which is the failure the fixture's own header warns of.
  for (const read of contract.reads) {
    it(`sends ${read.method} ${read.path} — ${read.what}`, async () => {
      const calls = recorder(
        read.expect.status === 200
          ? ok({ app: 'two words', behaviours: [] })
          : { ok: false, status: read.expect.status, body: { reason: 'no such project' } },
      )

      const [app] = read.call.args as [string]
      await fetchProject(app).catch(() => undefined) // a 404 rejects; the request still went out

      expect(calls).toHaveLength(1)
      expect(calls[0].url).toBe(read.path)
    })
  }
})

describe('what a refusal does to the caller', () => {
  it("surfaces writer.js's sentence, not the status code", async () => {
    // The whole value of the 409 path. `writer.js` refuses with "no behaviour
    // BEH-NOPE in this corpus" — that sentence tells him how to fix what he
    // typed, and a client that reported "409" or "Conflict" would throw away the
    // only guidance the corpus can give.
    recorder({
      ok: false,
      status: 409,
      body: { error: 'no-such-behaviour', reason: 'no behaviour BEH-NOPE in this corpus' },
    })

    await expect(addStep('gamma', 'BEH-NOPE', 'then sees region:Main')).rejects.toThrow(
      'no behaviour BEH-NOPE in this corpus',
    )
  })

  it('falls back to the error code when the server sends no reason', async () => {
    recorder({ ok: false, status: 409, body: { error: 'duplicate-id' } })
    await expect(addBehaviour('gamma', { id: 'BEH-G', title: 't' })).rejects.toThrow('duplicate-id')
  })

  it('says the server is not running, rather than reporting a write that never happened', async () => {
    // A rejected fetch and a refused edit are different problems with different
    // fixes; the failure that must never occur is either one reading as success.
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('fetch failed') }))

    await expect(addStep('gamma', 'BEH-G', 'then sees region:Main')).rejects.toThrow(/dotnet run --project backend\/Balenthiran\.Kit\.WebApi/)
    await expect(addStep('gamma', 'BEH-G', 'then sees region:Main')).rejects.toBeInstanceOf(ApiError)
  })

  // His kit#1003 screenshot (2026-12-08): a deployed Kit showed him how to start the server from a repo root.
  it('in a deployed build, says to try again rather than how to start a local server', async () => {
    vi.stubEnv('DEV', false)
    try {
      vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('Load failed') }))
      const failed = addStep('gamma', 'BEH-G', 'then sees region:Main')
      await expect(failed).rejects.toThrow('Could not reach Kit at /api/projects/gamma/behaviours/BEH-G/steps. Check your connection and try again.')
      await expect(fetchProject('gamma')).rejects.toThrow(/^Could not reach Kit at \/api\/projects\/gamma\. Check your connection and try again\.$/)
    } finally {
      vi.unstubAllEnvs()
    }
  })
})

describe('the path Kit is served under (kit#49, rule 8)', () => {
  // The prefix is applied inside `get`/`post` rather than at the call sites, so
  // these assert the two fetchers and deliberately not all nine routes: a route
  // added later cannot miss it, which is the property worth pinning.
  //
  // ⚠️ The failure this guards is silent. Deployed, Kit shares one host with four
  // other apps and every unmatched path there answers **200 with the portfolio's
  // SPA** — so an unprefixed fetch does not 404, it resolves, and `res.json()`
  // fails three layers from the cause.

  it('prefixes every read and every write with BASE_URL', async () => {
    vi.stubEnv('BASE_URL', '/kit/')
    const calls = recorder(ok({ projects: [] }))

    await fetchProject('gamma').catch(() => undefined)
    await addStep('gamma', 'BEH-G', 'then sees region:Main').catch(() => undefined)

    expect(calls.map((c) => c.url)).toEqual([
      '/kit/api/projects/gamma',
      '/kit/api/projects/gamma/behaviours/BEH-G/steps',
    ])
  })

  it('CONTROL: with no prefix the URLs are byte-identical to what they always were', async () => {
    // `BASE_URL` is '/' when vite built with no `base`, and the trailing slash is
    // stripped rather than joined — so the local tool's requests do not change at
    // all. Without this control the test above would also pass on a version that
    // prefixed every URL with a stray slash.
    vi.stubEnv('BASE_URL', '/')
    const calls = recorder(ok({ projects: [] }))

    await fetchProject('gamma').catch(() => undefined)

    expect(calls[0].url).toBe('/api/projects/gamma')
  })

  it('names the URL it actually requested when the server is unreachable', async () => {
    // The diagnostic has to be the path that went out, not the unprefixed one it
    // was derived from — otherwise the one error that would reveal a misconfigured
    // prefix prints the spelling that would have worked.
    vi.stubEnv('BASE_URL', '/kit/')
    vi.stubGlobal('fetch', vi.fn(async () => { throw new TypeError('fetch failed') }))

    await expect(fetchProject('gamma')).rejects.toThrow('/kit/api/projects/gamma')
  })
})
