import { Card } from '@jemmy8oy-northstar/design-system'
import { fetchUsage } from '../api/client'
import type { AgentRun, UserUsage } from '../api/types'
import { useResource } from '../hooks/useResource'
import ResourceView from '../components/Resource'
import { stageName, when } from '../runs'

/** A dollar amount to the cent. */
function usd(n: number): string {
  return `$${n.toFixed(2)}`
}

/** One run's tokens, all four kinds added. */
function tokensOf(r: AgentRun): number {
  return r.inputTokens + r.outputTokens + r.cacheWriteTokens + r.cacheReadTokens
}

/**
 * BEH-USERS-7: the signed-in user's own runs, the tokens they used and what each cost. Nothing is charged while no
 * payment has been taken, and the page says so: the cost shown is a bill that is coming, not a charge.
 */
export default function Usage() {
  const resource = useResource(fetchUsage, [])
  return (
    <>
      <h1>Usage</h1>
      <ResourceView resource={resource}>{(usage) => <UsageView usage={usage} />}</ResourceView>
    </>
  )
}

function UsageView({ usage }: { usage: UserUsage }) {
  const tokens = usage.inputTokens + usage.outputTokens + usage.cacheWriteTokens + usage.cacheReadTokens
  const billed = usage.billing !== 'none'
  return (
    <>
      <Card elevation="flat">
        <dl>
          <dt>Tokens used</dt>
          <dd>{tokens.toLocaleString('en-GB')}</dd>
          <dt>Cost at list price</dt>
          <dd>{usd(usage.costUsd)}</dd>
          <dt>Charged so far</dt>
          <dd>{usd(usage.chargedUsd)}</dd>
        </dl>
        {billed ? null : (
          <p>
            Nothing is charged yet. The cost above is a bill to come, and it is shown here before any payment is taken. During
            testing Kit covers the AI cost, so you bring no API key of your own.
          </p>
        )}
      </Card>
      {usage.runs.length === 0 ? (
        <p className="muted">You have no runs yet.</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>Project</th>
              <th>Stage</th>
              <th>Model</th>
              <th>Started</th>
              <th>Tokens</th>
              <th>Cost</th>
            </tr>
          </thead>
          <tbody>
            {usage.runs.map((r) => (
              <tr key={r.id}>
                <td>{r.project}</td>
                <td>{stageName(r.stage) ?? 'by hand'}</td>
                <td>{r.model}</td>
                <td>{when(r.started)}</td>
                <td>{tokensOf(r).toLocaleString('en-GB')}</td>
                <td>{usd(r.costUsd)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  )
}
