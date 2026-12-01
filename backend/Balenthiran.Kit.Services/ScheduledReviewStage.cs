using System.Text;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-13</c>: the task text of the scheduled review, a run on the stronger model that looks over a
/// project's pipeline on the cadence he chose: neglected tickets, a sample of finished work and the architecture. It
/// writes what it finds as NOTES on the project, so findings enter the pipeline like any other note, and changes no code.
/// Pure: nothing here starts a run.
/// </summary>
public static class ScheduledReviewStage
{
    /// <summary>The work-item name the review's runs carry in Runs, and what <see cref="Pipeline.ReviewTick"/> reads the last review from.</summary>
    public const string WorkItem = "scheduled-review";

    /// <summary>Most open tickets the task lists.</summary>
    public const int MaxTickets = 50;

    /// <summary>The task for a review run of <paramref name="project"/>, written at <paramref name="at"/> (UTC).</summary>
    public static string BuildTask(string project, string notesPath, string branch, DateTimeOffset at, IReadOnlyList<PipelineTicket> tickets)
    {
        var stamp = at.UtcDateTime.ToString("yyyy-MM-dd HH:mm'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append("You are the scheduled review for project \"").Append(project).Append("\", a stronger model looking over the pipeline on the timer its owner chose. Your job is to report, not to build: write what you find as NOTES. Change no code, no spec and no test.\n\n");
        sb.Append("Steps:\n");
        sb.Append("1. Neglected tickets: from the list below, flag those that look neglected: blocked with no reply, stopped, or still new, ready or planned long after the work around them moved on.\n");
        sb.Append("2. Finished work: read the last few merged pull requests of the repo (git log, or the pull requests themselves) and sample two to four. Check each against its card and tests: does it do what the card says, and is it tested?\n");
        sb.Append("3. Architecture: read the repo's layout and its architecture notes (the decisions in the spec, if any). Say where the code has drifted from them, or where a seam, duplicate or dead part is making change harder.\n");
        sb.Append("4. Write each finding as its own note, appended to the end of ").Append(notesPath).Append(" on branch ").Append(branch)
            .Append(" (create the file with the heading \"# Notes on ").Append(project).Append("\" if it is not there). A note is a heading line \"## <UTC date and time>\" shaped like \"## ").Append(stamp)
            .Append("\" (give each note its own minute, counting on from that one), a blank line, the line \"<!-- from: agent -->\", a blank line, then the finding in plain words: what you saw, where, and what you suggest. Never write a line of text that begins with \"##\" inside a note.\n");
        sb.Append("5. Make findings concrete and few: each should be something a later stage could act on. If you find nothing worth a note, write none.\n");
        sb.Append("6. Commit only the notes file, push the branch to origin, then STOP. Do not change any other file, do not open a pull request, and do not start any other work.\n\n");

        sb.Append("## Open tickets\n\n");
        var listed = tickets.Take(MaxTickets).ToList();
        if (listed.Count == 0)
        {
            sb.Append("None.\n");
        }

        foreach (var t in listed)
        {
            var title = t.Title.Length > TriageStage.MaxTicketTitle ? t.Title[..TriageStage.MaxTicketTitle] : t.Title;
            sb.Append("- ").Append(t.Slug).Append(" (").Append(t.State.ToString().ToLowerInvariant()).Append(", priority ").Append(t.Priority).Append("): ").Append(title);
            if (t.BlockedBecause is not null)
            {
                sb.Append(" [blocked]");
            }

            if (t.StoppedBecause is not null)
            {
                sb.Append(" [stopped]");
            }

            sb.Append('\n');
        }

        if (tickets.Count > listed.Count)
        {
            sb.Append("- and ").Append(tickets.Count - listed.Count).Append(" more not listed.\n");
        }

        return sb.ToString();
    }
}
