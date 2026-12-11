using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>
/// BEH-SPECAGENT-5: the market research the spec agent does for a project. It searches the web for the
/// closest existing products and writes what it found as text; it writes no code and no spec. A fake
/// stands in for the model in tests, and the real client is scripted over HTTP.
/// </summary>
public interface IMarketResearch
{
    /// <summary>The model the research runs on.</summary>
    string Model { get; }

    /// <summary>
    /// The research for <paramref name="context"/> (the project's spec). Never throws for the model's refusal,
    /// an unreachable API or running out of searches: that is a <see cref="TriageReply"/> with no text and a reason.
    /// </summary>
    Task<TriageReply> ResearchAsync(string context, CancellationToken cancellationToken = default);
}
