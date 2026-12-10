using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-DEBT-2 (claude-code-bot#35): the implement stage of <see cref="Pipeline"/>, split out of Pipeline.cs with no change in
/// behaviour. The class is one partial class; the stages share its fields.
/// </summary>
public sealed partial class Pipeline
{
    private void StartReady()
    {
        // BEH-ORCH-21: nothing starts while the usage limit holds; the pause's end calls this again.
        if (Holding())
        {
            return;
        }

        // An item that ends at once (a triage with nothing to read, or one that cannot start) frees its project, so
        // look again. A queued triage goes first: its new notes may update a bundle that would otherwise be specced
        // or built twice. Then a build, so an item is finished before another is specced, even when a later triage
        // sent an item earlier in the list back to spec.
        bool again;
        do
        {
            again = false;
            // A project the merge job is waiting on starts nothing here either (mergeWants): with no job owning a stage, this
            // is where its next run starts, the moment the one before it ends, so the merge job would never find it free.
            // Triage is not held back, as in JobTick's case: his notes can change a bundle.
            var ready = items.Where(i => !IsWaiting(i) && (i.Stage == PipelineStage.Triage || !mergeWants.Contains(i.Project))).OrderBy(i => i.Stage switch { PipelineStage.Triage => 0, PipelineStage.Implement => 1, _ => 2 });
            foreach (var next in Orchestrator.Startable(ready))
            {
                var index = items.IndexOf(next);
                try
                {
                    Set(index, Begin(index, next));
                }
                catch (Exception e)
                {
                    // A spec or notes file that cannot be read stops this item; it must not fail the note or the run's report.
                    Set(index, Stop(next, $"the project could not be read ({e.GetType().Name})"));
                }

                again |= items[index].Status != WorkItemStatus.Running;
            }
        }
        while (again);
    }

    /// <summary>The item once its run is handed to the pool; Done when a triage has nothing to read; Stopped when it cannot start.</summary>
    private WorkItem Begin(int index, WorkItem item)
    {
        var corpus = corpora.ReadText(item.Project);
        var (repoAt, problem) = RepoDirective.Read(corpus);
        if (repoAt is null)
        {
            return Stop(item, problem ?? $"{item.Project} names no repo: its spec wants a `# kit:repo owner/repo@branch` line");
        }

        if (item.Stage != PipelineStage.Triage)
        {
            if (bundles.GetValueOrDefault((item.Project, item.Slug)) is not { } bundle)
            {
                return Stop(item, "its bundle is gone");
            }

            // kit#1005: the first build of an item notes which of its cards are still to be built, so a merge look can tell
            // when another change built them all first. A later build (a retry) keeps the first note.
            if (item.Stage == PipelineStage.Implement && !pendingAtBuild.ContainsKey((item.Project, item.Slug))
                && CorpusCards(item.Project) is { } cards)
            {
                pendingAtBuild[(item.Project, item.Slug)] = cards.Where(c => c.Pending && bundle.Cards.Contains(c.Id)).Select(c => c.Id).ToList();
            }

            string text;
            try
            {
                text = item.Stage switch
                {
                    PipelineStage.Design => DesignStage.BuildTask(item.Project, corpora.RelativePath(item.Project), bundle, scheduledSlugs.Contains((item.Project, item.Slug))),
                    PipelineStage.Implement => ImplementStage.BuildTask(item.Project, bundle),
                    PipelineStage.Merge when fixing.Contains((item.Project, item.Slug)) && failedAt.TryGetValue((item.Project, item.Slug), out var red)
                        => FixStage.BuildTask(item.Project, bundle, repoAt[(repoAt.LastIndexOf('@') + 1)..], red,
                            TestCommandFor(item.Project, TriageStage.Branch(bundle.Slug), red)?.Command),
                    PipelineStage.Merge => ResolveStage.BuildTask(item.Project, bundle, repoAt[(repoAt.LastIndexOf('@') + 1)..]),
                    PipelineStage.Test => TestStage.BuildTask(item.Project, bundle, repoAt[(repoAt.LastIndexOf('@') + 1)..], testing[(item.Project, item.Slug)], TrainLedBy((item.Project, item.Slug), repoAt)),
                    _ => ReviewStage.BuildTask(item.Project, bundle),
                };
            }
            catch (InvalidOperationException e)
            {
                return Stop(item, e.Message);
            }

            // BEH-ORCH-18 slice 2: a project that names its suite runs it with no model call, at the same branch and commit the task names.
            var test = item.Stage == PipelineStage.Test
                ? TestCommandFor(item.Project, TrainLedBy((item.Project, item.Slug), repoAt)?.Branch ?? TriageStage.Branch(bundle.Slug), testing[(item.Project, item.Slug)])
                : null;
            var shownAs = item.Stage == PipelineStage.Test ? TrainWorkItem((item.Project, item.Slug), repoAt) : null;
            return Enqueue(index, item, repoAt, text, [], bundle, test, shownAs);
        }

        // BEH-ORCH-16 slice 3: his replies on blocked tickets first, so a long run of notes cannot crowd them out.
        var replies = Replies(item.Project);
        var notes = replies.Select(r => (r.Ref, r.Text, r.Key, Card: (string?)null, By: (string?)null)).Concat(Untriaged(item.Project)).ToList();

        // The plain rule first (BEH-ORCH-1): a note that asks for nothing is set aside here, with no run, and counts as sorted.
        var noise = notes.Where(n => NoteNoise.IsNoise(n.Text)).ToList();
        if (noise.Count > 0)
        {
            MarkSorted(item.Project, noise.Select(n => n.Key).ToList());
            var aside = Stop(new WorkItem(item.Project, TriageStage.SetAside, PipelineStage.Triage, WorkItemStatus.Running), $"set aside: {NoteNoise.Reason}");
            Record(item.Project, TriageStage.SetAside, aside, null);
            notes = notes.Where(n => !NoteNoise.IsNoise(n.Text)).ToList();
        }

        // BEH-TICKET-10: a triage the silence look queued runs with no notes, to act on the defaults he left unanswered.
        var forSilence = silenceDue.Remove(item.Project);
        if (notes.Count == 0 && !forSilence)
        {
            return item with { Status = WorkItemStatus.Done };
        }

        TriageTask task;
        try
        {
            // A blocked ticket is left out of the list, so no note updates it, except one he has replied on: that reply is its
            // update. Listed first (priority 0), so the list's cap can never drop the ticket the reply names.
            var replied = replies.Select(r => r.Slug).ToHashSet(StringComparer.Ordinal);
            var tickets = OpenTickets(item.Project).Select(t => replied.Contains(t.Slug) ? t with { BlockedBecause = null, Priority = 0 } : t).ToList();
            task = TriageStage.BuildTask(item.Project, notes.Select(n => (n.Ref, TriageStage.OnCard(n.Card, n.Text, n.By))).ToList(), Cards(corpus), tickets, corpora.RelativePath(item.Project), Silent(item.Project), Malformed(item.Project));
        }
        catch (InvalidOperationException e)
        {
            return Stop(item, e.Message);
        }

        // Worked out before the run is queued, so nothing can throw between queuing it and recording it.
        var taken = notes.Take(task.NotesTaken).Select(n => n.Key).ToList();
        return Enqueue(index, item, repoAt, task.Text, taken, null);
    }

    /// <summary>BEH-ORCH-11: <paramref name="app"/>'s tickets, for the triage task to list the open ones. A store that cannot be read gives none: the triage then runs as before.</summary>
    private IReadOnlyList<PipelineTicket> OpenTickets(string app)
    {
        try
        {
            // The priorities are the live ones, not the rows': a card may have been re-prioritised since the row was written.
            var cards = CorpusCards(app);
            return ticketStore.Read(app)
                .Select(t => t with { Priority = (cards is null ? null : CardPriority(t.Cards, cards)) ?? priorities.GetValueOrDefault((t.Project, t.Slug), t.Priority) })
                .ToList();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s tickets for triage threw {e.GetType().Name}");
            return [];
        }
    }

    /// <summary>Hands a run of <paramref name="item"/>'s stage to the pool and records it; Stopped when the pool will not take it.</summary>
    private WorkItem Enqueue(int index, WorkItem item, string repoAt, string task, IReadOnlyList<string> notes, ContextBundle? given, TestCommand? test = null, string? shownAs = null)
    {
        // The merge job's run is the one that resolves a conflict, and Runs shows it so.
        // A fix run of a red head (claude-code-bot#151) is the merge job's too, and is shown as what it is.
        var stage = item.Stage == PipelineStage.Merge
            ? fixing.Contains((item.Project, item.Slug)) ? "fix" : "resolve"
            : item.Stage.ToString().ToLowerInvariant();
        var at = repoAt.LastIndexOf('@');
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var token = AgentTokens.Mint();
        var run = runs.Create(owner, item.Project, Orchestrator.ModelFor(item.Stage, models, given?.Flag), AgentTokens.Hash(token), now,
            item.Stage == PipelineStage.Triage ? null : shownAs ?? item.Slug, stage);
        try
        {
            pool.Enqueue(run, token, repoAt[..at], task, repoAt[(at + 1)..], Orchestrator.TurnsFor(item.Stage, turns ?? StageTurnSettings.Defaults), Orchestrator.SecondsFor(item.Stage), test);
        }
        catch (Exception e)
        {
            // The type only, as StartRun logs it: the exception may carry what the pool was told, and the token is in it.
            Console.Error.WriteLine($"kit: queuing a {stage} run threw {e.GetType().Name}");
            runs.SetStatus(run.Id, AgentRunStatus.Failed, now);
            return Stop(item, $"the runner pool would not take the {stage} run");
        }

        started[run.Id] = (index, notes, given, repoAt);
        return Orchestrator.Start(item);
    }

}
