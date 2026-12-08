using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-3</c>, wiring slice 1: a note left in Kit queues a triage run of its project's notes
/// (BEH-ORCH-1) on the runner pool, and the run's end lets the next one start. A triage run reports the bundles
/// it pushed with its end, and each becomes a work item queued for spec (or review, when flagged). Spec, build and
/// review runs start from that bundle and report it back changed, which moves the item on. A built item gets a pull
/// request from its branch, opened by Kit. Exists
/// only with <c>KIT_PIPELINE=on</c>, as every run it starts spends Kit's own Anthropic credit. Each work item with a
/// bundle is also a ticket in the store (BEH-ORCH-11), which <see cref="Resume"/> reloads, so a restart keeps it; the
/// pool's queue and the runs in flight are in memory only, as before. Which
/// notes a triage has sorted is kept in the store (BEH-ORCH-8), so that triage reads only the notes still unsorted.
/// </summary>
/// <param name="owner">Whose runs these are: the operator's, as only he leaves notes.</param>
/// <param name="projects">The starting values of the per-project switch (<c>KIT_PIPELINE_PROJECTS</c>, BEH-ORCH-15): a project with no <c># kit:pipeline</c> line is on when named here; null is every project.</param>
/// <param name="pulls">Opens a built item's pull request; null stops a built item, saying Kit cannot open one.</param>
/// <param name="scheduled"><c>KIT_PIPELINE_SCHEDULED</c> (BEH-ORCH-4): also start the agent's scheduled cards at spec, one per project at a time. Off by default: each starts runs on the owner's subscription.</param>
/// <param name="merger">Merges a built item's pull request once its checks pass (BEH-ORCH-10); null stops such an item, saying Kit cannot merge.</param>
/// <param name="merge"><c>KIT_PIPELINE_MERGE</c> (BEH-ORCH-10): <see cref="MergeReadyAsync"/> merges built items' pull requests. Off by default: a merge puts code no person has read into the base branch.</param>
/// <param name="sorted">Where the notes a triage sorted are kept (BEH-ORCH-8), so a restart does not triage them again; null keeps them in memory.</param>
/// <param name="tickets">Where the tickets are kept (BEH-ORCH-11), so a restart does not lose them; null keeps them in memory.</param>
/// <param name="jobs">The stages a job owns (BEH-ORCH-11, slices 4 and 5: <see cref="PipelineStage.Design"/> with <c>KIT_PIPELINE_JOB_DESIGN=on</c>, <see cref="PipelineStage.Implement"/> with <c>KIT_PIPELINE_JOB_IMPLEMENT=on</c>). An item queued at one of them waits for <see cref="JobTick"/> instead of <see cref="StartReady"/> starting it. Null or empty is none: each job's run spends the owner's subscription, so each is off by default.</param>
/// <param name="runRetries">BEH-ORCH-19: how many more times a context, design, implement or review run that failed, was lost or changed nothing is tried at the same stage before its ticket is blocked. 0 blocks at once.</param>
public sealed class Pipeline(ICorpusDirectory corpora, RunnerPool pool, IAgentRunStore runs, StageModelSettings models, string owner = ISessionStore.Operator, TimeProvider? clock = null, IReadOnlySet<string>? projects = null, IPullRequestOpener? pulls = null, StageTurnSettings? turns = null, bool scheduled = false, ITriagedNoteStore? sorted = null, IPullRequestMerger? merger = null, bool merge = false, ITicketStore? tickets = null, IReadOnlySet<PipelineStage>? jobs = null, int runRetries = 0)
{
    private readonly object gate = new();

    // BEH-ORCH-11, slice 1: every work item that has a bundle is also a ticket row, written whenever the item changes
    // and reloaded by Resume. A work item's stage and status map onto a ticket's state like this. Each job's switch takes
    // over exactly one hop of the chain: a triaged item goes straight to the design stage. With
    // KIT_PIPELINE_JOB_DESIGN on, a queued Design item waits, however it got
    // there, for the design job to start its design run; with it off StartReady starts it as before. The same holds for a
    // queued Implement item (a planned ticket) and KIT_PIPELINE_JOB_IMPLEMENT, the implement job.
    //   Design (queued, running, or under review) -> ready
    //   Implement (queued, running, or under review) -> planned
    //   Implement, Done, no pull request merged      -> built      (its pull request, once opened, is on the ticket)
    //   Implement, Done, Merged                      -> merged
    //   any stage, Stopped                       -> stopped    (with why)
    // A triage item is not a ticket: it has no bundle. Neither is the set-aside or backlog pseudo-item.
    // Resume reverses it: ready becomes a queued Design item (which waits when the design job is on), and so does new; planned becomes a queued Implement item (which waits when the implement
    // job is on), built a Done Implement item, which is not queued and so is never taken by a job.
    // A run in flight, or a review under way, is not kept: a resumed item starts its stage again.
    private readonly ITicketStore ticketStore = tickets ?? new MemoryTicketStore();

    // The priority a resumed ticket had (1 to 4, lowest first): a job takes the waiting ticket with the lowest,
    // and a save writes it back rather than resetting it. A ticket not here has DefaultPriority.
    private readonly Dictionary<(string App, string Slug), int> priorities = [];

    // Work items Kit made itself from a scheduled card (BEH-ORCH-4): their bundle is not on a branch yet.
    private readonly HashSet<(string App, string Slug)> scheduledSlugs = [];

    // BEH-TICKET-10: per ticket, the block reason the silence look last acted on, so one unanswered question starts one
    // triage and never a loop of them; a new block (a new question) is a new silence. Kept in memory: a restart may act
    // once more on a block it already acted on, which costs one triage.
    private readonly Dictionary<(string App, string Slug), string> silenceActed = [];

    // BEH-TICKET-10: when the silence look first saw a ticket blocked on a reason, for a ticket with no "Blocked:" comment.
    private readonly Dictionary<(string App, string Slug, string Reason), DateTimeOffset> silenceSeen = [];

    // BEH-TICKET-10: the projects whose next triage the silence look queued, so it runs even with no notes to read.
    private readonly HashSet<string> silenceDue = new(StringComparer.Ordinal);

    // BEH-ORCH-11, slice 7b: per ticket, the head commit its last conflict-resolution run was started for and how many it has
    // had. A conflict at that same head means the run changed nothing, so the ticket stops; a conflict at a new head means the
    // base moved on after a run that worked, so it gets another, up to MaxResolveRuns (claude-code-bot#151). In memory only:
    // the ticket row has no column for it, so a restart forgets it and a ticket may then get more runs.
    private readonly Dictionary<(string App, string Slug), (string? Head, int Runs)> resolved = [];

    /// <summary>BEH-ORCH-11: the most conflict-resolution runs one ticket gets, however often its base moves.</summary>
    public const int MaxResolveRuns = 3;

    // claude-code-bot#151: per ticket, the head commit its last test run failed at. The ticket stays built, and the next merge
    // look that finds it still needing a test at that same head starts a fix run (FixStage) instead of testing it again.
    private readonly Dictionary<(string App, string Slug), string> failedAt = [];

    // claude-code-bot#151: per ticket, the head its last fix run was started at and how many it has had. A test that fails
    // again at that head means the fix run changed nothing, so the ticket stops. In memory only, like resolved.
    private readonly Dictionary<(string App, string Slug), (string Head, int Runs)> fixes = [];

    // claude-code-bot#151: the heads a ticket was tested at again because a fix run there changed nothing. One retest per
    // head: a red that does not come back was load, not code. In memory only, like fixes.
    private readonly HashSet<(string App, string Slug, string Head)> retested = [];

    // The tickets whose merge-stage run in flight is a fix run rather than a conflict resolution.
    private readonly HashSet<(string App, string Slug)> fixing = [];

    /// <summary>claude-code-bot#151: the most fix runs one ticket gets for a red test run, however often its head moves.</summary>
    public const int MaxFixRuns = 2;

    /// <summary>How a test run that reached its verdict and did not pass reports itself (runner/entrypoint.sh, step=verdict).</summary>
    public const string RedVerdict = "verdict exit ";

    // BEH-ORCH-12: the head commit a Kit test run passed at, per ticket, which the merge look hands the merger; and the commit
    // a test run in flight was started for. In memory only, like resolved: a restart forgets them and a ticket may get one more test run.
    private readonly Dictionary<(string App, string Slug), string> tested = [];

    private readonly Dictionary<(string App, string Slug), string> testing = [];

    // BEH-ORCH-11: the projects whose merge job, at its last look, needed a run (a test or a resolve) but found the
    // project busy. No job starts a ticket on them, so the next free slot goes to finishing a ticket, not starting one.
    // Replaced whole at the end of each merge look, so a want the merge job no longer has lasts at most one look.
    private HashSet<string> mergeWants = new(StringComparer.Ordinal);

    // BEH-ORCH-18: the merge train of each repo and base ("owner/repo@branch"), from when it is built until its riders are
    // merged or it fails. In memory only: a restart forgets it, and the next look builds another.
    private readonly Dictionary<string, Train> trains = new(StringComparer.Ordinal);

    // Tickets that rode a train that failed, or that could not join one: they go the single way from then on. In memory only.
    private readonly HashSet<(string App, string Slug)> offTrain = [];

    /// <summary>BEH-ORCH-18: the most pull requests one train carries.</summary>
    public const int TrainCars = 5;

    /// <summary>BEH-ORCH-18: a train's branch is this and its base branch, so kit/train/dev.</summary>
    public const string TrainPrefix = "kit/train/";

    // Each rider with its pull request and the head commit that went onto the train; Lead is the ticket whose test run tests it.
    private sealed record Train(string Sha, string BaseSha, IReadOnlyList<((string App, string Slug) Key, string Url, string HeadSha)> Riders, (string App, string Slug) Lead, bool Passed = false);

    // Only ever appended to, so an index names the same item for the life of the pipeline.
    private readonly List<WorkItem> items = [];

    // A started run's item, the note keys a triage's task carries, the bundle a later stage's run was given, and the
    // owner/repo@branch it ran on, which a built item's pull request goes into.
    private readonly Dictionary<string, (int Index, IReadOnlyList<string> Notes, ContextBundle? Given, string RepoAt)> started = new(StringComparer.Ordinal);

    // Notes a finished triage run has already sorted into bundles, per project: a later triage leaves them out.
    // Read from the store on a project's first use, and written through to it (BEH-ORCH-8).
    private readonly Dictionary<string, HashSet<string>> triaged = new(StringComparer.Ordinal);

    private readonly ITriagedNoteStore store = sorted ?? new MemoryTriagedNoteStore();

    // Each work item's bundle, as its triage reported it: what the stages after triage start from.
    private readonly Dictionary<(string App, string Slug), ContextBundle> bundles = [];

    // claude-code-bot#151, kit#1005: the bundle's cards that were still pending in the spec when its build started. When every one
    // of them has lost its pending line on the base before the pull request merged, another change built them, and the run is
    // superseded. Kept in memory only, so a restart drops the check for items already built (they merge or conflict as before).
    private readonly Dictionary<(string App, string Slug), IReadOnlyList<string>> pendingAtBuild = [];

    /// <summary>BEH-ORCH-8: how long after a failed triage the next try is made.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>BEH-ORCH-8: a failing triage is tried again at most this many times in a row, until one works.</summary>
    public const int MaxRetries = 12;

    // Per project, under gate: consecutive failed triages, and the one timer of the retry pending (null when none)
    // with its generation, so a timer that fires after it was replaced does not take its replacement's turn.
    private readonly Dictionary<string, (int Failures, ITimer? Pending, int Generation)> retries = new(StringComparer.Ordinal);

    private int retryGeneration;

    /// <summary>BEH-ORCH-19: the retries Kit itself gives a run that failed, was lost or changed nothing, so three runs in all.</summary>
    public const int RunRetries = 2;

    // BEH-ORCH-19: per ticket, the runs of its current stage that failed, were lost or changed nothing. In memory only: a
    // restart forgets them, and Resume gives a ticket blocked that way one more go.
    private readonly Dictionary<(string App, string Slug), int> tries = [];

    // BEH-ORCH-19: a block a run made, not a decision: the run failed or was lost, changed nothing, or reported no bundle; or
    // a test run failed or was lost. Resume tries such a ticket again rather than waiting for a reply. A genuinely red pull
    // request is tested once more per restart; a built ticket has no other way out of a block (a reply wakes only new, ready,
    // planned). claude-code-bot#151: a review RUN that failed is retried too (its verdict is never "the review run failed").
    // The ticket comes back at the state it reached, so its stage runs again and is reviewed again: one more run, where
    // before it stayed blocked for good. Measured 2026-12-01: four tickets were blocked on 2026-11-25 13:31Z when every run
    // failed within seconds (an outage before usage limits were told apart), and had stayed blocked since.
    private static readonly System.Text.RegularExpressions.Regex RetryableBlock =
        new(@"^(the (context|spec|build|design|implement|review) run (failed|left the bundle unchanged|reported no bundle for its work item)|the project's tests failed at |the test run was lost"
            // claude-code-bot#151: a conflict is dev moving under the branch, not a decision; its resolve run may now succeed.
            + @"|the conflict-resolution run failed|its pull request was not merged: (it has a conflict with its base branch|it still conflicts with its base|its base kept moving)"
            // claude-code-bot#151: a red head is a run's to fix, like a conflict.
            + @"|the fix run failed|its tests still fail )");

    // claude-code-bot#151: a context, design or implement run lost every time it ran. Its runner died each time, so the ticket's
    // own work is what kills it, and each try held the pool for a whole lease (150 minutes) with nothing to show. Measured
    // 2026-12-01: tab-row-scroll-lock was lost 10 times from 11-28 to 11-30, re-armed by every restart and every usage-limit
    // reset. Such a ticket is still planned, so a reply wakes its triage; it waits for that instead. A lost TEST run is
    // still retried: it is capped at 30 minutes, and a built ticket has no reply path out of a block.
    private static readonly System.Text.RegularExpressions.Regex LostEveryTime =
        new(@"^the (context|spec|build|design|implement|review) run failed \(lost\), \d+ runs in a row$");

    // claude-code-bot#151: a run that changed nothing several times in a row has nothing to do without an answer. Measured
    // 2026-12-08: epic-work-left (design, its flag escalated to him) was re-armed by every restart from 12-07 21:08Z, and
    // each time ran design three more times, unchanged ($0.61 over 9 runs). It waits for a reply instead, as a lost one does.
    private static readonly System.Text.RegularExpressions.Regex UnchangedEveryTime =
        new(@"^the (context|spec|build|design|implement|review) run left the bundle unchanged, \d+ runs in a row$");

    /// <summary>BEH-ORCH-19: whether <paramref name="because"/> is a block a run made rather than one that needs a person.</summary>
    public static bool Retryable(string? because) =>
        because is not null && RetryableBlock.IsMatch(because) && !LostEveryTime.IsMatch(because)
        && !UnchangedEveryTime.IsMatch(because) && ConflictTries(because) < MaxResolveRuns;

    /// <summary>The stop of a ticket whose resolve run left its branch as it was.</summary>
    public const string StillConflicts = "its pull request was not merged: it still conflicts with its base after an agent tried to resolve it";

    // claude-code-bot#151: that stop was retried at every restart and every usage-limit reset, one resolve run each time. Measured
    // 2026-12-02: kit#889 had 23 resolve runs from 11-26 to 12-02 (about $1 each), and its head never moved, because the branch
    // was 366 commits behind dev and rewrote the same code. Now each re-armed try is counted in the stop text, and after
    // MaxResolveRuns of them the ticket waits for him like any other decision.
    private static readonly System.Text.RegularExpressions.Regex StillConflictsTimes =
        new("^" + System.Text.RegularExpressions.Regex.Escape(StillConflicts) + @"(, (\d+) times)?$");

    /// <summary>How many resolve runs in a row, across restarts, left the branch as it was: 0 for any other block.</summary>
    public static int ConflictTries(string? because)
    {
        var m = because is null ? null : StillConflictsTimes.Match(because);
        return m is not { Success: true } ? 0 : m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
    }

    // Per ticket, ConflictTries of the block it was re-armed from, so the next "still conflicts" stop counts on from it.
    private readonly Dictionary<(string App, string Slug), int> conflictTries = [];

    // BEH-ORCH-21: until when no run is handed to the pool, because a run ended on the subscription's usage limit, which is
    // the whole account's. Null when not paused. Not a column of its own: the failed run's record carries the reset time,
    // and Resume reads it back from there (RestorePause), so a restart during the pause keeps it.
    private DateTimeOffset? pausedUntil;

    // The one timer that ends the pause, with its generation, so a timer that fires after it was replaced does nothing.
    private ITimer? pauseTimer;

    private int pauseGeneration;

    /// <summary>BEH-ORCH-21: the shortest pause, so a reset time already past cannot start a run that meets the limit at once.</summary>
    public static readonly TimeSpan MinPause = TimeSpan.FromMinutes(1);

    /// <summary>BEH-ORCH-21: the longest pause, past a weekly limit's window, so a misread date cannot stop the pipeline for good.</summary>
    public static readonly TimeSpan MaxPause = TimeSpan.FromDays(8);

    // BEH-ORCH-21: per ticket, how to take back what starting its resolve or fix run counted (resolved, fixes), should the
    // run end on the usage limit: it did no work, so it must not use up the ticket's runs.
    private readonly Dictionary<(string App, string Slug), Action> uncount = [];

    // BEH-ORCH-21: per ticket (a project's triage counts as one), its usage-limit endings in a row. In memory only, like tries.
    private readonly Dictionary<(string App, string Slug), int> limitEnds = [];

    /// <summary>BEH-ORCH-21: the usage-limit endings in a row a ticket may have for free; the next is an ordinary failure, so one whose own work only looks like the limit cannot run for ever.</summary>
    public const int MaxLimitEnds = 3;

    // Counts a resolve or fix run of <paramref name="key"/> in <paramref name="counts"/>, keeping how to take it back (uncount). Called with the gate held.
    private void Count<T>(Dictionary<(string App, string Slug), T> counts, (string App, string Slug) key, T value)
    {
        var had = counts.TryGetValue(key, out var before);
        counts[key] = value;
        uncount[key] = had ? () => counts[key] = before! : () => counts.Remove(key);
    }

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    private int count;

    /// <summary>BEH-ORCH-16: every ticket of <paramref name="project"/>, oldest first, each with its comments, oldest first.</summary>
    public IReadOnlyList<(PipelineTicket Ticket, IReadOnlyList<TicketComment> Comments)> Tickets(string project) =>
        ticketStore.Read(project).Select(t => (t, ticketStore.Comments(project, t.Slug))).ToList();

    /// <summary>
    /// BEH-TICKET-14/13: the ids <paramref name="ticket"/> waits on, each dependency that no merged ticket of
    /// <paramref name="project"/> is. Empty when it depends on none, and when it is merged itself.
    /// </summary>
    public IReadOnlyList<string> UnmetDependencies(string project, PipelineTicket ticket) =>
        ticket.State == TicketState.Merged ? [] : UnmetOf(project, ticket.DependsOn ?? []);

    // BEH-TICKET-13: the dependencies in ids that no merged ticket of the project is. A denied, blocked or unknown one never is.
    private IReadOnlyList<string> UnmetOf(string project, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var merged = ticketStore.Read(project).Where(t => t.State == TicketState.Merged).Select(t => t.Slug).ToHashSet(StringComparer.Ordinal);
        return ids.Where(id => !merged.Contains(id)).ToList();
    }

    // BEH-TICKET-13: what the open tickets that hold card id wait on. Empty when none of them waits.
    private IReadOnlyList<string> WaitingOn(string project, string cardId)
    {
        var slug = SlugOf(cardId);
        return ticketStore.Read(project)
            .Where(t => t.State != TicketState.Merged && (t.Slug == slug || t.Cards.Contains(cardId)))
            .SelectMany(t => UnmetOf(project, t.DependsOn ?? []))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    // BEH-TICKET-2: the dependencies a triage names that match no ticket of the project, or no item of it (a question, not a silent add).
    private IReadOnlyList<string> UnknownDependencies(string project, ContextBundle bundle)
    {
        if (bundle.DependsOn is not { Count: > 0 } ids)
        {
            return [];
        }

        var known = ticketStore.Read(project).Select(t => t.Slug)
            .Concat(items.Where(i => i.Project == project).Select(i => i.Slug))
            .ToHashSet(StringComparer.Ordinal);
        return ids.Where(id => !known.Contains(id)).ToList();
    }

    /// <summary>Every work item, oldest first.</summary>
    public IReadOnlyList<WorkItem> Items()
    {
        lock (gate)
        {
            return items.ToList();
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ProjectLine = new(
        $@"^#[{CorpusParser.Ws}]*kit:project[{CorpusParser.Ws}]+([a-z0-9-]+)[{CorpusParser.Ws}]*\z", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// BEH-ORCH-15: whether the pipeline is on for <paramref name="app"/>. The switch is the <c># kit:pipeline on|off</c>
    /// line in the app's PROJECT's primary file (a secondary file carries <c># kit:project &lt;name&gt;</c>; an app with none is
    /// its own project). With no line, the starting value: on when <c>projects</c> names the app or is unset. A corpus that
    /// cannot be read leaves the starting value too, and says so.
    /// </summary>
    private bool On(string app)
    {
        try
        {
            if (PipelineDirective.Read(PrimaryText(app)) is { } on)
            {
                return on;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s pipeline switch threw {e.GetType().Name}; using the starting value");
        }

        return PipelineDirective.StartsOn(projects, app);
    }

    /// <summary>
    /// The text of <paramref name="app"/>'s PROJECT's primary file, where a project-wide directive lives: the file named by the app's
    /// <c># kit:project &lt;name&gt;</c> line, or the app's own file with none. Throws when a file cannot be read.
    /// </summary>
    private string PrimaryText(string app)
    {
        var own = corpora.ReadText(app);
        foreach (var line in own.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (ProjectLine.Match(line) is { Success: true } m)
            {
                return m.Groups[1].Value == app ? own : corpora.ReadText(m.Groups[1].Value);
            }
        }

        return own;
    }

    /// <summary>
    /// BEH-ORCH-18 slice 2: the suite a test run of <paramref name="app"/> runs as a command at <paramref name="sha"/> on
    /// <paramref name="branch"/>, from the <c># kit:test</c> line in its project's primary file; null with no line, and null when the
    /// file cannot be read, so the run falls back to the agent's test run, which the task already describes.
    /// </summary>
    private TestCommand? TestCommandFor(string app, string branch, string sha)
    {
        try
        {
            return TestDirective.Read(PrimaryText(app)) is { } command ? new TestCommand(command, branch, sha) : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading {app}'s test command threw {e.GetType().Name}; its test run is the agent's");
            return null;
        }
    }

    /// <summary>
    /// A note was left on <paramref name="app"/>: queue a triage of its notes, unless one is already queued (that
    /// one will read this note too), then start whatever may start. A project whose pipeline is off queues nothing.
    /// </summary>
    public void NoteLeft(string app)
    {
        if (!On(app))
        {
            return;
        }

        lock (gate)
        {
            QueueTriage(app);
            StartReady();

            // After the triage, which may have ended at once: notes go first.
            if (QueueScheduled(app))
            {
                StartReady();
            }
        }
    }

    /// <summary>
    /// Kit has started (BEH-ORCH-8): each project with sorted notes on record and notes not yet sorted gets a triage,
    /// so a note left while Kit was down, or whose triage failed, does not wait for his next note. A project with
    /// nothing on record starts nothing, so the first start with a store does not triage every note without a word
    /// from him. A store or notes file that cannot be read starts nothing for that project.
    /// </summary>
    public void Resume()
    {
        RestorePause();
        ResumeTickets();

        IReadOnlyList<string> recorded;
        try
        {
            recorded = store.Projects();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: listing the projects with triaged notes threw {e.GetType().Name}");
            return;
        }

        lock (gate)
        {
            foreach (var app in recorded.Where(On))
            {
                bool waiting;
                try
                {
                    waiting = Untriaged(app).Count > 0 || Replies(app).Count > 0;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"kit: reading {app}'s notes to resume threw {e.GetType().Name}");
                    continue;
                }

                if (waiting)
                {
                    QueueTriage(app);
                }
            }

            StartReady();
        }
    }

    /// <summary>
    /// BEH-ORCH-11: reloads the open tickets as work items, so a restart does not lose them. A ticket whose project is
    /// whose pipeline is off, whose bundle cannot be read, or which the pipeline already holds is left out. A store that
    /// cannot be read resumes none. Starts nothing itself: <see cref="Resume"/> does that once everything is loaded.
    /// </summary>
    private void ResumeTickets()
    {
        IReadOnlyList<PipelineTicket> open;
        try
        {
            open = ticketStore.Open();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading the open tickets threw {e.GetType().Name}");
            return;
        }

        lock (gate)
        {
            foreach (var ticket in open)
            {
                if (!On(ticket.Project) || items.Any(i => i.Project == ticket.Project && i.Slug == ticket.Slug))
                {
                    continue;
                }

                var bundle = ticket.Bundle is null ? null : ContextBundle.Parse(ticket.Bundle).Bundle;
                if (bundle is null)
                {
                    Console.Error.WriteLine($"kit: the bundle of ticket {ticket.Project} {ticket.Slug} could not be read; not resuming it");
                    continue;
                }

                var item = Unblocked(ticket);
                if (item is null)
                {
                    continue;
                }

                // BEH-ORCH-19: unless a run made the block (it failed, was lost or changed nothing): that ticket gets one more go,
                // and says so. It comes back unblocked, so the job of its state takes it.
                var again = Retryable(ticket.BlockedBecause);
                if (again)
                {
                    item = item with { PullRequest = ticket.PullRequest };
                    conflictTries[(ticket.Project, ticket.Slug)] = ConflictTries(ticket.BlockedBecause);
                }
                // BEH-ORCH-16: a blocked ticket comes back still stopped, so no job takes it and he still sees why.
                else if (ticket.BlockedBecause is not null)
                {
                    item = item with { Status = WorkItemStatus.Stopped, StoppedBecause = ticket.BlockedBecause, PullRequest = ticket.PullRequest };
                }

                bundles[(ticket.Project, ticket.Slug)] = bundle;
                priorities[(ticket.Project, ticket.Slug)] = ticket.Priority;
                if (ticket.Scheduled)
                {
                    scheduledSlugs.Add((ticket.Project, ticket.Slug));
                }

                if (!again)
                {
                    items.Add(item);
                    Adopt(items.Count - 1, bundle);
                    continue;
                }

                // Written at once, so the board shows the ticket unblocked, with a comment saying why.
                Add(item);
                SayTryingAgain(ticket, "after a restart");
            }
        }
    }

    /// <summary>
    /// claude-code-bot#151: a design or build run still going when Kit restarted (each release is one) is the item's run
    /// again, so its report moves the item on. Before this the item was queued afresh, and the same stage ran twice: the
    /// pool held the second run until the first ended, the first one's report was then dropped (no run of that id was
    /// started), and the second built over a branch the first had already pushed. A run that never reports is lost at its
    /// lease (RunnerPool.Forgotten), and that ends the item as any lost run does. Other stages hold state a restart
    /// forgets (a test's commit, a review's stage), so they are queued again as before. Called with the gate held.
    /// </summary>
    private void Adopt(int index, ContextBundle bundle)
    {
        var item = items[index];
        if (item is not { Status: WorkItemStatus.Queued, Stage: PipelineStage.Design or PipelineStage.Implement })
        {
            return;
        }

        try
        {
            var stage = item.Stage.ToString().ToLowerInvariant();
            var live = runs.List()
                .Where(r => r.Status == AgentRunStatus.Running && r.Project == item.Project && r.WorkItem == item.Slug && r.Stage == stage)
                .OrderByDescending(r => r.Started)
                .FirstOrDefault();
            if (live is null || RepoDirective.Read(corpora.ReadText(item.Project)).Repo is not { } repoAt)
            {
                return;
            }

            started[live.Id] = (index, [], bundle, repoAt);
            items[index] = Orchestrator.Start(item);
        }
        catch (Exception e)
        {
            // Nothing adopted: the item stays queued and its stage runs again, as before.
            Console.Error.WriteLine($"kit: looking for {item.Project} {item.Slug}'s run from before the restart threw {e.GetType().Name}");
        }
    }

    /// <summary>
    /// The work item an open <paramref name="ticket"/> comes back as, unblocked: queued at the stage its state waits for, or
    /// built. Null for a state no work item stands for. Called with the gate held.
    /// </summary>
    private WorkItem? Unblocked(PipelineTicket ticket) => ticket.State switch
    {
        TicketState.New or TicketState.Ready => new WorkItem(ticket.Project, ticket.Slug, PipelineStage.Design, WorkItemStatus.Queued),
        TicketState.Planned => new WorkItem(ticket.Project, ticket.Slug, PipelineStage.Implement, WorkItemStatus.Queued),
        TicketState.Built => new WorkItem(ticket.Project, ticket.Slug, PipelineStage.Implement, WorkItemStatus.Done, PullRequest: ticket.PullRequest),
        _ => null,
    };

    /// <summary>BEH-ORCH-19: says on <paramref name="ticket"/>'s thread that its run-made block is being tried again, and <paramref name="when"/>.</summary>
    private void SayTryingAgain(PipelineTicket ticket, string when)
    {
        try
        {
            ticketStore.Comment(new TicketComment(ticket.Project, ticket.Slug, KitAuthor, $"Trying again {when}: the block was a run's, not a decision ({ticket.BlockedBecause})", Now));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: commenting on the ticket {ticket.Project} {ticket.Slug} threw {e.GetType().Name}");
        }
    }

    /// <summary>
    /// BEH-ORCH-21: a run ended on the usage limit, which resets at <paramref name="reset"/>: no run is handed to the pool
    /// until then (at least <see cref="MinPause"/>, at most <see cref="MaxPause"/> from now). A later reset extends the
    /// pause; an earlier one leaves it as it is. Called with the gate held.
    /// </summary>
    private void Pause(DateTimeOffset reset)
    {
        var now = Now;
        var until = reset < now + MinPause ? now + MinPause : reset > now + MaxPause ? now + MaxPause : reset;
        if (pausedUntil is { } had && had >= until)
        {
            return;
        }

        pausedUntil = until;
        Arm(until - now);
        Console.Error.WriteLine($"kit: pipeline paused until {until.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}: the subscription's usage limit");
    }

    // (Re)sets the one timer that ends the pause after <paramref name="due"/>. Called with the gate held.
    private void Arm(TimeSpan due)
    {
        pauseTimer?.Dispose();
        var generation = ++pauseGeneration;
        pauseTimer = (clock ?? TimeProvider.System).CreateTimer(_ => PauseDue(generation), null, due, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// BEH-ORCH-21: whether runs are held back now. A pause whose time has come ends here, whichever caller sees it first
    /// (the timer, a job's tick, a run's end), so a lost timer costs at most a tick. Called with the gate held.
    /// </summary>
    private bool Holding()
    {
        if (pausedUntil is not { } until)
        {
            return false;
        }

        if (Now < until)
        {
            return true;
        }

        pausedUntil = null;
        pauseTimer?.Dispose();
        pauseTimer = null;
        Console.Error.WriteLine("kit: pipeline resumes: the usage limit has reset");
        RearmRunBlocks();
        return false;
    }

    /// <summary>The pause's timer: ends it and starts what waited. A timer that fired early is set again for the rest.</summary>
    private void PauseDue(int generation)
    {
        try
        {
            lock (gate)
            {
                if (generation != pauseGeneration)
                {
                    return;
                }

                if (Holding())
                {
                    Arm(pausedUntil!.Value - Now);
                    return;
                }

                StartReady();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: ending the pipeline's pause threw {e.GetType().Name}");
        }
    }

    /// <summary>
    /// BEH-ORCH-21: the pause has ended, so each held ticket a run blocked (<see cref="Retryable"/>) gets one more go, as at a
    /// restart (<see cref="ResumeTickets"/>), with what this process counted for it forgotten as a restart forgets it. This
    /// catches a ticket the limit blocked before its run could say so: one that ran out of retries on it, or was stopped
    /// by a runner older than this card. Called with the gate held.
    /// </summary>
    private void RearmRunBlocks()
    {
        IReadOnlyList<PipelineTicket> open;
        try
        {
            open = ticketStore.Open();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: reading the open tickets threw {e.GetType().Name}");
            return;
        }

        foreach (var ticket in open.Where(t => Retryable(t.BlockedBecause)))
        {
            var index = items.FindIndex(i => i.Project == ticket.Project && i.Slug == ticket.Slug);
            if (index < 0 || items[index] is not { Status: WorkItemStatus.Stopped, Merged: false } || Unblocked(ticket) is not { } item)
            {
                continue;
            }

            var key = (ticket.Project, ticket.Slug);
            tries.Remove(key);
            limitEnds.Remove(key);
            resolved.Remove(key);
            failedAt.Remove(key);
            fixes.Remove(key);
            offTrain.Remove(key);
            conflictTries[key] = ConflictTries(ticket.BlockedBecause);
            Set(index, item with { PullRequest = ticket.PullRequest });
            SayTryingAgain(ticket, "now the usage limit has reset");
        }
    }

    /// <summary>
    /// BEH-ORCH-21: Kit has started. A run on record that ended on the usage limit and whose reset is still to come pauses
    /// the pipeline again until then, so a restart during the pause does not spend a run on the limit to learn of it.
    /// </summary>
    private void RestorePause()
    {
        IReadOnlyList<IAgentRun> all;
        try
        {
            all = runs.List();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: listing the runs to restore a pause threw {e.GetType().Name}");
            return;
        }

        var now = Now;
        var latest = all.Where(r => r.Status == AgentRunStatus.Failed)
            .Select(r => UsageLimit.ResetOf(r.Failure))
            .Where(at => at > now)
            .Max();
        if (latest is { } reset)
        {
            lock (gate)
            {
                Pause(reset);
            }
        }
    }

    /// <summary>
    /// BEH-ORCH-21: what the pipeline's page says while runs are held back for the usage limit, as
    /// "Paused: usage limit, resumes 13:00Z" (with the date when it is not today); null when they are not.
    /// </summary>
    public string? PausedNote()
    {
        lock (gate)
        {
            var now = Now;
            if (pausedUntil is not { } until || until <= now)
            {
                return null;
            }

            var at = until.UtcDateTime;
            var when = at.Date == now.UtcDateTime.Date
                ? at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : at.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            return $"Paused: usage limit, resumes {when}Z";
        }
    }

    /// <summary>Puts <paramref name="item"/> at <paramref name="index"/> and writes its ticket.</summary>
    private void Set(int index, WorkItem item)
    {
        var wasBlocked = items[index].Status == WorkItemStatus.Stopped;
        items[index] = item;
        Persist(item, wasBlocked);
    }

    /// <summary>Appends <paramref name="item"/> and writes its ticket.</summary>
    private void Add(WorkItem item)
    {
        items.Add(item);
        Persist(item);
    }

    /// <summary>
    /// Writes <paramref name="item"/>'s ticket (the mapping is at the top of the class). A store that cannot be written
    /// costs the ticket its restart, not the pipeline its run. Called with the gate held.
    /// </summary>
    private void Persist(WorkItem item, bool wasBlocked = false)
    {
        // "#" is never in a bundle slug: a triage's own item is no ticket, nor are the pseudo-items of notes set aside.
        if (item.Slug.Contains('#') || item.Slug is TriageStage.SetAside or TriageStage.Backlog)
        {
            return;
        }

        bundles.TryGetValue((item.Project, item.Slug), out var bundle);
        string? text = null;
        try
        {
            text = bundle?.Render();
        }
        catch (InvalidOperationException)
        {
            // A bundle that will not render is kept out of the row; the ticket is still written.
        }

        // BEH-ORCH-16: a stopped item keeps the state it reached and is tagged blocked with its reason, so the ticket is
        // "ready but blocked" rather than a state of its own.
        var stage = item.Stage == PipelineStage.Review ? item.ReviewedStage ?? PipelineStage.Design : item.Stage;
        var state = item switch
        {
            { Merged: true } => TicketState.Merged,
            _ => stage switch
            {
                PipelineStage.Design => TicketState.Ready,
                // A stopped item is no longer Done, so its pull request is what says it was built (a refused merge).
                PipelineStage.Implement => item.Status == WorkItemStatus.Done || item.PullRequest is not null ? TicketState.Built : TicketState.Planned,
                PipelineStage.Merge => TicketState.Built, // its conflict-resolution run is in flight (slice 7b)
                PipelineStage.Test => TicketState.Built, // its test run is in flight (BEH-ORCH-12)
                _ => TicketState.New, // a triage under review
            },
        };
        var blocked = item.Status == WorkItemStatus.Stopped && !item.Merged ? item.StoppedBecause ?? "stopped" : null;
        try
        {
            ticketStore.Save(new PipelineTicket(item.Project, item.Slug, bundle?.Title ?? item.Slug, state, priorities.GetValueOrDefault((item.Project, item.Slug), DefaultPriority), bundle?.Cards ?? [], text, item.PullRequest, item.StoppedBecause, scheduledSlugs.Contains((item.Project, item.Slug)), blocked, bundle?.DependsOn));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: writing the ticket {item.Project} {item.Slug} threw {e.GetType().Name}");
        }

        // Apart from the row, so a row that could not be written does not also lose the only comment saying why.
        if (blocked is not null && !wasBlocked)
        {
            try
            {
                ticketStore.Comment(new TicketComment(item.Project, item.Slug, KitAuthor, $"Blocked: {blocked}", (clock ?? TimeProvider.System).GetUtcNow()));
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: commenting on the ticket {item.Project} {item.Slug} threw {e.GetType().Name}");
            }
        }
    }

    // BEH-ORCH-11, slice 6: a ticket's priority is the lowest `priority` (1 to 4) among the cards its bundle lists, and
    // 3 when none of them has one. The jobs read it again on every tick, so a card re-prioritised in Kit reorders the waiting tickets.
    private const int DefaultPriority = 3;

    /// <summary><paramref name="app"/>'s cards, parsed; null when its corpus cannot be read, so the priorities it had stand.</summary>
    private IReadOnlyList<IBehaviour>? CorpusCards(string app)
    {
        try
        {
            return new CorpusParser().Parse(corpora.Read(app), corpora.RelativePath(app));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: pipeline could not read the priorities of {app}'s cards ({e.GetType().Name})");
            return null;
        }
    }

    /// <summary>
    /// Sets the priority of ticket (<paramref name="app"/>, <paramref name="slug"/>) from the cards <paramref name="bundle"/> lists.
    /// A card that is not in <paramref name="cards"/>, or has no priority, is ignored; when none counts the ticket keeps the
    /// priority it has (3, or the one a restart read back). A null <paramref name="cards"/> changes nothing. Called with the gate held.
    /// </summary>
    private void SetPriority(string app, string slug, ContextBundle bundle, IReadOnlyList<IBehaviour>? cards)
    {
        if (cards is null)
        {
            return;
        }

        if (CardPriority(bundle.Cards, cards) is { } priority)
        {
            priorities[(app, slug)] = priority;
        }
    }

    /// <summary>
    /// The lowest priority (1 to 4; the card scale's 5 counts as 4) of the cards <paramref name="ids"/> names, and
    /// <see cref="DefaultPriority"/> when they are in <paramref name="cards"/> but none has one (so a priority line he
    /// removes takes effect). Null only when none of them is in <paramref name="cards"/>: there is nothing to read it from.
    /// </summary>
    private static int? CardPriority(IEnumerable<string> ids, IReadOnlyList<IBehaviour> cards)
    {
        var found = ids.SelectMany(id => cards.Where(c => c.Id == id)).ToList();
        if (found.Count == 0)
        {
            return null;
        }

        var set = found.Where(c => c.Priority is not null).Select(c => Math.Min(c.Priority!.Value, 4)).ToList();
        return set.Count == 0 ? DefaultPriority : set.Min();
    }

    /// <summary>Reads <paramref name="app"/>'s cards once and sets the priority of each of its tickets that has a bundle. Called with the gate held.</summary>
    private void RefreshPriorities(string app)
    {
        var cards = CorpusCards(app);
        if (cards is null)
        {
            return;
        }

        foreach (var ((project, slug), bundle) in bundles.Where(b => b.Key.App == app).ToList())
        {
            SetPriority(project, slug, bundle, cards);
        }
    }

    /// <summary>
    /// BEH-ORCH-8, slice 2: a triage of <paramref name="app"/> failed (a failed run, or one cut short by the subscription's
    /// limit), so another is tried <see cref="RetryAfter"/> later. A project has at most one retry pending, and none is
    /// scheduled once <see cref="MaxRetries"/> retries in a row have failed too. Called with the gate held.
    /// </summary>
    private void TriageFailed(string app)
    {
        retries.TryGetValue(app, out var state);
        var failures = state.Failures + 1;
        if (failures > MaxRetries)
        {
            state.Pending?.Dispose();
            retries[app] = (failures, null, 0);
            Console.Error.WriteLine($"kit: {app}'s triage failed {failures} times in a row; not retrying until one works");
            return;
        }

        if (state.Pending is not null)
        {
            retries[app] = (failures, state.Pending, state.Generation);
            return;
        }

        var generation = ++retryGeneration;
        var pending = (clock ?? TimeProvider.System).CreateTimer(_ => RetryDue(app, generation), null, RetryAfter, Timeout.InfiniteTimeSpan);
        retries[app] = (failures, pending, generation);
    }

    /// <summary>A triage of <paramref name="app"/> worked: its failures are forgotten and a retry still pending is cancelled. Called with the gate held.</summary>
    private void ClearRetries(string app)
    {
        if (retries.Remove(app, out var state))
        {
            state.Pending?.Dispose();
        }
    }

    /// <summary>The hour is up: queue the triage again, which reads only the notes still unsorted.</summary>
    private void RetryDue(string app, int generation)
    {
        try
        {
            lock (gate)
            {
                if (!retries.TryGetValue(app, out var state) || state.Pending is null || state.Generation != generation)
                {
                    return;
                }

                state.Pending.Dispose();
                retries[app] = (state.Failures, null, 0);
                QueueTriage(app);
                StartReady();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"kit: retrying {app}'s triage threw {e.GetType().Name}");
        }
    }

    /// <summary>The bundle work item <paramref name="slug"/> of <paramref name="app"/> was last given by a triage; null when none.</summary>
    public ContextBundle? Bundle(string app, string slug)
    {
        lock (gate)
        {
            return bundles.GetValueOrDefault((app, slug));
        }
    }

    /// <summary>
    /// Run <paramref name="runId"/> ended. A triage that worked marks its notes triaged and queues another, which
    /// reads any notes left for a later run; one that failed stops its item. A run the pipeline did not start is
    /// ignored. A run that never reports holds its project, as it holds the pool's, until the pool counts its runner
    /// lost (<see cref="RunnerPool.Lease"/>, BEH-ORCH-14) and ends it here as failed.
    /// <paramref name="reported"/> are the bundles a triage run says it pushed: each becomes a work item queued for
    /// the stage after triage (review when it is flagged), or a stopped one saying why it could not be used.
    /// </summary>
    /// <paramref name="failure"/> is where a failed run stopped, as its runner reported it ("claude exit 1"), or
    /// <see cref="RunnerPool.LostFailure"/>; a block names it (BEH-ORCH-19).
    public void RunEnded(string runId, bool succeeded, IReadOnlyList<ReportedBundle>? reported = null, string? failure = null)
    {
        (int Index, WorkItem Item, ContextBundle Bundle, string RepoAt)? built = null;

        // BEH-ORCH-21: a run that ended on the usage limit did no work and says nothing about it. Runs wait for the reset,
        // whoever started this one (the limit is the account's), and its work item waits to run the same step again.
        var limited = succeeded ? null : UsageLimit.ResetOf(failure);
        lock (gate)
        {
            if (started.TryGetValue(runId, out var whose))
            {
                var of = items[whose.Index];
                var key = (of.Project, of.Stage == PipelineStage.Triage ? "triage" : of.Slug);
                var ends = limited is null ? 0 : limitEnds.GetValueOrDefault(key) + 1;
                if (ends > MaxLimitEnds)
                {
                    // Neither a pause nor a free run: it spends a try through the ordinary path, and the count starts again.
                    Console.Error.WriteLine($"kit: {of.Project} {of.Slug} met the usage limit {ends} runs in a row; counted as a failure");
                    limited = null;
                    ends = 0;
                }

                if (ends == 0)
                {
                    limitEnds.Remove(key);
                }
                else
                {
                    limitEnds[key] = ends;
                }
            }

            if (limited is { } reset)
            {
                Pause(reset);
            }

            if (!started.Remove(runId, out var run))
            {
                return;
            }

            var item = items[run.Index];
            if (item.Stage == PipelineStage.Merge)
            {
                // BEH-ORCH-11, slice 7b: a conflict-resolution run. It reports no bundle; its success is the run's. A
                // built item again, so the next merge look reads its pull request, waits for the checks on the new head
                // and merges. The pull request is already open, so none is opened here.
                // claude-code-bot#151: or a fix run of a red head, which ends the same way: built again, tested at its new head.
                var key = (item.Project, item.Slug);
                var wasFix = fixing.Remove(key);
                uncount.Remove(key, out var undo);
                if (limited is not null)
                {
                    // BEH-ORCH-21: built again, with the run it was counted given back, so the look after the reset starts it again.
                    undo?.Invoke();
                    Set(run.Index, item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done });
                }
                else
                {
                    Set(run.Index, succeeded
                        ? item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done }
                        : Stop(item, wasFix ? "the fix run failed" : "the conflict-resolution run failed"));
                }
            }
            else if (item.Stage == PipelineStage.Test)
            {
                // BEH-ORCH-12: a test run of the pull request's head commit. It reports no bundle; its success is the run's. A
                // pass is remembered for that commit and the item is built again, so the next merge look merges exactly it.
                var key = (item.Project, item.Slug);
                testing.Remove(key, out var sha);

                // BEH-ORCH-18: a train's test run. A pass lets the next look merge its riders; a fail stops no ticket, it sends
                // every rider the single way, where each is tested alone. Either way the lead is a built ticket again.
                if (trains.FirstOrDefault(t => t.Value.Lead == key && t.Value.Sha == sha && !t.Value.Passed) is { Value: { } ridden } entry)
                {
                    if (succeeded)
                    {
                        trains[entry.Key] = ridden with { Passed = true };
                    }
                    else
                    {
                        trains.Remove(entry.Key);
                        // BEH-ORCH-19: a lost run said nothing about the riders, so they may ride the next train. Nor did
                        // one that ended on the usage limit (BEH-ORCH-21).
                        if (failure != RunnerPool.LostFailure && limited is null)
                        {
                            offTrain.UnionWith(ridden.Riders.Select(r => r.Key));
                        }
                    }

                    Set(run.Index, item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done });
                }
                else if (succeeded && sha is not null)
                {
                    tested[key] = sha;
                    tries.Remove(key);
                    failedAt.Remove(key);
                    Set(run.Index, item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done });
                }
                else if (limited is not null)
                {
                    // BEH-ORCH-21: no verdict, and no lost run counted: built again, and the merge look after the reset tests it.
                    Set(run.Index, item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done });
                }
                else if (failure == RunnerPool.LostFailure)
                {
                    // BEH-ORCH-19: a lost test run says nothing about the tests, so the ticket is built again and the next look
                    // tests it, up to RunRetries times in a row; a runner lost every time must not cost a test run for ever.
                    var lost = tries.GetValueOrDefault(key) + 1;
                    tries[key] = lost;
                    Set(run.Index, lost <= RunRetries
                        ? item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done }
                        : Stop(item with { Stage = PipelineStage.Implement }, $"the test run was lost, {lost} runs in a row"));
                    if (lost > RunRetries)
                    {
                        tries.Remove(key);
                    }
                }
                else if (sha is not null && jobs?.Contains(PipelineStage.Merge) == true && failure is { } step && step.StartsWith(RedVerdict, StringComparison.Ordinal))
                {
                    // claude-code-bot#151: a red head is not a decision. The ticket stays built and the next merge look starts a
                    // fix run at this head (MergeOneAsync), as a conflict starts a resolve run, rather than stopping here. Only a
                    // run that reached its verdict and did not pass says the tests are red: one that ran out of time or crashed
                    // says nothing about the code, and still stops as before.
                    failedAt[key] = sha;
                    Set(run.Index, item with { Stage = PipelineStage.Implement, Status = WorkItemStatus.Done });
                }
                else
                {
                    Set(run.Index, Stop(item, $"the project's tests failed at {(sha is null ? "its head commit" : sha.Length > 7 ? sha[..7] : sha)}"));
                }
            }
            else if (limited is not null)
            {
                // BEH-ORCH-21: no try is spent. A ticket waits to run the same stage again; a triage stops, and another is
                // queued that reads the same notes, which this one never marked sorted.
                if (item.Stage == PipelineStage.Triage)
                {
                    Set(run.Index, Stop(item, "the triage run met the usage limit"));
                    QueueTriage(item.Project);
                }
                else
                {
                    Set(run.Index, item with { Status = WorkItemStatus.Queued });
                }
            }
            else if (item.Stage != PipelineStage.Triage)
            {
                Set(run.Index, Ended(item, run.Given!, succeeded, reported, failure));

                // Built, whether straight from its build run or after a review of it: its branch becomes a pull request.
                if (items[run.Index] is { Stage: PipelineStage.Implement, Status: WorkItemStatus.Done } done)
                {
                    built = (run.Index, done, bundles[(done.Project, done.Slug)], run.RepoAt);
                }
            }
            else if (!succeeded)
            {
                Set(run.Index, Stop(item, "the triage run failed"));
                TriageFailed(item.Project);
            }
            else
            {
                var usable = 0;
                var took = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in reported ?? [])
                {
                    if (Took(item.Project, b))
                    {
                        usable++;
                        took.Add(b.Slug);
                    }
                }

                // Every note goes in a bundle, so a triage with none usable sorted nothing: its notes are read again by
                // the next note's triage, as a failed run's are, rather than being dropped.
                if (usable == 0)
                {
                    Set(run.Index, Stop(item, "the triage reported no usable bundle"));
                }
                else
                {
                    Set(run.Index, item with { Status = WorkItemStatus.Done });
                    SayUnchanged(item.Project, run.Notes, took);
                    MarkSorted(item.Project, run.Notes);
                    ClearRetries(item.Project);

                    // Always queued, so nothing is read here, outside StartReady's guard: a triage with no notes left is Done at once.
                    QueueTriage(item.Project);
                }
            }

            StartReady();
            if (QueueScheduled(items[run.Index].Project))
            {
                StartReady();
            }
        }

        // Outside the lock: opening it is a request to GitHub, and the pipeline must not wait on one.
        if (built is { } pr)
        {
            _ = OpenPullRequestAsync(pr.Index, pr.Item, pr.Bundle, pr.RepoAt);
        }
    }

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

    /// <summary>
    /// A design or review run of <paramref name="item"/> ended: it must report its own bundle back, changed, and that
    /// bundle moves the item on. Bundles it reports for other work items are not its business.
    /// </summary>
    private WorkItem Ended(WorkItem item, ContextBundle given, bool succeeded, IReadOnlyList<ReportedBundle>? reported, string? failure = null)
    {
        var stage = item.Stage.ToString().ToLowerInvariant();
        if (!succeeded)
        {
            return TryAgain(item, $"the {stage} run failed", failure);
        }

        var own = reported?.FirstOrDefault(b => b.Slug == item.Slug);
        if (own is null)
        {
            return TryAgain(item, $"the {stage} run reported no bundle for its work item");
        }

        var parsed = own.Text is null ? null : ContextBundle.Parse(own.Text);
        if (parsed is null)
        {
            return Stop(item, "its bundle was too large for the runner to report");
        }

        if (parsed.Bundle is not { } bundle)
        {
            return Stop(item, $"{TriageStage.MalformedPrefix}{parsed.Error}");
        }

        if (bundle.Slug != item.Slug)
        {
            return Stop(item, $"its bundle names work item \"{bundle.Slug}\"");
        }

        // A branch the run checked out and left alone is reported as it was: a stage that changed nothing did nothing.
        if (bundle.Render() == given.Render())
        {
            return TryAgain(item, $"the {stage} run left the bundle unchanged");
        }

        // A spec that only flagged itself would reach build after its review with nothing planned.
        if (item.Stage == PipelineStage.Design && !bundle.Context.Contains(DesignStage.TestPlanHeading, StringComparison.Ordinal))
        {
            return Stop(item, "the design run wrote no test plan");
        }

        // A build that does not say what it built cannot be told from one that only flagged itself. A review of a build
        // is held to it too, or a revision that dropped the list would still open a pull request.
        if ((item.Stage == PipelineStage.Implement || item.ReviewedStage == PipelineStage.Implement)
            && !bundle.Context.Contains(ImplementStage.BuiltHeading, StringComparison.Ordinal))
        {
            return Stop(item, $"the {stage} run left no list of what was built");
        }

        // claude-code-bot#151: a flag this run raised or rewrote has not been reviewed, whatever Review line an earlier
        // stage's review left in the bundle. kit#964's implement stopped before any code with a high flag, kept the design
        // review's "Review: revised" line, and so went straight to a pull request holding only its bundle.
        if (item.Stage != PipelineStage.Review && bundle.Flag is { } raised && bundle.Review is not null
            && !string.Equals(raised.Trim(), given.Flag?.Trim(), StringComparison.Ordinal))
        {
            bundle = bundle with { Review = null };
        }

        bundles[(item.Project, item.Slug)] = bundle;
        tries.Remove((item.Project, item.Slug));
        return Orchestrator.Advance(item, new StageResult(item.Stage, true, bundle, null));
    }

    /// <summary>
    /// BEH-ORCH-19: a run of <paramref name="item"/> failed, was lost or changed nothing. With tries left it is queued at
    /// the same stage again (a job's next look, or StartReady, takes it); without, it is stopped saying why, where the
    /// last run stopped and how many runs were tried.
    /// </summary>
    private WorkItem TryAgain(WorkItem item, string because, string? failure = null)
    {
        var key = (item.Project, item.Slug);
        var tried = tries.GetValueOrDefault(key) + 1;
        if (tried <= runRetries)
        {
            tries[key] = tried;
            Console.Error.WriteLine($"kit: pipeline retries {item.Project} {item.Slug} ({tried} of {runRetries}): {because}{(failure is null ? "" : $" ({failure})")}");
            return item with { Status = WorkItemStatus.Queued };
        }

        tries.Remove(key);
        var why = failure is null ? because : $"{because} ({failure})";
        return Stop(item, tried > 1 ? $"{why}, {tried} runs in a row" : why);
    }

    /// <summary>An item a job owns the stage of and has not taken yet: queued, but not for <see cref="StartReady"/> to start.</summary>
    private bool IsWaiting(WorkItem item) => item.Status == WorkItemStatus.Queued && jobs?.Contains(item.Stage) == true;

    /// <summary>
    /// BEH-ORCH-11, slices 4 and 5: one look of the job for <paramref name="stage"/> (Design: <c>ready</c>
    /// tickets, the design job; Implement: <c>planned</c> tickets, the implement job). With that stage's switch off, nothing happens. Per project with a ticket waiting at that
    /// stage, and no run in flight, takes the one with the lowest priority number (oldest first among equals) and starts
    /// its run. One ticket at a time per project, and a project with nothing waiting makes no model call. A ticket that
    /// cannot start (no repo, no bundle) is stopped with why, and the next one is taken.
    /// </summary>
    public void JobTick(PipelineStage stage)
    {
        if (jobs?.Contains(stage) != true)
        {
            return;
        }

        lock (gate)
        {
            // BEH-ORCH-21: nothing starts while the usage limit holds.
            if (Holding())
            {
                return;
            }

            // A project the merge job is waiting on for a test or resolve run starts nothing new (mergeWants).
            foreach (var app in items.Where(i => i.Stage == stage && IsWaiting(i)).Select(i => i.Project).Distinct(StringComparer.Ordinal).Where(app => !mergeWants.Contains(app)).ToList())
            {
                RefreshPriorities(app);
                // Begin returns Running or Stopped, never Queued, so each pass takes a ticket off the waiting list.
                while (!items.Any(i => i.Project == app && i.Status == WorkItemStatus.Running))
                {
                    var next = items
                        .Select((item, index) => (Item: item, Index: index))
                        .Where(x => x.Item.Project == app && x.Item.Stage == stage && IsWaiting(x.Item))
                        .OrderBy(x => priorities.GetValueOrDefault((x.Item.Project, x.Item.Slug), DefaultPriority))
                        .ThenBy(x => x.Index)
                        .Cast<(WorkItem Item, int Index)?>()
                        .FirstOrDefault();
                    if (next is not { } taken)
                    {
                        break;
                    }

                    try
                    {
                        Set(taken.Index, Begin(taken.Index, taken.Item));
                    }
                    catch (Exception e)
                    {
                        Set(taken.Index, Stop(taken.Item, $"the project could not be read ({e.GetType().Name})"));
                    }
                }
            }

            StartReady();
        }
    }

    /// <summary>
    /// <c>BEH-ORCH-4</c>: <paramref name="app"/>'s schedule changed (a card was added to it): with
    /// <c>KIT_PIPELINE_SCHEDULED=on</c>, queue its first unstarted scheduled card at spec. Otherwise nothing happens.
    /// </summary>
    public void ScheduleChanged(string app)
    {
        if (!scheduled || !On(app))
        {
            return;
        }

        lock (gate)
        {
            if (QueueScheduled(app))
            {
                StartReady();
            }
        }
    }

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

    /// <summary>
    /// <c>BEH-ORCH-4</c>: with the switch on, no triage queued for <paramref name="app"/> and no scheduled card of it
    /// unfinished, queue the first scheduled pending card that has no work item yet straight at spec, with a bundle
    /// written from the card itself. A card whose bundle cannot be made is queued stopped, saying why, so it is not
    /// tried again. True when an item was added.
    /// </summary>
    private bool QueueScheduled(string app)
    {
        if (!scheduled
            || !On(app)
            || items.Any(i => i.Project == app && i.Stage == PipelineStage.Triage && i.Status == WorkItemStatus.Queued)
            || items.Any(i => i.Project == app && scheduledSlugs.Contains((app, i.Slug)) && i.Status is WorkItemStatus.Queued or WorkItemStatus.Running))
        {
            return false;
        }

        try
        {
            var behaviours = new CorpusParser().Parse(corpora.Read(app), corpora.RelativePath(app));
            foreach (var id in Schedule.Parse(corpora.ReadScheduleText(app)))
            {
                var card = behaviours.FirstOrDefault(b => b.Id == id);
                // A paused card stays on the Backlog and is not built (BEH-BOARD-16), even when it is scheduled.
                if (card is not { Pending: true, Paused: false })
                {
                    continue;
                }

                // BEH-TICKET-13: a card whose ticket waits on a dependency is not woken; the next scheduled card is looked at.
                if (WaitingOn(app, id).Count > 0)
                {
                    continue;
                }

                var slug = SlugOf(id);

                // BEH-TICKET-13: a triage made this ticket with dependencies, now met, so its own bundle goes on to spec.
                var waiting = items.FindIndex(i => i.Project == app && i.Slug == slug && i.Stage == PipelineStage.Triage && i.Status == WorkItemStatus.Done);
                if (waiting >= 0 && bundles.TryGetValue((app, slug), out var triaged))
                {
                    var released = Orchestrator.Advance(items[waiting] with { Status = WorkItemStatus.Running }, new StageResult(PipelineStage.Triage, true, triaged, null));
                    items[waiting] = released;
                    Persist(released);
                    return true;
                }

                if (items.Any(i => i.Project == app && i.Slug == slug))
                {
                    continue;
                }

                QueueCard(app, card, behaviours, "the scheduled card");
                return true;
            }
        }
        catch (Exception e)
        {
            // Not read means not queued: the next note, schedule change or run's end looks again.
            Console.Error.WriteLine($"kit: pipeline could not read the schedule of {app} ({e.GetType().Name})");
        }

        return false;
    }

    /// <summary>
    /// Queues <paramref name="card"/> straight at spec with a bundle written from the card itself, as a ticket Kit made
    /// (BEH-ORCH-4, BEH-TICKET-11): <paramref name="what"/> names where it came from, in the bundle and in a stop. A card whose
    /// bundle cannot be made is queued stopped, saying why, so it is not tried again. Returns the slug. Called with the gate held.
    /// </summary>
    private string QueueCard(string app, IBehaviour card, IReadOnlyList<IBehaviour> behaviours, string what)
    {
        var slug = SlugOf(card.Id);
        var contracts = card.Steps.Where(s => s.Kind == "contract").Select(s => s.Text.Trim()).Where(t => t.Length > 0).ToList();
        var context = contracts.Count == 0
            ? $"Kit made this bundle from {what} {card.Id}, which has no contract lines yet."
            : $"Kit made this bundle from {what} {card.Id}. Its contracts:\n" + string.Join('\n', contracts.Select(c => "- " + c));
        var notes = card.Source.Ref is { Length: > 0 } r && r == r.Trim() && !r.Contains('\n') ? [r] : new List<string>();
        var bundle = new ContextBundle(card.Title, slug, [card.Id], notes, [], context);

        // Marked as a card Kit made itself, so the design stage creates the branch no triage made (DesignStage.BuildTask).
        scheduledSlugs.Add((app, slug));
        if (bundle.Check() is { } why)
        {
            Add(Stop(new WorkItem(app, slug, PipelineStage.Design, WorkItemStatus.Queued), $"{what}'s bundle is not valid: {why}"));
        }
        else
        {
            bundles[(app, slug)] = bundle;
            SetPriority(app, slug, bundle, behaviours);
            Add(new WorkItem(app, slug, PipelineStage.Design, WorkItemStatus.Queued));
        }

        return slug;
    }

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

    /// <summary>
    /// BEH-TICKET-11 (kit#932): for each project whose spec has a <c># kit:drive on</c> line and that has nothing in flight
    /// (no item queued or running, and no built pull request still waiting to merge), queues the next card toward its goal
    /// and says so on the ticket. The goal is the first open epic, as BEH-NARR-1 reads it: in file order, the first whose
    /// title does not park it "out of scope" with a pending card beneath its features, at any depth. The next card is that
    /// epic's pending, unpaused card that is his to build (not denied, in review or a proposal: <see cref="Drivable"/>) with the best priority (1 first, none counting as 3), then file order, that the
    /// pipeline holds no item for and whose ticket, if it has one, is not blocked, built, merged or stopped and has no bundle
    /// (a ticket with a bundle is already the pipeline's). That covers the tickets BEH-TICKET-9 migrated, which have none.
    /// One card per project per call, so a project moves one ticket at a time. A project with no line, or whose spec or
    /// tickets cannot be read, is left as it is. Returns the cards queued, as (project, card id).
    /// </summary>
    public IReadOnlyList<(string App, string Card)> DriveTick()
    {
        var queued = new List<(string App, string Card)>();
        lock (gate)
        {
            IEnumerable<string> apps;
            try
            {
                apps = corpora.Corpora().Where(On).ToList();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"kit: listing the projects for the goal driver threw {e.GetType().Name}");
                return queued;
            }

            foreach (var app in apps)
            {
                try
                {
                    if (!DriveDirective.Read(corpora.ReadText(app)) || Busy(app))
                    {
                        continue;
                    }

                    var corpus = new CorpusParser().ParseCorpus(corpora.Read(app), corpora.RelativePath(app));
                    if (Goal(corpus) is not { } goal)
                    {
                        continue;
                    }

                    // A card is taken when any ticket or item of the app lists it, whatever its slug (triage names tickets
                    // freely), merged ones included, so a card whose pending line outlived its merge is not built twice. The
                    // one exception is the bundle-less, unblocked ticket BEH-TICKET-9 migrated under the card's own slug.
                    var tickets = ticketStore.Read(app);
                    var held = tickets
                        .Where(t => !(t.Slug == SlugOf(t.Cards.FirstOrDefault() ?? "") && t.Cards.Count == 1 && t.BlockedBecause is null && t.Bundle is null
                            && t.State is TicketState.New or TicketState.Ready or TicketState.Planned
                            && !items.Any(i => i.Project == app && i.Slug == t.Slug)))
                        .SelectMany(t => t.Cards)
                        .Concat(items.Where(i => i.Project == app).SelectMany(i => bundles.GetValueOrDefault((app, i.Slug))?.Cards ?? []))
                        .ToHashSet(StringComparer.Ordinal);
                    var next = goal.Cards
                        .Select((card, order) => (card, order))
                        .Where(c => !held.Contains(c.card.Id) && !items.Any(i => i.Project == app && i.Slug == SlugOf(c.card.Id)))
                        // BEH-TICKET-13: a card whose ticket waits on an unmet dependency is skipped; the next by priority is taken.
                        .Where(c => WaitingOn(app, c.card.Id).Count == 0)
                        .OrderBy(c => Math.Min(c.card.Priority ?? DefaultPriority, 4))
                        .ThenBy(c => c.order)
                        .Select(c => c.card)
                        .FirstOrDefault();
                    if (next is null)
                    {
                        continue;
                    }

                    var slug = QueueCard(app, next, corpus.Behaviours, $"the next card toward the goal {goal.Epic.Id}");
                    if (items.LastOrDefault(i => i.Project == app && i.Slug == slug) is not { Status: WorkItemStatus.Queued })
                    {
                        continue; // queued stopped (its bundle was not valid): the stop's own comment says why
                    }

                    queued.Add((app, next.Id));
                    try
                    {
                        ticketStore.Comment(new TicketComment(app, slug, KitAuthor, $"Kit picked this up as the next card toward the goal {goal.Epic.Id} \"{goal.Epic.Title}\", with nothing else in flight. Reply to stop or redirect it.", Now));
                    }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine($"kit: commenting on the ticket {app} {slug} threw {e.GetType().Name}");
                    }
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"kit: the goal driver could not read {app} ({e.GetType().Name})");
                }
            }

            if (queued.Count > 0)
            {
                StartReady();
            }
        }

        return queued;
    }

    // BEH-TICKET-11: busy is counted across every app whose spec names the same repo (kit and kit-ui share kit@dev), since
    // their pull requests land on one branch. In flight is an item queued or running at any stage, or a built pull request not
    // yet merged (its test or merge is still to come), so the driver never stacks a second pull request on one not landed.
    // A ticket Kit made itself that a RUN blocked (Retryable: a failed or lost run, a conflict) also holds the driver, so a
    // broken runner or environment stops at one blocked card instead of draining the epic one card per tick; a block that
    // is a decision for him does not. Reads the specs: called inside DriveTick's try.
    private bool Busy(string app)
    {
        var repo = RepoDirective.Read(corpora.ReadText(app)).Repo;
        var siblings = items.Select(i => i.Project).Distinct(StringComparer.Ordinal)
            .Where(p => p == app || (repo is not null && RepoDirective.Read(corpora.ReadText(p)).Repo == repo))
            .ToHashSet(StringComparer.Ordinal);
        return items.Any(i => siblings.Contains(i.Project) && !i.Merged
            && (i.Status is WorkItemStatus.Queued or WorkItemStatus.Running
                || (i.Status == WorkItemStatus.Done && i.Stage is PipelineStage.Implement or PipelineStage.Test or PipelineStage.Merge)
                || (i.Status == WorkItemStatus.Stopped && scheduledSlugs.Contains((i.Project, i.Slug)) && Retryable(i.StoppedBecause))));
    }

    /// <summary>BEH-NARR-1: the first open epic of <paramref name="corpus"/> and its pending, unpaused cards in file order; null when none is open.</summary>
    public static (IEpic Epic, IReadOnlyList<IBehaviour> Cards)? Goal(IParsedCorpus corpus)
    {
        foreach (var epic in corpus.Epics)
        {
            if (epic.Title.Contains("out of scope", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The features in the epic and every feature beneath them; the parser refuses loops, `seen` keeps a diamond to one visit.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var walk = new Queue<string>(corpus.Features.Where(f => f.Epics.Any(e => e.Id == epic.Id)).Select(f => f.Id));
            while (walk.TryDequeue(out var id))
            {
                if (seen.Add(id))
                {
                    foreach (var child in corpus.Features.Where(f => f.In.Any(p => p.Id == id)))
                    {
                        walk.Enqueue(child.Id);
                    }
                }
            }

            var under = corpus.Behaviours.Where(b => b.In.Any(p => seen.Contains(p.Id))).ToList();
            if (under.Any(b => b.Pending))
            {
                return (epic, under.Where(b => b is { Pending: true, Paused: false } && Drivable(b)).ToList());
            }
        }

        return null;
    }

    // BEH-TICKET-11: a card the driver may start is one he has not turned away or been asked about: not denied, not waiting
    // in review, and not a proposal (inferred and unreviewed, the Proposed column), which is his to approve before it is built.
    private static bool Drivable(IBehaviour card) =>
        card.Review.State is not ("denied" or "requested")
        && !(card.Source.Origin == "inferred" && card.Review.State == "unreviewed");

    /// <summary>The work-item slug of card <paramref name="id"/>: lower-case words joined by hyphens (<c>BEH-ORCH-4</c> is <c>beh-orch-4</c>).</summary>
    private static string SlugOf(string id) =>
        System.Text.RegularExpressions.Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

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

    private static WorkItem Stop(WorkItem item, string because)
    {
        Console.Error.WriteLine($"kit: pipeline stopped {item.Project} {item.Slug}: {because}");
        return item with { Status = WorkItemStatus.Stopped, StoppedBecause = because };
    }
}
