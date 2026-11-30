using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-TICKET-9 (kit.beh): writes each project's open behaviour-board work as tickets, so the ticket boards are the
/// only boards. The mapping is the one written on BEH-TICKET-9 and is an unreviewed assumption: backlog and proposed
/// become new; queue becomes ready; in-progress becomes planned; blocked becomes ready with its line as the blocked
/// reason; a pending card in review gets the state it would have without the request, blocked on that request; a
/// built card still waiting on him becomes built, blocked on its line; done and denied get no ticket. The corpus is
/// never written: migration only adds tickets, so every card stays as it was.
/// </summary>
public static class TicketMigration
{
    /// <summary>The priority a card without a <c>priority</c> line gets: the pipeline's default (BEH-ORCH-4).</summary>
    private const int DefaultPriority = 3;

    /// <summary>Migrates every project <paramref name="corpora"/> holds that has no tickets yet. Returns how many tickets were written.</summary>
    public static int MigrateAll(ICorpusDirectory corpora, ITicketStore store)
    {
        var written = 0;
        foreach (var app in corpora.Corpora())
        {
            // A project with tickets has been migrated (or is run by the pipeline now), so it is left alone.
            if (store.Read(app).Count > 0)
            {
                continue;
            }

            try
            {
                written += Migrate(app, corpora, store);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: ticket migration of {app} was not written ({e.GetType().Name})");
            }
        }

        return written;
    }

    /// <summary>Writes <paramref name="app"/>'s open behaviour-board work as tickets into <paramref name="store"/>. Returns how many were written.</summary>
    public static int Migrate(string app, ICorpusDirectory corpora, ITicketStore store)
    {
        var cards = new CorpusParser().Parse(corpora.Read(app), corpora.RelativePath(app));
        var planned = Plan(app, cards, Schedule.Parse(corpora.ReadScheduleText(app)));
        foreach (var ticket in planned)
        {
            store.Save(ticket);
        }

        return planned.Count;
    }

    /// <summary>
    /// The tickets of <paramref name="app"/>'s cards, in corpus order, with the schedule's next card as the one in progress.
    /// A card on no column (done, or denied) gets no ticket.
    /// </summary>
    public static IReadOnlyList<PipelineTicket> Plan(string app, IReadOnlyList<IBehaviour> cards, IReadOnlyList<string> schedule)
    {
        // The schedule's next card: the first one listed that is still pending (BEH-SCHED-3), as the board reads it.
        var next = schedule
            .Select(id => cards.FirstOrDefault(c => c.Id == id))
            .FirstOrDefault(c => c is { Pending: true })?.Id;

        var tickets = new List<PipelineTicket>();
        foreach (var card in cards)
        {
            var requested = card.Review.State == "requested";

            // A pending card waiting in review gets the state it would have without the request (BEH-TICKET-9).
            var column = Column(card, card.Id == next, ignoreRequest: requested);
            var mapped = Map(column, card);
            if (mapped is not { } state)
            {
                continue;
            }

            var blocked = requested ? ReviewReason(card) : state.BlockedBecause;
            tickets.Add(new PipelineTicket(
                Project: app,
                Slug: SlugOf(card.Id),
                Title: card.Title,
                State: state.State,
                Priority: Math.Min(card.Priority ?? DefaultPriority, 4),
                Cards: [card.Id],
                Bundle: null,
                PullRequest: null,
                StoppedBecause: null,
                Scheduled: false,
                BlockedBecause: blocked));
        }

        return tickets;
    }

    /// <summary>
    /// The behaviour board's column for <paramref name="card"/> (board.ts <c>columnOf</c>): null for a denied card, and
    /// otherwise one of proposed, review, backlog, blocked, queue, in-progress, done. With <paramref name="ignoreRequest"/>
    /// the review request is not counted, so the column is the one the card would be in without it.
    /// </summary>
    public static string? Column(IBehaviour card, bool next, bool ignoreRequest = false)
    {
        if (card.Review.State == "denied")
        {
            return null;
        }

        if (card.Review.State == "requested" && !ignoreRequest)
        {
            return "review";
        }

        if (card.Source.Origin == "inferred" && card.Review.State == "unreviewed")
        {
            return "proposed";
        }

        if (!card.Pending)
        {
            return HasText(card.NeedsContext) ? "blocked" : "done";
        }

        if (card.Paused)
        {
            return "backlog";
        }

        if (HasText(card.NeedsContext))
        {
            return "blocked";
        }

        return next ? "in-progress" : "queue";
    }

    /// <summary>The ticket state and blocked reason a column gives, or null when the column gives no ticket.</summary>
    private static (TicketState State, string? BlockedBecause)? Map(string? column, IBehaviour card) => column switch
    {
        "proposed" or "backlog" => (TicketState.New, null),
        "queue" => (TicketState.Ready, null),
        "in-progress" => (TicketState.Planned, null),
        "blocked" when card.Pending => (TicketState.Ready, card.NeedsContext),
        "blocked" => (TicketState.Built, card.NeedsContext),
        _ => null,
    };

    private static string ReviewReason(IBehaviour card) =>
        HasText(card.Review.Note) ? $"review requested: {card.Review.Note}" : "review requested";

    private static bool HasText(string? text) => !string.IsNullOrEmpty(text);

    /// <summary>The work-item slug of card <paramref name="id"/> (as <c>Pipeline.SlugOf</c>): lower-case words joined by hyphens.</summary>
    private static string SlugOf(string id) =>
        Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
}
