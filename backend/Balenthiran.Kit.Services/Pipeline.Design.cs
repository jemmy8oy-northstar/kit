using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-DEBT-2 (claude-code-bot#35): the design stage of <see cref="Pipeline"/>, split out of Pipeline.cs with no change in
/// behaviour. The class is one partial class; the stages share its fields.
/// </summary>
public sealed partial class Pipeline
{
    /// <summary>
    /// <c>BEH-ORCH-4</c>: <paramref name="app"/>'s schedule changed (a card was added to it): with
    /// <c>KIT_PIPELINE_SCHEDULED=on</c>, queue its first unstarted scheduled card at spec. Otherwise nothing happens.
    /// </summary>
    public void ScheduleChanged(string app)
    {
        if (!scheduled || !On(app))
        {
            return;
        }

        lock (gate)
        {
            if (QueueScheduled(app))
            {
                StartReady();
            }
        }
    }

    /// <summary>
    /// <c>BEH-ORCH-4</c>: with the switch on, no triage queued for <paramref name="app"/> and no scheduled card of it
    /// unfinished, queue the first scheduled pending card that has no work item yet straight at spec, with a bundle
    /// written from the card itself. A card whose bundle cannot be made is queued stopped, saying why, so it is not
    /// tried again. True when an item was added.
    /// </summary>
    private bool QueueScheduled(string app)
    {
        if (!scheduled
            || !On(app)
            || items.Any(i => i.Project == app && i.Stage == PipelineStage.Triage && i.Status == WorkItemStatus.Queued)
            || items.Any(i => i.Project == app && scheduledSlugs.Contains((app, i.Slug)) && i.Status is WorkItemStatus.Queued or WorkItemStatus.Running))
        {
            return false;
        }

        try
        {
            var behaviours = new CorpusParser().Parse(corpora.Read(app), corpora.RelativePath(app));
            foreach (var id in Schedule.Parse(corpora.ReadScheduleText(app)))
            {
                var card = behaviours.FirstOrDefault(b => b.Id == id);
                // A paused card stays on the Backlog and is not built (BEH-BOARD-16), even when it is scheduled.
                if (card is not { Pending: true, Paused: false })
                {
                    continue;
                }

                // BEH-TICKET-13: a card whose ticket waits on a dependency is not woken; the next scheduled card is looked at.
                if (WaitingOn(app, id).Count > 0)
                {
                    continue;
                }

                var slug = SlugOf(id);

                // BEH-TICKET-13: a triage made this ticket with dependencies, now met, so its own bundle goes on to spec.
                var waiting = items.FindIndex(i => i.Project == app && i.Slug == slug && i.Stage == PipelineStage.Triage && i.Status == WorkItemStatus.Done);
                if (waiting >= 0 && bundles.TryGetValue((app, slug), out var triaged))
                {
                    var released = Orchestrator.Advance(items[waiting] with { Status = WorkItemStatus.Running }, new StageResult(PipelineStage.Triage, true, triaged, null));
                    items[waiting] = released;
                    Persist(released);
                    return true;
                }

                if (items.Any(i => i.Project == app && i.Slug == slug))
                {
                    continue;
                }

                QueueCard(app, card, behaviours, "the scheduled card");
                return true;
            }
        }
        catch (Exception e)
        {
            // Not read means not queued: the next note, schedule change or run's end looks again.
            Console.Error.WriteLine($"kit: pipeline could not read the schedule of {app} ({e.GetType().Name})");
        }

        return false;
    }

    /// <summary>
    /// Queues <paramref name="card"/> straight at spec with a bundle written from the card itself, as a ticket Kit made
    /// (BEH-ORCH-4, BEH-TICKET-11): <paramref name="what"/> names where it came from, in the bundle and in a stop. A card whose
    /// bundle cannot be made is queued stopped, saying why, so it is not tried again. Returns the slug. Called with the gate held.
    /// </summary>
    private string QueueCard(string app, IBehaviour card, IReadOnlyList<IBehaviour> behaviours, string what)
    {
        var slug = SlugOf(card.Id);
        var contracts = card.Steps.Where(s => s.Kind == "contract").Select(s => s.Text.Trim()).Where(t => t.Length > 0).ToList();
        var context = contracts.Count == 0
            ? $"Kit made this bundle from {what} {card.Id}, which has no contract lines yet."
            : $"Kit made this bundle from {what} {card.Id}. Its contracts:\n" + string.Join('\n', contracts.Select(c => "- " + c));
        var notes = card.Source.Ref is { Length: > 0 } r && r == r.Trim() && !r.Contains('\n') ? [r] : new List<string>();
        var bundle = new ContextBundle(card.Title, slug, [card.Id], notes, [], context);

        // Marked as a card Kit made itself, so the design stage creates the branch no triage made (DesignStage.BuildTask).
        scheduledSlugs.Add((app, slug));
        if (bundle.Check() is { } why)
        {
            Add(Stop(new WorkItem(app, slug, PipelineStage.Design, WorkItemStatus.Queued), $"{what}'s bundle is not valid: {why}"));
        }
        else
        {
            bundles[(app, slug)] = bundle;
            SetPriority(app, slug, bundle, behaviours);
            Add(new WorkItem(app, slug, PipelineStage.Design, WorkItemStatus.Queued));
        }

        return slug;
    }

    /// <summary>
    /// BEH-TICKET-11 (kit#932): for each project whose spec has a <c># kit:drive on</c> line and that has nothing in flight
    /// (no item queued or running, and no built pull request still waiting to merge), queues the next card toward its goal
    /// and says so on the ticket. The goal is the first open epic, as BEH-NARR-1 reads it: in file order, the first whose
    /// title does not park it "out of scope" with a pending card beneath its features, at any depth. The next card is that
    /// epic's pending, unpaused card that is his to build (not denied, in review or a proposal: <see cref="Drivable"/>) with the best priority (1 first, none counting as 3), then file order, that the
    /// pipeline holds no item for and whose ticket, if it has one, is not blocked, built, merged or stopped and has no bundle
    /// (a ticket with a bundle is already the pipeline's). That covers the tickets BEH-TICKET-9 migrated, which have none.
    /// One card per project per call, so a project moves one ticket at a time. A project with no line, or whose spec or
    /// tickets cannot be read, is left as it is. Returns the cards queued, as (project, card id).
    /// </summary>
    public IReadOnlyList<(string App, string Card)> DriveTick()
    {
        var queued = new List<(string App, string Card)>();
        lock (gate)
        {
            IEnumerable<string> apps;
            try
            {
                apps = corpora.Corpora().Where(On).ToList();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: listing the projects for the goal driver threw {e.GetType().Name}");
                return queued;
            }

            foreach (var app in apps)
            {
                try
                {
                    if (!DriveDirective.Read(corpora.ReadText(app)) || Busy(app))
                    {
                        continue;
                    }

                    var corpus = new CorpusParser().ParseCorpus(corpora.Read(app), corpora.RelativePath(app));
                    if (Goal(corpus) is not { } goal)
                    {
                        continue;
                    }

                    // A card is taken when any ticket or item of the app lists it, whatever its slug (triage names tickets
                    // freely), merged ones included, so a card whose pending line outlived its merge is not built twice. The
                    // one exception is the bundle-less, unblocked ticket BEH-TICKET-9 migrated under the card's own slug.
                    var tickets = ticketStore.Read(app);
                    var held = tickets
                        .Where(t => !(t.Slug == SlugOf(t.Cards.FirstOrDefault() ?? "") && t.Cards.Count == 1 && t.BlockedBecause is null && t.Bundle is null
                            && t.State is TicketState.New or TicketState.Ready or TicketState.Planned
                            && !items.Any(i => i.Project == app && i.Slug == t.Slug)))
                        .SelectMany(t => t.Cards)
                        .Concat(items.Where(i => i.Project == app).SelectMany(i => bundles.GetValueOrDefault((app, i.Slug))?.Cards ?? []))
                        .ToHashSet(StringComparer.Ordinal);
                    var next = goal.Cards
                        .Select((card, order) => (card, order))
                        .Where(c => !held.Contains(c.card.Id) && !items.Any(i => i.Project == app && i.Slug == SlugOf(c.card.Id)))
                        // BEH-TICKET-13: a card whose ticket waits on an unmet dependency is skipped; the next by priority is taken.
                        .Where(c => WaitingOn(app, c.card.Id).Count == 0)
                        .OrderBy(c => Math.Min(c.card.Priority ?? DefaultPriority, 4))
                        .ThenBy(c => c.order)
                        .Select(c => c.card)
                        .FirstOrDefault();
                    if (next is null)
                    {
                        continue;
                    }

                    var slug = QueueCard(app, next, corpus.Behaviours, $"the next card toward the goal {goal.Epic.Id}");
                    if (items.LastOrDefault(i => i.Project == app && i.Slug == slug) is not { Status: WorkItemStatus.Queued })
                    {
                        continue; // queued stopped (its bundle was not valid): the stop's own comment says why
                    }

                    queued.Add((app, next.Id));
                    try
                    {
                        ticketStore.Comment(new TicketComment(app, slug, KitAuthor, $"Kit picked this up as the next card toward the goal {goal.Epic.Id} \"{goal.Epic.Title}\", with nothing else in flight. Reply to stop or redirect it.", Now));
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine($"kit: commenting on the ticket {app} {slug} threw {e.GetType().Name}");
                    }
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"kit: the goal driver could not read {app} ({e.GetType().Name})");
                }
            }

            if (queued.Count > 0)
            {
                StartReady();
            }
        }

        return queued;
    }

    // BEH-TICKET-11: busy is counted across every app whose spec names the same repo (kit and kit-ui share kit@dev), since
    // their pull requests land on one branch. In flight is an item queued or running at any stage, or a built pull request not
    // yet merged (its test or merge is still to come), so the driver never stacks a second pull request on one not landed.
    // A ticket Kit made itself that a RUN blocked (Retryable: a failed or lost run, a conflict) also holds the driver, so a
    // broken runner or environment stops at one blocked card instead of draining the epic one card per tick; a block that
    // is a decision for him does not. Reads the specs: called inside DriveTick's try.
    private bool Busy(string app)
    {
        var repo = RepoDirective.Read(corpora.ReadText(app)).Repo;
        var siblings = items.Select(i => i.Project).Distinct(StringComparer.Ordinal)
            .Where(p => p == app || (repo is not null && RepoDirective.Read(corpora.ReadText(p)).Repo == repo))
            .ToHashSet(StringComparer.Ordinal);
        return items.Any(i => siblings.Contains(i.Project) && !i.Merged
            && (i.Status is WorkItemStatus.Queued or WorkItemStatus.Running
                || (i.Status == WorkItemStatus.Done && i.Stage is PipelineStage.Implement or PipelineStage.Test or PipelineStage.Merge)
                || (i.Status == WorkItemStatus.Stopped && scheduledSlugs.Contains((i.Project, i.Slug)) && Retryable(i.StoppedBecause))));
    }

    /// <summary>BEH-NARR-1: the first open epic of <paramref name="corpus"/> and its pending, unpaused cards in file order; null when none is open.</summary>
    public static (IEpic Epic, IReadOnlyList<IBehaviour> Cards)? Goal(IParsedCorpus corpus)
    {
        foreach (var epic in corpus.Epics)
        {
            if (epic.Title.Contains("out of scope", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The features in the epic and every feature beneath them; the parser refuses loops, `seen` keeps a diamond to one visit.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var walk = new Queue<string>(corpus.Features.Where(f => f.Epics.Any(e => e.Id == epic.Id)).Select(f => f.Id));
            while (walk.TryDequeue(out var id))
            {
                if (seen.Add(id))
                {
                    foreach (var child in corpus.Features.Where(f => f.In.Any(p => p.Id == id)))
                    {
                        walk.Enqueue(child.Id);
                    }
                }
            }

            var under = corpus.Behaviours.Where(b => b.In.Any(p => seen.Contains(p.Id))).ToList();
            if (under.Any(b => b.Pending))
            {
                return (epic, under.Where(b => b is { Pending: true, Paused: false } && Drivable(b)).ToList());
            }
        }

        return null;
    }

    // BEH-TICKET-11: a card the driver may start is one he has not turned away or been asked about: not denied, not waiting
    // in review, and not a proposal (inferred and unreviewed, the Proposed column), which is his to approve before it is built.
    private static bool Drivable(IBehaviour card) =>
        card.Review.State is not ("denied" or "requested")
        && !(card.Source.Origin == "inferred" && card.Review.State == "unreviewed");

    /// <summary>The work-item slug of card <paramref name="id"/>: lower-case words joined by hyphens (<c>BEH-ORCH-4</c> is <c>beh-orch-4</c>).</summary>
    private static string SlugOf(string id) =>
        System.Text.RegularExpressions.Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

}
