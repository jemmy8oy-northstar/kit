import type { Ticket } from '../api/types'
import { loadTickets, stageColumns } from '../tickets'
import { useReloadableResource } from '../hooks/useResource'

/**
 * The colour of a dot is its stage's tone (BEH-UI-11): one class per pipeline state, so the colour is the stage and
 * nothing else. A state the pipeline has not named yet gets the neutral tone.
 */
function toneOf(stage: string): string {
  return ['new', 'ready', 'planned', 'built', 'stopped'].includes(stage) ? stage : 'other'
}

/**
 * BEH-UI-11: the project home's picture of what the pipeline is working on. One labelled column per pipeline stage,
 * left to right in pipeline order, and one dot per open ticket in the column of its stage. Every dot is the same size
 * and shade, so a stage crowded with tickets looks the same as one with a single ticket; pressure is a later step.
 */
export default function StageTimeline({ tickets }: { tickets: Ticket[] }) {
  return (
    <section className="stage-timeline" aria-label="Pipeline stages">
      {stageColumns(tickets).map((column) => (
        <div key={column.state} className="stage-column" data-stage-column={column.state}>
          <span className="stage-label">{column.state}</span>
          <div className="stage-dots">
            {column.tickets.map((t) => (
              <span key={t.slug} className={`stage-dot stage-${toneOf(column.state)}`} data-slug={t.slug} title={`${t.title} (${t.slug})`} />
            ))}
          </div>
        </div>
      ))}
    </section>
  )
}

/**
 * The timeline on one project's home page, from that project's tickets only (BEH-UI-11). It shows nothing while the
 * tickets are loading, for someone the project is refused to, or when the pipeline is off for it: the same as the board.
 */
export function ProjectTimeline({ app }: { app: string }) {
  const { resource } = useReloadableResource(() => loadTickets(app), [app])
  if (resource.state !== 'ready' || !resource.value?.on) return null
  return <StageTimeline tickets={resource.value.tickets} />
}
