using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-6</c>: the bot's wake reads how the pipeline did and proposes one change to its weakest stage.
/// The loop is not wired to a scheduled wake yet; these cases pin the reading it makes.
/// </summary>
public class PipelineFeedbackTests
{
    [Fact]
    public void BEH_ORCH_6_Given_stopped_items_the_wake_names_the_weakest_stage_and_proposes_one_change()
    {
        var stopped = new[]
        {
            // Triage stopped two items with no flag and no rejection: score 2, cost 0.30.
            new PipelineFeedback.StoppedItem("list-sorting", PipelineStage.Triage, Flagged: false, ReviewRejected: false, CostUsd: 0.10m),
            new PipelineFeedback.StoppedItem("date-filter", PipelineStage.Triage, Flagged: false, ReviewRejected: false, CostUsd: 0.20m),
            // Spec's one item was flagged: score 2, cost 0.05.
            new PipelineFeedback.StoppedItem("export", PipelineStage.Design, Flagged: true, ReviewRejected: false, CostUsd: 0.05m),
            // Build's one item was flagged and its review rejected the output: score 3, though it has fewer stops.
            new PipelineFeedback.StoppedItem("dark-mode", PipelineStage.Implement, Flagged: true, ReviewRejected: true, CostUsd: 0.50m),
        };

        var proposal = PipelineFeedback.Weakest(stopped);

        // One proposal, for one stage: the weakest by score, with its own model setting and nothing for the others.
        Assert.NotNull(proposal);
        Assert.Equal((PipelineStage.Implement, "KIT_STAGE_MODEL_IMPLEMENT", 3, 0.50m), (proposal.Stage, proposal.Setting, proposal.Score, proposal.CostUsd));

        // With nothing stopped there is no weakest stage, so the wake proposes nothing.
        Assert.Null(PipelineFeedback.Weakest([]));
    }
}
