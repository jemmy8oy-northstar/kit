using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-DEBT-2 (claude-code-bot#35): the merge stage of <see cref="Pipeline"/>, split out of Pipeline.cs with no change in
/// behaviour. The class is one partial class; the stages share its fields.
/// </summary>
public sealed partial class Pipeline
{
    /// <summary>
    /// Opens the pull request of built <paramref name="item"/> from its work branch into the branch it ran on, and
    /// records its page on the item, or stops the item saying why there is none. An item a later triage has replaced
    /// meanwhile is left as it is.
    /// </summary>
    private async Task OpenPullRequestAsync(int index, WorkItem item, ContextBundle bundle, string repoAt)
    {
        var at = repoAt.LastIndexOf('@');
        string? url = null;
        string reason;
        if (pulls is null)
        {
            reason = "Kit has no way to open a pull request";
        }
        else
        {
            try
            {
                var result = await pulls.OpenAsync(TriageStage.Branch(item.Slug), repoAt[(at + 1)..], bundle.Title, ImplementStage.PullRequestBody(item.Project, bundle), repoAt[..at]);
                url = result.Url;
                reason = result.Reason ?? "GitHub returned no pull request";
            }
            catch (Exception e)
            {
                // The type only, as Enqueue logs it: an exception from the opener may carry the token it sent.
                reason = $"opening it threw {e.GetType().Name}";
            }
        }

        lock (gate)
        {
            if (items[index] != item)
            {
                return;
            }

            Set(index, url is null ? Stop(item, $"its pull request could not be opened: {reason}") : item with { PullRequest = url });
        }
    }

    /// <summary>
    /// <c>BEH-ORCH-10</c>: with the switch on, asks to merge the pull request of each built item not yet merged. A merge
    /// is merged, still waiting (left for the next look), or refused (the item stops saying why, and the pull request
    /// stays open). An item changed meanwhile is left as it is. Does nothing with the switch off.
    /// </summary>
    public async Task MergeReadyAsync(CancellationToken cancellationToken)
    {
        // With the merge job on, the job owns this hop (BEH-ORCH-11, slice 7), whatever KIT_PIPELINE_MERGE says.
        if (!merge || jobs?.Contains(PipelineStage.Merge) == true)
        {
            return;
        }

        List<WorkItem> ready;
        lock (gate)
        {
            ready = items.Where(IsBuilt).ToList();
        }

        foreach (var item in ready)
        {
            await MergeOneAsync(item, false, cancellationToken);
        }
    }

    private static bool IsBuilt(WorkItem i) => i is { Stage: PipelineStage.Implement, Status: WorkItemStatus.Done, PullRequest: not null, Merged: false };

    /// <summary>
    /// BEH-ORCH-11, slice 7: one look of the merge job (<c>KIT_PIPELINE_JOB_MERGE=on</c>; nothing happens with it off). Per
    /// project with a built, unmerged item, takes only the one with the lowest priority number (oldest first among equals)
    /// and asks to merge it after bringing its branch up to date with its base, so merges into the base branch happen one
    /// at a time in priority order. Merged, waiting and refused are as for <see cref="MergeReadyAsync"/>: a refused item
    /// stops, and the next look takes the next one.
    /// </summary>
    public async Task MergeTickAsync(CancellationToken cancellationToken)
    {
        // BEH-ORCH-14: with its runner dead nothing claims, so this look frees a lost run's project before it waits on it.
        pool.FailLost(this);
        if (jobs?.Contains(PipelineStage.Merge) != true)
        {
            return;
        }

        // BEH-ORCH-21: a look may start a test, resolve or fix run, so none is taken while the usage limit holds.
        lock (gate)
        {
            if (Holding())
            {
                return;
            }
        }

        var wants = new HashSet<string>(StringComparer.Ordinal);
        if (merger is IMergeTrain train)
        {
            await TrainTickAsync(train, wants, cancellationToken);
        }

        List<WorkItem> top;
        lock (gate)
        {
            // A project whose ticket is having a conflict resolved (slice 7b) or tested (BEH-ORCH-12) merges nothing else until that run ends,
            // nor does one with a ticket on a merge train (BEH-ORCH-18).
            var apps = items.Where(IsBuilt).Select(i => i.Project).Distinct(StringComparer.Ordinal)
                .Where(app => !items.Any(i => i.Project == app && i.Stage is PipelineStage.Merge or PipelineStage.Test && i.Status == WorkItemStatus.Running))
                .Where(app => !trains.Values.Any(t => t.Riders.Any(r => r.Key.App == app)) && (trains.Count == 0 || RepoAtOf(app) is not { } at || !trains.ContainsKey(at)))
                .ToList();
            top = [];
            foreach (var app in apps)
            {
                RefreshPriorities(app);
                var next = items
                    .Select((item, index) => (Item: item, Index: index))
                    .Where(x => x.Item.Project == app && IsBuilt(x.Item))
                    .OrderBy(x => priorities.GetValueOrDefault((x.Item.Project, x.Item.Slug), DefaultPriority))
                    .ThenBy(x => x.Index)
                    .First();
                top.Add(next.Item);
            }
        }

        foreach (var item in top)
        {
            await MergeOneAsync(item, true, cancellationToken, wants);
        }

        lock (gate)
        {
            // A project no longer wanted starts what waited behind its reservation now, not at some later run's end.
            mergeWants = wants;
            StartReady();
        }
    }

    /// <summary>
    /// BEH-ORCH-18, slice 1: one look at the merge trains. A train whose test run passed is merged rider by rider, each
    /// through its own pull request at the head commit it rode at, but only while the base is still where the train was
    /// built, because only then is the result the tree that was tested. Then, for each repo and base with no train and at
    /// least two built tickets that may ride, a train is built and its first rider's ticket starts one test run of it.
    /// A rider that conflicts goes the single way. A public repo whose pull requests have Actions runs gets no train.
    /// </summary>
    private async Task TrainTickAsync(IMergeTrain train, HashSet<string> wants, CancellationToken cancellationToken)
    {
        List<(string RepoAt, Train Train)> passed;
        lock (gate)
        {
            // A train still being tested whose lead is no longer in its test run (stopped or ended elsewhere) will never pass.
            foreach (var orphan in trains.Where(t => !t.Value.Passed && !items.Any(i => (i.Project, i.Slug) == t.Value.Lead && i is { Stage: PipelineStage.Test, Status: WorkItemStatus.Running })).Select(t => t.Key).ToList())
            {
                trains.Remove(orphan);
            }

            // A passed train whose riders are not all still built tickets (one was stopped, rebuilt or merged) is not the tree
            // that was tested without it, so it is dropped, merging nothing, and the next look builds another.
            foreach (var changed in trains.Where(t => t.Value.Passed && !t.Value.Riders.All(r => items.Any(i => (i.Project, i.Slug) == r.Key && IsBuilt(i)))).Select(t => t.Key).ToList())
            {
                trains.Remove(changed);
            }

            passed = trains.Where(t => t.Value.Passed).Select(t => (t.Key, t.Value)).ToList();
        }

        foreach (var (repoAt, t) in passed)
        {
            var (repo, baseBranch) = SplitRepoAt(repoAt);
            var merged = new List<(string App, string Slug)>();
            var head = await train.HeadOfAsync(repo, baseBranch, cancellationToken);
            if (head is null)
            {
                // Could not look: the train stays passed and the next look asks again, rather than paying for another test.
                continue;
            }

            var moved = head != t.BaseSha;
            string? why = null;
            if (!moved)
            {
                foreach (var rider in t.Riders)
                {
                    why = await train.MergeAtAsync(rider.Url, rider.HeadSha, cancellationToken);
                    if (why is not null)
                    {
                        break;
                    }

                    merged.Add(rider.Key);
                }
            }

            lock (gate)
            {
                trains.Remove(repoAt);
                foreach (var key in merged)
                {
                    var index = items.FindIndex(i => i.Project == key.App && i.Slug == key.Slug && IsBuilt(i));
                    if (index >= 0)
                    {
                        Set(index, items[index] with { Merged = true });
                    }
                }

                // A base that moved builds the train again at the next look. A rider that would not merge sends the rest the single way.
                if (why is not null)
                {
                    Console.Error.WriteLine($"kit: a merge train on {repoAt} stopped merging: {why}");
                    offTrain.UnionWith(t.Riders.Select(r => r.Key).Except(merged));
                }
            }
        }

        List<(string RepoAt, List<WorkItem> Cars)> wanted;
        lock (gate)
        {
            var repoOf = items.Where(IsBuilt).Select(i => i.Project).Distinct(StringComparer.Ordinal)
                .ToDictionary(app => app, app => RepoAtOf(app), StringComparer.Ordinal);
            wanted = items.Where(i => IsBuilt(i) && !offTrain.Contains((i.Project, i.Slug)) && repoOf[i.Project] is not null)
                .Where(i => !items.Any(o => o.Project == i.Project && o.Stage is PipelineStage.Merge or PipelineStage.Test && o.Status == WorkItemStatus.Running))
                .GroupBy(i => repoOf[i.Project]!, StringComparer.Ordinal)
                .Where(g => !trains.ContainsKey(g.Key))
                .Select(g =>
                {
                    foreach (var app in g.Select(i => i.Project).Distinct(StringComparer.Ordinal))
                    {
                        RefreshPriorities(app);
                    }

                    return (g.Key, g.OrderBy(i => priorities.GetValueOrDefault((i.Project, i.Slug), DefaultPriority)).ThenBy(i => items.IndexOf(i)).Take(TrainCars).ToList());
                })
                .Where(g => g.Item2.Count >= 2)
                .ToList();
        }

        foreach (var (repoAt, cars) in wanted)
        {
            var (repo, baseBranch) = SplitRepoAt(repoAt);
            var built = await train.BuildAsync(repo, baseBranch, TrainPrefix + baseBranch, cars.Select(c => c.PullRequest!).ToList(), cancellationToken);
            lock (gate)
            {
                // Its pull requests have their own CI, so the single way takes them. Not remembered: the answer is about
                // these pull requests, and the next look's may have none (claude-code-bot#145).
                if (built.NotPrivate)
                {
                    continue;
                }

                if (built is not { Sha: { } sha, BaseSha: { } baseSha })
                {
                    Console.Error.WriteLine($"kit: a merge train on {repoAt} could not be built: {built.Reason}");
                    continue;
                }

                foreach (var url in built.Conflicted)
                {
                    if (cars.FirstOrDefault(c => c.PullRequest == url) is { } left)
                    {
                        offTrain.Add((left.Project, left.Slug));
                    }
                }

                var riders = built.Riders
                    .Select(r => (Car: cars.FirstOrDefault(c => c.PullRequest == r.Url), r.Url, r.HeadSha))
                    .Where(r => r.Car is not null)
                    .Select(r => ((r.Car!.Project, r.Car.Slug), r.Url, r.HeadSha))
                    .ToList();
                if (riders.Count < 2)
                {
                    continue;
                }

                var lead = riders[0].Item1;
                var index = items.FindIndex(i => i.Project == lead.Project && i.Slug == lead.Slug && IsBuilt(i));
                if (index < 0)
                {
                    continue;
                }

                // Its test run needs the lead's project free; until it is, no new ticket starts there (mergeWants).
                if (items.Any(i => i.Project == lead.Project && i.Status == WorkItemStatus.Running))
                {
                    wants.Add(lead.Project);
                    continue;
                }

                trains[repoAt] = new Train(sha, baseSha, riders, lead);
                testing[lead] = sha;
                try
                {
                    Set(index, Begin(index, items[index] with { Stage = PipelineStage.Test, Status = WorkItemStatus.Queued }));
                }
                catch (Exception e)
                {
                    trains.Remove(repoAt);
                    testing.Remove(lead);
                    Console.Error.WriteLine($"kit: a merge train on {repoAt} could not start its test run ({e.GetType().Name})");
                }

                if (items[index].Status != WorkItemStatus.Running)
                {
                    trains.Remove(repoAt);
                    testing.Remove(lead);
                }
            }
        }
    }

    // "owner/repo@branch", or null when the project names no repo or cannot be read. Called with the gate held.
    private string? RepoAtOf(string app)
    {
        try
        {
            var (repoAt, _) = RepoDirective.Read(corpora.ReadText(app));
            return repoAt;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The branch and riders of the train whose test run <paramref name="lead"/> starts, or null when it leads none. Called with the gate held.
    private (string Branch, IReadOnlyList<string> Riders)? TrainLedBy((string App, string Slug) lead, string repoAt) =>
        trains.TryGetValue(repoAt, out var t) && t.Lead == lead && !t.Passed
            ? (TrainPrefix + SplitRepoAt(repoAt).Base, t.Riders.Select(r => r.Url).ToList())
            : null;

    // BEH-ORCH-18: the work item a train's test run is shown under in Runs, "train: <slug>, <slug>, …" for the tickets riding it,
    // lead first; null when the ticket leads no train that is out for testing. Called with the gate held.
    private string? TrainWorkItem((string App, string Slug) lead, string repoAt) =>
        trains.TryGetValue(repoAt, out var t) && t.Lead == lead && !t.Passed
            ? "train: " + string.Join(", ", t.Riders.Select(r => r.Key.Slug))
            : null;

    private static (string Repo, string Base) SplitRepoAt(string repoAt) =>
        (repoAt[..repoAt.LastIndexOf('@')], repoAt[(repoAt.LastIndexOf('@') + 1)..]);

    private async Task MergeOneAsync(WorkItem item, bool updateFirst, CancellationToken cancellationToken, HashSet<string>? wants = null)
    {
        IPullRequestMerge? result = null;
        string? reason = null;
        if (merger is null)
        {
            reason = "Kit has no way to merge a pull request";
        }
        else
        {
            string? testedSha = null;
            if (updateFirst)
            {
                lock (gate)
                {
                    tested.TryGetValue((item.Project, item.Slug), out testedSha);
                }
            }

            try
            {
                result = await merger.MergeIfGreenAsync(item.PullRequest!, null, cancellationToken, updateFirst, testedSha);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The type only, as OpenPullRequestAsync does: an exception from the merger may carry the token it sent.
                Console.Error.WriteLine($"kit: merging {item.Project} {item.Slug} threw {e.GetType().Name}");
                return;
            }
        }

        // kit#1005: a pull request still to be tested, resolved or waited on whose cards were all built on the base meanwhile
        // duplicates that work: it stops here, before a test, resolve or fix run is spent on it, and is never merged.
        if (result is { Merged: false } and ({ Waiting: true } or { Conflict: true } or { NeedsTest: true }))
        {
            lock (gate)
            {
                var index = items.IndexOf(item);
                if (index >= 0 && items[index] == item && Superseded(item) is { } why)
                {
                    Set(index, Stop(item, why));
                    return;
                }
            }
        }

        if (result is { Merged: false, Waiting: true })
        {
            // BEH-ORCH-10: not stopped, but the Runs page should say what it still waits for, not look idle.
            var note = result.Reason ?? WaitingNote;
            lock (gate)
            {
                var waiting = items.IndexOf(item);
                if (waiting >= 0 && items[waiting] == item && item.MergeNote != note)
                {
                    Set(waiting, item with { MergeNote = note });
                }
            }

            return;
        }

        lock (gate)
        {
            var index = items.IndexOf(item);
            if (index < 0 || items[index] != item)
            {
                return;
            }

            // BEH-ORCH-11, slice 7b: with the merge job on, a conflict goes to a resolve run instead of stopping the item:
            // one per head commit, so a base that moved on after a run that worked is resolved again (claude-code-bot#151).
            if (updateFirst && result is { Merged: false, Conflict: true })
            {
                var key = (item.Project, item.Slug);
                if (resolved.TryGetValue(key, out var last))
                {
                    // No head to compare (or the same one) means the last run left the branch as it was.
                    if (result.HeadSha is null || result.HeadSha == last.Head)
                    {
                        // Counted across restarts through the stop text itself, the one thing a restart keeps (claude-code-bot#151).
                        var tried = conflictTries.GetValueOrDefault(key) + 1;
                        Set(index, Stop(item, tried > 1 ? $"{StillConflicts}, {tried} times" : StillConflicts));
                        return;
                    }

                    if (last.Runs >= MaxResolveRuns)
                    {
                        Set(index, Stop(item, $"its pull request was not merged: its base kept moving and it conflicted again after {last.Runs} resolve runs"));
                        return;
                    }
                }

                // A project with a run in flight is busy: the item stays built, the project is kept for it, and the next look asks again.
                if (items.Any(i => i.Project == item.Project && i.Status == WorkItemStatus.Running))
                {
                    wants?.Add(item.Project);
                    return;
                }

                Count(resolved, key, (result.HeadSha, (resolved.TryGetValue(key, out var had) ? had.Runs : 0) + 1));
                try
                {
                    Set(index, Begin(index, item with { Stage = PipelineStage.Merge, Status = WorkItemStatus.Queued, MergeNote = null }));
                }
                catch (Exception e)
                {
                    Set(index, Stop(item, $"the project could not be read ({e.GetType().Name})"));
                }

                return;
            }

            // BEH-ORCH-12: a private repo's pull request has no Actions run, so Kit tests the head commit itself, once per
            // commit: a head that moves is asked about again, and a pass is remembered for the commit it passed at.
            if (updateFirst && result is { Merged: false, NeedsTest: true, HeadSha: { Length: > 0 } sha })
            {
                // A project with a run in flight is busy: the item stays built, the project is kept for it, and the next look asks again.
                if (items.Any(i => i.Project == item.Project && i.Status == WorkItemStatus.Running))
                {
                    wants?.Add(item.Project);
                    return;
                }

                // claude-code-bot#151: its last test run failed at this very head, so testing it again would fail again: a fix
                // run goes first, once per head and at most MaxFixRuns, and a fix that left the head as it was stops the ticket.
                var key = (item.Project, item.Slug);

                // A fix run that ran the suite, saw it pass and pushed nothing is evidence the red was load, not code
                // (claude-code-bot#151: four tickets stopped so on 2026-12-02). So that head is tested once more before the
                // ticket stops; a second red at the same head stops it below.
                if (failedAt.TryGetValue(key, out var lastRed) && lastRed == sha
                    && fixes.TryGetValue(key, out var fixedAt) && fixedAt.Runs > 0 && fixedAt.Head == sha
                    && retested.Add((item.Project, item.Slug, sha)))
                {
                    failedAt.Remove(key);
                }

                if (failedAt.TryGetValue(key, out var red) && red == sha)
                {
                    var had = fixes.TryGetValue(key, out var lastFix) ? lastFix.Runs : 0;
                    if (had > 0 && lastFix.Head == sha)
                    {
                        Set(index, Stop(item, $"its tests still fail at {(sha.Length > 7 ? sha[..7] : sha)} after a fix run changed nothing and a retest"));
                        return;
                    }

                    if (had >= MaxFixRuns)
                    {
                        Set(index, Stop(item, $"its tests still fail at {(sha.Length > 7 ? sha[..7] : sha)} after {had} fix runs"));
                        return;
                    }

                    Count(fixes, key, (sha, had + 1));
                    fixing.Add(key);
                    try
                    {
                        Set(index, Begin(index, item with { Stage = PipelineStage.Merge, Status = WorkItemStatus.Queued, MergeNote = null }));
                    }
                    catch (Exception e)
                    {
                        fixing.Remove(key);
                        Set(index, Stop(item, $"the project could not be read ({e.GetType().Name})"));
                    }

                    if (items[index].Status != WorkItemStatus.Running)
                    {
                        fixing.Remove(key);
                    }

                    return;
                }

                testing[(item.Project, item.Slug)] = sha;
                try
                {
                    Set(index, Begin(index, item with { Stage = PipelineStage.Test, Status = WorkItemStatus.Queued, MergeNote = null }));
                }
                catch (Exception e)
                {
                    Set(index, Stop(item, $"the project could not be read ({e.GetType().Name})"));
                }

                return;
            }

            Set(index, result is { Merged: true }
                ? item with { Merged = true, MergeNote = null }
                : Stop(item, $"its pull request was not merged: {reason ?? result?.Reason ?? "GitHub gave no reason"}"));
        }
    }

    /// <summary>The start of the stop of an item whose cards another change built first (kit#1005). Not retryable: there is nothing left to build.</summary>
    public const string SupersededStop = "superseded: another change built ";

    /// <summary>
    /// kit#1005: why <paramref name="item"/> is superseded, or null. It is when its build started with at least one of its cards
    /// pending and none of those is pending in the spec now (its own pull request is not merged, so it did not remove them).
    /// A card that is gone from the spec is not counted as built. Null when the spec cannot be read. Called with the gate held.
    /// </summary>
    private string? Superseded(WorkItem item)
    {
        if (!pendingAtBuild.TryGetValue((item.Project, item.Slug), out var pending) || pending.Count == 0
            || CorpusCards(item.Project) is not { } cards)
        {
            return null;
        }

        var now = cards.ToDictionary(c => c.Id, c => c.Pending, StringComparer.Ordinal);
        return pending.All(id => now.TryGetValue(id, out var still) && !still)
            ? $"{SupersededStop}{string.Join(", ", pending)} while this ran, so its pull request is not merged; close it, or reopen the ticket if something is left to build"
            : null;
    }

    /// <summary>What a look that is still waiting says when GitHub gave no reason (BEH-ORCH-10): checks running, none yet, or mergeability unknown.</summary>
    private const string WaitingNote = "waiting for its checks to pass, or for GitHub to say whether it can merge";

    /// <summary>
    /// BEH-ORCH-10: why a built item is not merged yet, for the Runs page: null when it is not built or is merged. With
    /// neither <c>KIT_PIPELINE_MERGE</c> nor the merge job on, the item is not looked at, so the note says so rather than
    /// leaving it to look idle.
    /// </summary>
    public string? MergeNoteOf(WorkItem item)
    {
        if (!IsBuilt(item))
        {
            return null;
        }

        return merge || jobs?.Contains(PipelineStage.Merge) == true
            ? item.MergeNote
            : "not merged: KIT_PIPELINE_MERGE is off, so Kit does not look at this pull request";
    }

}
