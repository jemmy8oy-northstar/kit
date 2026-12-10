using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-DEBT-2 (claude-code-bot#35): the review stage of <see cref="Pipeline"/>, split out of Pipeline.cs with no change in
/// behaviour. The class is one partial class; the stages share its fields.
/// </summary>
public sealed partial class Pipeline
{
    /// <summary>
    /// BEH-ORCH-13: the one exception to the no-timer rule (BEH-ORCH-3). For each project whose pipeline is on and whose
    /// primary file has a <c># kit:review daily|every-two-days|weekly</c> line, queues one review run on the stronger model
    /// (<see cref="StageModelSettings.Review"/>) when none has started within that period. No line is off, the default, and
    /// starts nothing. The last review is read from the run store (a run of stage review named
    /// <see cref="ScheduledReviewStage.WorkItem"/>), so a restart does not start another early. The run writes notes on the
    /// project and changes no code; nothing waits on its end. Returns the projects a run was queued for.
    /// </summary>
    public IReadOnlyList<string> ReviewTick()
    {
        var queued = new List<string>();
        lock (gate)
        {
            if (Holding())
            {
                return queued;
            }

            IReadOnlyList<string> apps;
            IReadOnlyList<IAgentRun> before;
            try
            {
                apps = corpora.Corpora().Where(On).ToList();
                before = runs.List();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: listing the projects for the scheduled review threw {e.GetType().Name}");
                return queued;
            }

            var now = Now;
            foreach (var app in apps)
            {
                try
                {
                    if (ReviewDirective.Period(ReviewDirective.Read(corpora.ReadText(app))) is not { } period
                        || before.Any(r => r.Project == app && r.Stage == "review" && r.WorkItem == ScheduledReviewStage.WorkItem && now - r.Started < period)
                        || RepoAtOf(app) is not { } repoAt)
                    {
                        continue;
                    }

                    var (repo, branch) = SplitRepoAt(repoAt);
                    var open = OpenTickets(app).Where(t => t.State != TicketState.Merged).ToList();
                    var task = ScheduledReviewStage.BuildTask(app, corpora.RelativeNotesPath(app), branch, now, open);
                    var token = AgentTokens.Mint();
                    var run = runs.Create(owner, app, models.Review, AgentTokens.Hash(token), now, ScheduledReviewStage.WorkItem, "review");
                    try
                    {
                        pool.Enqueue(run, token, repo, task, branch, Orchestrator.TurnsFor(PipelineStage.Review, turns ?? StageTurnSettings.Defaults), null, null);
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine($"kit: queuing {app}'s scheduled review threw {e.GetType().Name}");
                        runs.SetStatus(run.Id, AgentRunStatus.Failed, now);
                        continue;
                    }

                    queued.Add(app);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"kit: the scheduled review could not read {app} ({e.GetType().Name})");
                }
            }
        }

        return queued;
    }

}
