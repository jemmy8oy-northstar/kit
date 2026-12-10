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
public sealed partial class Pipeline(ICorpusDirectory corpora, RunnerPool pool, IAgentRunStore runs, StageModelSettings models, string owner = ISessionStore.Operator, TimeProvider? clock = null, IReadOnlySet<string>? projects = null, IPullRequestOpener? pulls = null, StageTurnSettings? turns = null, bool scheduled = false, ITriagedNoteStore? sorted = null, IPullRequestMerger? merger = null, bool merge = false, ITicketStore? tickets = null, IReadOnlySet<PipelineStage>? jobs = null, int runRetries = 0)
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

    private static WorkItem Stop(WorkItem item, string because)
    {
        Console.Error.WriteLine($"kit: pipeline stopped {item.Project} {item.Slug}: {because}");
        return item with { Status = WorkItemStatus.Stopped, StoppedBecause = because };
    }
}
