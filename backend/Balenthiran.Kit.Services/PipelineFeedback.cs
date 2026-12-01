namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-6</c>: the reading the bot makes when it wakes. Given the items the pipeline stopped, each
/// with whether it was flagged, whether its review rejected the stage's output, and what its runs cost, it names the
/// stage that did worst and proposes one change: that stage's model (<c>KIT_STAGE_MODEL_*</c>). It proposes nothing
/// for any other stage, and it changes nothing itself.
/// </summary>
public static class PipelineFeedback
{
    /// <summary>The stages whose model is a setting (<c>KIT_STAGE_MODEL_*</c>); a stop at any other stage is not proposed for.</summary>
    private static readonly PipelineStage[] Tunable = [PipelineStage.Triage, PipelineStage.Review, PipelineStage.Design, PipelineStage.Implement];

    /// <summary>One item the pipeline stopped, and the stage it stopped at.</summary>
    public sealed record StoppedItem(string Slug, PipelineStage Stage, bool Flagged, bool ReviewRejected, decimal CostUsd);

    /// <summary>The weakest stage, the one setting proposed for it, its score, and what its stopped items cost.</summary>
    public sealed record Proposal(PipelineStage Stage, string Setting, int Score, decimal CostUsd);

    /// <summary>
    /// The stage that did worst, or null when no tunable stage stopped anything. An item scores 1 for stopping,
    /// plus 1 if it was flagged and 1 if its review rejected the output. Ties go to the stage that cost more, then
    /// to the earlier stage in the pipeline.
    /// </summary>
    public static Proposal? Weakest(IEnumerable<StoppedItem> items) =>
        items
            .Where(i => Tunable.Contains(i.Stage))
            .GroupBy(i => i.Stage)
            .Select(g => new Proposal(g.Key, $"KIT_STAGE_MODEL_{g.Key.ToString().ToUpperInvariant()}", g.Sum(Score), g.Sum(i => i.CostUsd)))
            .OrderByDescending(p => p.Score)
            .ThenByDescending(p => p.CostUsd)
            .ThenBy(p => p.Stage)
            .FirstOrDefault();

    private static int Score(StoppedItem item) => 1 + (item.Flagged ? 1 : 0) + (item.ReviewRejected ? 1 : 0);
}
