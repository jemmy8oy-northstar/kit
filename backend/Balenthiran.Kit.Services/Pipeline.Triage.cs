using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-DEBT-2 (claude-code-bot#35): the triage stage of <see cref="Pipeline"/>, split out of Pipeline.cs with no change in
/// behaviour. The class is one partial class; the stages share its fields.
/// </summary>
public sealed partial class Pipeline
{
    /// <summary>
    /// BEH-TICKET-10 (kit#932): for each project whose spec has a <c># kit:silence &lt;hours&gt;</c> line, a blocked ticket
    /// whose question carries a default and that has had no reply from him for that long gets a triage of its own, which
    /// acts on the default (BEH-TICKET-3), instead of waiting for his next note. Kit says so on the ticket. Each block is
    /// acted on once: a triage that leaves it blocked does not start another, so silence never loops. A project with no
    /// line, or whose spec cannot be read, is left as it is. Returns the tickets acted on, as (project, slug).
    /// </summary>
    public IReadOnlyList<(string App, string Slug)> SilenceTick()
    {
        var acted = new List<(string App, string Slug)>();
        lock (gate)
        {
            IEnumerable<string> apps;
            try
            {
                apps = ticketStore.Open().Select(t => t.Project).Distinct(StringComparer.Ordinal).Where(On).ToList();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: reading the open tickets for the silence look threw {e.GetType().Name}");
                return acted;
            }

            var now = Now;
            foreach (var app in apps)
            {
                TimeSpan wait;
                try
                {
                    if (SilenceDirective.Read(corpora.ReadText(app)) is not { } hours)
                    {
                        continue;
                    }

                    wait = hours;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"kit: reading {app}'s spec for the silence look threw {e.GetType().Name}");
                    continue;
                }

                var due = Silent(app)
                    .Where(t => silenceActed.GetValueOrDefault((app, t.Slug)) != t.BlockedBecause)
                    .Where(t => now - BlockedSince(app, t, now) >= wait)
                    .ToList();
                if (due.Count == 0)
                {
                    continue;
                }

                foreach (var t in due)
                {
                    silenceActed[(app, t.Slug)] = t.BlockedBecause!;
                    acted.Add((app, t.Slug));
                    try
                    {
                        ticketStore.Comment(new TicketComment(app, t.Slug, KitAuthor, $"No reply for {(int)wait.TotalHours}h, so Kit is acting on the default: {TriageStage.DefaultOf(t.BlockedBecause)}. Reply to change it.", now));
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine($"kit: commenting on the ticket {app} {t.Slug} threw {e.GetType().Name}");
                    }
                }

                silenceDue.Add(app);
                QueueTriage(app);
            }

            if (acted.Count > 0)
            {
                StartReady();
            }
        }

        return acted;
    }

    // BEH-TICKET-10: when a ticket's silence began: Kit's latest "Blocked:" comment on it (another Kit comment, such as
    // "Fixed:", does not restart it). A ticket with none (one migrated already blocked, BEH-TICKET-9) counts from the first
    // look that saw it blocked on this reason, so a ticket of unknown age waits one full silence, and then is acted on.
    private DateTimeOffset BlockedSince(string app, PipelineTicket ticket, DateTimeOffset now)
    {
        try
        {
            var blocked = ticketStore.Comments(app, ticket.Slug)
                .Where(c => c.Author == KitAuthor && c.Body.StartsWith("Blocked:", StringComparison.Ordinal))
                .ToList();
            if (blocked.Count > 0)
            {
                return blocked.Max(c => c.At);
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading the comments of {app} {ticket.Slug} threw {e.GetType().Name}");
            return now;
        }

        var key = (app, ticket.Slug, ticket.BlockedBecause ?? "");
        if (!silenceSeen.TryGetValue(key, out var seen))
        {
            silenceSeen[key] = seen = now;
        }

        return seen;
    }

    private void QueueTriage(string app)
    {
        if (!items.Any(i => i.Project == app && i.Stage == PipelineStage.Triage && i.Status == WorkItemStatus.Queued))
        {
            // "#" is never in a bundle slug, so a triage item can never be mistaken for a bundle's.
            items.Add(new WorkItem(app, $"triage #{++count}", PipelineStage.Triage, WorkItemStatus.Queued));
        }
    }

    /// <summary>
    /// A bundle a triage of <paramref name="app"/> reported, as its work item. A later triage that updates a bundle
    /// replaces the item, unless that item is running a later stage. True when the bundle was usable.
    /// BEH-ORCH-11, slice 2: the open tickets are in the triage's task, so a bundle reported under an open ticket's
    /// slug is that ticket's update: it replaces the ticket's item and bundle (one item, one row). Today a project runs
    /// one thing at a time, and the reporting triage is it, so no other item can be running when the report lands; when
    /// the jobs run beside triage that can happen, and the update is then dropped here (its notes still count as sorted),
    /// which the job slices must handle.
    /// </summary>
    private bool Took(string app, ReportedBundle reported)
    {
        var triage = new WorkItem(app, reported.Slug, PipelineStage.Triage, WorkItemStatus.Running);
        // BEH-TICKET-5: the item this report replaces, so a bundle that now parses can say what it was.
        var before = items.Find(i => i.Project == app && i.Slug == reported.Slug);
        var parsed = reported.Text is null ? null : ContextBundle.Parse(reported.Text);
        ContextBundle? usable = null;
        WorkItem item;
        if (parsed is null)
        {
            item = Stop(triage, "its bundle was too large for the runner to report");
        }
        else if (parsed.Bundle is not { } bundle)
        {
            item = Stop(triage, $"{TriageStage.MalformedPrefix}{parsed.Error}");
        }
        else if (bundle.Slug != reported.Slug)
        {
            item = Stop(triage, $"its bundle names work item \"{bundle.Slug}\"");
        }
        else if (bundle.Slug == TriageStage.SetAside)
        {
            // Its notes are sorted, so they are not triaged again, but nothing is built from them and no model reviews
            // them now: the item stops for a person, with the triage's reason.
            item = Stop(triage, $"set aside: {bundle.Flag ?? "the triage found nothing to build"}");
            usable = bundle;
        }
        else if (bundle.Slug == TriageStage.Backlog)
        {
            // An idea for later: its notes are sorted, nothing is specced or built, and the bot schedules it from its cards.
            item = Stop(triage, $"on the backlog: {bundle.Flag ?? "an idea for later"}");
            usable = bundle;
        }
        else if (UnknownDependencies(app, bundle) is { Count: > 0 } unknown)
        {
            // BEH-TICKET-2: a dependency naming no ticket is a question on this ticket; it is kept on the ticket, not dropped.
            item = Stop(triage, $"it depends on {string.Join(", ", unknown)}, which is no ticket: say which ticket is meant, or remove the dependency");
            usable = bundle;
        }
        else
        {
            var next = Orchestrator.Advance(triage, new StageResult(PipelineStage.Triage, true, bundle, null));
            // BEH-TICKET-13: a ticket with an unmet dependency waits as triaged, and goes on to spec when it is scheduled once they are met.
            item = UnmetOf(app, bundle.DependsOn ?? []) is { Count: > 0 } ? triage with { Status = WorkItemStatus.Done } : next;
            usable = bundle;
        }

        var recorded = Record(app, reported.Slug, item, usable);

        // BEH-TICKET-5: a bundle triage rewrote from malformed is recorded beside its ticket, with what it was.
        if (usable is not null && before?.StoppedBecause is { } was && was.StartsWith(TriageStage.MalformedPrefix, StringComparison.Ordinal))
        {
            try
            {
                ticketStore.Comment(new TicketComment(app, reported.Slug, KitAuthor, $"Fixed: triage rewrote the malformed bundle to its shape. It was: {was}", (clock ?? TimeProvider.System).GetUtcNow()));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: commenting on the ticket {app} {reported.Slug} threw {e.GetType().Name}");
            }
        }

        return recorded;
    }

    /// <summary>Puts <paramref name="item"/> in the list, replacing an earlier item of the same slug unless that is running. True when <paramref name="usable"/> is not null.</summary>
    private bool Record(string app, string slug, WorkItem item, ContextBundle? usable)
    {
        var at = items.FindIndex(i => i.Project == app && i.Slug == slug);
        if (at >= 0 && items[at].Status == WorkItemStatus.Running)
        {
            return usable is not null;
        }

        var wasBlocked = at >= 0 && items[at].Status == WorkItemStatus.Stopped;
        if (at < 0)
        {
            items.Add(item);
        }
        else
        {
            items[at] = item;
        }

        if (usable is null)
        {
            bundles.Remove((app, slug));
        }
        else
        {
            bundles[(app, slug)] = usable;
            SetPriority(app, slug, usable, CorpusCards(app));
        }

        // After the bundle is recorded, as the ticket carries it (and its priority).
        Persist(item, wasBlocked);
        return usable is not null;
    }

    /// <summary>
    /// The plain notes and behaviour requests on <paramref name="app"/> no finished triage has read, oldest first,
    /// as (ref, text, key, card). A note's date is to the minute, so two left in one minute share a ref: the triaged
    /// set is keyed on the date AND the text, or the second would be counted read with the first. The card is the
    /// behaviour a note was left on, null for a note on the project: its text alone may not name it ("I think this is
    /// ready now", 2026-11-16 22:56Z on BEH-USERS-12, was set aside as naming no card).
    /// </summary>
    private List<(string Ref, string Text, string Key, string? Card, string? By)> Untriaged(string app)
    {
        var file = corpora.RelativeNotesPath(app);
        return Notes.Parse(corpora.ReadNotesText(app))
            .Where(n => n.Kind is Notes.NoteKind or Notes.RequestKind)
            .Select(n => (Ref: $"{file}#{n.At}", n.Text, Key: KeyOf(n.At, n.Text), Card: n.Behaviour, n.By))
            .Where(n => !Sorted(app).Contains(n.Key))
            .ToList();
    }

    /// <summary>
    /// BEH-ORCH-16 slice 3: his replies on <paramref name="app"/>'s blocked tickets that no finished triage has read, oldest
    /// first, each as a note for the triage task: (ticket slug, ref, text, key). Only a ticket the first agent can still
    /// change counts (new, ready or planned): a built one's block is a pull request's, which a spec change does not clear.
    /// A reply is keyed like a note, in the same store, so a failed triage reads it again and a finished one never does.
    /// A store that cannot be read gives none.
    /// </summary>
    private List<(string Slug, string Ref, string Text, string Key)> Replies(string app)
    {
        try
        {
            return ticketStore.Read(app)
                .Where(t => t.BlockedBecause is not null && t.State is TicketState.New or TicketState.Ready or TicketState.Planned)
                .SelectMany(t => ticketStore.Comments(app, t.Slug)
                    .Where(c => c.Author != KitAuthor)
                    .Select(c => (Ticket: t, Comment: c, Key: KeyOf($"ticket {t.Slug} {c.At:O}", c.Body))))
                .Where(r => !Sorted(app).Contains(r.Key))
                .OrderBy(r => r.Comment.At)
                .Select(r => (
                    r.Ticket.Slug,
                    $"ticket {r.Ticket.Slug}, reply of {r.Comment.At.UtcDateTime:yyyy-MM-dd HH:mm}Z",
                    // His words first, and the rest short: a note is cut at TriageStage.MaxNoteChars, and a reply's
                    // ref is no file the agent could read the cut part from (MaxReply keeps the whole within it).
                    $"The reply: {r.Comment.Body}\n"
                        + $"It is {r.Comment.Author}'s reply on ticket {r.Ticket.Slug} (\"{Short(r.Ticket.Title, 80)}\"), blocked because: {Short(r.Ticket.BlockedBecause!, 200)}\n"
                        + $"Report this note under THAT ticket's slug, {r.Ticket.Slug}, on its branch {TriageStage.Branch(r.Ticket.Slug)}: change the spec as the reply says and update the bundle. Add a Flag line only if a question is still open.",
                    r.Key))
                .ToList();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s ticket replies threw {e.GetType().Name}");
            return [];
        }
    }

    /// <summary>
    /// BEH-TICKET-5: <paramref name="app"/>'s open tickets whose bundle failed its shape check, so triage rewrites each one.
    /// A store that cannot be read gives none.
    /// </summary>
    private IReadOnlyList<PipelineTicket> Malformed(string app)
    {
        try
        {
            return ticketStore.Read(app)
                .Where(TriageStage.IsMalformed)
                .Where(t => t.State is TicketState.New or TicketState.Ready or TicketState.Planned)
                .ToList();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s malformed tickets for triage threw {e.GetType().Name}");
            return [];
        }
    }

    /// <summary>
    /// BEH-TICKET-3: <paramref name="app"/>'s blocked tickets whose question carries a default and that have no comment from
    /// him, so he has stayed silent on them and triage acts on the default. A store that cannot be read gives none.
    /// </summary>
    private IReadOnlyList<PipelineTicket> Silent(string app)
    {
        try
        {
            return ticketStore.Read(app)
                .Where(t => TriageStage.DefaultOf(t.BlockedBecause) is not null && t.State is TicketState.New or TicketState.Ready or TicketState.Planned)
                .Where(t => !ticketStore.Comments(app, t.Slug).Any(c => c.Author != KitAuthor))
                .ToList();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s silent tickets for triage threw {e.GetType().Name}");
            return [];
        }
    }

    private static string Short(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>
    /// BEH-ORCH-16 slice 3: after a finished triage of <paramref name="app"/>, a reply it read whose ticket it reported no
    /// bundle for is still marked read, as every note in a finished triage is, so Kit says on the thread that nothing
    /// changed: otherwise his reply would sit, read and unanswered, under a ticket still blocked. Called before the run's
    /// notes are marked sorted, while the replies are still pending.
    /// </summary>
    private void SayUnchanged(string app, IReadOnlyList<string> read, IReadOnlySet<string> reported)
    {
        foreach (var slug in Replies(app).Where(r => read.Contains(r.Key) && !reported.Contains(r.Slug)).Select(r => r.Slug).Distinct())
        {
            try
            {
                ticketStore.Comment(new TicketComment(app, slug, KitAuthor, "Read your reply. The triage did not update this ticket, so it is still blocked: leave another reply, or a note, to try again.", (clock ?? TimeProvider.System).GetUtcNow()));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: commenting on the ticket {app} {slug} threw {e.GetType().Name}");
            }
        }
    }

    /// <summary>The author of every comment Kit posts itself.</summary>
    public const string KitAuthor = "kit";

    /// <summary>What <see cref="Replied"/> did.</summary>
    public enum Reply
    {
        /// <summary>No ticket of that project has that slug.</summary>
        NoTicket,

        /// <summary>The comment is on the thread; the ticket is not blocked where the first agent can act, so nothing runs.</summary>
        Commented,

        /// <summary>The comment is on the thread, and a triage is queued to read it.</summary>
        Woke,

        /// <summary>The ticket store could not be read or written, so the reply is not saved.</summary>
        NotSaved,
    }

    /// <summary>
    /// BEH-ORCH-16 slice 3: <paramref name="author"/> replied <paramref name="body"/> on <paramref name="app"/>'s ticket
    /// <paramref name="slug"/>. The reply goes on its thread; on a blocked ticket the first agent can still change, it
    /// wakes a triage, as a note does, which reads it and updates the ticket. A project whose pipeline is off wakes nothing.
    /// </summary>
    public Reply Replied(string app, string slug, string author, string body)
    {
        lock (gate)
        {
            PipelineTicket? ticket;
            try
            {
                ticket = ticketStore.Read(app).FirstOrDefault(t => t.Slug == slug);
                if (ticket is null)
                {
                    return Reply.NoTicket;
                }

                ticketStore.Comment(new TicketComment(app, slug, author, body, (clock ?? TimeProvider.System).GetUtcNow()));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: replying on the ticket {app} {slug} threw {e.GetType().Name}");
                return Reply.NotSaved;
            }
            if (ticket.BlockedBecause is null
                || ticket.State is not (TicketState.New or TicketState.Ready or TicketState.Planned)
                || !On(app))
            {
                return Reply.Commented;
            }

            QueueTriage(app);
            StartReady();
            return Reply.Woke;
        }
    }

    /// <summary>A note's key: the SHA-256 of its date and text, so the store keeps no copy of what he wrote.</summary>
    public static string KeyOf(string at, string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(at + "\n" + text)));

    /// <summary>
    /// <paramref name="app"/>'s sorted notes, read from the store on first use. A store that cannot be read is
    /// counted as empty until Kit restarts, so the cost of a database that is down is a triage, not Kit.
    /// </summary>
    private HashSet<string> Sorted(string app)
    {
        if (!triaged.TryGetValue(app, out var keys))
        {
            try
            {
                keys = store.Read(app).ToHashSet(StringComparer.Ordinal);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: reading {app}'s triaged notes threw {e.GetType().Name}");
                keys = new HashSet<string>(StringComparer.Ordinal);
            }

            triaged[app] = keys;
        }

        return keys;
    }

    /// <summary>
    /// BEH-TICKET-12: whether a finished triage has taken <paramref name="note"/> on <paramref name="app"/>: it is in a bundle,
    /// set aside or on the backlog. The mark is the sorted-notes record (BEH-ORCH-8), keyed by the note's date and text, so
    /// the note's own text is never edited and only a triage writes the mark. A bell or a resolution is never triaged.
    /// </summary>
    public bool IsTriaged(string app, INote note)
    {
        if (note.Kind is not (Notes.NoteKind or Notes.RequestKind))
        {
            return false;
        }

        lock (gate)
        {
            return Sorted(app).Contains(KeyOf(note.At, note.Text));
        }
    }

    /// <summary>Marks <paramref name="keys"/> sorted on <paramref name="app"/>, here and in the store; a store that cannot be written costs a later triage, not this one's report.</summary>
    private void MarkSorted(string app, IReadOnlyList<string> keys)
    {
        Sorted(app).UnionWith(keys);
        try
        {
            store.Add(app, keys);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: recording {app}'s triaged notes threw {e.GetType().Name}");
        }
    }

    /// <summary>Each behaviour of <paramref name="corpus"/> as (id, title), in file order.</summary>
    public static List<(string Id, string Title)> Cards(string corpus)
    {
        var cards = new List<(string, string)>();
        foreach (var line in corpus.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (!line.StartsWith("behaviour ", StringComparison.Ordinal))
            {
                continue;
            }

            var rest = line["behaviour ".Length..];
            var space = rest.IndexOf(' ');
            var id = space < 0 ? rest : rest[..space];
            var title = space < 0 ? "" : rest[(space + 1)..].Trim().Trim('"');
            cards.Add((id, title));
        }

        return cards;
    }

}
