using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-SPECAGENT-5: the spec agent's market research for a project. One run searches the web for the closest
/// existing products (at most five searches, <c>AnthropicMarketResearch.MaxSearches</c>) and leaves the answer as
/// one note on the project. A run runs at a project's start and again only when he asks, and each counts as one
/// reply against <c>KIT_TRIAGE_DAILY_LIMIT</c>; a run that fails gives its reply back.
/// </summary>
public sealed partial class KitRouter
{
    /// <summary>The first line of the note a research run leaves. A project whose notes carry it is analysed.</summary>
    public const string ResearchMarker = "Market research (BEH-SPECAGENT-5)";

    private static readonly Regex ResearchAskRoute = new(@"^/api/projects/([^/]+)/research\z", RegexOptions.Compiled);


    // A project with no behaviour yet is a new one: its first analysis is the one that researches it.
    private static readonly Regex AnyBehaviour = new(@"^behaviour\s", RegexOptions.Multiline | RegexOptions.Compiled);

    private readonly object researchGate = new();
    private readonly HashSet<string> researchStarted = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>POST /api/projects/:app/research</c>: his ask. It runs even for a project already researched, and
    /// it counts one reply. Past the write gates, so only the operator reaches here.
    /// </summary>
    private KitResponse ResearchAsked(string app) => Research(app);

    /// <summary><c>GET /api/projects/:app</c>: the project's view, after its first-analysis trigger for the operator's own read.</summary>
    private IProjectView ViewOf(string app, string? cookie)
    {
        if (!IsOtherUser(cookie))
        {
            StartResearchIfNew(app);
        }

        return viewer.View(app);
    }

    /// <summary>
    /// The project-start trigger: when a project with no behaviour yet, and no research note, is first read, one
    /// research run starts for it. Once per project per process, so a run that failed is not retried on every read.
    /// </summary>
    private void StartResearchIfNew(string app)
    {
        if (research is null)
        {
            return;
        }

        try
        {
            if (AnyBehaviour.IsMatch(corpora.ReadText(app)) || (corpora.ReadNotesText(app) is { } notes && notes.Contains(ResearchMarker, StringComparison.Ordinal)))
            {
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException)
        {
            return;
        }

        lock (researchGate)
        {
            if (!researchStarted.Add(app))
            {
                return;
            }
        }

        Research(app);
    }

    /// <summary>
    /// One research run for <paramref name="app"/>: takes a reply from the day's allowance (none is taken when the
    /// cap is switched off with 0), asks the model, and on an answer writes it as the project's note.
    /// </summary>
    private KitResponse Research(string app)
    {
        if (research is null)
        {
            return Json(503, new ApiError
            {
                Error = "triage-not-configured",
                Reason = "the spec agent is not switched on on this server yet: the kit-anthropic secret (Anthropic__ApiKey) is not set",
            });
        }

        // KIT_TRIAGE_DAILY_LIMIT=0 switches the daily cap off for research runs, so none is refused for the cap.
        var capped = triageLimit > 0;
        if (capped && !TakeTriageTurn())
        {
            return Json(429, new ApiError
            {
                Error = "triage-cap-reached",
                Reason = $"today's {triageLimit} spec-agent replies are used up; the count starts again at midnight UTC",
            });
        }

        var reply = Searched(app);
        if (reply.Text is not { } text)
        {
            if (capped)
            {
                ReturnTriageTurn();
            }

            return Json(502, new ApiError { Error = "research-failed", Reason = reply.Failure ?? "the research gave no answer" });
        }

        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var written = Notes.Append(corpora.ReadNotesText(app), app, $"{ResearchMarker}\n{text}", null, now);
        corpora.WriteNotesText(app, written);
        return Json(200, GitOutcome(corpora.FullNotesPath(app), $"research the market for {app}", app, new WriteOutcome
        {
            App = app,
            File = corpora.RelativeNotesPath(app),
            Note = NotCommitted,
        }));
    }

    /// <summary>The research model's answer for <paramref name="app"/>'s spec; a failure when it threw.</summary>
    private TriageReply Searched(string app)
    {
        // Sync over async, as Ask does: the host has no synchronisation context to deadlock on.
        try
        {
            return research!.ResearchAsync(corpora.ReadText(app)).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: a market research run threw {e.GetType().Name}");
            return new TriageReply(null, "the model could not be asked, so there is no research; try again in a minute");
        }
    }
}
