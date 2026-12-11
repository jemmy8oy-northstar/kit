using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;
using Balenthiran.Kit.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-3</c> wiring slice 1: with <c>KIT_PIPELINE=on</c> a note left in Kit queues a triage run
/// (BEH-ORCH-1) on the runner pool, and the run's end lets the next start. Driven as he drives it: notes go through
/// the router, runs are claimed and reported through <see cref="RunnerPoolRoutes"/> as a runner pod does.
/// </summary>
public class PipelineTests
{
    private const string PoolToken = "pool-secret";

    private const string Corpus = """
        # kit:repo someone/demo@dev

        behaviour BEH-A "A user sees the list"
          actor engineer

        behaviour BEH-B "A user adds an item"
          actor engineer
        """;

    private sealed class Rig : IDisposable
    {
        private readonly string root;
        private readonly bool owned;

        public Rig(string corpus = Corpus, bool on = true, IReadOnlySet<string>? projects = null, bool canOpenPulls = true, StageTurnSettings? turns = null, bool scheduled = false, string? schedule = null, ITriagedNoteStore? sorted = null, string? root = null, bool merge = false, TimeProvider? clock = null, ITicketStore? tickets = null, bool planJob = false, bool buildJob = false, bool mergeJob = false, IPullRequestMerger? merger = null, int runRetries = 0, MemoryAgentRunStore? store = null)
        {
            owned = root is null;
            Tickets = tickets ?? new MemoryTicketStore();
            this.root = root ?? Directory.CreateTempSubdirectory("kit-pipeline-").FullName;
            root = this.root;
            Sorted = sorted ?? new MemoryTriagedNoteStore();
            File.WriteAllText(Path.Combine(root, "demo.beh"), corpus);
            if (schedule is not null)
            {
                File.WriteAllText(Path.Combine(root, "demo.schedule"), schedule);
            }

            Store = store ?? new MemoryAgentRunStore();
            Pool = new RunnerPool(Store, clock);
            var corpora = new CorpusDirectory(root, root);
            var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
            Pipeline = on ? new Pipeline(corpora, Pool, Store, Models, clock: clock, projects: projects, pulls: canOpenPulls ? Pulls : null, turns: turns, scheduled: scheduled, sorted: Sorted, merger: merger ?? Merges, merge: merge, tickets: Tickets, jobs: Jobs(planJob, buildJob, mergeJob), runRetries: runRetries) : null;
            // One fixed minute: every note shares its date, as notes left in the same minute do, so a ref alone cannot tell them apart.
            Router = new KitRouter(corpora, viewer, new UiBundle(Path.Combine(root, "no-bundle")), null, clock: new Clock(), runStore: Store, runLauncher: Pool, runnerPool: Pool, pipeline: Pipeline);
            Routes = new RunnerPoolRoutes(Pool, Store, PoolToken, TimeSpan.Zero, clock: clock, pipeline: Pipeline);
        }

        public string Root => root;

        public MemoryAgentRunStore Store { get; }

        public ITriagedNoteStore Sorted { get; }

        public ITicketStore Tickets { get; }

        public Opener Pulls { get; } = new();

        public Merger Merges { get; } = new();

        public RunnerPool Pool { get; }

        public Pipeline? Pipeline { get; }

        public KitRouter Router { get; }

        public RunnerPoolRoutes Routes { get; }

        public string NotesFile => Path.Combine(root, "demo.notes.md");

        public void Note(string text, string kind = "note", string? behaviour = null)
        {
            var r = Router.Route("POST", "/api/projects/demo/notes", body: behaviour is null ? Json(new { text, kind }) : Json(new { text, kind, behaviour }));
            Assert.Equal(200, r.Status);
        }

        public PoolClaim? Claim()
        {
            var r = Routes.ClaimAsync(PoolToken).GetAwaiter().GetResult();
            return r.Status == 204 ? null : Assert.IsType<PoolClaim>(r.Body);
        }

        private int finished;

        // A finished triage reports one bundle, as every triage of at least one note does.
        public void Finish(PoolClaim claim, string status = "finished")
        {
            var slug = $"work-{++finished}";
            var body = status == "finished" ? Json(new { status, bundles = new[] { new { slug, text = BundleText(slug) } } }) : Json(new { status });
            Assert.Equal(200, Routes.Finished(claim.Token, body).Status);
        }

        public KitResponse FinishWith(PoolClaim claim, params object[] bundles) =>
            Routes.Finished(claim.Token, Json(new { status = "finished", bundles }));

        // Kit restarting: the same files and the same triaged-notes store, but a new pool, run store and pipeline,
        // so everything kept in memory is gone. Disposing the restarted rig leaves the files to this one. Tickets
        // are kept only when asked for (BEH-ORCH-11), so the BEH-ORCH-8 restarts above them are as they were; so are
        // the runs, which Kit keeps in its database (claude-code-bot#151).
        public Rig Restart(ITriagedNoteStore? sorted = null, ITicketStore? tickets = null, bool planJob = false, bool buildJob = false, MemoryAgentRunStore? store = null) => new(sorted: sorted ?? Sorted, root: root, tickets: tickets, planJob: planJob, buildJob: buildJob, store: store);

        // The stages a job owns, from the switches (BEH-ORCH-11).
        private static IReadOnlySet<PipelineStage> Jobs(bool plan, bool build, bool mergeJob) =>
            new[] { (plan, PipelineStage.Design), (build, PipelineStage.Implement), (mergeJob, PipelineStage.Merge) }.Where(j => j.Item1).Select(j => j.Item2).ToHashSet();

        // His edit of the spec between two looks of the pipeline (BEH-ORCH-11, slice 6).
        public void SetCorpus(string corpus) => File.WriteAllText(Path.Combine(root, "demo.beh"), corpus);

        // A second project, with the same repo as the first (BEH-ORCH-11: a job takes one ticket per project).
        public void AddProject(string name) => File.WriteAllText(Path.Combine(root, name + ".beh"), Corpus);

        public void Dispose()
        {
            if (owned)
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // Records each pull request asked for and answers with Answer: a page, or GitHub's reason for none.
    private sealed class Opener : IPullRequestOpener
    {
        public List<(string Head, string Base, string Title, string Body, string? Repository)> Asked { get; } = [];

        public PullRequestResult Answer { get; set; } = new() { Opened = true, Number = 7, Url = "https://github.com/someone/demo/pull/7" };

        public Task<IPullRequestResult> OpenAsync(string head, string baseBranch, string title, string body, string? repository = null, CancellationToken cancellationToken = default)
        {
            Asked.Add((head, baseBranch, title, body, repository));
            return Task.FromResult<IPullRequestResult>(Answer);
        }
    }

    // Records each pull request asked to be merged and answers with Answer (BEH-ORCH-10); OnAsk runs once, during the first ask.
    private sealed class Merger : IPullRequestMerger
    {
        public List<string> Asked { get; } = [];

        public IPullRequestMerge Answer { get; set; } = new PullRequestMerge { Merged = true };

        public Func<Task>? OnAsk { get; set; }

        // Whether each ask brought the branch up to date first (BEH-ORCH-11, slice 7).
        public List<bool> UpdateFirst { get; } = [];

        // The answer for a pull request, when it is not the default one.
        public Dictionary<string, IPullRequestMerge> AnswerFor { get; } = [];

        // The commit each ask said a Kit test run had passed at (BEH-ORCH-12), null when none had.
        public List<string?> TestedSha { get; } = [];

        public async Task<IPullRequestMerge> MergeIfGreenAsync(string pullRequestUrl, string? repository, CancellationToken cancellationToken, bool updateFirst = false, string? testedSha = null)
        {
            Asked.Add(pullRequestUrl);
            UpdateFirst.Add(updateFirst);
            TestedSha.Add(testedSha);
            if (AnswerFor.TryGetValue(pullRequestUrl, out var own))
            {
                return own;
            }

            var answer = Answer;
            if (OnAsk is { } during)
            {
                OnAsk = null;
                Answer = new PullRequestMerge { Merged = true };
                await during();
            }

            return answer;
        }
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 5, 12, 30, 0, TimeSpan.Zero);
    }

    // A clock whose timers fire only when the test moves it on, so a retry's hour costs no wait.
    private sealed class Ticking : TimeProvider
    {
        private readonly List<Tick> ticks = [];
        private DateTimeOffset now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);

        public int Pending
        {
            get
            {
                lock (ticks)
                {
                    return ticks.Count(t => !t.Disposed);
                }
            }
        }

        public override DateTimeOffset GetUtcNow() => now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var tick = new Tick(callback, state, now + dueTime);
            lock (ticks)
            {
                ticks.Add(tick);
            }

            return tick;
        }

        public void Advance(TimeSpan by)
        {
            now += by;
            List<Tick> due;
            lock (ticks)
            {
                due = ticks.Where(t => !t.Disposed && t.Due <= now).ToList();
            }

            foreach (var t in due)
            {
                t.Callback(t.State);
            }
        }

        private sealed class Tick(TimerCallback callback, object? state, DateTimeOffset due) : ITimer
        {
            public TimerCallback Callback { get; } = callback;

            public object? State { get; } = state;

            public DateTimeOffset Due { get; } = due;

            public bool Disposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period) => false;

            public void Dispose() => Disposed = true;

            public ValueTask DisposeAsync()
            {
                Disposed = true;
                return ValueTask.CompletedTask;
            }
        }
    }

    private static readonly StageModelSettings Models = new("claude-haiku-5-5", "claude-opus-5-5", "claude-haiku-5-5", "claude-haiku-5-5");

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void A_note_queues_a_triage_run_of_the_projects_notes_on_the_repo_its_spec_names()
    {
        using var rig = new Rig();

        rig.Note("the list should sort by date");

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("someone/demo", claim.Repo);
        Assert.Equal("dev", claim.BaseBranch);
        Assert.Equal("claude-haiku-5-5", claim.Model);
        Assert.Contains("You are the triage stage for project \"demo\"", claim.Task);
        Assert.Contains("the list should sort by date", claim.Task);
        Assert.Contains("- BEH-A: A user sees the list", claim.Task);
        Assert.Contains("- BEH-B: A user adds an item", claim.Task);
        var item = Assert.Single(rig.Pipeline!.Items());
        Assert.Equal((PipelineStage.Triage, WorkItemStatus.Running), (item.Stage, item.Status));
    }

    [Fact]
    public void A_run_whose_runner_never_reports_fails_as_lost_after_the_lease_and_frees_its_project()
    {
        // BEH-ORCH-14: his 2026-11-16 22:56Z and 22:58Z notes waited until a restart at 07:30Z the next day.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        var lost = Assert.IsType<PoolClaim>(rig.Claim());

        clock.Advance(RunnerPool.Lease - TimeSpan.FromMinutes(1));
        Assert.Null(rig.Claim());
        Assert.Equal(AgentRunStatus.Running, rig.Store.List().Single(r => r.Id == lost.Id).Status);

        clock.Advance(TimeSpan.FromMinutes(2));
        rig.Claim();
        var run = rig.Store.List().Single(r => r.Id == lost.Id);
        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (run.Status, run.Failure));
        Assert.Equal(409, rig.Routes.Finished(lost.Token, Json(new { status = "finished" })).Status);
        Assert.Empty(rig.Pool.Lost());

        // The project is free: the failed triage's retry is handed out, and it reads the note again.
        clock.Advance(Pipeline.RetryAfter);
        var retry = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.NotEqual(lost.Id, retry.Id);
        Assert.Contains("the list should sort by date", retry.Task);
    }

    [Theory]
    [InlineData("/api/pipeline")]
    [InlineData("/api/runs")]
    public void BEH_ORCH_14_A_lost_run_is_failed_when_Kit_is_read_with_no_claim_and_its_project_is_freed(string route)
    {
        // 2026-11-30: the runner pod died, so nothing ever claimed, and a run past its lease stayed "running" for hours.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        var lost = Assert.IsType<PoolClaim>(rig.Claim());

        clock.Advance(RunnerPool.Lease - TimeSpan.FromMinutes(1));
        Assert.Equal(200, rig.Router.Route("GET", route).Status);
        Assert.Equal(AgentRunStatus.Running, rig.Store.List().Single(r => r.Id == lost.Id).Status);

        // No runner asks for work from here on: only Kit is read.
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(200, rig.Router.Route("GET", route).Status);
        var run = rig.Store.List().Single(r => r.Id == lost.Id);
        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (run.Status, run.Failure));
        Assert.Equal(409, rig.Routes.Finished(lost.Token, Json(new { status = "finished" })).Status);
        Assert.Empty(rig.Pool.Lost());

        // Its work item was told, so the failed triage retries and its project is free to run it.
        clock.Advance(Pipeline.RetryAfter);
        var retry = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.NotEqual(lost.Id, retry.Id);
    }

    [Fact]
    public async Task BEH_ORCH_14_The_merge_jobs_look_also_fails_a_lost_run_with_no_claim()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        var lost = Assert.IsType<PoolClaim>(rig.Claim());

        clock.Advance(RunnerPool.Lease + TimeSpan.FromMinutes(1));
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var run = rig.Store.List().Single(r => r.Id == lost.Id);
        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (run.Status, run.Failure));
    }

    [Fact]
    public void BEH_ORCH_14_The_pipeline_says_when_the_runner_last_asked_for_work_and_how_many_runs_wait()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        var before = Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Runner;
        Assert.Null(before.LastClaim);
        Assert.Equal(1, before.Waiting);

        // An ask answered with nothing waiting still counts: it shows the runner is alive.
        Assert.IsType<PoolClaim>(rig.Claim());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(rig.Claim());
        var after = Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Runner;
        Assert.Equal(clock.GetUtcNow(), after.LastClaim);
        Assert.Equal(0, after.Waiting);
        var wire = JsonSerializer.Serialize(rig.Router.Route("GET", "/api/pipeline").Body, typeof(PipelineItemList), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"runner\":{\"lastClaim\":\"2026-11-07T12:05:00+00:00\",\"waiting\":0}", wire);

        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(clock.GetUtcNow() - TimeSpan.FromHours(2), Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Runner.LastClaim);
    }

    [Fact]
    public void BEH_ORCH_17_The_runs_list_says_when_a_runner_took_each_run_still_going_and_when_it_counts_as_lost()
    {
        // BEH-ORCH-17: his 2026-11-19 19:29Z note: "how long does a test run actually take atm".
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        Assert.Empty(Assert.IsType<AgentRunList>(rig.Router.Route("GET", "/api/runs").Body).Claims);

        clock.Advance(TimeSpan.FromMinutes(3));
        var taken = Assert.IsType<PoolClaim>(rig.Claim());
        var claim = Assert.Single(Assert.IsType<AgentRunList>(rig.Router.Route("GET", "/api/runs").Body).Claims);
        Assert.Equal(taken.Id, claim.RunId);
        Assert.Equal(clock.GetUtcNow(), claim.ClaimedAt);
        Assert.Equal(claim.ClaimedAt + RunnerPool.Lease, claim.LostAt);

        // Once it reports, it is over and no longer claimed.
        rig.FinishWith(taken, new { slug = "list-sorting", text = BundleText("list-sorting") });
        Assert.DoesNotContain(Assert.IsType<AgentRunList>(rig.Router.Route("GET", "/api/runs").Body).Claims, c => c.RunId == taken.Id);
    }

    [Fact]
    public void BEH_ORCH_17_A_test_run_limit_is_three_times_the_slower_recorded_time_once_a_cold_run_is_recorded()
    {
        // BEH-ORCH-17: the warm suite took 378 seconds on 2026-11-19; the limit waits on a cold run timed on the runner.
        // A changed recorded figure fails here, so the limit cannot drift from the card without someone noticing.
        int? cold = Orchestrator.TestColdSeconds;
        var expected = cold is { } c ? (3 * Math.Max(378, c) + 59) / 60 * 60 : 1800;
        Assert.Equal(expected, Orchestrator.TestSeconds);
    }

    [Fact]
    public void BEH_ORCH_17_Only_a_test_run_has_a_time_limit_of_its_own()
    {
        Assert.Equal(Orchestrator.TestSeconds, Orchestrator.SecondsFor(PipelineStage.Test));
        foreach (var stage in Enum.GetValues<PipelineStage>().Where(s => s != PipelineStage.Test))
        {
            Assert.Null(Orchestrator.SecondsFor(stage));
        }
    }

    [Fact]
    public void BEH_ORCH_17_A_test_runs_lease_is_its_limit_plus_ten_minutes_and_a_run_with_no_limit_keeps_150()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), RunnerPool.LeaseMargin);
        Assert.Equal(TimeSpan.FromSeconds(Orchestrator.TestSeconds) + RunnerPool.LeaseMargin, RunnerPool.LeaseFor(Orchestrator.TestSeconds));
        Assert.Equal(TimeSpan.FromMinutes(150), RunnerPool.LeaseFor(null));
    }

    [Fact]
    public void BEH_ORCH_17_A_test_run_gives_up_at_its_limit_and_is_counted_lost_ten_minutes_after_that_not_at_150()
    {
        // BEH-ORCH-17: kit#768's test run went 90 minutes without a word on 2026-11-19, on a suite that takes 6.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var test = rig.Store.Create("operator", "kit", "m", "h1", clock.GetUtcNow(), "list-sorting", "test");
        rig.Pool.Enqueue(test, "tok", "o/r", "t", "dev", 15, Orchestrator.TestSeconds);
        var taken = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(Orchestrator.TestSeconds, taken.MaxSeconds);

        var limit = TimeSpan.FromSeconds(Orchestrator.TestSeconds);
        var claim = Assert.Single(Assert.IsType<AgentRunList>(rig.Router.Route("GET", "/api/runs").Body).Claims);
        Assert.Equal(clock.GetUtcNow() + limit, claim.GivesUpAt);
        Assert.Equal(clock.GetUtcNow() + limit + RunnerPool.LeaseMargin, claim.LostAt);

        clock.Advance(limit + RunnerPool.LeaseMargin - TimeSpan.FromSeconds(1));
        Assert.Empty(rig.Pool.Lost());
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(test.Id, Assert.Single(rig.Pool.Lost()));
    }

    [Fact]
    public void BEH_ORCH_20_A_test_or_merge_run_is_claimed_before_an_older_build_on_another_project()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var build = rig.Store.Create("operator", "kit-ui", "m", "h1", clock.GetUtcNow(), "a-page", "build");
        rig.Pool.Enqueue(build, "tok", "o/ui", "t", "dev", 15);
        var resolve = rig.Store.Create("operator", "other", "m", "h2", clock.GetUtcNow(), "a-conflict", "resolve");
        rig.Pool.Enqueue(resolve, "tok", "o/other", "t", "dev", 15);
        var test = rig.Store.Create("operator", "kit", "m", "h3", clock.GetUtcNow(), "list-sorting", "test");
        rig.Pool.Enqueue(test, "tok", "o/r", "t", "dev", 15, Orchestrator.TestSeconds);

        // Oldest first among test and merge runs, and the build only once neither is left.
        Assert.Equal(resolve.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
        Assert.Equal(test.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
        Assert.Equal(build.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
    }

    [Fact]
    public void BEH_ORCH_20_A_test_run_whose_project_is_busy_does_not_hold_up_a_build_on_a_free_one()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var running = rig.Store.Create("operator", "kit", "m", "h1", clock.GetUtcNow(), "first", "build");
        rig.Pool.Enqueue(running, "tok", "o/r", "t", "dev", 15);
        Assert.Equal(running.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);

        var test = rig.Store.Create("operator", "kit", "m", "h2", clock.GetUtcNow(), "second", "test");
        rig.Pool.Enqueue(test, "tok", "o/r", "t", "dev", 15, Orchestrator.TestSeconds);
        var build = rig.Store.Create("operator", "kit-ui", "m", "h3", clock.GetUtcNow(), "a-page", "build");
        rig.Pool.Enqueue(build, "tok", "o/ui", "t", "dev", 15);

        Assert.Equal(test.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
        Assert.Equal(build.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
        Assert.True(RunnerPool.GoesFirst("test") && RunnerPool.GoesFirst("resolve"));
        Assert.False(RunnerPool.GoesFirst("build") || RunnerPool.GoesFirst("triage") || RunnerPool.GoesFirst(null));
    }

    [Fact]
    public void BEH_ORCH_17_A_run_with_no_limit_of_its_own_keeps_the_150_minute_lease_and_no_give_up_time()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var build = rig.Store.Create("operator", "kit", "m", "h1", clock.GetUtcNow(), "list-sorting", "build");
        rig.Pool.Enqueue(build, "tok", "o/r", "t", "dev", 15);
        Assert.Null(Assert.IsType<PoolClaim>(rig.Claim()).MaxSeconds);

        var claim = Assert.Single(Assert.IsType<AgentRunList>(rig.Router.Route("GET", "/api/runs").Body).Claims);
        Assert.Null(claim.GivesUpAt);
        Assert.Equal(clock.GetUtcNow() + RunnerPool.Lease, claim.LostAt);
        clock.Advance(TimeSpan.FromMinutes(41));
        Assert.Empty(rig.Pool.Lost());
    }

    [Fact]
    public void BEH_ORCH_19_After_a_restart_a_forgotten_queued_run_fails_at_once_and_a_forgotten_running_one_at_its_own_lease()
    {
        // BEH-ORCH-17: his 2026-11-19 20:28Z screenshot of Runs → Now: runs "waiting for a runner · 306h" and "running since
        // before Kit last started", left going for ever by earlier restarts. BEH-ORCH-19: his 23:43Z screenshot still had
        // them, because the lease was counted from the restart and Kit restarts at every release.
        var clock = new Ticking();
        var store = new MemoryAgentRunStore();
        var queued = store.Create("operator", "kit", "m", "h1", clock.GetUtcNow(), null, "triage");
        var old = store.Create("operator", "kit", "m", "h2", clock.GetUtcNow(), "list-sorting", "build");
        Assert.True(store.StartIfQueued(old.Id));
        clock.Advance(TimeSpan.FromHours(3));
        var recent = store.Create("operator", "kit", "m", "h4", clock.GetUtcNow(), "other", "build");
        Assert.True(store.StartIfQueued(recent.Id));
        clock.Advance(TimeSpan.FromMinutes(10));

        // Kit starts again: a new pool over the same store.
        var pool = new RunnerPool(store, clock);
        var routes = new RunnerPoolRoutes(pool, store, PoolToken, TimeSpan.Zero, clock: clock);
        var fresh = store.Create("operator", "kit", "m", "h3", clock.GetUtcNow(), null, "triage");
        Assert.Equal(204, routes.ClaimAsync(PoolToken).GetAwaiter().GetResult().Status);

        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (store.List().Single(r => r.Id == queued.Id).Status, store.List().Single(r => r.Id == queued.Id).Failure));
        // Three hours in, it is past its lease: it goes at once rather than getting a fresh one.
        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (store.List().Single(r => r.Id == old.Id).Status, store.List().Single(r => r.Id == old.Id).Failure));
        Assert.Equal(AgentRunStatus.Running, store.List().Single(r => r.Id == recent.Id).Status);
        Assert.Equal(AgentRunStatus.Queued, store.List().Single(r => r.Id == fresh.Id).Status);
        Assert.Empty(pool.Claimed());

        // One made ten minutes before the restart may still report until the lease, counted from the restart, runs out.
        clock.Advance(RunnerPool.Lease - TimeSpan.FromMinutes(1));
        routes.ClaimAsync(PoolToken).GetAwaiter().GetResult();
        Assert.Equal(AgentRunStatus.Running, store.List().Single(r => r.Id == recent.Id).Status);
        clock.Advance(TimeSpan.FromMinutes(2));
        routes.ClaimAsync(PoolToken).GetAwaiter().GetResult();
        Assert.Equal((AgentRunStatus.Failed, RunnerPool.LostFailure), (store.List().Single(r => r.Id == recent.Id).Status, store.List().Single(r => r.Id == recent.Id).Failure));
        Assert.Equal(AgentRunStatus.Queued, store.List().Single(r => r.Id == fresh.Id).Status);
    }

    [Fact]
    public void A_lost_run_is_given_out_once_and_again_only_when_it_could_not_be_failed()
    {
        // BEH-ORCH-14: two claims at once cannot both fail it, and a store error on failing it does not forget it.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("the list should sort by date");
        var lost = Assert.IsType<PoolClaim>(rig.Claim());
        clock.Advance(RunnerPool.Lease + TimeSpan.FromMinutes(1));

        Assert.Equal(lost.Id, Assert.Single(rig.Pool.Lost()));
        Assert.Empty(rig.Pool.Lost());

        rig.Pool.StillLost(lost.Id);
        Assert.Equal(lost.Id, Assert.Single(rig.Pool.Lost()));
    }

    [Fact]
    public void With_the_pipeline_off_a_note_starts_nothing()
    {
        using var rig = new Rig(on: false);

        rig.Note("the list should sort by date");

        Assert.Null(rig.Claim());
        Assert.Empty(rig.Store.List());
    }

    [Fact]
    public void A_behaviour_request_queues_triage_but_a_bell_does_not()
    {
        using var bell = new Rig();
        bell.Note("", kind: "bell", behaviour: "BEH-A");
        Assert.Null(bell.Claim());
        Assert.Empty(bell.Store.List());
        Assert.Empty(bell.Pipeline!.Items());

        using var request = new Rig();
        request.Note("a page that exports the list", kind: "request");
        Assert.Contains("a page that exports the list", Assert.IsType<PoolClaim>(request.Claim()).Task);
    }

    [Fact]
    public void A_note_left_on_a_card_reaches_triage_with_the_card_it_was_left_on()
    {
        // His 2026-11-16 22:56Z note on BEH-USERS-12, "I think this is ready now", was set aside as naming no card.
        using var onCard = new Rig();
        onCard.Note("I think this is ready now", behaviour: "BEH-A");
        Assert.Contains("(Left on card BEH-A.)\nI think this is ready now", Assert.IsType<PoolClaim>(onCard.Claim()).Task);

        using var onProject = new Rig();
        onProject.Note("I think this is ready now");
        var task = Assert.IsType<PoolClaim>(onProject.Claim()).Task;
        Assert.Contains("I think this is ready now", task);
        Assert.DoesNotContain("(Left on card", task);
    }

    [Fact]
    public void Notes_left_while_triage_runs_queue_one_more_run_which_reads_only_the_new_notes()
    {
        using var rig = new Rig();
        rig.Note("first note");
        var first = Assert.IsType<PoolClaim>(rig.Claim());

        rig.Note("second note");
        rig.Note("third note");

        Assert.Null(rig.Claim());
        Assert.Equal(2, rig.Pipeline!.Items().Count);

        rig.Finish(first);

        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.DoesNotContain("first note", next.Task);
        Assert.Contains("second note", next.Task);
        Assert.Contains("third note", next.Task);
        Assert.Equal(WorkItemStatus.Done, rig.Pipeline.Items()[0].Status);
        Assert.Equal(WorkItemStatus.Running, rig.Pipeline.Items()[1].Status);
    }

    [Fact]
    public void A_triage_run_that_failed_stops_its_item_and_its_notes_are_read_again_by_the_next()
    {
        using var rig = new Rig();
        rig.Note("first note");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), "failed");

        var stopped = Assert.Single(rig.Pipeline!.Items());
        Assert.Equal(WorkItemStatus.Stopped, stopped.Status);
        Assert.Equal("the triage run failed", stopped.StoppedBecause);
        Assert.Null(rig.Claim());

        rig.Note("second note");

        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("first note", next.Task);
        Assert.Contains("second note", next.Task);
    }

    [Fact]
    public void Notes_a_finished_triage_did_not_take_are_queued_for_another_run_at_once()
    {
        using var rig = new Rig();
        // A task is at most 8000 characters, and every note costs its heading line, so 150 notes cannot all fit one.
        rig.Note("note-first");
        var first = Assert.IsType<PoolClaim>(rig.Claim());
        for (var i = 1; i <= 150; i++)
        {
            rig.Note($"note-{i:D3}");
        }

        rig.Finish(first);
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("note-001", second.Task);
        Assert.DoesNotContain("note-150", second.Task);

        rig.Finish(second);

        Assert.IsType<PoolClaim>(rig.Claim());
        var third =Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("note-150", third.Task);
        Assert.DoesNotContain("note-001", third.Task);
        Assert.DoesNotContain("note-first", third.Task);
    }

    [Fact]
    public void A_project_whose_spec_names_no_repo_stops_the_item_and_starts_no_run()
    {
        using var rig = new Rig(corpus: "behaviour BEH-A \"A user sees the list\"\n  actor engineer\n");

        rig.Note("the list should sort by date");

        Assert.Null(rig.Claim());
        Assert.Empty(rig.Store.List());
        var item = Assert.Single(rig.Pipeline!.Items());
        Assert.Equal(WorkItemStatus.Stopped, item.Status);
        Assert.Contains("# kit:repo", item.StoppedBecause);
    }

    [Fact]
    public void A_run_the_pipeline_did_not_start_is_not_its_business()
    {
        using var rig = new Rig();
        rig.Pipeline!.RunEnded("run-nobody-started", succeeded: true);

        Assert.Empty(rig.Pipeline.Items());
    }

    private static string BundleText(string slug, string? flag = null) =>
        $"# Sort the list\nWork-item: {slug}\n" + (flag is null ? "" : $"Flag: {flag}\n")
        + "Cards:\n- BEH-A\nNotes:\n- demo.notes.md#x\nFiles:\n- src/List.cs\nContext:\nsort by date\n";

    [Fact]
    public void A_triage_reporting_a_bundle_starts_its_work_items_spec_and_keeps_the_bundle()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");

        Assert.Equal(200, rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") }).Status);

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (item.Stage, item.Status));
        Assert.Equal(["BEH-A"], rig.Pipeline.Bundle("demo", "list-sorting")!.Cards);
    }

    [Fact]
    public void A_flagged_bundle_starts_a_review_of_the_triage()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting", flag: "unsure which card") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Review, WorkItemStatus.Running, PipelineStage.Triage), (item.Stage, item.Status, item.ReviewedStage));
    }

    [Fact]
    public void A_set_aside_bundle_stops_for_a_person_with_its_flag_and_its_notes_are_not_triaged_again()
    {
        using var rig = new Rig();
        // Not a note the plain rule catches, so a run is started and the triage itself sets it aside.
        rig.Note("asdf, sorry");

        rig.FinishWith(rig.Claim()!, new { slug = TriageStage.SetAside, text = BundleText(TriageStage.SetAside, flag: "a test note, asks for nothing") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == TriageStage.SetAside);
        Assert.Equal((WorkItemStatus.Stopped, "set aside: a test note, asks for nothing"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_1_A_lone_test_note_starts_no_run_and_is_set_aside_and_not_triaged_again()
    {
        using var rig = new Rig();

        rig.Note("Test");

        Assert.Null(rig.Claim());
        Assert.Empty(rig.Store.List());
        var aside = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == TriageStage.SetAside);
        Assert.Equal((WorkItemStatus.Stopped, "set aside: a test note, no run started"), (aside.Status, aside.StoppedBecause));
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Status is WorkItemStatus.Queued or WorkItemStatus.Running);

        rig.Note("the list should sort by date");

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("the list should sort by date", claim.Task);
        Assert.DoesNotContain("### demo.notes.md#2026-11-05 12:30\nTest", claim.Task);
        Assert.Single(rig.Pipeline.Items(), i => i.Slug == TriageStage.SetAside);
    }

    [Fact]
    public void BEH_ORCH_1_A_test_note_among_real_ones_is_set_aside_and_only_the_real_ones_reach_the_run()
    {
        using var rig = new Rig();
        rig.Note("This is a test.");
        rig.Note("the list should sort by date");
        rig.Note("test");

        var claim = Assert.IsType<PoolClaim>(rig.Claim());

        Assert.Contains("the list should sort by date", claim.Task);
        Assert.Contains("## New notes (1)", claim.Task);
        Assert.DoesNotContain("This is a test.", claim.Task);
        Assert.Equal(WorkItemStatus.Stopped, Assert.Single(rig.Pipeline!.Items(), i => i.Slug == TriageStage.SetAside).Status);

        // A later set-aside, from a run or the rule, replaces the item rather than throwing on its slug.
        rig.FinishWith(claim, new { slug = TriageStage.SetAside, text = BundleText(TriageStage.SetAside, flag: "accidental") });
        rig.Note("ignore");
        Assert.Single(rig.Pipeline.Items(), i => i.Slug == TriageStage.SetAside);
    }

    [Fact]
    public void BEH_ORCH_1_A_backlog_bundle_stops_as_on_the_backlog_and_starts_nothing()
    {
        using var rig = new Rig();
        rig.Note("one day the list could export to csv");

        rig.FinishWith(rig.Claim()!, new { slug = TriageStage.Backlog, text = BundleText(TriageStage.Backlog, flag: "an idea for later") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == TriageStage.Backlog);
        Assert.Equal((WorkItemStatus.Stopped, "on the backlog: an idea for later"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
        Assert.Equal(["BEH-A"], rig.Pipeline.Bundle("demo", TriageStage.Backlog)!.Cards);
    }

    [Fact]
    public void A_bundle_that_is_malformed_too_large_or_for_another_slug_stops_its_item_with_the_reason()
    {
        using var rig = new Rig();
        rig.Note("n");

        rig.FinishWith(
            rig.Claim()!,
            new { slug = "broken", text = "not a bundle" },
            new { slug = "huge", text = (string?)null },
            new { slug = "named-wrong", text = BundleText("something-else") });

        string? Why(string slug) => Assert.Single(rig.Pipeline!.Items(), i => i.Slug == slug).StoppedBecause;
        Assert.StartsWith("its bundle is malformed: line 1", Why("broken"));
        Assert.Equal("its bundle was too large for the runner to report", Why("huge"));
        Assert.Equal("its bundle names work item \"something-else\"", Why("named-wrong"));
        Assert.Null(rig.Pipeline!.Bundle("demo", "broken"));
    }

    [Fact]
    public void BEH_ORCH_5_Each_stages_run_is_claimed_with_that_stages_turn_limit()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(30, triage.MaxTurns);

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });
        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(30, spec.MaxTurns);

        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });
        Assert.Equal(100, Assert.IsType<PoolClaim>(rig.Claim()).MaxTurns);
    }

    [Fact]
    public void BEH_ORCH_5_A_flagged_stage_is_reviewed_on_the_review_turn_limit()
    {
        using var rig = new Rig();

        var review = Triaged(rig, flag: "touches the schema");

        Assert.Equal(20, review.MaxTurns);
        Assert.Contains("review", review.Task, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BEH_ORCH_2_A_low_level_flag_is_reviewed_on_the_cheaper_model()
    {
        using var rig = new Rig();

        Assert.Equal("claude-sonnet-5-5", Triaged(rig, flag: "unsure of the wording (level: low)").Model);
    }

    [Fact]
    public void BEH_ORCH_2_The_spec_and_build_tasks_say_what_the_levels_mean()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);
        Assert.Contains("level: low", spec.Task);
        Assert.Contains("level: high", spec.Task);

        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("level: low", build.Task);
        Assert.Contains("level: high", build.Task);
    }

    [Theory]
    [InlineData("touches the schema (level: high)")]
    [InlineData("touches the schema")]
    [InlineData("touches the schema (level: mid)")]
    public void BEH_ORCH_2_A_high_unlevelled_or_unreadable_flag_is_reviewed_on_the_review_model(string flag)
    {
        using var rig = new Rig();

        Assert.Equal("claude-opus-5-5", Triaged(rig, flag: flag).Model);
    }

    [Fact]
    public void BEH_ORCH_5_A_turn_limit_that_is_set_reaches_the_claim()
    {
        using var rig = new Rig(turns: new StageTurnSettings(3, 4, 5, 6));
        rig.Note("the list should sort by date");

        Assert.Equal(3, Assert.IsType<PoolClaim>(rig.Claim()).MaxTurns);
    }

    [Fact]
    public void BEH_ORCH_6_The_memory_store_keeps_the_work_item_a_run_was_created_for()
    {
        var store = new MemoryAgentRunStore();
        var now = DateTimeOffset.UtcNow;
        var forItem = store.Create("ann", "demo", "m", "h1", now, "list-sorting");
        var none = store.Create("ann", "demo", "m", "h2", now);

        Assert.Equal("list-sorting", forItem.WorkItem);
        Assert.Null(none.WorkItem);
        store.AddUsage(forItem.Id, new AgentUsage(1, 2, 0, 0), 0.1m);
        Assert.Equal("list-sorting", store.ByTokenHash("h1")!.WorkItem);
    }

    [Fact]
    public void BEH_ORCH_6_A_triage_run_has_no_work_item_and_spec_and_build_runs_carry_the_slug()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Null(Assert.Single(rig.Store.List()).WorkItem);

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });
        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("list-sorting", rig.Store.List()[0].WorkItem);

        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });
        Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("list-sorting", rig.Store.List()[0].WorkItem);
        Assert.Equal(3, rig.Store.List().Count);
        Assert.Single(rig.Store.List(), r => r.WorkItem is null);
    }

    [Fact]
    public void BEH_ORCH_6_The_runs_json_carries_each_runs_work_item()
    {
        var store = new MemoryAgentRunStore();
        store.Create("ann", "demo", "m", "h1", DateTimeOffset.UtcNow, "list-sorting");
        store.Create("ann", "demo", "m", "h2", DateTimeOffset.UtcNow);

        var json = JsonSerializer.Serialize(new AgentRunList { CapUsd = 1m, Runs = store.List() }, typeof(AgentRunList), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var doc = JsonDocument.Parse(json);
        var runs = doc.RootElement.GetProperty("runs").EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, runs[0].GetProperty("workItem").ValueKind);
        Assert.Equal("list-sorting", runs[1].GetProperty("workItem").GetString());
    }

    [Fact]
    public void A_running_build_does_not_hold_back_the_projects_next_triage()
    {
        using var rig = new Rig();
        rig.Note("first note");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Specced("list-sorting") });
        var build = Assert.IsType<PoolClaim>(rig.Claim());

        rig.Note("second note");
        Assert.Contains("second note", Assert.IsType<PoolClaim>(rig.Claim()).Task);

        rig.FinishWith(build, new { slug = "list-sorting", text = Built("list-sorting") });
    }

    // The bundle as a spec run leaves it: a test plan added to the end of its Context.
    private static string Specced(string slug, string? flag = null) =>
        BundleText(slug, flag) + "Test plan:\n- BEH-A: the list is sorted by date\n";

    // The bundle as a build run leaves it: what it built added after the test plan.
    private static string Built(string slug, string? flag = null) =>
        Specced(slug, flag) + "Built:\n- BEH-A: ListTests.Sorts_by_date\n- the suite ran 12 tests and passed\n";

    // Triage, then spec, of list-sorting; the implement run of it is what is claimed next.
    private static PoolClaim Specced(Rig rig)
    {
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting") });
        return Assert.IsType<PoolClaim>(rig.Claim());
    }

    [Fact]
    public void A_specced_item_starts_a_build_run_on_its_branch_with_the_bundle_and_its_test_plan()
    {
        using var rig = new Rig();

        var build = Specced(rig);

        Assert.Equal(("someone/demo", "dev", "claude-haiku-5-5"), (build.Repo, build.BaseBranch, build.Model));
        Assert.Contains("You are the implement stage for project \"demo\"", build.Task);
        Assert.Contains("Check out branch kit/work/list-sorting", build.Task);
        Assert.Contains("- BEH-A: the list is sorted by date", build.Task);
        Assert.Contains("Do not open a pull request", build.Task);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Running), (item.Stage, item.Status));
    }

    [Fact]
    public void A_build_that_says_what_it_built_is_done_and_kit_opens_its_pull_request_into_the_branch_it_ran_on()
    {
        using var rig = new Rig();

        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting") });

        var asked = Assert.Single(rig.Pulls.Asked);
        Assert.Equal(("kit/work/list-sorting", "dev", "Sort the list", "someone/demo"), (asked.Head, asked.Base, asked.Title, asked.Repository));
        Assert.Contains("Built:\n- BEH-A: ListTests.Sorts_by_date", asked.Body);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, "https://github.com/someone/demo/pull/7"), (item.Stage, item.Status, item.PullRequest));
        Assert.Null(rig.Claim());
    }

    [Theory]
    [InlineData("not said", "the implement run left no list of what was built")]
    [InlineData("unchanged", "the implement run left the bundle unchanged")]
    [InlineData("failed", "the implement run failed")]
    public void A_build_run_that_did_not_say_what_it_built_stops_the_item_and_opens_nothing(string report, string why)
    {
        using var rig = new Rig();
        var build = Specced(rig);

        var body = report switch
        {
            "not said" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = Specced("list-sorting").Replace("sort by date", "sort by date, done") } } }),
            "unchanged" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = Specced("list-sorting") } } }),
            _ => Json(new { status = "failed" }),
        };
        Assert.Equal(200, rig.Routes.Finished(build.Token, body).Status);

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Stopped, why), (item.Stage, item.Status, item.StoppedBecause));
        Assert.Empty(rig.Pulls.Asked);
    }

    [Fact]
    public void BEH_ORCH_19_a_build_run_that_fails_is_run_again_twice_and_then_blocked_saying_where_it_stopped()
    {
        // His 2026-11-19 23:57Z screenshot of Blocked: "almost every run is the bundle was unchanged or build failed", each
        // stopped for good by its first failure.
        using var rig = new Rig(runRetries: 2);
        var build = Specced(rig);

        for (var run = 1; run <= 2; run++)
        {
            Assert.Equal(200, rig.Routes.Finished(build.Token, Json(new { status = "failed", failure = "claude exit 1" })).Status);
            var queued = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
            Assert.Equal((PipelineStage.Implement, WorkItemStatus.Running), (queued.Stage, queued.Status));
            var again = Assert.IsType<PoolClaim>(rig.Claim());
            Assert.NotEqual(build.Id, again.Id);
            Assert.Contains("You are the implement stage", again.Task);
            build = again;
        }

        Assert.Equal(200, rig.Routes.Finished(build.Token, Json(new { status = "failed", failure = "claude exit 1" })).Status);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, "the implement run failed (claude exit 1), 3 runs in a row"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_19_a_build_run_that_changed_nothing_is_run_again_and_a_good_one_then_opens_the_pull_request()
    {
        using var rig = new Rig(runRetries: 2);
        var build = Specced(rig);

        rig.FinishWith(build, new { slug = "list-sorting", text = Specced("list-sorting") });
        rig.FinishWith(Assert.IsType<PoolClaim>(rig.Claim()), new { slug = "list-sorting", text = Built("list-sorting") });

        Assert.Single(rig.Pulls.Asked);
        Assert.Equal(WorkItemStatus.Done, Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting").Status);
    }

    [Fact]
    public void BEH_ORCH_19_with_no_retries_a_lost_build_run_blocks_at_once_and_says_it_was_lost()
    {
        using var rig = new Rig();
        var build = Specced(rig);

        rig.Pipeline!.RunEnded(build.Id, false, failure: RunnerPool.LostFailure);

        Assert.Equal("the implement run failed (lost)", Assert.Single(rig.Pipeline.Items(), i => i.Slug == "list-sorting").StoppedBecause);
    }

    [Fact]
    public void BEH_ORCH_19_after_a_restart_a_ticket_a_run_blocked_is_tried_again_and_one_waiting_on_a_person_is_not()
    {
        var store = new MemoryTicketStore();
        store.Save(Seeded("list-sorting") with { BlockedBecause = "the design run failed" });
        store.Save(Seeded("other", priority: 4) with { BlockedBecause = "Decision for a person: which sort order" });
        using var rig = new Rig(tickets: store);

        rig.Pipeline!.Resume();

        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", spec.Task);
        Assert.Contains("list-sorting", spec.Task);
        Assert.Null(store.Read("demo").Single(t => t.Slug == "list-sorting").BlockedBecause);
        Assert.Equal("Trying again after a restart: the block was a run's, not a decision (the design run failed)", store.Comments("demo", "list-sorting").Last().Body);
        Assert.Equal((WorkItemStatus.Stopped, "Decision for a person: which sort order"), (rig.Pipeline.Items().Single(i => i.Slug == "other").Status, rig.Pipeline.Items().Single(i => i.Slug == "other").StoppedBecause));
    }

    [Fact]
    public void BEH_ORCH_19_after_a_restart_a_ticket_a_failed_review_run_blocked_runs_its_stage_again()
    {
        // claude-code-bot#151: the 2026-11-25 13:31Z outage left four tickets blocked like this, and no path brought them back.
        var store = new MemoryTicketStore();
        store.Save(Seeded("list-sorting") with { BlockedBecause = "the review run failed (claude exit 1), 3 runs in a row" });
        using var rig = new Rig(tickets: store);

        rig.Pipeline!.Resume();

        var again = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", again.Task);
        Assert.Null(store.Read("demo").Single(t => t.Slug == "list-sorting").BlockedBecause);
        Assert.Equal("Trying again after a restart: the block was a run's, not a decision (the review run failed (claude exit 1), 3 runs in a row)", store.Comments("demo", "list-sorting").Last().Body);
    }

    [Fact]
    public void BEH_ORCH_19_after_a_restart_a_build_lost_every_time_stays_blocked_and_holds_no_runner()
    {
        // claude-code-bot#151: tab-row-scroll-lock was lost 10 times in 3 days, re-armed at each restart, each loss a
        // 150-minute lease of the only runner.
        const string because = "the implement run failed (lost), 3 runs in a row";
        var store = new MemoryTicketStore();
        store.Save(Seeded("list-sorting", TicketState.Planned) with { BlockedBecause = because });
        using var rig = new Rig(tickets: store);

        rig.Pipeline!.Resume();

        Assert.Null(rig.Claim());
        Assert.Equal(because, store.Read("demo").Single(t => t.Slug == "list-sorting").BlockedBecause);
        var item = Assert.Single(rig.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, because), (item.Status, item.StoppedBecause));
    }

    [Fact]
    public void BEH_ORCH_19_after_a_restart_a_design_unchanged_every_time_stays_blocked_and_holds_no_runner()
    {
        // claude-code-bot#151: epic-work-left was re-armed at each restart from 12-07, three unchanged design runs each time.
        const string because = "the design run left the bundle unchanged, 3 runs in a row";
        var store = new MemoryTicketStore();
        store.Save(Seeded("list-sorting", TicketState.Planned) with { BlockedBecause = because });
        using var rig = new Rig(tickets: store);

        rig.Pipeline!.Resume();

        Assert.Null(rig.Claim());
        Assert.Equal(because, store.Read("demo").Single(t => t.Slug == "list-sorting").BlockedBecause);
    }

    [Theory]
    [InlineData("the build run failed", true)]
    [InlineData("the spec run left the bundle unchanged", true)]
    [InlineData("the context run reported no bundle for its work item", true)]
    [InlineData("the test run was lost, 3 runs in a row", true)]
    // claude-code-bot#151: a review run that failed is a run's block, not a verdict (2026-11-25 outage left four for good).
    [InlineData("the review run failed", true)]
    [InlineData("the review run failed (claude exit 1), 3 runs in a row", true)]
    [InlineData("the review run failed (lost), 3 runs in a row", false)]
    [InlineData("the review run left the bundle unchanged", true)]
    // claude-code-bot#151: unchanged every time means the run has nothing to do without an answer; it waits for a reply.
    [InlineData("the design run left the bundle unchanged, 3 runs in a row", false)]
    [InlineData("the implement run left the bundle unchanged, 2 runs in a row", false)]
    [InlineData("the project's tests failed at abc1234", true)]
    [InlineData("the build run failed (claude exit 1), 3 runs in a row", true)]
    // claude-code-bot#151: lost every time means the ticket's own work kills its runner; it waits for a reply instead.
    [InlineData("the build run failed (lost), 3 runs in a row", false)]
    [InlineData("the spec run failed (lost), 3 runs in a row", false)]
    [InlineData("the context run failed (lost), 3 runs in a row", false)]
    [InlineData("the build run failed (lost)", true)]
    [InlineData("the build run failed (claude exit 1)", true)]
    [InlineData("the spec run wrote no test plan", false)]
    [InlineData("its pull request was not merged: conflict", false)]
    [InlineData("the conflict-resolution run failed", true)]
    [InlineData("its pull request was not merged: it has a conflict with its base branch", true)]
    [InlineData("its pull request was not merged: it still conflicts with its base after an agent tried to resolve it", true)]
    [InlineData("its pull request was not merged: it still conflicts with its base after an agent tried to resolve it, 2 times", true)]
    // claude-code-bot#151: the third resolve run that changed nothing waits for him.
    [InlineData("its pull request was not merged: it still conflicts with its base after an agent tried to resolve it, 3 times", false)]
    [InlineData("its pull request was not merged: its base kept moving and it conflicted again after 3 resolve runs", true)]
    [InlineData("its pull request was not merged: ci did not succeed (failure)", false)]
    [InlineData("Decision for a person: which sort order", false)]
    public void BEH_ORCH_19_only_a_block_a_run_made_is_retryable(string because, bool retryable) =>
        Assert.Equal(retryable, Pipeline.Retryable(because));

    [Fact]
    public void A_build_that_flags_itself_is_reviewed_and_an_agreed_review_opens_the_pull_request()
    {
        using var rig = new Rig();

        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting", flag: "the sort may be unstable") });
        Assert.Empty(rig.Pulls.Asked);
        var review = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the review stage", review.Task);

        rig.FinishWith(review, new { slug = "list-sorting", text = Built("list-sorting", "the sort may be unstable").Replace("Cards:", "Review: agreed — stable enough\nCards:") });

        Assert.Contains("Review: agreed — stable enough", Assert.Single(rig.Pulls.Asked).Body);
        Assert.Equal(WorkItemStatus.Done, Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting").Status);
    }

    // A spec flagged and revised by its review: the build run is given a bundle carrying both lines.
    private static PoolClaim SpeccedAndRevised(Rig rig)
    {
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict").Replace("Cards:", "Review: revised — build the first card\nCards:") });
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the implement stage", build.Task);
        return build;
    }

    [Fact]
    public void A_build_that_raises_a_new_flag_is_reviewed_though_the_spec_review_line_is_still_in_its_bundle()
    {
        // claude-code-bot#151, kit#964: implement stopped before any code with a new high flag and kept the design
        // review's line; the pipeline opened a pull request of the bundle alone.
        using var rig = new Rig();
        var build = SpeccedAndRevised(rig);

        rig.FinishWith(build, new { slug = "list-sorting", text = Built("list-sorting", flag: "stopped before any code: the card waits on another (level: high)").Replace("Cards:", "Review: revised — build the first card\nCards:") });

        Assert.Empty(rig.Pulls.Asked);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Review, PipelineStage.Implement), (item.Stage, item.ReviewedStage));
        var review = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the review stage", review.Task);
        Assert.DoesNotContain("Review: revised — build the first card", review.Task);
        Assert.Contains("A Review line already in the file answered an earlier flag: replace it", review.Task);
    }

    [Fact]
    public void BEH_ORCH_2_A_build_that_adds_a_second_flag_line_under_the_reviewed_one_is_reviewed()
    {
        // claude-code-bot#151, beh-users-7: implement added its own Flag line beside design's reviewed one. Read as one flag,
        // its text changed, so the doubt it adds is reviewed rather than carried past the old Review line.
        using var rig = new Rig();
        var build = SpeccedAndRevised(rig);
        var text = Built("list-sorting", flag: "two cards may conflict")
            .Replace("Flag: two cards may conflict\n", "Flag: only part is built (level: high)\nFlag: two cards may conflict\n")
            .Replace("Cards:", "Review: revised — build the first card\nCards:");
        Assert.Contains("Flag: only part is built (level: high)\nFlag: two cards may conflict\n", text);

        rig.FinishWith(build, new { slug = "list-sorting", text });

        Assert.Empty(rig.Pulls.Asked);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Review, PipelineStage.Implement), (item.Stage, item.ReviewedStage));
    }

    [Fact]
    public void A_build_that_keeps_the_reviewed_flag_opens_its_pull_request_without_another_review()
    {
        // The other side of the seam: the flag the spec review already answered is not reviewed twice.
        using var rig = new Rig();
        var build = SpeccedAndRevised(rig);

        rig.FinishWith(build, new { slug = "list-sorting", text = Built("list-sorting", flag: "two cards may conflict").Replace("Cards:", "Review: revised — build the first card\nCards:") });

        Assert.Contains("Review: revised — build the first card", Assert.Single(rig.Pulls.Asked).Body);
        Assert.Equal(WorkItemStatus.Done, Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting").Status);
    }

    [Fact]
    public void A_pull_request_github_would_not_open_or_kit_cannot_open_stops_the_built_item_with_the_reason()
    {
        using var refused = new Rig();
        refused.Pulls.Answer = new PullRequestResult { Reason = "GitHub said: No commits between dev and kit/work/list-sorting" };
        refused.FinishWith(Specced(refused), new { slug = "list-sorting", text = Built("list-sorting") });
        var item = Assert.Single(refused.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request could not be opened: GitHub said: No commits between dev and kit/work/list-sorting"), (item.Status, item.StoppedBecause));

        using var none = new Rig(canOpenPulls: false);
        none.FinishWith(Specced(none), new { slug = "list-sorting", text = Built("list-sorting") });
        Assert.Equal("its pull request could not be opened: Kit has no way to open a pull request", Assert.Single(none.Pipeline!.Items(), i => i.Slug == "list-sorting").StoppedBecause);
    }

    [Fact]
    public void A_review_of_a_build_that_drops_its_built_list_stops_the_item_and_opens_nothing()
    {
        using var rig = new Rig();
        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting", flag: "unsure") });

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Specced("list-sorting", "unsure").Replace("Cards:", "Review: revised — trimmed\nCards:") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, "the review run left no list of what was built"), (item.Status, item.StoppedBecause));
        Assert.Empty(rig.Pulls.Asked);
    }

    [Fact]
    public void A_build_waiting_starts_before_an_item_earlier_in_the_list_that_a_triage_sent_back_to_spec()
    {
        using var rig = new Rig();
        rig.Note("first note");
        rig.FinishWith(rig.Claim()!, new { slug = "one", text = BundleText("one") }, new { slug = "two", text = BundleText("two") });
        rig.FinishWith(rig.Claim()!, new { slug = "one", text = Specced("one") });
        rig.FinishWith(rig.Claim()!, new { slug = "one", text = Built("one") });
        var specTwo = Assert.IsType<PoolClaim>(rig.Claim());
        rig.Note("second note");

        // two's spec ends with a triage queued, so the triage runs first and sends one, earlier in the list, back to spec.
        rig.FinishWith(specTwo, new { slug = "two", text = Specced("two") });
        rig.FinishWith(rig.Claim()!, new { slug = "one", text = BundleText("one").Replace("sort by date", "sort by date, newest first") });

        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the implement stage", next.Task);
        Assert.Contains("Work-item: two", next.Task);
    }

    [Fact]
    public void A_build_task_needs_a_test_plan()
    {
        var bundle = ContextBundle.Parse(BundleText("list-sorting")).Bundle!;

        Assert.Equal("the bundle has no test plan to build from", Assert.Throws<InvalidOperationException>(() => ImplementStage.BuildTask("demo", bundle)).Message);
    }

    // Triage reports one bundle for list-sorting; the design run of it is what is claimed next.
    private static PoolClaim Triaged(Rig rig, string? flag = null)
    {
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting", flag) });
        return Assert.IsType<PoolClaim>(rig.Claim());
    }

    [Fact]
    public void A_bundle_queued_for_spec_starts_a_spec_run_on_its_branch_with_the_bundle_and_the_spec_path()
    {
        using var rig = new Rig();

        var spec = Triaged(rig);

        Assert.Equal(("someone/demo", "dev", "claude-haiku-5-5"), (spec.Repo, spec.BaseBranch, spec.Model));
        Assert.Contains("You are the design stage for project \"demo\"", spec.Task);
        Assert.Contains("Check out branch kit/work/list-sorting", spec.Task);
        Assert.Contains("Read the cards under Cards in the spec at demo.beh", spec.Task);
        Assert.Contains("Work-item: list-sorting", spec.Task);
        Assert.Contains("Write no tests and no code", spec.Task);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (item.Stage, item.Status));
    }

    [Fact]
    public void A_spec_run_reporting_its_bundle_changed_starts_the_items_build_and_keeps_the_new_bundle()
    {
        using var rig = new Rig();

        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Running), (item.Stage, item.Status));
        Assert.Contains("Test plan:", rig.Pipeline.Bundle("demo", "list-sorting")!.Context);
    }

    [Theory]
    [InlineData("unchanged", "the design run left the bundle unchanged")]
    [InlineData("none", "the design run reported no bundle for its work item")]
    [InlineData("other", "the design run reported no bundle for its work item")]
    [InlineData("malformed", "its bundle is malformed: line 1 must be the title, \"# <title>\"")]
    [InlineData("huge", "its bundle was too large for the runner to report")]
    [InlineData("failed", "the design run failed")]
    [InlineData("flag only", "the design run wrote no test plan")]
    public void A_spec_run_that_did_not_change_its_own_bundle_stops_the_item_with_the_reason(string report, string why)
    {
        using var rig = new Rig();
        var spec = Triaged(rig);

        var body = report switch
        {
            "unchanged" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = (string?)BundleText("list-sorting") } } }),
            "none" => Json(new { status = "finished" }),
            "other" => Json(new { status = "finished", bundles = new[] { new { slug = "another", text = (string?)Specced("another") } } }),
            "malformed" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = (string?)"not a bundle" } } }),
            "huge" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = (string?)null } } }),
            "flag only" => Json(new { status = "finished", bundles = new[] { new { slug = "list-sorting", text = (string?)BundleText("list-sorting", flag: "unsure") } } }),
            _ => Json(new { status = "failed" }),
        };
        Assert.Equal(200, rig.Routes.Finished(spec.Token, body).Status);

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Stopped, why), (item.Stage, item.Status, item.StoppedBecause));
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Slug == "another");
    }

    [Fact]
    public void A_flagged_triage_is_reviewed_first_and_an_agreed_review_starts_the_spec()
    {
        using var rig = new Rig();

        var review = Triaged(rig, flag: "unsure which card");
        Assert.Equal("claude-opus-5-5", review.Model);
        Assert.Contains("You are the review stage for project \"demo\"", review.Task);
        Assert.Contains("unsure which card", review.Task);

        rig.FinishWith(review, new { slug = "list-sorting", text = BundleText("list-sorting", "unsure which card").Replace("Cards:", "Review: agreed — BEH-A is right\nCards:") });

        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", spec.Task);
        Assert.Contains("Review: agreed — BEH-A is right", spec.Task);
        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running, (PipelineStage?)null), (item.Stage, item.Status, item.ReviewedStage));
    }

    [Fact]
    public void A_spec_that_flags_itself_is_reviewed_and_an_escalated_review_stops_the_item_for_a_person()
    {
        using var rig = new Rig();

        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        var flagged = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Review, PipelineStage.Design), (flagged.Stage, flagged.ReviewedStage));

        var review = Assert.IsType<PoolClaim>(rig.Claim());
        rig.FinishWith(review, new { slug = "list-sorting", text = Specced("list-sorting", "two cards may conflict").Replace("Cards:", "Review: escalated — which sort order does he want?\nCards:") });

        var item = Assert.Single(rig.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, "which sort order does he want?"), (item.Status, item.StoppedBecause));
    }

    [Fact]
    public void A_review_run_that_failed_or_changed_nothing_stops_the_item()
    {
        using var failed = new Rig();
        failed.Routes.Finished(Triaged(failed, flag: "unsure").Token, Json(new { status = "failed" }));
        Assert.Equal("the review run failed", Assert.Single(failed.Pipeline!.Items(), i => i.Slug == "list-sorting").StoppedBecause);

        using var unchanged = new Rig();
        unchanged.FinishWith(Triaged(unchanged, flag: "unsure"), new { slug = "list-sorting", text = BundleText("list-sorting", "unsure") });
        Assert.Equal("the review run left the bundle unchanged", Assert.Single(unchanged.Pipeline!.Items(), i => i.Slug == "list-sorting").StoppedBecause);
    }

    [Fact]
    public void A_triage_that_updates_a_bundle_whose_spec_is_already_running_leaves_that_run_its_bundle_and_one_item()
    {
        using var rig = new Rig();
        rig.Note("first note");
        var first = rig.Claim()!;
        rig.Note("second note");
        rig.FinishWith(first, new { slug = "list-sorting", text = BundleText("list-sorting") });

        // The spec is Running beside this triage (BEH-ORCH-3), so the second triage's update does not replace it.
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        rig.FinishWith(second,new { slug = "list-sorting", text = BundleText("list-sorting").Replace("sort by date", "sort by date, newest first") });

        Assert.DoesNotContain("newest first", spec.Task);
        Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting" && i.Status == WorkItemStatus.Running);
    }

    [Fact]
    public void A_review_that_left_no_review_line_stops_the_item()
    {
        using var rig = new Rig();

        rig.FinishWith(Triaged(rig, flag: "unsure"), new { slug = "list-sorting", text = BundleText("list-sorting", "unsure").Replace("sort by date", "sort by date, newest first") });

        Assert.Equal("the review left no Review line", Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting").StoppedBecause);
    }

    [Fact]
    public void Notes_waiting_are_triaged_before_any_bundle_is_specced_and_each_item_is_built_before_the_next_is_specced()
    {
        using var rig = new Rig();
        rig.Note("first note");
        var triage = rig.Claim()!;
        rig.Note("second note");
        rig.FinishWith(triage, new { slug = "one", text = BundleText("one") }, new { slug = "two", text = BundleText("two") });

        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("second note", next.Task);
        var first = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("Work-item: one", first.Task);
        Assert.Null(rig.Claim());
        rig.FinishWith(next, new { slug = "three", text = BundleText("three") });
        Assert.Null(rig.Claim());
        rig.FinishWith(first, new { slug = "one", text = Specced("one") });

        // One live run per stage kind per project: the item's build and the next item's spec start together, one of each.
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the implement stage", build.Task);
        Assert.Contains("Work-item: one", build.Task);
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("Work-item: two", second.Task);
        Assert.Contains("You are the design stage", second.Task);
        Assert.Null(rig.Claim());
        rig.FinishWith(build, new { slug = "one", text = Built("one") });
    }

    [Fact]
    public void A_bad_update_from_a_later_triage_does_not_stop_an_item_whose_spec_is_already_running()
    {
        using var rig = new Rig();
        rig.Note("first note");
        var first = rig.Claim()!;
        rig.Note("second note");
        rig.FinishWith(first, new { slug = "list-sorting", text = BundleText("list-sorting") });

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = "# broken" });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal(WorkItemStatus.Running, item.Status);
        Assert.NotNull(rig.Pipeline.Bundle("demo", "list-sorting"));
    }

    [Fact]
    public void A_failed_triage_takes_no_bundles()
    {
        using var rig = new Rig();
        rig.Note("n");

        Assert.Equal(200, rig.Routes.Finished(rig.Claim()!.Token, Json(new { status = "failed", bundles = new[] { new { slug = "x", text = BundleText("x") } } })).Status);

        Assert.DoesNotContain(rig.Pipeline!.Items(), i => i.Slug == "x");
    }

    [Fact]
    public void A_finished_triage_with_no_usable_bundle_stops_and_its_notes_are_read_again()
    {
        using var rig = new Rig();
        rig.Note("first note");

        Assert.Equal(200, rig.Routes.Finished(rig.Claim()!.Token, Json(new { status = "finished" })).Status);

        var stopped = Assert.Single(rig.Pipeline!.Items());
        Assert.Equal("the triage reported no usable bundle", stopped.StoppedBecause);
        Assert.Null(rig.Claim());

        rig.Note("second note");
        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("first note", next.Task);

        rig.FinishWith(next, new { slug = "broken", text = "not a bundle" });
        rig.Note("third note");
        Assert.Contains("first note", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void A_failed_report_with_malformed_bundles_still_ends_the_run()
    {
        using var rig = new Rig();
        rig.Note("n");

        var r = rig.Routes.Finished(rig.Claim()!.Token, JsonDocument.Parse("""{"status":"failed","bundles":"x"}""").RootElement);

        Assert.Equal(200, r.Status);
        Assert.Equal(AgentRunStatus.Failed, rig.Store.List()[0].Status);
    }

    [Theory]
    [InlineData("""{"status":"finished","bundles":"x"}""")]
    [InlineData("""{"status":"finished","bundles":[{"text":"t"}]}""")]
    [InlineData("""{"status":"finished","bundles":[{"slug":"Bad Slug","text":"t"}]}""")]
    [InlineData("""{"status":"finished","bundles":[{"slug":"a","text":7}]}""")]
    [InlineData("""{"status":"finished","bundles":[{"slug":"a","text":"t"},{"slug":"a","text":"t"}]}""")]
    [InlineData("""{"status":"finished","bundles":[{"slug":"triage #1","text":"t"}]}""")]
    public void Malformed_bundles_are_400_and_the_run_is_not_ended(string body)
    {
        using var rig = new Rig();
        rig.Note("n");
        var claim = rig.Claim()!;

        var r = rig.Routes.Finished(claim.Token, JsonDocument.Parse(body).RootElement);

        Assert.Equal(400, r.Status);
        Assert.Equal("bad-bundles", Assert.IsType<ApiError>(r.Body).Error);
        Assert.Equal(AgentRunStatus.Running, rig.Store.List()[0].Status);
    }

    [Fact]
    public void More_than_the_most_bundles_is_400()
    {
        using var rig = new Rig();
        rig.Note("n");

        var r = rig.FinishWith(rig.Claim()!, Enumerable.Range(0, RunnerPoolRoutes.MaxBundles + 1).Select(i => (object)new { slug = $"b{i}", text = "t" }).ToArray());

        Assert.Equal(400, r.Status);
    }

    [Fact]
    public void Cards_are_each_behaviours_id_and_title_in_file_order()
    {
        Assert.Equal([("BEH-A", "A user sees the list"), ("BEH-B", "A user adds an item")], Pipeline.Cards(Corpus));
    }

    [Fact]
    public void A_note_on_a_project_outside_the_list_queues_nothing_and_one_inside_it_does()
    {
        using var outside = new Rig(projects: new HashSet<string> { "kit" });
        outside.Note("the list should sort by date");
        Assert.Null(outside.Claim());
        Assert.Empty(outside.Pipeline!.Items());

        using var inside = new Rig(projects: new HashSet<string> { "kit", "demo" });
        inside.Note("the list should sort by date");
        Assert.NotNull(inside.Claim());
    }

    [Fact]
    public void BEH_ORCH_15_a_project_outside_the_starting_set_but_switched_on_is_triaged()
    {
        using var rig = new Rig("# kit:pipeline on\n" + Corpus, projects: new HashSet<string> { "kit" });
        rig.Note("the list should sort by date");
        Assert.NotNull(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_15_a_project_in_the_starting_set_but_switched_off_is_not()
    {
        using var rig = new Rig("# kit:pipeline off\n" + Corpus, projects: new HashSet<string> { "kit", "demo" });
        rig.Note("the list should sort by date");
        Assert.Null(rig.Claim());
        Assert.Empty(rig.Pipeline!.Items());
    }

    [Fact]
    public void BEH_ORCH_15_a_secondary_file_follows_its_primary_files_switch()
    {
        using var off = new Rig("# kit:pipeline off\n" + Corpus, projects: new HashSet<string> { "demo", "demo-ui" });
        File.WriteAllText(Path.Combine(off.Root, "demo-ui.beh"), "# kit:project demo\n" + Corpus);
        Assert.Equal(200, off.Router.Route("POST", "/api/projects/demo-ui/notes", body: Json(new { text = "a note", kind = "note" })).Status);
        Assert.Null(off.Claim());

        using var on = new Rig("# kit:pipeline on\n" + Corpus, projects: new HashSet<string> { "kit" });
        File.WriteAllText(Path.Combine(on.Root, "demo-ui.beh"), "# kit:project demo\n" + Corpus);
        Assert.Equal(200, on.Router.Route("POST", "/api/projects/demo-ui/notes", body: Json(new { text = "a note", kind = "note" })).Status);
        Assert.NotNull(on.Claim());
    }

    [Fact]
    public void KIT_PIPELINE_PROJECTS_names_the_projects_triaged_and_unset_means_all()
    {
        Assert.Null(KitSettings.ParsePipelineProjects(null));
        Assert.Null(KitSettings.ParsePipelineProjects(" "));
        Assert.Equal(new HashSet<string> { "kit", "kit-ui" }, KitSettings.ParsePipelineProjects(" kit , kit-ui "));
        foreach (var bad in new[] { "kit,", "Kit", "kit;kit-ui", "kit,,kit-ui" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineProjects(bad));
        }
    }

    [Fact]
    public void KIT_PIPELINE_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipeline(null));
        Assert.False(KitSettings.ParsePipeline(" "));
        Assert.False(KitSettings.ParsePipeline("off"));
        Assert.True(KitSettings.ParsePipeline(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipeline(bad));
        }
    }

    private const string ScheduledCorpus = """
        # kit:repo someone/demo@dev

        behaviour BEH-A "A user sees the list"
          source defined demo.notes.md#2026-11-07-0151
          pending
          contract the list sorts by date
          contract the newest is first

        behaviour BEH-B "A user adds an item"
          pending
        """;

    [Fact]
    public void BEH_ORCH_4_with_the_switch_off_a_scheduled_card_is_not_queued()
    {
        using var rig = new Rig(ScheduledCorpus, schedule: "BEH-A\n");

        rig.Pipeline!.ScheduleChanged("demo");
        Assert.Null(rig.Claim());
        rig.Note("the list should sort by date");

        Assert.Contains("You are the triage stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);
    }

    [Fact]
    public void BEH_ORCH_4_the_first_scheduled_card_starts_at_spec_with_a_bundle_kit_wrote_and_no_triage()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\nBEH-B\n");

        rig.Pipeline!.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal(("beh-a", PipelineStage.Design, WorkItemStatus.Running), (item.Slug, item.Stage, item.Status));
        var bundle = Assert.IsType<ContextBundle>(rig.Pipeline.Bundle("demo", "beh-a"));
        Assert.Equal("A user sees the list", bundle.Title);
        Assert.Equal(["BEH-A"], bundle.Cards);
        Assert.Equal(["demo.notes.md#2026-11-07-0151"], bundle.Notes);
        Assert.Empty(bundle.Files);
        Assert.Contains("the list sorts by date", bundle.Context);
        Assert.Contains("the newest is first", bundle.Context);
        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", claim.Task);
        Assert.Contains("create it from the branch you started on", claim.Task);
        Assert.Contains("Work-item: beh-a", claim.Task);
        Assert.Contains("the newest is first", claim.Task);
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Triage);
    }

    // ---- BEH-ROUTE-2: the pipeline wakes for a backlog card the agent marks ready to schedule ----------

    [Fact]
    public void BEH_ROUTE_2_a_card_marked_ready_to_schedule_in_the_corpus_wakes_the_pipeline_at_spec()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n");

        rig.Pipeline!.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal(("beh-a", PipelineStage.Design, WorkItemStatus.Running), (item.Slug, item.Stage, item.Status));
    }

    [Fact]
    public void BEH_ROUTE_2_a_ready_to_schedule_said_only_in_a_note_does_not_wake_the_pipeline()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true);

        rig.Note("BEH-A is ready to schedule, start it now");
        rig.Pipeline!.ScheduleChanged("demo");

        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design || i.Slug == "beh-a");
    }

    [Fact]
    public void BEH_ORCH_4_a_queued_triage_runs_beside_the_scheduled_card_and_is_claimed_first()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n");

        rig.Note("the list should sort by date");

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the triage stage", claim.Task);
        Assert.Contains(rig.Pipeline!.Items(), i => i.Slug == "beh-a" && i.Stage == PipelineStage.Design && i.Status == WorkItemStatus.Running);

        rig.Finish(claim);

        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", spec.Task);
    }

    [Fact]
    public void BEH_ORCH_4_a_paused_scheduled_card_is_skipped_for_the_next()
    {
        var corpus = ScheduledCorpus.Replace("  pending\n  contract the list sorts", "  pending\n  paused\n  contract the list sorts");
        Assert.Contains("paused", corpus);
        using var rig = new Rig(corpus, scheduled: true, schedule: "BEH-A\nBEH-B\n");

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.Equal(["beh-b"], rig.Pipeline.Items().Select(i => i.Slug));
    }

    [Fact]
    public void BEH_ORCH_4_a_second_scheduled_card_waits_while_the_first_is_unfinished()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\nBEH-B\n");
        rig.Pipeline!.ScheduleChanged("demo");
        var claim = Assert.IsType<PoolClaim>(rig.Claim());

        rig.Pipeline.ScheduleChanged("demo");

        Assert.Equal(["beh-a"], rig.Pipeline.Items().Where(i => i.Stage == PipelineStage.Design).Select(i => i.Slug));

        rig.Finish(claim, status: "failed");

        Assert.Contains(rig.Pipeline.Items(), i => i.Slug == "beh-b" && i.Stage == PipelineStage.Design && i.Status == WorkItemStatus.Running);
    }

    [Fact]
    public void BEH_ORCH_4_KIT_PIPELINE_SCHEDULED_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipelineScheduled(null));
        Assert.False(KitSettings.ParsePipelineScheduled(" "));
        Assert.False(KitSettings.ParsePipelineScheduled("off"));
        Assert.True(KitSettings.ParsePipelineScheduled(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineScheduled(bad));
        }
    }

    // ---- BEH-PR-1: the pipeline raises a pull request for finished work, into the integration branch ----

    [Fact]
    public void BEH_PR_1_finished_work_raises_exactly_one_pull_request_and_the_pull_request_names_the_card_it_builds()
    {
        using var rig = new Rig();

        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting") });

        var asked = Assert.Single(rig.Pulls.Asked);
        Assert.Contains("Built:\n- BEH-A: ListTests.Sorts_by_date", asked.Body);
    }

    [Fact]
    public void BEH_PR_1_the_pull_request_targets_the_integration_branch_the_run_started_from_and_never_main()
    {
        using var rig = new Rig();

        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting") });

        var asked = Assert.Single(rig.Pulls.Asked);
        Assert.Equal("dev", asked.Base);
        Assert.NotEqual("main", asked.Base);
    }

    [Fact]
    public void BEH_PR_1_work_that_is_not_finished_raises_no_pull_request()
    {
        using var rig = new Rig();
        var build = Specced(rig);
        Assert.Empty(rig.Pulls.Asked);

        Assert.Equal(200, rig.Routes.Finished(build.Token, Json(new { status = "failed" })).Status);

        Assert.Empty(rig.Pulls.Asked);
    }

    // ---- BEH-PR-2: the pipeline completes a pull request only when the corpus says it may merge -------

    [Fact]
    public async Task BEH_PR_2_a_raised_pull_request_with_merging_off_is_left_open_and_nothing_is_merged()
    {
        using var rig = await BuiltRig(merge: false);

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Empty(rig.Merges.Asked);
        var item = BuiltItem(rig);
        Assert.Equal((WorkItemStatus.Done, "https://github.com/someone/demo/pull/7", false), (item.Status, item.PullRequest, item.Merged));
    }

    // ---- BEH-ORCH-10: the pipeline merges the pull request of what it built ---------------------------

    private static async Task<Rig> BuiltRig(bool merge = true)
    {
        var rig = new Rig(merge: merge);
        rig.FinishWith(Specced(rig), new { slug = "list-sorting", text = Built("list-sorting") });
        await Task.Yield();
        return rig;
    }

    private static WorkItem BuiltItem(Rig rig) => Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");

    [Fact]
    public async Task BEH_ORCH_10_a_built_item_whose_pull_request_is_green_is_merged_once()
    {
        using var rig = await BuiltRig();

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);
        await rig.Pipeline.MergeReadyAsync(CancellationToken.None);

        Assert.Equal(["https://github.com/someone/demo/pull/7"], rig.Merges.Asked);
        var item = BuiltItem(rig);
        Assert.True(item.Merged);
        Assert.Equal(WorkItemStatus.Done, item.Status);
    }

    [Fact]
    public async Task BEH_ORCH_10_a_pull_request_still_waiting_is_left_alone_and_asked_again_next_time()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Waiting = true };

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);
        await rig.Pipeline.MergeReadyAsync(CancellationToken.None);

        Assert.Equal(2, rig.Merges.Asked.Count);
        var item = BuiltItem(rig);
        Assert.False(item.Merged);
        Assert.Equal(WorkItemStatus.Done, item.Status);
    }

    [Fact]
    public async Task BEH_ORCH_10_a_refused_merge_stops_the_item_with_the_reason_and_is_not_asked_again()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Reason = "ci did not succeed (failure)" };

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);
        await rig.Pipeline.MergeReadyAsync(CancellationToken.None);

        var item = BuiltItem(rig);
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: ci did not succeed (failure)"), (item.Status, item.StoppedBecause));
        Assert.Single(rig.Merges.Asked);
    }

    [Fact]
    public async Task BEH_ORCH_10_with_merging_off_nothing_is_asked()
    {
        using var rig = await BuiltRig(merge: false);

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Empty(rig.Merges.Asked);
        Assert.False(BuiltItem(rig).Merged);
    }

    [Fact]
    public async Task BEH_ORCH_10_an_item_that_changed_while_the_merge_was_asked_is_left_alone()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Reason = "late refusal" };

        // While the first look waits on GitHub, a second look merges the item: the first must not stop it.
        rig.Merges.OnAsk = () => rig.Pipeline!.MergeReadyAsync(CancellationToken.None);
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        var item = BuiltItem(rig);
        Assert.True(item.Merged);
        Assert.Equal(WorkItemStatus.Done, item.Status);
        Assert.Null(item.StoppedBecause);
    }

    [Fact]
    public async Task BEH_ORCH_10_the_pipeline_lists_whether_each_item_was_merged()
    {
        using var rig = await BuiltRig();
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        var list = Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body);

        Assert.True(Assert.Single(list.Items, i => i.Slug == "list-sorting").Merged);
        Assert.Contains("\"merged\":true", JsonSerializer.Serialize(list, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Fact]
    public async Task BEH_ORCH_10_with_merging_off_the_built_item_says_why_it_is_not_merged()
    {
        using var rig = await BuiltRig(merge: false);
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        var item = Assert.Single(Listed(rig), i => i.Slug == "list-sorting");
        Assert.False(item.Merged);
        Assert.Equal(("implement", "done"), (item.Stage, item.Status));
        Assert.Contains("KIT_PIPELINE_MERGE is off", item.MergeNote);
        Assert.Null(item.StoppedBecause);
    }

    [Fact]
    public async Task BEH_ORCH_10_a_built_item_still_waiting_says_what_it_waits_for_and_is_not_stopped()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Waiting = true };
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        var item = Assert.Single(Listed(rig), i => i.Slug == "list-sorting");
        Assert.False(item.Merged);
        Assert.Null(item.StoppedBecause);
        Assert.Equal("waiting for its checks to pass, or for GitHub to say whether it can merge", item.MergeNote);
    }

    [Fact]
    public async Task BEH_ORCH_10_the_reason_a_look_is_waiting_is_the_one_shown()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Waiting = true, Reason = "brought up to date with dev" };
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Equal("brought up to date with dev", Assert.Single(Listed(rig), i => i.Slug == "list-sorting").MergeNote);
    }

    [Fact]
    public async Task BEH_ORCH_10_once_merged_the_waiting_note_is_gone()
    {
        using var rig = await BuiltRig();
        rig.Merges.Answer = new PullRequestMerge { Waiting = true };
        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);
        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeReadyAsync(CancellationToken.None);

        var item = Assert.Single(Listed(rig), i => i.Slug == "list-sorting");
        Assert.True(item.Merged);
        Assert.Null(item.MergeNote);
    }

    private static IReadOnlyList<IPipelineItem> Listed(Rig rig) =>
        Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Items;

    [Fact]
    public void BEH_ORCH_10_KIT_PIPELINE_MERGE_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipelineMerge(null));
        Assert.False(KitSettings.ParsePipelineMerge(" "));
        Assert.False(KitSettings.ParsePipelineMerge("off"));
        Assert.True(KitSettings.ParsePipelineMerge(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineMerge(bad));
        }
    }

    // ---- BEH-ORCH-9: the pipeline page's data ---------------------------------------------------------

    [Fact]
    public void BEH_ORCH_9_the_pipeline_lists_each_work_item_with_its_stage_status_and_flag()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting", flag: "unsure which card") });

        var r = rig.Router.Route("GET", "/api/pipeline");

        Assert.Equal(200, r.Status);
        var list = Assert.IsType<PipelineItemList>(r.Body);
        Assert.True(list.On);
        Assert.Equal(["triage #1", "list-sorting", "triage #2"], list.Items.Select(i => i.Slug));
        var item = list.Items[1];
        Assert.Equal(("demo", "review", "running", "unsure which card"), (item.Project, item.Stage, item.Status, item.Flag));
        Assert.Null(item.Review);
        Assert.Equal("done", list.Items[0].Status);
    }

    [Fact]
    public void BEH_ORCH_9_a_stopped_item_says_why_and_a_reviewed_one_carries_its_outcome()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting", flag: "unsure which card") });
        var review = rig.Claim()!;
        rig.FinishWith(review, new { slug = "list-sorting", text = BundleText("list-sorting", flag: "unsure which card").Replace("Cards:", "Review: escalated — he must pick the card\nCards:") });

        var item = Assert.Single(Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Items, i => i.Slug == "list-sorting");

        Assert.Equal(("stopped", "escalated", "he must pick the card"), (item.Status, item.Review, item.ReviewNote));
        Assert.NotNull(item.StoppedBecause);
    }

    [Fact]
    public void BEH_ORCH_9_each_pipeline_run_records_its_stage_and_a_run_by_hand_none()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });
        var byHand = rig.Store.Create("james", "demo", "m", "hand", DateTimeOffset.UtcNow);

        var runs = rig.Store.List();
        Assert.Equal(["design", "triage"], runs.Where(r => r.Stage is not null).Select(r => r.Stage!).Order());
        Assert.Equal("list-sorting", Assert.Single(runs, r => r.Stage == "design").WorkItem);
        Assert.Null(byHand.Stage);
    }

    [Fact]
    public void BEH_ORCH_9_with_the_pipeline_off_the_list_is_empty_and_says_so()
    {
        using var rig = new Rig(on: false);

        var list = Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body);

        Assert.False(list.On);
        Assert.Empty(list.Items);
    }

    // ---- BEH-ORCH-8: the notes a triage sorted survive a restart ---------------------------------------

    [Fact]
    public void BEH_ORCH_8_after_a_restart_a_note_triages_only_the_notes_no_triage_has_sorted()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));

        using var restarted = rig.Restart();
        restarted.Note("the list should export");

        var task = Assert.IsType<PoolClaim>(restarted.Claim()).Task;
        Assert.Contains("the list should export", task);
        Assert.DoesNotContain("the list should sort by date", task);
    }

    [Fact]
    public void BEH_ORCH_8_without_the_store_a_restart_triages_every_note_again()
    {
        // The other side of the seam: the store is what remembers, not something else that survives a restart.
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));

        using var restarted = rig.Restart(new MemoryTriagedNoteStore());
        restarted.Note("the list should export");

        Assert.Contains("the list should sort by date", Assert.IsType<PoolClaim>(restarted.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_8_on_start_a_note_whose_triage_failed_is_triaged_without_a_new_note()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));
        rig.Note("the list should export");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");

        using var restarted = rig.Restart();
        restarted.Pipeline!.Resume();

        var task = Assert.IsType<PoolClaim>(restarted.Claim()).Task;
        Assert.Contains("the list should export", task);
        Assert.DoesNotContain("the list should sort by date", task);
    }

    [Fact]
    public void BEH_ORCH_8_a_failed_triage_is_tried_again_an_hour_later_on_the_notes_still_unsorted()
    {
        var time = new Ticking();
        using var rig = new Rig(clock: time);
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed"); // the design run of the bundle it reported
        rig.Note("the list should export");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        Assert.Null(rig.Claim());

        time.Advance(TimeSpan.FromMinutes(59));
        Assert.Null(rig.Claim());

        time.Advance(TimeSpan.FromMinutes(1));
        var task = Assert.IsType<PoolClaim>(rig.Claim()).Task;
        Assert.Contains("the list should export", task);
        Assert.DoesNotContain("the list should sort by date", task);
    }

    [Fact]
    public void BEH_ORCH_8_a_triage_that_works_ends_the_retries()
    {
        var time = new Ticking();
        using var rig = new Rig(clock: time);
        rig.Note("the list should export");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        Assert.Equal(1, time.Pending);

        // A new note's triage works before the hour is up: nothing is left to retry.
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));
        Assert.Equal(0, time.Pending);
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed"); // the design run of the bundle it reported

        time.Advance(TimeSpan.FromHours(2));
        Assert.Null(rig.Claim());

        // And the count starts again: one failure afterwards schedules a retry, as a first failure does.
        rig.Note("the list should print");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        Assert.Equal(1, time.Pending);
    }

    [Fact]
    public void BEH_ORCH_8_a_triage_failing_while_a_retry_is_pending_does_not_add_a_second()
    {
        var time = new Ticking();
        using var rig = new Rig(clock: time);
        rig.Note("the list should export");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        rig.Note("the list should print");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");

        Assert.Equal(1, time.Pending);
        time.Advance(TimeSpan.FromHours(1));
        Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_8_a_failing_triage_is_tried_again_twelve_times_and_then_stops()
    {
        var time = new Ticking();
        using var rig = new Rig(clock: time);
        rig.Note("the list should export");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        for (var retry = 1; retry <= Pipeline.MaxRetries; retry++)
        {
            Assert.Equal(1, time.Pending);
            time.Advance(Pipeline.RetryAfter);
            rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()), status: "failed");
        }

        // The twelfth retry failed too: nothing more is scheduled.
        Assert.Equal(0, time.Pending);
        time.Advance(TimeSpan.FromDays(1));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_8_on_start_nothing_runs_when_every_note_is_sorted_or_none_was_ever_recorded()
    {
        using var sorted = new Rig();
        sorted.Note("the list should sort by date");
        sorted.Finish(Assert.IsType<PoolClaim>(sorted.Claim()));
        using var allSorted = sorted.Restart();
        allSorted.Pipeline!.Resume();
        Assert.Null(allSorted.Claim());

        // Never recorded: the first start with a store must not triage the whole notes file without a note from him.
        using var failed = new Rig();
        failed.Note("the list should sort by date");
        failed.Finish(Assert.IsType<PoolClaim>(failed.Claim()), status: "failed");
        using var fresh = failed.Restart();
        fresh.Pipeline!.Resume();
        Assert.Null(fresh.Claim());
        Assert.Empty(fresh.Store.List());
    }

    [Fact]
    public void BEH_ORCH_8_a_set_aside_test_note_is_recorded_as_sorted_too()
    {
        using var rig = new Rig();
        rig.Note("test");
        Assert.Null(rig.Claim());
        Assert.Single(rig.Sorted.Read("demo"));
        Assert.Contains(rig.Pipeline!.Items(), i => i.Slug == TriageStage.SetAside);

        using var restarted = rig.Restart();
        restarted.Note("the list should export");

        Assert.IsType<PoolClaim>(restarted.Claim());
        Assert.DoesNotContain(restarted.Pipeline!.Items(), i => i.Slug == TriageStage.SetAside);
    }

    [Fact]
    public void BEH_ORCH_8_the_store_keeps_a_hash_of_a_note_not_its_text()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));

        var key = Assert.Single(rig.Sorted.Read("demo"));
        Assert.Matches("^[0-9a-f]{64}$", key);
        Assert.Equal(["demo"], rig.Sorted.Projects());
    }

    [Fact]
    public void BEH_ORCH_8_the_postgres_store_keeps_keys_per_project_and_ignores_a_repeat()
    {
        // Needs a real database, so CI without one skips it by passing. Run it with KIT_TEST_DATABASE set.
        if (Environment.GetEnvironmentVariable("KIT_TEST_DATABASE") is not { Length: > 0 } connection)
        {
            return;
        }

        using var store = new PostgresTriagedNoteStore(connection);
        var project = $"p{Guid.NewGuid():N}"[..12];
        var other = $"p{Guid.NewGuid():N}"[..12];

        store.Add(project, ["a", "b"]);
        store.Add(project, ["b", "c"]);
        store.Add(other, ["a"]);
        store.Add(project, []);

        Assert.Equal(["a", "b", "c"], store.Read(project).Order(StringComparer.Ordinal));
        Assert.Equal(["a"], store.Read(other));
        Assert.Empty(store.Read($"p{Guid.NewGuid():N}"[..12]));
        Assert.Contains(project, store.Projects());
    }

    // ---- BEH-ORCH-11, slice 1: tickets kept in the database --------------------------------------------

    private static PipelineTicket Ticket(Rig rig) => Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "list-sorting");

    [Fact]
    public void BEH_ORCH_11_a_bundle_a_triage_reports_is_written_as_a_ticket_and_the_triage_is_not()
    {
        using var rig = new Rig();

        Triaged(rig);

        var ticket = Ticket(rig);
        Assert.Equal((TicketState.Ready, 3, "Sort the list"), (ticket.State, ticket.Priority, ticket.Title));
        Assert.Equal(["BEH-A"], ticket.Cards);
        Assert.Contains("Work-item: list-sorting", ticket.Bundle);
        Assert.Null(ticket.PullRequest);
        Assert.Single(rig.Tickets.Read("demo"));
    }

    [Fact]
    public async Task BEH_ORCH_11_a_ticket_follows_its_item_from_spec_to_build_to_a_pull_request_to_merged()
    {
        using var rig = await BuiltRig(merge: true);
        Assert.Equal((TicketState.Built, "https://github.com/someone/demo/pull/7"), (Ticket(rig).State, Ticket(rig).PullRequest));
        Assert.Contains("Built:", Ticket(rig).Bundle);

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Equal(TicketState.Merged, Ticket(rig).State);
    }

    [Fact]
    public void BEH_ORCH_11_a_ticket_being_built_is_planned_and_keeps_the_spec_runs_bundle()
    {
        using var rig = new Rig();

        Specced(rig);

        var ticket = Ticket(rig);
        Assert.Equal(TicketState.Planned, ticket.State);
        Assert.Contains("Test plan:", ticket.Bundle);
    }

    [Fact]
    public void BEH_ORCH_11_a_ticket_whose_run_failed_is_stopped_with_why()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);

        rig.Finish(spec, status: "failed");

        var ticket = Ticket(rig);
        Assert.Equal((TicketState.Ready, "the design run failed", "the design run failed"), (ticket.State, ticket.StoppedBecause, ticket.BlockedBecause));
    }

    [Fact]
    public void BEH_ORCH_16_a_blocked_ticket_gets_its_reason_as_one_comment()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);

        rig.Finish(spec, status: "failed");

        var comment = Assert.Single(rig.Tickets.Comments("demo", "list-sorting"));
        Assert.Equal(("kit", "Blocked: the design run failed"), (comment.Author, comment.Body));
    }

    [Fact]
    public void BEH_ORCH_16_a_projects_tickets_are_served_with_their_state_blocked_tag_and_thread()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);
        rig.Finish(spec, status: "failed");

        var r = rig.Router.Route("GET", "/api/projects/demo/tickets");

        Assert.Equal(200, r.Status);
        var list = Assert.IsType<TicketList>(r.Body);
        Assert.True(list.On);
        var ticket = Assert.Single(list.Tickets);
        Assert.Equal(("list-sorting", "ready", "the design run failed"), (ticket.Slug, ticket.State, ticket.BlockedBecause));
        var comment = Assert.Single(ticket.Comments);
        Assert.Equal(("kit", "Blocked: the design run failed"), (comment.Author, comment.Body));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ\z", comment.At);
    }

    [Fact]
    public void BEH_ORCH_16_his_reply_on_a_blocked_ticket_wakes_triage_on_it_and_its_update_clears_the_tag()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");

        var r = rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by the date column, newest first" }));

        Assert.Equal(200, r.Status);
        Assert.True(Assert.IsType<TicketReplyResult>(r.Body).Woke);
        Assert.Equal(["Blocked: the design run failed", "sort by the date column, newest first"], rig.Tickets.Comments("demo", "list-sorting").Select(c => c.Body));
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("The reply: sort by the date column, newest first\nIt is @operator's reply on ticket list-sorting (\"Sort the list\"), blocked because: the design run failed", triage.Task);
        Assert.Contains("Report this note under THAT ticket's slug, list-sorting, on its branch kit/work/list-sorting", triage.Task);
        Assert.Contains("- list-sorting [ready] Sort the list", triage.Task); // listed, though blocked, so the update has a ticket to name

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Null(Ticket(rig).BlockedBecause);
        var next = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage for project \"demo\"", next.Task);
    }

    [Fact]
    public void BEH_ORCH_16_a_reply_a_finished_triage_has_read_is_not_read_again()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date" }));
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });
        rig.Finish(rig.Claim()!, status: "failed"); // blocked again, by its next spec run

        rig.Note("an unrelated note");

        Assert.DoesNotContain("The reply: sort by date", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_16_a_triage_that_read_his_reply_but_left_the_ticket_says_so_on_its_thread()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date" }));

        rig.FinishWith(rig.Claim()!, new { slug = "something-else", text = BundleText("something-else") });

        Assert.Equal("the design run failed", Ticket(rig).BlockedBecause);
        var last = rig.Tickets.Comments("demo", "list-sorting")[^1];
        Assert.Equal(Pipeline.KitAuthor, last.Author);
        Assert.StartsWith("Read your reply. The triage did not update this ticket, so it is still blocked", last.Body);
    }

    [Fact]
    public void BEH_ORCH_16_a_triage_that_updated_the_ticket_adds_no_unchanged_comment()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date" }));

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.DoesNotContain(rig.Tickets.Comments("demo", "list-sorting"), c => c.Body.StartsWith("Read your reply", StringComparison.Ordinal));
    }

    [Fact]
    public void BEH_ORCH_16_the_longest_reply_reaches_the_triage_whole()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        var reply = string.Concat(Enumerable.Repeat("date! ", KitRouter.MaxReply / 6)) + "END";
        Assert.True(reply.Length <= KitRouter.MaxReply);

        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = reply }));
        var task = Assert.IsType<PoolClaim>(rig.Claim()).Task;

        Assert.Contains(reply, task);
        Assert.DoesNotContain("[truncated", task);
    }

    [Fact]
    public void BEH_ORCH_16_a_failed_triage_reads_the_reply_again()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date" }));
        rig.Finish(rig.Claim()!, status: "failed");

        rig.Note("an unrelated note");

        Assert.Contains("The reply: sort by date", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_16_a_reply_on_a_ticket_that_is_not_blocked_goes_on_its_thread_and_wakes_nothing()
    {
        using var rig = new Rig();
        Triaged(rig); // its spec run is claimed and running, so the ticket is ready and not blocked

        var r = rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "looks right" }));

        Assert.False(Assert.IsType<TicketReplyResult>(r.Body).Woke);
        Assert.Equal("looks right", Assert.Single(rig.Tickets.Comments("demo", "list-sorting")).Body);
        Assert.Null(rig.Claim());
    }

    [Theory]
    [InlineData("/api/projects/demo/tickets/no-such/comments", "{\"body\":\"hi\"}", 404)]
    [InlineData("/api/projects/nope/tickets/list-sorting/comments", "{\"body\":\"hi\"}", 404)]
    [InlineData("/api/projects/demo/tickets/list-sorting/comments", "{\"body\":\"   \"}", 400)]
    [InlineData("/api/projects/demo/tickets/list-sorting/comments", "{}", 400)]
    public void BEH_ORCH_16_a_reply_with_no_ticket_or_no_text_is_refused(string path, string body, int status)
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");

        Assert.Equal(status, rig.Router.Route("POST", path, body: JsonDocument.Parse(body).RootElement).Status);
        Assert.Single(rig.Tickets.Comments("demo", "list-sorting")); // only Kit's own Blocked comment
    }

    [Fact]
    public void BEH_ORCH_16_a_reply_longer_than_the_limit_is_refused()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");

        var r = rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = new string('x', KitRouter.MaxReply + 1) }));

        Assert.Equal(400, r.Status);
    }

    [Fact]
    public void BEH_ORCH_16_after_a_restart_a_blocked_ticket_stays_stopped_and_no_job_takes_it()
    {
        using var rig = new Rig();
        // Not a run's own failure, which BEH-ORCH-19 tries again after a restart.
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = BundleText("list-sorting").Replace("sort by date", "sort by date, newest first") });

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();

        Assert.Null(restarted.Claim());
        var item = Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((WorkItemStatus.Stopped, "the design run wrote no test plan"), (item.Status, item.StoppedBecause));
        Assert.Single(restarted.Tickets.Comments("demo", "list-sorting"));
    }

    [Fact]
    public void BEH_ORCH_16_the_triage_run_is_told_where_the_project_spec_is()
    {
        using var rig = new Rig();

        var task = TriageClaim(rig).Task;

        Assert.Contains("Edit the spec at demo.beh", task);
    }

    [Fact]
    public void BEH_ORCH_16_the_triage_task_does_not_list_a_blocked_ticket()
    {
        using var rig = new Rig();

        var task = TriageClaim(rig, Seeded("list-sorting"), Seeded("stuck", TicketState.Ready) with { BlockedBecause = "the design run failed" }).Task;

        Assert.Contains("## Open tickets (1)\n- list-sorting [ready]", task);
        Assert.DoesNotContain("stuck", task);
    }

    [Fact]
    public void BEH_ORCH_11_after_a_restart_a_ready_ticket_is_specced_again_from_its_bundle()
    {
        using var rig = new Rig();
        Triaged(rig);

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();

        var spec = Assert.IsType<PoolClaim>(restarted.Claim());
        Assert.Contains("You are the design stage for project \"demo\"", spec.Task);
        Assert.Contains("Work-item: list-sorting", spec.Task);
        var item = Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (item.Stage, item.Status));
    }

    [Fact]
    public void BEH_ORCH_11_after_a_restart_a_planned_ticket_is_built_from_its_test_plan()
    {
        using var rig = new Rig();
        Specced(rig);

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();

        var build = Assert.IsType<PoolClaim>(restarted.Claim());
        Assert.Contains("You are the implement stage for project \"demo\"", build.Task);
        Assert.Contains("- BEH-A: the list is sorted by date", build.Task);
    }

    [Fact]
    public void After_a_restart_a_build_run_still_going_is_the_items_run_and_is_not_started_again()
    {
        using var rig = new Rig();
        var build = Specced(rig);

        // A release while the build runs: the runner pod is not restarted with Kit, so the run reports to the new Kit.
        using var restarted = rig.Restart(tickets: rig.Tickets, store: rig.Store);
        restarted.Pipeline!.Resume();

        Assert.Null(restarted.Claim());
        var running = Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Running), (running.Stage, running.Status));

        Assert.Equal(200, restarted.FinishWith(build, new { slug = "list-sorting", text = Built("list-sorting") }).Status);

        var item = Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, "https://github.com/someone/demo/pull/7"), (item.Stage, item.Status, item.PullRequest));
        Assert.Single(restarted.Pulls.Asked);
        Assert.Single(restarted.Store.List(), r => r.Stage == "implement");
    }

    [Fact]
    public void After_a_restart_a_design_run_still_going_is_the_items_run_and_its_report_starts_the_build()
    {
        using var rig = new Rig();
        var design = Triaged(rig);

        using var restarted = rig.Restart(tickets: rig.Tickets, store: rig.Store);
        restarted.Pipeline!.Resume();
        Assert.Null(restarted.Claim());

        Assert.Equal(200, restarted.FinishWith(design, new { slug = "list-sorting", text = Specced("list-sorting") }).Status);

        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(restarted.Claim()).Task);
        Assert.Single(restarted.Store.List(), r => r.Stage == "design");
    }

    [Fact]
    public void After_a_restart_a_build_run_that_had_already_ended_is_built_again()
    {
        using var rig = new Rig();
        Specced(rig);
        // Over in the store, but the old Kit went before its pipeline moved on: nothing to adopt, so the stage runs again.
        rig.Store.SetStatus(rig.Store.List().Single(r => r.Stage == "implement").Id, AgentRunStatus.Failed, DateTimeOffset.UtcNow, "lost");

        using var restarted = rig.Restart(tickets: rig.Tickets, store: rig.Store);
        restarted.Pipeline!.Resume();

        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(restarted.Claim()).Task);
        Assert.Equal(2, restarted.Store.List().Count(r => r.Stage == "implement"));
    }

    [Fact]
    public async Task BEH_ORCH_11_after_a_restart_a_built_ticket_keeps_its_pull_request_and_is_not_built_again()
    {
        using var rig = await BuiltRig(merge: false);

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();

        Assert.Null(restarted.Claim());
        var item = Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, "https://github.com/someone/demo/pull/7"), (item.Stage, item.Status, item.PullRequest));
        Assert.Contains("Built:", restarted.Pipeline.Bundle("demo", "list-sorting")!.Context);
    }

    [Fact]
    public async Task BEH_ORCH_11_after_a_restart_stopped_and_merged_tickets_are_not_resumed()
    {
        using var stopped = new Rig();
        stopped.FinishWith(Triaged(stopped), new { slug = "list-sorting", text = BundleText("list-sorting").Replace("sort by date", "sort by date, newest first") });
        using var afterStop = stopped.Restart(tickets: stopped.Tickets);
        afterStop.Pipeline!.Resume();
        Assert.Null(afterStop.Claim());
        Assert.Equal(WorkItemStatus.Stopped, Assert.Single(afterStop.Pipeline.Items()).Status); // BEH-ORCH-16: kept, blocked

        using var merged = await BuiltRig(merge: true);
        await merged.Pipeline!.MergeReadyAsync(CancellationToken.None);
        using var afterMerge = merged.Restart(tickets: merged.Tickets);
        afterMerge.Pipeline!.Resume();
        Assert.Null(afterMerge.Claim());
        Assert.Empty(afterMerge.Pipeline.Items());
    }

    [Fact]
    public void BEH_ORCH_11_without_the_ticket_store_a_restart_forgets_the_ticket()
    {
        // The other side of the seam: the store is what remembers.
        using var rig = new Rig();
        Triaged(rig);

        using var restarted = rig.Restart();
        restarted.Pipeline!.Resume();

        Assert.Null(restarted.Claim());
        Assert.Empty(restarted.Pipeline.Items());
    }

    [Fact]
    public void BEH_ORCH_11_a_resumed_ticket_is_not_added_twice_by_a_second_resume()
    {
        using var rig = new Rig();
        Triaged(rig);

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();
        restarted.Pipeline.Resume();

        Assert.Single(restarted.Pipeline.Items(), i => i.Slug == "list-sorting");
    }

    [Fact]
    public void BEH_ORCH_11_a_scheduled_ticket_is_still_specced_from_its_card_after_a_restart()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n");
        rig.Pipeline!.ScheduleChanged("demo");
        var ticket = Assert.Single(rig.Tickets.Read("demo"));
        Assert.Equal(("beh-a", TicketState.Ready, true), (ticket.Slug, ticket.State, ticket.Scheduled));

        using var restarted = rig.Restart(tickets: rig.Tickets);
        restarted.Pipeline!.Resume();

        Assert.Contains("create it from the branch you started on", Assert.IsType<PoolClaim>(restarted.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_the_postgres_store_keeps_a_ticket_across_stores_and_replaces_it_on_save()
    {
        // Needs a real database, so CI without one skips it by passing. Run it with KIT_TEST_DATABASE set.
        if (Environment.GetEnvironmentVariable("KIT_TEST_DATABASE") is not { Length: > 0 } connection)
        {
            return;
        }

        var project = $"p{Guid.NewGuid():N}"[..12];
        var ticket = new PipelineTicket(project, "list-sorting", "Sort the list", TicketState.Ready, 3, ["BEH-A", "BEH-B"], "# Sort the list\n", null, null, false);
        using (var store = new PostgresTicketStore(connection))
        {
            store.Save(ticket);
            store.Save(ticket with { State = TicketState.Built, PullRequest = "https://github.com/someone/demo/pull/7" });
            store.Save(ticket with { Slug = "other", State = TicketState.Stopped, StoppedBecause = "the design run failed", Bundle = null });
        }

        using var again = new PostgresTicketStore(connection);
        var all = again.Read(project);
        Assert.Equal(["list-sorting", "other"], all.Select(t => t.Slug));
        Assert.Equal((TicketState.Built, "https://github.com/someone/demo/pull/7", (IReadOnlyList<string>)["BEH-A", "BEH-B"]), (all[0].State, all[0].PullRequest, all[0].Cards));
        Assert.Equal(("the design run failed", null), (all[1].StoppedBecause, all[1].Bundle));
        Assert.Equal(["list-sorting"], again.Open().Where(t => t.Project == project).Select(t => t.Slug));
    }

    // ---- BEH-ORCH-11, slice 2: triage reads and updates open tickets ------------------------------------

    // A ticket row as the pipeline writes it: its bundle is the real rendering of a parsed bundle.
    // A seeded priority other than 3 stands for one read earlier: its card (BEH-STORED) is not in the spec, so slice 6 keeps the stored value.
    private static PipelineTicket Seeded(string slug, TicketState state = TicketState.Ready, int priority = 3, string? title = null)
    {
        var text = priority == DefaultSeedPriority ? BundleText(slug) : StoredPriority(BundleText(slug));
        var bundle = ContextBundle.Parse(text).Bundle!;
        return new PipelineTicket("demo", slug, title ?? bundle.Title, state, priority, bundle.Cards, bundle.Render(), null, null, false);
    }

    private const int DefaultSeedPriority = 3;

    private static string StoredPriority(string bundleText) => bundleText.Replace("Cards:\n- BEH-A\n", "Cards:\n- BEH-STORED\n", StringComparison.Ordinal);

    private static PoolClaim TriageClaim(Rig rig, params PipelineTicket[] tickets)
    {
        foreach (var t in tickets)
        {
            rig.Tickets.Save(t);
        }

        rig.Note("the list should sort by date");
        var claim = rig.Claim()!;
        Assert.Contains("You are the triage stage", claim.Task);
        return claim;
    }

    [Fact]
    public void BEH_ORCH_11_the_triage_task_lists_the_open_tickets_and_not_the_merged_or_stopped_ones()
    {
        using var rig = new Rig();

        var task = TriageClaim(rig, Seeded("list-sorting"), Seeded("already-merged", TicketState.Merged), Seeded("gave-up", TicketState.Stopped)).Task;

        Assert.Contains("## Open tickets (1)\n- list-sorting [ready] Sort the list (BEH-A)\n", task);
        Assert.DoesNotContain("already-merged", task);
        Assert.DoesNotContain("gave-up", task);
        Assert.Contains("report a bundle with THAT ticket's slug", task);
    }

    [Fact]
    public void BEH_ORCH_11_the_triage_task_does_not_list_a_built_ticket_so_an_update_cannot_strand_its_pull_request()
    {
        using var rig = new Rig();

        var task = TriageClaim(rig, Seeded("list-sorting"), Seeded("next-step", TicketState.Planned), Seeded("has-a-pr", TicketState.Built)).Task;

        Assert.Contains("## Open tickets (2)\n", task);
        Assert.Contains("- next-step [planned]", task);
        Assert.DoesNotContain("has-a-pr", task);
    }

    [Fact]
    public void BEH_ORCH_11_a_triage_with_no_open_ticket_has_no_ticket_section_or_instruction()
    {
        using var rig = new Rig();

        var task = TriageClaim(rig, Seeded("already-merged", TicketState.Merged)).Task;

        Assert.DoesNotContain("Open tickets", task);
        Assert.DoesNotContain("THAT ticket's slug", task);
    }

    [Fact]
    public void BEH_ORCH_11_a_bundle_reported_under_an_open_tickets_slug_updates_it_rather_than_opening_a_second()
    {
        using var rig = new Rig();
        // No Resume: it would start the open ticket's spec beside this triage (BEH-ORCH-3), which would not take the update.
        var claim = TriageClaim(rig, Seeded("list-sorting"));
        var updated = BundleText("list-sorting").Replace("sort by date", "sort by date, newest first", StringComparison.Ordinal).Replace("- BEH-A", "- BEH-A\n- BEH-B", StringComparison.Ordinal);

        rig.FinishWith(claim, new { slug = "list-sorting", text = updated });

        Assert.Single(rig.Pipeline.Items(), i => i.Slug == "list-sorting");
        var ticket = Ticket(rig);
        Assert.Single(rig.Tickets.Read("demo"));
        Assert.Equal(["BEH-A", "BEH-B"], ticket.Cards);
        Assert.Contains("newest first", ticket.Bundle);
        Assert.Contains("newest first", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_a_bundle_under_a_new_slug_still_opens_a_ticket_and_leaves_the_open_one_alone()
    {
        using var rig = new Rig();
        var claim = TriageClaim(rig, Seeded("list-sorting"));

        rig.FinishWith(claim, new { slug = "another-thing", text = BundleText("another-thing") });

        Assert.Equal(["list-sorting", "another-thing"], rig.Tickets.Read("demo").Select(t => t.Slug));
        Assert.Equal(Seeded("list-sorting").Bundle, rig.Tickets.Read("demo")[0].Bundle);
    }

    [Fact]
    public void BEH_ORCH_11_the_ticket_list_holds_the_highest_priority_first_and_at_most_the_cap()
    {
        using var rig = new Rig();
        var many = Enumerable.Range(1, TriageStage.MaxTickets + 10).Select(i => Seeded($"t-{i}", priority: i == 7 ? 1 : 3)).ToArray();

        var task = TriageClaim(rig, many).Task;

        Assert.Contains($"## Open tickets ({TriageStage.MaxTickets + 10})\n- t-7 [ready]", task);
        Assert.Equal(TriageStage.MaxTickets, task.Split('\n').Count(l => l.StartsWith("- t-", StringComparison.Ordinal)));
        Assert.Contains("- t-60 [ready]", task);
        Assert.DoesNotContain("- t-10 [ready]", task);
        Assert.Contains("10 more open tickets not listed", task);
        Assert.InRange(task.Length, 1, KitRouter.MaxTask);
    }

    [Fact]
    public void BEH_ORCH_11_long_ticket_lists_are_cut_by_size_and_never_push_the_task_past_its_limit()
    {
        var long60 = new string('w', TriageStage.MaxTicketTitle * 2);
        var tickets = Enumerable.Range(1, TriageStage.MaxTickets)
            .Select(i => Seeded($"ticket-{i}", title: long60) with { Cards = ["BEH-A", "BEH-B", "BEH-C", "BEH-D", "BEH-E", "new: " + long60] })
            .ToList();

        var section = TriageStage.TicketSection(tickets);
        var task = TriageStage.BuildTask("demo", [("demo.notes.md#x", new string('n', 1000))], [("BEH-A", "A card")], tickets);

        Assert.InRange(section.Length, 1, TriageStage.MaxTicketChars + 120);
        Assert.Contains("more open tickets not listed", section);
        Assert.Contains($"{new string('w', TriageStage.MaxTicketTitle - 1)}…", section);
        Assert.DoesNotContain(long60, section);
        Assert.Contains("+2 more", section);
        Assert.InRange(task.Text.Length, 1, KitRouter.MaxTask);
        Assert.Equal(1, task.NotesTaken);
    }

    // ---- BEH-ORCH-11: the jobs' shared helpers ----------------------------------------------------------

    private static List<PoolClaim> Claims(Rig rig)
    {
        var claims = new List<PoolClaim>();
        while (rig.Claim() is { } claim)
        {
            claims.Add(claim);
        }

        return claims;
    }

    private static WorkItem ItemOf(Rig rig, string slug, string project = "demo") => Assert.Single(rig.Pipeline!.Items(), i => i.Project == project && i.Slug == slug);

    [Fact]
    public void BEH_ORCH_11_a_triaged_item_goes_straight_to_spec_and_the_ticket_is_ready()
    {
        using var rig = new Rig();

        var spec = Triaged(rig);

        Assert.Contains("You are the design stage for project \"demo\"", spec.Task);
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));
        Assert.Equal(TicketState.Ready, Ticket(rig).State);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_11_the_pipeline_jobs_look_every_two_minutes_unless_set()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), KitSettings.ParsePipelineJobInterval(null));
        Assert.Equal(TimeSpan.FromMinutes(5), KitSettings.ParsePipelineJobInterval(" 5 "));
        foreach (var bad in new[] { "0", "-1", "soon", "1.5" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineJobInterval(bad));
        }
    }

    // ---- BEH-ORCH-11, slice 4: the plan job --------------------------------------------------------------

    // Tickets in the store, as a restart finds them, for a pipeline with the plan job on and two projects.
    private static Rig PlanRig(params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var rig = new Rig(planJob: true, tickets: store);
        rig.AddProject("other");
        rig.Pipeline!.Resume();
        return rig;
    }

    // A planned ticket whose bundle carries a test plan, so that on start it is built (a run in flight for its project).
    private static PipelineTicket PlannedSeed(string slug, int priority = 3)
    {
        var ticket = Seeded(slug, TicketState.Planned, priority);
        return ticket with { Bundle = ticket.Bundle!.Replace("sort by date", "sort by date\n" + DesignStage.TestPlanHeading + "\n- BEH-A: sorts by date") };
    }

    [Fact]
    public void BEH_ORCH_11_with_the_plan_switch_off_a_queued_spec_item_starts_as_before_and_a_plan_tick_does_nothing()
    {
        using var plain = new Rig();
        Triaged(plain);
        plain.Pipeline!.JobTick(PipelineStage.Design);
        Assert.Null(plain.Claim());
    }

    [Fact]
    public void BEH_ORCH_11_with_the_plan_switch_on_a_triaged_item_waits_at_ready_until_the_plan_tick()
    {
        using var rig = new Rig(planJob: true);

        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Null(rig.Claim());
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));
        Assert.Equal(TicketState.Ready, Ticket(rig).State);

        rig.Pipeline!.JobTick(PipelineStage.Design);

        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage for project \"demo\"", spec.Task);
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));
        Assert.Equal("design", rig.Store.List().Single(r => r.WorkItem == "list-sorting").Stage);
    }

    [Fact]
    public void BEH_ORCH_11_a_resumed_tickets_priority_is_kept_when_it_is_saved_again()
    {
        using var rig = PlanRig(Seeded("a", TicketState.Ready, 1));
        rig.Pipeline!.JobTick(PipelineStage.Design);

        rig.FinishWith(rig.Claim()!, new { slug = "a", text = StoredPriority(Specced("a")) });

        Assert.Equal((TicketState.Planned, 1), (rig.Tickets.Read("demo").Single().State, rig.Tickets.Read("demo").Single().Priority));
    }

    [Fact]
    public void BEH_ORCH_11_one_plan_tick_takes_only_the_highest_priority_ready_ticket()
    {
        using var rig = PlanRig(Seeded("a", TicketState.Ready, 3), Seeded("b", TicketState.Ready, 1), Seeded("c", TicketState.Ready, 1), Seeded("d", TicketState.Ready, 2));
        Assert.Null(rig.Claim());

        rig.Pipeline!.JobTick(PipelineStage.Design);
        rig.Pipeline.JobTick(PipelineStage.Design);

        var claim = Assert.Single(Claims(rig));
        Assert.Contains("Work-item: b", claim.Task);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "b").Status);
        Assert.All(new[] { "a", "c", "d" }, slug => Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (ItemOf(rig, slug).Stage, ItemOf(rig, slug).Status)));
    }

    [Fact]
    public void BEH_ORCH_11_among_equal_priorities_the_plan_job_takes_the_oldest_ticket_first()
    {
        using var rig = PlanRig(Seeded("old", TicketState.Ready, 2), Seeded("newer", TicketState.Ready, 2), Seeded("newest", TicketState.Ready, 2));

        rig.Pipeline!.JobTick(PipelineStage.Design);

        Assert.Contains("Work-item: old", Assert.Single(Claims(rig)).Task);
    }

    [Fact]
    public void BEH_ORCH_11_the_plan_job_skips_a_project_with_a_run_in_flight_and_another_project_goes_ahead()
    {
        // "busy" is planned, so on start it is built and its project has a run in flight; "waiting" is ready beside it.
        using var rig = PlanRig(PlannedSeed("busy"), Seeded("waiting", TicketState.Ready, 1), Seeded("o1", TicketState.Ready, 3) with { Project = "other" });

        rig.Pipeline!.JobTick(PipelineStage.Design);

        var claims = Claims(rig);
        Assert.Equal(2, claims.Count);
        Assert.Contains(claims, c => c.Task.Contains("You are the implement stage") && c.Task.Contains("Work-item: busy"));
        Assert.Contains(claims, c => c.Task.Contains("You are the design stage") && c.Task.Contains("Work-item: o1"));
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (ItemOf(rig, "waiting").Stage, ItemOf(rig, "waiting").Status));
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "o1", "other").Status);
    }

    [Fact]
    public void BEH_ORCH_11_with_nothing_waiting_a_plan_tick_enqueues_no_run()
    {
        using var empty = PlanRig();
        empty.Pipeline!.JobTick(PipelineStage.Design);
        Assert.Null(empty.Claim());
        Assert.Empty(empty.Store.List());

        // A ticket past ready is not the plan job's: its one run is the build the start gave it, and a tick adds none.
        using var later = PlanRig(PlannedSeed("p"));
        later.Pipeline!.JobTick(PipelineStage.Design);
        Assert.Contains("You are the implement stage", Assert.Single(Claims(later)).Task);
    }

    [Fact]
    public void BEH_ORCH_11_with_the_plan_switch_on_a_scheduled_card_waits_for_the_plan_tick()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", planJob: true);

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.Null(rig.Claim());
        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (item.Stage, item.Status));

        rig.Pipeline.JobTick(PipelineStage.Design);
        Assert.Contains("You are the design stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_after_a_restart_a_ready_ticket_waits_for_the_plan_job_when_the_switch_is_on_and_is_specced_when_it_is_off()
    {
        using var first = new Rig();
        Triaged(first);
        Assert.Equal(TicketState.Ready, Ticket(first).State);

        using var on = first.Restart(tickets: first.Tickets, planJob: true);
        on.Pipeline!.Resume();
        Assert.Null(on.Claim());
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (ItemOf(on, "list-sorting").Stage, ItemOf(on, "list-sorting").Status));
        on.Pipeline.JobTick(PipelineStage.Design);
        Assert.Contains("You are the design stage", Assert.IsType<PoolClaim>(on.Claim()).Task);

        using var off = first.Restart(tickets: first.Tickets);
        off.Pipeline!.Resume();
        Assert.Contains("You are the design stage", Assert.IsType<PoolClaim>(off.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_KIT_PIPELINE_JOB_DESIGN_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipelineJobDesign(null));
        Assert.False(KitSettings.ParsePipelineJobDesign(""));
        Assert.False(KitSettings.ParsePipelineJobDesign("off"));
        Assert.True(KitSettings.ParsePipelineJobDesign(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineJobDesign(bad));
        }

        var settings = new KitSettings("d", "r", null, "dist");
        Assert.False(settings.PipelineJobDesign);
        Assert.Empty(settings.PipelineJobs);
        Assert.Equal([PipelineStage.Design], (settings with { PipelineJobDesign = true }).PipelineJobs);
    }

    [Fact]
    public void BEH_ORCH_11_a_job_is_registered_only_for_a_switch_that_is_on()
    {
        static List<PipelineJob> Jobs(KitSettings settings)
        {
            using var provider = new ServiceCollection().AddKitServices(settings).BuildServiceProvider();
            return provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<PipelineJob>().ToList();
        }

        var baseline = new KitSettings("d", "r", null, "dist") with { Pipeline = true, RunnerPoolToken = "pool-token" };

        Assert.Empty(Jobs(baseline));
        Assert.Single(Jobs(baseline with { PipelineJobDesign = true }));
        Assert.Equal(2, Jobs(baseline with { PipelineJobImplement = true, PipelineJobDesign = true }).Count);
        Assert.Empty(Jobs(new KitSettings("d", "r", null, "dist") with { PipelineJobDesign = true }));
    }

    // ---- BEH-SCHED-1 (kit.beh): each pipeline stage runs on its own schedule ----------------------------
    // A stage's wake is what starts it: a note for triage, its own job tick for build (BEH-ORCH-11). The
    // conflict in kit.beh BEH-SCHED-1 (a slow build on the same project against one live run per project,
    // BEH-ORCH-3) is not tested here: it is raised for review, and the reading built keeps one run per project.

    [Fact]
    public void BEH_SCHED_1_a_build_that_has_not_woken_does_not_run_while_triage_runs_on_its_own_wake()
    {
        using var rig = new Rig(buildJob: true);

        // Triage's wake is a note left in Kit: triage runs, and its bundle makes the spec stage the next run.
        var spec = Triaged(rig);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "list-sorting").Status);
        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });

        // The build's wake has not fired, so the specced item waits as a planned ticket and no build runs.
        Assert.Null(rig.Claim());
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));

        // Only its own wake starts the build.
        rig.Pipeline!.JobTick(PipelineStage.Implement);
        Assert.Contains("You are the implement stage for project \"demo\"", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_SCHED_1_an_idle_build_does_not_hold_back_triage_when_triage_wakes()
    {
        using var rig = new Rig(buildJob: true);

        // Build's wake fires with nothing waiting for it: it makes no model call.
        rig.Pipeline!.JobTick(PipelineStage.Implement);
        Assert.Null(rig.Claim());

        // Triage's wake, a note, runs triage at once, without another tick.
        rig.Note("the list should sort by date");
        Assert.Contains("You are the triage stage for project \"demo\"", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    // ---- BEH-ORCH-11, slice 5: the build job -------------------------------------------------------------

    // Tickets in the store, as a restart finds them, for a pipeline with the build job on and two projects.
    private static Rig BuildRig(params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var rig = new Rig(buildJob: true, tickets: store);
        rig.AddProject("other");
        rig.Pipeline!.Resume();
        return rig;
    }

    [Fact]
    public void BEH_ORCH_11_with_the_build_switch_off_a_specced_items_build_starts_as_before_and_a_build_tick_does_nothing()
    {
        using var rig = new Rig();
        var build = Specced(rig);
        Assert.Contains("You are the implement stage", build.Task);

        rig.Pipeline!.JobTick(PipelineStage.Implement);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_11_with_the_build_switch_on_a_specced_item_waits_as_a_planned_ticket_until_the_build_tick()
    {
        using var rig = new Rig(buildJob: true);

        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting") });

        Assert.Null(rig.Claim());
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));
        Assert.Equal(TicketState.Planned, Ticket(rig).State);

        rig.Pipeline!.JobTick(PipelineStage.Design);
        Assert.Null(rig.Claim());

        rig.Pipeline.JobTick(PipelineStage.Implement);

        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the implement stage for project \"demo\"", build.Task);
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Running), (ItemOf(rig, "list-sorting").Stage, ItemOf(rig, "list-sorting").Status));
    }

    [Fact]
    public void BEH_ORCH_11_one_build_tick_takes_only_the_highest_priority_planned_ticket()
    {
        using var rig = BuildRig(PlannedSeed("a", 3), PlannedSeed("b", 1), PlannedSeed("c", 1), PlannedSeed("d", 2));
        Assert.Null(rig.Claim());

        rig.Pipeline!.JobTick(PipelineStage.Implement);
        rig.Pipeline.JobTick(PipelineStage.Implement);

        var claim = Assert.Single(Claims(rig));
        Assert.Contains("Work-item: b", claim.Task);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "b").Status);
        Assert.All(new[] { "a", "c", "d" }, slug => Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued), (ItemOf(rig, slug).Stage, ItemOf(rig, slug).Status)));
    }

    [Fact]
    public void BEH_ORCH_11_among_equal_priorities_the_build_job_takes_the_oldest_ticket_first()
    {
        using var rig = BuildRig(PlannedSeed("old", 2), PlannedSeed("newer", 2), PlannedSeed("newest", 2));

        rig.Pipeline!.JobTick(PipelineStage.Implement);

        Assert.Contains("Work-item: old", Assert.Single(Claims(rig)).Task);
    }

    [Fact]
    public void BEH_ORCH_11_the_build_job_skips_a_project_with_a_run_in_flight_and_another_project_goes_ahead()
    {
        // "busy" is ready, so on resume its spec starts (the plan job is off) and its project has a run in flight.
        using var rig = BuildRig(Seeded("busy", TicketState.Ready), PlannedSeed("waiting", 1), PlannedSeed("o1", 3) with { Project = "other" });
        Assert.Contains("You are the design stage", Assert.Single(Claims(rig)).Task);

        rig.Pipeline!.JobTick(PipelineStage.Implement);

        var claim = Assert.Single(Claims(rig));
        Assert.Contains("You are the implement stage", claim.Task);
        Assert.Contains("Work-item: o1", claim.Task);
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued), (ItemOf(rig, "waiting").Stage, ItemOf(rig, "waiting").Status));
    }

    [Fact]
    public void BEH_ORCH_11_a_built_ticket_is_never_taken_by_a_build_tick()
    {
        using var rig = BuildRig(Seeded("built", TicketState.Built), Seeded("merged", TicketState.Merged));

        rig.Pipeline!.JobTick(PipelineStage.Implement);

        Assert.Null(rig.Claim());
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done), (ItemOf(rig, "built").Stage, ItemOf(rig, "built").Status));
        Assert.Empty(rig.Store.List());
    }

    [Fact]
    public void BEH_ORCH_11_after_a_restart_a_planned_ticket_waits_for_the_build_job_when_the_switch_is_on_and_is_built_when_it_is_off()
    {
        using var first = new Rig();
        Specced(first);
        Assert.Equal(TicketState.Planned, Ticket(first).State);

        using var on = first.Restart(tickets: first.Tickets, buildJob: true);
        on.Pipeline!.Resume();
        Assert.Null(on.Claim());
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued), (ItemOf(on, "list-sorting").Stage, ItemOf(on, "list-sorting").Status));
        on.Pipeline.JobTick(PipelineStage.Implement);
        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(on.Claim()).Task);

        using var off = first.Restart(tickets: first.Tickets);
        off.Pipeline!.Resume();
        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(off.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_with_both_switches_on_a_ticket_walks_ready_then_planned_one_tick_at_a_time()
    {
        using var rig = new Rig(planJob: true, buildJob: true);
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });
        Assert.Equal(TicketState.Ready, Ticket(rig).State);
        Assert.Null(rig.Claim());

        rig.Pipeline!.JobTick(PipelineStage.Design);
        var spec = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", spec.Task);
        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });
        Assert.Equal(TicketState.Planned, Ticket(rig).State);
        Assert.Null(rig.Claim());

        rig.Pipeline.JobTick(PipelineStage.Implement);
        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_ORCH_11_KIT_PIPELINE_JOB_IMPLEMENT_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipelineJobImplement(null));
        Assert.False(KitSettings.ParsePipelineJobImplement(""));
        Assert.False(KitSettings.ParsePipelineJobImplement("off"));
        Assert.True(KitSettings.ParsePipelineJobImplement(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineJobImplement(bad));
        }

        var settings = new KitSettings("d", "r", null, "dist");
        Assert.False(settings.PipelineJobImplement);
        Assert.Empty(settings.PipelineJobs);
        Assert.Equal([PipelineStage.Implement], (settings with { PipelineJobImplement = true }).PipelineJobs);
        Assert.Equal([PipelineStage.Design, PipelineStage.Implement], (settings with { PipelineJobDesign = true, PipelineJobImplement = true }).PipelineJobs);
    }

    [Fact]
    public void BEH_ORCH_11_a_job_is_registered_for_the_build_switch()
    {
        var baseline = new KitSettings("d", "r", null, "dist") with { Pipeline = true, RunnerPoolToken = "pool-token", PipelineJobImplement = true };

        using var provider = new ServiceCollection().AddKitServices(baseline).BuildServiceProvider();
        Assert.Single(provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<PipelineJob>());
    }

    // ---- BEH-ORCH-11, slice 6: a ticket's priority comes from its cards ---------------------------------

    private static string PriorityCorpus(int urgent = 1) => $"""
        # kit:repo someone/demo@dev

        behaviour BEH-A "A user sees the list"
          actor engineer
          priority {urgent}

        behaviour BEH-B "A user adds an item"
          actor engineer
          priority 3

        behaviour BEH-C "A user removes an item"
          actor engineer
        """;

    // A bundle text listing exactly these cards.
    private static string BundleWith(string slug, params string[] cards) =>
        BundleText(slug).Replace("Cards:\n- BEH-A\n", "Cards:\n" + string.Concat(cards.Select(c => $"- {c}\n")), StringComparison.Ordinal);

    private static PipelineTicket ReadySeed(string slug, params string[] cards)
    {
        var bundle = ContextBundle.Parse(BundleWith(slug, cards)).Bundle!;
        return new PipelineTicket("demo", slug, bundle.Title, TicketState.Ready, 3, bundle.Cards, bundle.Render(), null, null, false);
    }

    private static Rig PriorityRig(params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var rig = new Rig(PriorityCorpus(), planJob: true, tickets: store);
        rig.Pipeline!.Resume();
        return rig;
    }

    // The priority a triage's bundle listing these cards gives the ticket it opens, as its saved row shows it.
    private static int TriagedPriority(params string[] cards)
    {
        using var rig = new Rig(PriorityCorpus());
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleWith("list-sorting", cards) });
        return Ticket(rig).Priority;
    }

    [Fact]
    public void BEH_ORCH_11_a_tickets_priority_is_the_lowest_among_its_cards()
    {
        Assert.Equal(1, TriagedPriority("BEH-A", "BEH-B"));
        Assert.Equal(1, TriagedPriority("BEH-B", "BEH-A"));
        Assert.Equal(3, TriagedPriority("BEH-B"));
    }

    [Fact]
    public void BEH_ORCH_11_a_ticket_with_no_card_or_no_priority_on_its_cards_has_priority_3()
    {
        Assert.Equal(3, TriagedPriority("new: a thing nobody has written yet"));
        Assert.Equal(3, TriagedPriority("BEH-C"));
        Assert.Equal(3, TriagedPriority("BEH-C", "new: another thing"));
    }

    [Fact]
    public void BEH_ORCH_11_a_card_missing_from_the_corpus_is_ignored()
    {
        Assert.Equal(1, TriagedPriority("BEH-GONE-1", "BEH-A"));
        Assert.Equal(3, TriagedPriority("BEH-GONE-1"));
    }

    [Fact]
    public void BEH_ORCH_11_a_priority_5_card_counts_as_4()
    {
        using var rig = new Rig(PriorityCorpus().Replace("priority 3", "priority 5", StringComparison.Ordinal));
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleWith("list-sorting", "BEH-B") });

        Assert.Equal(4, Ticket(rig).Priority);
    }

    [Fact]
    public void BEH_ORCH_11_a_scheduled_card_makes_a_ticket_with_its_own_priority()
    {
        var corpus = ScheduledCorpus.Replace("pending\n", "pending\n  priority 2\n", StringComparison.Ordinal);
        Assert.Contains("priority 2", corpus);
        using var rig = new Rig(corpus, scheduled: true, schedule: "BEH-A\n");

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.Equal(2, rig.Tickets.Read("demo").Single().Priority);
    }

    [Fact]
    public void BEH_ORCH_11_a_job_tick_takes_a_priority_1_ticket_ahead_of_an_older_priority_3_one()
    {
        using var rig = PriorityRig(ReadySeed("old", "BEH-B"), ReadySeed("urgent", "BEH-A"));

        rig.Pipeline!.JobTick(PipelineStage.Design);

        Assert.Contains("Work-item: urgent", Assert.Single(Claims(rig)).Task);
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Queued), (ItemOf(rig, "old").Stage, ItemOf(rig, "old").Status));
    }

    [Fact]
    public void BEH_ORCH_11_changing_a_cards_priority_between_ticks_reorders_the_waiting_tickets()
    {
        using var rig = PriorityRig(ReadySeed("first", "BEH-A"), ReadySeed("second", "BEH-B"));
        rig.SetCorpus(PriorityCorpus(urgent: 4));

        rig.Pipeline!.JobTick(PipelineStage.Design);

        Assert.Contains("Work-item: second", Assert.Single(Claims(rig)).Task);
    }

    [Fact]
    public void BEH_ORCH_11_removing_a_cards_priority_puts_its_ticket_back_to_3()
    {
        // "urgent" takes BEH-A's 1 at the first tick's read; with the line gone it is 3, so the older ticket goes first.
        using var rig = PriorityRig(ReadySeed("old", "BEH-B"), ReadySeed("urgent", "BEH-A") with { Priority = 1 });
        var corpus = PriorityCorpus().Replace("  priority 1\n", "", StringComparison.Ordinal);
        Assert.DoesNotContain("priority 1", corpus);
        rig.SetCorpus(corpus);

        rig.Pipeline!.JobTick(PipelineStage.Design);

        Assert.Contains("Work-item: old", Assert.Single(Claims(rig)).Task);
    }

    [Fact]
    public void BEH_ORCH_11_the_triage_task_lists_tickets_by_their_cards_current_priority()
    {
        using var rig = new Rig(PriorityCorpus());
        var many = Enumerable.Range(1, TriageStage.MaxTickets + 3).Select(i => i == 9 ? ReadySeed("t-9", "BEH-A") : ReadySeed($"t-{i}", "BEH-B")).ToArray();

        var task = TriageClaim(rig, many).Task;

        Assert.Contains($"## Open tickets ({TriageStage.MaxTickets + 3})\n- t-9 [ready]", task);
    }

    [Fact]
    public void BEH_ORCH_11_a_corpus_that_cannot_be_read_in_a_tick_keeps_the_priorities_they_had_and_stops_nothing()
    {
        // "urgent" was saved at priority 1 and "old" at 3; the corpus then stops parsing (9 is not on the card scale).
        using var rig = PriorityRig(ReadySeed("old", "BEH-C"), ReadySeed("urgent", "BEH-C") with { Priority = 1 });
        rig.SetCorpus("# kit:repo someone/demo@dev\n\nbehaviour BEH-A \"A\"\n  priority 9\n");

        rig.Pipeline!.JobTick(PipelineStage.Design);

        Assert.Contains("Work-item: urgent", Assert.Single(Claims(rig)).Task);
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Status == WorkItemStatus.Stopped);
    }

    // ---- BEH-ORCH-11, slice 7: the merge job --------------------------------------------------------------

    private static string PullOf(int number) => $"https://github.com/someone/demo/pull/{number}";

    // Built tickets as a restart finds them: a done item with its pull request. Slugs ending in a number take that pull request.
    private static PipelineTicket BuiltSeed(string slug, int pull, string project = "demo", params string[] cards) =>
        ReadySeed(slug, cards.Length == 0 ? ["BEH-B"] : cards) with { Project = project, State = TicketState.Built, PullRequest = PullOf(pull) };

    private static Rig MergeRig(bool mergeJob = true, bool merge = false, params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var rig = new Rig(PriorityCorpus(), merge: merge, mergeJob: mergeJob, tickets: store);
        rig.AddProject("other");
        rig.Pipeline!.Resume();
        return rig;
    }

    [Fact]
    public async Task BEH_ORCH_11_with_the_merge_switch_off_the_merge_of_BEH_ORCH_10_is_unchanged_and_a_tick_does_nothing()
    {
        using var rig = MergeRig(mergeJob: false, merge: true, BuiltSeed("a", 1), BuiltSeed("b", 2));

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Empty(rig.Merges.Asked);

        await rig.Pipeline.MergeReadyAsync(CancellationToken.None);

        Assert.Equal([PullOf(1), PullOf(2)], rig.Merges.Asked);
        Assert.Equal([false, false], rig.Merges.UpdateFirst);
        Assert.All(rig.Pipeline.Items(), i => Assert.True(i.Merged));
    }

    [Fact]
    public async Task BEH_ORCH_11_with_the_merge_switch_on_MergeReadyAsync_merges_nothing_even_with_KIT_PIPELINE_MERGE_on()
    {
        using var rig = MergeRig(mergeJob: true, merge: true, BuiltSeed("a", 1));

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Empty(rig.Merges.Asked);
        Assert.False(ItemOf(rig, "a").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_merge_tick_merges_only_the_highest_priority_built_item_and_leaves_the_rest()
    {
        // b's card is priority 1, a's is 3 and older: b goes first.
        using var rig = MergeRig(true, false, BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("c", 3, "demo", "BEH-B"));

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(2)], rig.Merges.Asked);
        Assert.True(ItemOf(rig, "b").Merged);
        Assert.False(ItemOf(rig, "a").Merged);
        Assert.False(ItemOf(rig, "c").Merged);
        Assert.Equal(TicketState.Merged, rig.Tickets.Read("demo").Single(t => t.Slug == "b").State);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        // Equal priority: the older one first.
        Assert.Equal([PullOf(2), PullOf(1)], rig.Merges.Asked);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_merge_that_is_waiting_is_left_and_the_next_tick_asks_for_the_same_item()
    {
        using var rig = MergeRig(true, false, BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        rig.Merges.Answer = new PullRequestMerge { Waiting = true, Reason = "brought up to date with dev" };

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(2), PullOf(2)], rig.Merges.Asked);
        Assert.All(rig.Pipeline.Items(), i => Assert.Equal((WorkItemStatus.Done, false), (i.Status, i.Merged)));
    }

    [Fact]
    public async Task BEH_ORCH_11_a_refused_merge_stops_the_item_and_the_next_tick_takes_the_next_one()
    {
        using var rig = MergeRig(true, false, BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        rig.Merges.Answer = new PullRequestMerge { Reason = "it has a conflict with its base branch" };

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var stopped = ItemOf(rig, "b");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: it has a conflict with its base branch"), (stopped.Status, stopped.StoppedBecause));
        Assert.Equal([PullOf(2)], rig.Merges.Asked);
        var ticket = Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "b");
        Assert.Equal((TicketState.Built, stopped.StoppedBecause), (ticket.State, ticket.BlockedBecause)); // BEH-ORCH-16: built but blocked

        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(2), PullOf(1)], rig.Merges.Asked);
        Assert.True(ItemOf(rig, "a").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_11_each_project_gets_one_merge_per_tick()
    {
        using var rig = MergeRig(true, false, BuiltSeed("a", 1), BuiltSeed("b", 2), BuiltSeed("x", 3, "other"), BuiltSeed("y", 4, "other"));

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1), PullOf(3)], rig.Merges.Asked.Order());
        Assert.True(ItemOf(rig, "a").Merged);
        Assert.False(ItemOf(rig, "b").Merged);
        Assert.True(ItemOf(rig, "x", "other").Merged);
        Assert.False(ItemOf(rig, "y", "other").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_11_the_merge_job_asks_for_the_branch_to_be_brought_up_to_date_first()
    {
        using var rig = MergeRig(true, false, BuiltSeed("a", 1));

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal([true], rig.Merges.UpdateFirst);
    }

    [Fact]
    public void BEH_ORCH_11_KIT_PIPELINE_JOB_MERGE_is_off_unless_it_says_on_and_a_typo_throws()
    {
        Assert.False(KitSettings.ParsePipelineJobMerge(null));
        Assert.False(KitSettings.ParsePipelineJobMerge(""));
        Assert.False(KitSettings.ParsePipelineJobMerge("off"));
        Assert.True(KitSettings.ParsePipelineJobMerge(" on "));
        foreach (var bad in new[] { "true", "1", "ON", "yes" })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParsePipelineJobMerge(bad));
        }

        var settings = new KitSettings("d", "r", null, "dist");
        Assert.False(settings.PipelineJobMerge);
        Assert.Empty(settings.PipelineJobs);
        Assert.Equal([PipelineStage.Merge], (settings with { PipelineJobMerge = true }).PipelineJobs);

        var baseline = settings with { Pipeline = true, RunnerPoolToken = "pool-token", PipelineJobMerge = true };
        using var provider = new ServiceCollection().AddKitServices(baseline).BuildServiceProvider();
        Assert.Single(provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<PipelineJob>());
    }

    // ---- BEH-ORCH-11, slice 7b: an agent resolves a conflict ------------------------------------------------

    private static readonly PullRequestMerge Conflicting = new() { Conflict = true, Reason = "it has a conflict with its base branch" };

    private static Rig ResolveRig(StageTurnSettings? turns = null, params PipelineTicket[] seeded) => ResolveRig(turns, null, seeded);

    private static Rig ResolveRig(StageTurnSettings? turns, TimeProvider? clock, params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var rig = new Rig(PriorityCorpus(), mergeJob: true, tickets: store, turns: turns, clock: clock);
        rig.AddProject("other");
        rig.Pipeline!.Resume();
        return rig;
    }

    private static void EndRun(Rig rig, PoolClaim claim, bool succeeded) =>
        Assert.Equal(200, rig.Routes.Finished(claim.Token, Json(new { status = succeeded ? "finished" : "failed" })).Status);

    // A failed run as the runner reports it, naming its step: "verdict exit 1" is a test run that did not pass.
    private static void EndRunFailed(Rig rig, PoolClaim claim, string failure) =>
        Assert.Equal(200, rig.Routes.Finished(claim.Token, Json(new { status = "failed", failure })).Status);

    private const string Red = "verdict exit 1";

    [Fact]
    public async Task BEH_ORCH_11_with_the_merge_switch_off_a_conflict_still_stops_the_item_and_starts_no_run()
    {
        using var rig = MergeRig(mergeJob: false, merge: true, BuiltSeed("a", 1));
        rig.Merges.Answer = Conflicting;

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: it has a conflict with its base branch"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public async Task BEH_ORCH_11_with_the_merge_switch_on_a_conflict_starts_exactly_one_resolve_run_on_the_pull_requests_branch()
    {
        using var rig = ResolveRig(new StageTurnSettings(10, 11, 12, 77), BuiltSeed("a", 1));
        rig.Merges.Answer = Conflicting;

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(("someone/demo", "dev", "claude-haiku-5-5", 77), (claim.Repo, claim.BaseBranch, claim.Model, claim.MaxTurns));
        Assert.Contains("You are the conflict-resolution stage for project \"demo\"", claim.Task);
        Assert.Contains("kit/work/a", claim.Task);
        Assert.Contains("origin/dev", claim.Task);
        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Merge, WorkItemStatus.Running, PullOf(1)), (item.Stage, item.Status, item.PullRequest));
        Assert.Equal(TicketState.Built, rig.Tickets.Read("demo").Single().State);
        Assert.Contains(rig.Store.List(), r => r.Stage == "resolve");

        // The next look neither asks for a merge nor starts a second run.
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1)], rig.Merges.Asked);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public async Task BEH_ORCH_11_a_resolve_run_that_worked_builds_the_item_again_and_the_next_tick_asks_to_merge_it()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = Conflicting;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, PullOf(1), false), (item.Stage, item.Status, item.PullRequest, item.Merged));
        Assert.Null(rig.Claim());

        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1), PullOf(1)], rig.Merges.Asked);
        Assert.True(ItemOf(rig, "a").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_resolve_run_that_failed_stops_the_item_with_why()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = Conflicting;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), false);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "the conflict-resolution run failed"), (item.Status, item.StoppedBecause));
        Assert.Equal((TicketState.Built, item.StoppedBecause), (rig.Tickets.Read("demo").Single().State, rig.Tickets.Read("demo").Single().BlockedBecause));
    }

    [Fact]
    public async Task BEH_ORCH_11_a_second_conflict_after_a_resolve_run_stops_the_item_without_another_run()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = Conflicting;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: it still conflicts with its base after an agent tried to resolve it"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    private static PullRequestMerge ConflictingAt(string head) => new() { Conflict = true, HeadSha = head, Reason = "it has a conflict with its base branch" };

    [Fact]
    public async Task BEH_ORCH_11_a_conflict_at_a_new_head_after_a_resolve_run_that_worked_gets_another_run()
    {
        // claude-code-bot#151: the run resolved it (new head h1), then the base moved on again.
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = ConflictingAt("h0");
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        rig.Merges.Answer = ConflictingAt("h1");
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Merge, WorkItemStatus.Running), (item.Stage, item.Status));
        Assert.Contains("You are the conflict-resolution stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_conflict_at_the_same_head_after_a_resolve_run_stops_the_item_without_another_run()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = ConflictingAt("h0");
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: it still conflicts with its base after an agent tried to resolve it"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public async Task BEH_ORCH_11_a_ticket_gets_at_most_three_resolve_runs_however_often_its_base_moves()
    {
        Assert.Equal(3, Pipeline.MaxResolveRuns);
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        for (var run = 0; run < Pipeline.MaxResolveRuns; run++)
        {
            rig.Merges.Answer = ConflictingAt($"h{run}");
            await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
            EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);
        }

        rig.Merges.Answer = ConflictingAt("h9");
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its pull request was not merged: its base kept moving and it conflicted again after 3 resolve runs"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public async Task BEH_ORCH_19_a_built_ticket_blocked_by_a_conflict_comes_back_after_a_restart_and_gets_a_resolve_run()
    {
        // claude-code-bot#151: kit#868 and others were stopped for good, because a built ticket has no reply path.
        using var rig = ResolveRig(null, BuiltSeed("a", 1) with { BlockedBecause = "its pull request was not merged: it still conflicts with its base after an agent tried to resolve it" });

        Assert.Null(rig.Tickets.Read("demo").Single().BlockedBecause);
        rig.Merges.Answer = ConflictingAt("h0");
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal((PipelineStage.Merge, WorkItemStatus.Running), (ItemOf(rig, "a").Stage, ItemOf(rig, "a").Status));
        Assert.Contains("You are the conflict-resolution stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_19_a_resolve_that_changes_nothing_is_counted_across_restarts_and_the_third_waits_for_him()
    {
        // claude-code-bot#151: kit#889 had 23 resolve runs in six days, one per restart or usage-limit reset, and its head never moved.
        using var rig = ResolveRig(null, BuiltSeed("a", 1) with { BlockedBecause = Pipeline.StillConflicts + ", 2 times" });
        Assert.Null(rig.Tickets.Read("demo").Single().BlockedBecause);
        rig.Merges.Answer = ConflictingAt("h0");
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, Pipeline.StillConflicts + ", 3 times"), (item.Status, item.StoppedBecause));
        Assert.False(Pipeline.Retryable(item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("its pull request was not merged: it has a conflict with its base branch", 0)]
    [InlineData(Pipeline.StillConflicts, 1)]
    [InlineData(Pipeline.StillConflicts + ", 2 times", 2)]
    [InlineData(Pipeline.StillConflicts + ", 7 times", 7)]
    [InlineData(Pipeline.StillConflicts + ", twice", 0)]
    public void BEH_ORCH_19_the_resolve_tries_are_read_back_from_the_stop(string? because, int tries) =>
        Assert.Equal(tries, Pipeline.ConflictTries(because));

    [Fact]
    public void BEH_ORCH_11_the_resolve_task_says_how_to_resolve_each_shared_kind_of_file()
    {
        var task = ResolveStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!, "dev");

        Assert.Contains("git diff --name-only --diff-filter=U", task);
        Assert.Contains(".kit/memory.md is a log of notes: keep every line from both sides", task);
        Assert.Contains("A .beh spec: usually each side added its own behaviour blocks", task);
        Assert.Contains("keep dev's id and give the branch's behaviour the next free one", task);
        Assert.Contains("do not pick one: push nothing and say the run failed, naming that behaviour", task);
        Assert.Contains("A .tests.json map: keep every key from both sides", task);
        Assert.Contains("it must find nothing", task);
        // kit#1005: a branch that dev already built another way is a duplicate, not something to keep both of.
        Assert.Contains("If dev has already built what the branch builds", task);
        Assert.Contains("do not keep both versions or add code to honour both", task);
        Assert.True(task.Length <= KitRouter.MaxTask);
    }

    [Fact]
    public async Task BEH_ORCH_11_no_other_ticket_of_the_project_merges_while_its_resolve_run_is_in_flight()
    {
        // b (priority 1) is the top item and conflicts; a waits behind it. Another project is not held.
        using var rig = ResolveRig(null, BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("x", 3, "other"));
        rig.Merges.AnswerFor[PullOf(2)] = Conflicting;

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Equal(PipelineStage.Merge, ItemOf(rig, "b").Stage);
        Assert.True(ItemOf(rig, "x", "other").Merged);

        rig.Merges.Asked.Clear();
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Empty(rig.Merges.Asked);
        Assert.False(ItemOf(rig, "a").Merged);

        // Once the run has ended, a is looked at again only after b has merged (b is built again and is the top item).
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);
        rig.Merges.AnswerFor.Clear();
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(2)], rig.Merges.Asked);
        Assert.True(ItemOf(rig, "b").Merged);
    }

    [Fact]
    public void BEH_ORCH_11_the_resolve_task_says_which_branch_to_merge_into_and_what_not_to_do()
    {
        var bundle = ContextBundle.Parse(Specced("a")).Bundle!;

        var task = ResolveStage.BuildTask("demo", bundle, "dev");

        Assert.Contains("Check out branch kit/work/a from origin", task);
        Assert.Contains("Merge origin/dev into it", task);
        Assert.Contains("keeping the intent of both sides", task);
        Assert.Contains("whole test suite", task);
        Assert.Contains("push it to kit/work/a on origin", task);
        Assert.Contains("Do not open a pull request, do not touch any other branch, and never force-push", task);
        Assert.Contains("## Bundle (.kit/bundles/a.md)", task);
        Assert.True(task.Length <= KitRouter.MaxTask);
    }

    [Fact]
    public void BEH_ORCH_11_the_resolve_stage_runs_on_the_build_stages_model_and_turns_unless_set()
    {
        Assert.Null(KitSettings.ParseStageModelResolve(null));
        Assert.Null(KitSettings.ParseStageModelResolve(" "));
        Assert.Equal("claude-opus-5-5", KitSettings.ParseStageModelResolve(" claude-opus-5-5 "));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageModelResolve("not a model!"));
        Assert.Null(KitSettings.ParseStageTurnsResolve(null));
        Assert.Equal(9, KitSettings.ParseStageTurnsResolve(" 9 "));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageTurnsResolve("0"));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageTurnsResolve("many"));
        var settings = new KitSettings("d", "r", null, "dist");
        Assert.Equal((null, null), (settings.StageModelResolve, settings.StageTurnsResolve));

        Assert.Equal("claude-haiku-5-5", Orchestrator.ModelFor(PipelineStage.Merge, Models));
        Assert.Equal("m-res", Orchestrator.ModelFor(PipelineStage.Merge, Models with { Resolve = "m-res" }));
        Assert.Equal(StageTurnSettings.DefaultImplement, Orchestrator.TurnsFor(PipelineStage.Merge, StageTurnSettings.Defaults));
        Assert.Equal(5, Orchestrator.TurnsFor(PipelineStage.Merge, StageTurnSettings.Defaults with { Resolve = 5 }));
    }

    // ---- BEH-ORCH-12: Kit runs a private project's test suite itself -----------------------------------------

    private const string HeadA = "abc1234def5678";

    private const string HeadB = "fed9876cba4321";

    private static PullRequestMerge NeedsTest(string sha) => new() { NeedsTest = true, HeadSha = sha, Reason = $"no Kit test run has passed at {sha[..7]}" };

    [Fact]
    public async Task BEH_ORCH_12_a_merge_look_that_needs_a_test_starts_one_test_run_at_that_commit_on_the_pull_requests_branch()
    {
        using var rig = ResolveRig(new StageTurnSettings(10, 11, 12, 77), BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(("someone/demo", "dev", "claude-haiku-5-5", 77), (claim.Repo, claim.BaseBranch, claim.Model, claim.MaxTurns));
        Assert.Equal("test", claim.Stage);
        Assert.Contains("You are the test stage for project \"demo\"", claim.Task);
        Assert.Contains(HeadA, claim.Task);
        Assert.Contains("kit/work/a", claim.Task);
        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Test, WorkItemStatus.Running, PullOf(1)), (item.Stage, item.Status, item.PullRequest));
        Assert.Equal(TicketState.Built, rig.Tickets.Read("demo").Single().State);
        Assert.Contains(rig.Store.List(), r => r.Stage == "test");
        Assert.Equal([null], rig.Merges.TestedSha);

        // The next look neither asks for a merge nor starts a second run: the project has a test running.
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1)], rig.Merges.Asked);
        Assert.Null(rig.Claim());
    }

    // ---- kit#1005: a build whose cards another change built first is superseded, not tested or merged ----------

    private const string PendingA = "# kit:repo someone/demo@dev\n\nbehaviour BEH-A \"A user sees the list\"\n  actor engineer\n  pending\n";

    private const string BuiltA = "# kit:repo someone/demo@dev\n\nbehaviour BEH-A \"A user sees the list\"\n  actor engineer\n";

    // A planned ticket for BEH-A, built with BEH-A pending: the build run ends and its pull request is open.
    private static Rig BuiltWhilePending()
    {
        var store = new MemoryTicketStore();
        store.Save(PlannedSeed("p1"));
        var rig = new Rig(mergeJob: true, buildJob: true, tickets: store);
        rig.SetCorpus(PendingA);
        rig.Pipeline!.Resume();
        rig.Pipeline.JobTick(PipelineStage.Implement);
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("implement", build.Stage);
        Assert.Equal(200, rig.FinishWith(build, new { slug = "p1", text = Built("p1") }).Status);
        Assert.NotNull(ItemOf(rig, "p1").PullRequest);
        return rig;
    }

    [Theory]
    [InlineData("needs-test")]
    [InlineData("conflict")]
    [InlineData("waiting")]
    public async Task BEH_ORCH_11_a_build_whose_cards_were_built_on_the_base_meanwhile_stops_as_superseded_and_starts_no_run(string answer)
    {
        using var rig = BuiltWhilePending();
        rig.SetCorpus(BuiltA); // another change built BEH-A on dev while this one ran
        rig.Merges.Answer = answer switch
        {
            "needs-test" => NeedsTest(HeadA),
            "conflict" => new PullRequestMerge { Conflict = true, HeadSha = HeadA },
            _ => new PullRequestMerge { Waiting = true },
        };

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "p1");
        Assert.Equal((WorkItemStatus.Stopped, false), (item.Status, item.Merged));
        Assert.StartsWith(Pipeline.SupersededStop + "BEH-A", item.StoppedBecause);
        Assert.False(Pipeline.Retryable(item.StoppedBecause));
        Assert.Null(rig.Claim());
    }

    [Fact]
    public async Task BEH_ORCH_11_a_build_whose_cards_are_still_pending_on_the_base_goes_on_to_its_test()
    {
        // The other side of the seam: the base did not move, so the merge look tests the pull request as before.
        using var rig = BuiltWhilePending();
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal("test", Assert.IsType<PoolClaim>(rig.Claim()).Stage);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "p1").Status);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_build_of_a_card_that_was_already_built_is_a_refinement_and_is_never_superseded()
    {
        // A ticket refining a built card started with nothing pending, so a base without the pending line proves nothing.
        var store = new MemoryTicketStore();
        store.Save(PlannedSeed("p1"));
        using var rig = new Rig(mergeJob: true, buildJob: true, tickets: store);
        rig.SetCorpus(BuiltA);
        rig.Pipeline!.Resume();
        rig.Pipeline.JobTick(PipelineStage.Implement);
        Assert.Equal(200, rig.FinishWith(Assert.IsType<PoolClaim>(rig.Claim()), new { slug = "p1", text = Built("p1") }).Status);
        Assert.NotNull(ItemOf(rig, "p1").PullRequest);
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal("test", Assert.IsType<PoolClaim>(rig.Claim()).Stage);
    }

    [Fact]
    public async Task BEH_ORCH_11_a_superseded_check_never_stops_a_pull_request_that_merged()
    {
        using var rig = BuiltWhilePending();
        rig.SetCorpus(BuiltA); // its own merge is what removed the pending line
        rig.Merges.Answer = new PullRequestMerge { Merged = true };

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.True(ItemOf(rig, "p1").Merged);
        Assert.Null(ItemOf(rig, "p1").StoppedBecause);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_test_run_that_passed_is_remembered_and_the_next_merge_look_merges_that_commit()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, PullOf(1), false), (item.Stage, item.Status, item.PullRequest, item.Merged));
        Assert.Null(rig.Claim());

        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([null, HeadA], rig.Merges.TestedSha);
        Assert.True(ItemOf(rig, "a").Merged);
        Assert.Equal(TicketState.Merged, rig.Tickets.Read("demo").Single().State);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_test_run_that_failed_leaves_the_item_built_and_the_next_merge_look_starts_a_fix_run_at_that_head()
    {
        // claude-code-bot#151: five pull requests failed the spec gate at their merge-time test and each stopped for good.
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, null), (item.Stage, item.Status, item.StoppedBecause));
        Assert.Null(rig.Tickets.Read("demo").Single().BlockedBecause);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var fix = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("fix", fix.Stage);
        Assert.True(RunnerPool.GoesFirst(fix.Stage));
        Assert.Contains("You are the fix stage for project \"demo\"", fix.Task);
        Assert.Contains(HeadA, fix.Task);
        Assert.Contains("kit/work/a", fix.Task);
        Assert.Contains("Do not delete or weaken a test", fix.Task);
        Assert.Equal((PipelineStage.Merge, WorkItemStatus.Running), (ItemOf(rig, "a").Stage, ItemOf(rig, "a").Status));

        // The fix pushed a new head; the next look tests that one, not the red one.
        EndRun(rig, fix, true);
        rig.Merges.Answer = NeedsTest(HeadB);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var retest = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", retest.Stage);
        Assert.Contains(HeadB, retest.Task);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_fix_run_that_left_the_head_where_it_was_stops_the_item_with_why()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        // Still at HeadA: the fix run found the suite passing (claude-code-bot#151), so HeadA is tested once more, not fixed again.
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        var retest = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", retest.Stage);
        Assert.Contains(HeadA, retest.Task);

        // Red again at the same head: no third run of either kind, and the ticket stops saying both were tried.
        EndRunFailed(rig, retest, Red);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its tests still fail at abc1234 after a fix run changed nothing and a retest"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());
        Assert.True(Pipeline.Retryable(item.StoppedBecause));
    }

    [Fact]
    public async Task BEH_ORCH_12_a_red_that_a_retest_does_not_repeat_was_load_and_the_ticket_goes_on_to_merge()
    {
        // claude-code-bot#151, 2026-12-02: four kit tickets were red on the runner, their fix runs changed nothing, and the
        // same commits passed the same command elsewhere. A green retest is the head's verdict.
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true); // the retest passes

        var item = ItemOf(rig, "a");
        Assert.NotEqual(WorkItemStatus.Stopped, item.Status);
        Assert.Null(item.StoppedBecause);
    }

    [Fact]
    public void BEH_ORCH_12_a_fix_task_names_the_exact_test_command_that_judged_it_red()
    {
        var bundle = ContextBundle.Parse(Specced("a")).Bundle!;
        var task = FixStage.BuildTask("demo", bundle, "dev", HeadA, "bash scripts/test-suite.sh");

        Assert.Contains("run exactly `bash scripts/test-suite.sh`", task);
        Assert.Contains("If it passes, run it twice more", task);
        Assert.Contains("Kit then tests the commit once more", task);
        Assert.DoesNotContain(TestStage.WholeSuite, task);
        Assert.Contains("Do not delete or weaken a test", task);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_ticket_gets_at_most_two_fix_runs_and_a_failed_fix_run_says_so()
    {
        Assert.Equal(2, Pipeline.MaxFixRuns);
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        string[] heads = ["h0aaaaaaaa", "h1bbbbbbbb", "h2cccccccc"];
        for (var run = 0; run < Pipeline.MaxFixRuns; run++)
        {
            rig.Merges.Answer = NeedsTest(heads[run]);
            await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
            EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red); // the test at this head fails
            await rig.Pipeline.MergeTickAsync(CancellationToken.None);
            var fix = Assert.IsType<PoolClaim>(rig.Claim());
            Assert.Contains("You are the fix stage", fix.Task);
            EndRun(rig, fix, true);
        }

        rig.Merges.Answer = NeedsTest(heads[2]);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "its tests still fail at h2ccccc after 2 fix runs"), (item.Status, item.StoppedBecause));
        Assert.Null(rig.Claim());

        // A fix run that fails names itself, not a conflict resolution.
        using var other = ResolveRig(null, BuiltSeed("b", 2));
        other.Merges.Answer = NeedsTest(HeadA);
        await other.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(other, Assert.IsType<PoolClaim>(other.Claim()), Red);
        await other.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(other, Assert.IsType<PoolClaim>(other.Claim()), false);

        var failed = ItemOf(other, "b");
        Assert.Equal((WorkItemStatus.Stopped, "the fix run failed"), (failed.Status, failed.StoppedBecause));
        Assert.True(Pipeline.Retryable(failed.StoppedBecause));
    }

    [Theory]
    [InlineData("time exit 124")]
    [InlineData("claude exit 1")]
    [InlineData(null)]
    public async Task BEH_ORCH_12_a_test_run_that_ran_out_of_time_or_crashed_stops_the_item_and_starts_no_fix(string? failure)
    {
        // A run that never reached its verdict says nothing about the code, so there is nothing for a fix run to fix.
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        if (failure is null)
        {
            EndRun(rig, claim, false);
        }
        else
        {
            EndRunFailed(rig, claim, failure);
        }

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "the project's tests failed at abc1234"), (item.Status, item.StoppedBecause));

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1)], rig.Merges.Asked);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_ORCH_6_The_implement_task_says_code_only_its_test_calls_is_not_built()
    {
        // kit#948 met "the wake names the weakest stage" with a function nothing called: the wake is the bot's.
        var task = ImplementStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!);
        Assert.Contains(ImplementStage.Reachable, task);
        Assert.Contains("A function that only its test calls is not built", task);
        Assert.Contains("add a Flag saying so and write no code for it", task);
    }

    [Fact]
    public void BEH_ORCH_16_The_implement_task_says_a_card_is_built_only_when_its_tests_are_linked_and_pending_is_gone()
    {
        // kit#986 named NAV-6/7/8 in 14 test titles, linked none and left each pending, so the Queue offered them again.
        var task = ImplementStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!);
        Assert.Contains(ImplementStage.CloseCards, task);
        Assert.Contains("its `pending` line is deleted", task);
        Assert.Contains("\"contract left: <what is not built>\"", task);
    }

    [Fact]
    public void BEH_ORCH_6_The_implement_task_says_to_write_the_built_line_even_when_nothing_was_built()
    {
        // claude-code-bot#151: beh-users-13's run built nothing, flagged why, wrote no Built line, and was stopped for it.
        var task = ImplementStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!);
        Assert.Contains(ImplementStage.BuiltNothing, task);
        Assert.Contains("\"- nothing: <one-line reason>\"", task);
    }

    [Fact]
    public void BEH_CHATV2_3_The_implement_task_says_a_review_request_names_both_implementations()
    {
        // kit#1003, his 2026-12-11 07:55Z note: Chat v2 asks a review request as buttons, so each choice names its reading.
        var task = ImplementStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!);
        Assert.Contains(ImplementStage.ReviewChoices, task);
        Assert.Contains("\"Approve to <the reading you built>; deny to <the other reading>\"", task);
        Assert.Contains("never write \"keep this reading\"", task);
    }

    [Fact]
    public void BEH_ORCH_6_The_implement_task_says_to_name_each_failing_test_not_count_it()
    {
        // claude-code-bot#151: beh-projconf-1's run counted 2 failures as ICU; they were its own BEH-STAGE-10/EPIC-5 breaks.
        var task = ImplementStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!);
        Assert.Contains(ImplementStage.NameFailures, task);
        Assert.Contains("name each failing test in the Built line", task);
        Assert.Contains("a test your change broke is yours to fix", task);
    }

    [Fact]
    public void BEH_ORCH_2_Design_implement_and_review_are_told_a_cited_note_may_not_be_on_their_branch_yet()
    {
        // claude-code-bot#151: his notes live on kit/hosted until he commits them, so a design run that looked for one on
        // its branch stopped epic-work-left, and another flagged notes-show-triage-tag high, on that alone.
        var bundle = ContextBundle.Parse(Specced("a", "unsure (level: high)")).Bundle!;
        Assert.Contains(FlagLevels.NotesNotYetOnBranch, DesignStage.BuildTask("demo", "spec.beh", bundle));
        Assert.Contains(FlagLevels.NotesNotYetOnBranch, ImplementStage.BuildTask("demo", bundle));
        Assert.Contains(FlagLevels.NotesNotYetOnBranch, ReviewStage.BuildTask("demo", bundle));
        Assert.Contains("not a reason to flag, escalate or stop", FlagLevels.NotesNotYetOnBranch);
    }

    [Fact]
    public void BEH_ORCH_12_build_resolve_fix_and_test_all_name_the_same_whole_suite_with_its_ci_steps()
    {
        // claude-code-bot#151: the build ran the test projects, the test run ran every CI step, and only the second ran the spec gate.
        Assert.Contains(".github/workflows", TestStage.WholeSuite);
        Assert.Contains("spec gate", TestStage.WholeSuite);
        var bundle = ContextBundle.Parse(Specced("a")).Bundle!;
        Assert.Contains(TestStage.WholeSuite, ImplementStage.BuildTask("demo", bundle));
        Assert.Contains(TestStage.WholeSuite, ResolveStage.BuildTask("demo", bundle, "dev"));
        Assert.Contains(TestStage.WholeSuite, FixStage.BuildTask("demo", bundle, "dev", HeadA));
        Assert.Contains(TestStage.WholeSuite, TestStage.BuildTask("demo", bundle, "dev", HeadA));
    }

    [Fact]
    public void BEH_ORCH_12_the_fix_task_may_mark_pending_a_card_its_branch_added_but_not_one_built_on_the_base()
    {
        // claude-code-bot#151: kit#832 added two unbuilt cards; the fix run was told never to mark a card pending, so
        // it changed nothing and the ticket stopped at every restart's retry.
        var task = FixStage.BuildTask("demo", ContextBundle.Parse(Specced("a")).Bundle!, "dev", HeadA);

        Assert.Contains("a card the branch added but did not build (give it a `pending` line)", task);
        Assert.Contains("repeats one already in the spec (delete it", task);
        Assert.Contains("do not mark pending a card that is built on dev", task);
    }

    [Fact]
    public async Task BEH_ORCH_19_a_lost_test_run_leaves_the_ticket_built_and_the_next_merge_look_tests_it_again()
    {
        // kit#768's test run was lost at the 2026-11-19 20:17Z restart, which blocked it as "tests failed".
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        var lost = Assert.IsType<PoolClaim>(rig.Claim());

        // As RunnerPoolRoutes.FailLost does it: the run is failed as lost, then its item is told.
        rig.Store.SetStatus(lost.Id, AgentRunStatus.Failed, DateTimeOffset.UtcNow, RunnerPool.LostFailure);
        rig.Pipeline.RunEnded(lost.Id, false, failure: RunnerPool.LostFailure);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, null), (item.Stage, item.Status, item.StoppedBecause));
        Assert.Null(rig.Tickets.Read("demo").Single().BlockedBecause);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.NotEqual(lost.Id, Assert.IsType<PoolClaim>(rig.Claim()).Id);
    }

    [Fact]
    public async Task BEH_ORCH_19_a_test_run_lost_three_times_in_a_row_blocks_the_ticket_rather_than_testing_for_ever()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);

        for (var run = 1; run <= Pipeline.RunRetries + 1; run++)
        {
            await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
            var lost = Assert.IsType<PoolClaim>(rig.Claim());
            rig.Store.SetStatus(lost.Id, AgentRunStatus.Failed, DateTimeOffset.UtcNow, RunnerPool.LostFailure);
            rig.Pipeline.RunEnded(lost.Id, false, failure: RunnerPool.LostFailure);
        }

        var item = ItemOf(rig, "a");
        Assert.Equal((WorkItemStatus.Stopped, "the test run was lost, 3 runs in a row"), (item.Status, item.StoppedBecause));
        Assert.Equal((TicketState.Built, item.StoppedBecause), (rig.Tickets.Read("demo").Single().State, rig.Tickets.Read("demo").Single().BlockedBecause));
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Null(rig.Claim());
    }

    // ---- BEH-ORCH-21: the pipeline waits out the subscription's usage limit ------------------------------------

    // Two hours after a Ticking clock's start, as the runner reports a run that ended on the usage limit.
    private const string Limited = "limit exit 1 resets 2026-11-07T14:00:00Z";

    [Fact]
    public void BEH_ORCH_21_a_build_run_that_meets_the_usage_limit_spends_no_try_and_nothing_starts_until_the_reset()
    {
        // claude-code-bot#151: twice in 24 hours a usage limit spent every ticket's retries and blocked them until a redeploy.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var build = Specced(rig);

        // No retries at all, so an ordinary failure would block the ticket here.
        EndRunFailed(rig, build, Limited);

        var item = ItemOf(rig, "list-sorting");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Queued, null), (item.Stage, item.Status, item.StoppedBecause));
        Assert.Null(Ticket(rig).BlockedBecause);
        Assert.Equal("Paused: usage limit, resumes 14:00Z", rig.Pipeline!.PausedNote());
        Assert.Equal("Paused: usage limit, resumes 14:00Z", Assert.IsType<PipelineItemList>(rig.Router.Route("GET", "/api/pipeline").Body).Paused);
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromMinutes(119));
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromMinutes(1));
        var again = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.NotEqual(build.Id, again.Id);
        Assert.Contains("You are the implement stage", again.Task);
        Assert.Null(rig.Pipeline.PausedNote());
    }

    [Fact]
    public void BEH_ORCH_21_a_ticket_that_meets_the_limit_more_than_three_times_in_a_row_spends_a_try_and_does_not_pause()
    {
        // A run whose own failure only reads like the limit must not run for ever, free, every half hour.
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        var build = Specced(rig);
        string LimitIn1h() => $"limit exit 1 resets {clock.GetUtcNow().AddHours(1).UtcDateTime:yyyy-MM-dd'T'HH:mm:ss'Z'}";

        for (var ended = 1; ended <= Pipeline.MaxLimitEnds; ended++)
        {
            EndRunFailed(rig, build, LimitIn1h());
            Assert.Equal(WorkItemStatus.Queued, ItemOf(rig, "list-sorting").Status);
            clock.Advance(TimeSpan.FromHours(1));
            build = Assert.IsType<PoolClaim>(rig.Claim());
        }

        var last = LimitIn1h();
        EndRunFailed(rig, build, last);

        // No retries in this rig, so the ordinary path blocks it at once.
        Assert.Equal((WorkItemStatus.Stopped, $"the implement run failed ({last})"), (ItemOf(rig, "list-sorting").Status, ItemOf(rig, "list-sorting").StoppedBecause));
        Assert.Null(rig.Pipeline!.PausedNote());
    }

    [Fact]
    public void BEH_ORCH_21_a_triage_that_meets_the_usage_limit_reads_the_same_notes_after_the_reset()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        rig.Note("Sort the list by date");

        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Limited);
        rig.Note("And by name");
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromHours(2));
        var again = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("Sort the list by date", again.Task);
        Assert.Contains("And by name", again.Task);
    }

    [Fact]
    public async Task BEH_ORCH_21_a_fix_run_that_meets_the_usage_limit_is_not_counted_and_the_look_after_the_reset_starts_it_again()
    {
        var clock = new Ticking();
        using var rig = ResolveRig(null, clock, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        var fix = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("fix", fix.Stage);

        EndRunFailed(rig, fix, Limited);

        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done, null), (item.Stage, item.Status, item.StoppedBecause));
        var asked = rig.Merges.Asked.Count;
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Equal(asked, rig.Merges.Asked.Count);
        Assert.Null(rig.Claim());

        // Still at HeadA, but the fix did nothing because it could not run: another fix run, not "a fix run changed nothing".
        clock.Advance(TimeSpan.FromHours(2));
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Equal("fix", Assert.IsType<PoolClaim>(rig.Claim()).Stage);
        Assert.Null(ItemOf(rig, "a").StoppedBecause);
    }

    [Fact]
    public void BEH_ORCH_21_at_the_reset_a_ticket_a_run_blocked_gets_one_more_go()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        EndRunFailed(rig, Specced(rig), "claude exit 1");
        Assert.Equal("the implement run failed (claude exit 1)", Ticket(rig).BlockedBecause);

        // Any run meeting the limit pauses the pipeline, even one it did not start: the limit is the whole account's.
        rig.Pipeline!.RunEnded("not-the-pipelines", false, failure: Limited);
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromHours(2));

        Assert.Contains("You are the implement stage", Assert.IsType<PoolClaim>(rig.Claim()).Task);
        Assert.Null(Ticket(rig).BlockedBecause);
        Assert.Equal("Trying again now the usage limit has reset: the block was a run's, not a decision (the implement run failed (claude exit 1))", rig.Tickets.Comments("demo", "list-sorting").Last().Body);
    }

    [Fact]
    public void BEH_ORCH_21_a_restart_during_the_pause_keeps_it_from_the_failed_runs_record()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        foreach (var failure in new[] { "limit exit 1 resets 2026-11-07T11:00:00Z", Limited, "claude exit 1" })
        {
            var run = rig.Store.Create(ISessionStore.Operator, "demo", "claude-haiku-5-5", "hash", clock.GetUtcNow().AddHours(-1), null, "build");
            rig.Store.SetStatus(run.Id, AgentRunStatus.Failed, clock.GetUtcNow(), failure);
        }

        rig.Pipeline!.Resume();

        Assert.Equal("Paused: usage limit, resumes 14:00Z", rig.Pipeline.PausedNote());
        rig.Note("Sort the list by date");
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal("triage", Assert.IsType<PoolClaim>(rig.Claim()).Stage);
    }

    [Fact]
    public void BEH_ORCH_21_a_reset_already_past_still_pauses_a_minute_and_a_day_far_off_at_most_eight()
    {
        var clock = new Ticking();
        using var past = new Rig(clock: clock);
        past.Pipeline!.RunEnded("x", false, failure: "limit exit 1 resets 2026-11-07T11:00:00Z");
        Assert.Equal("Paused: usage limit, resumes 12:01Z", past.Pipeline.PausedNote());

        using var far = new Rig(clock: clock);
        far.Pipeline!.RunEnded("x", false, failure: "limit exit 1 resets 2027-11-07T11:00:00Z");
        Assert.Equal("Paused: usage limit, resumes 2026-11-15 12:00Z", far.Pipeline.PausedNote());
    }

    [Fact]
    public async Task BEH_ORCH_12_a_head_that_moved_after_a_pass_is_tested_again_at_the_new_commit()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        // The merger sees a new head: the pass at HeadA does not cover it.
        rig.Merges.Answer = NeedsTest(HeadB);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal([null, HeadA], rig.Merges.TestedSha);
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains(HeadB, second.Task);
        Assert.DoesNotContain(HeadA, second.Task);
        Assert.Equal(PipelineStage.Test, ItemOf(rig, "a").Stage);
        Assert.Equal(2, rig.Store.List().Count(r => r.Stage == "test"));

        EndRun(rig, second, true);
        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal(HeadB, rig.Merges.TestedSha[^1]);
        Assert.True(ItemOf(rig, "a").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_project_with_another_run_in_flight_starts_no_test_and_the_item_stays_built()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Note("something to triage");
        Assert.IsType<PoolClaim>(rig.Claim());
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal([PullOf(1)], rig.Merges.Asked);
        var item = ItemOf(rig, "a");
        Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done), (item.Stage, item.Status));
        Assert.Null(rig.Claim());
        Assert.DoesNotContain(rig.Store.List(), r => r.Stage == "test");
    }

    [Fact]
    public async Task BEH_ORCH_12_a_test_the_merge_job_could_not_start_gets_the_projects_next_free_slot_before_another_build()
    {
        // His 2026-11-19 21:07Z comment on claude-code-bot#145: "I don't see the merge runners at all". The build job took
        // a freed project at once, while the merge look was still asking GitHub, so with tickets planned no test ever ran.
        var store = new MemoryTicketStore();
        foreach (var ticket in new[] { BuiltSeed("a", 1), PlannedSeed("p1", 1), PlannedSeed("p2", 2) })
        {
            store.Save(ticket);
        }

        using var rig = new Rig(mergeJob: true, buildJob: true, tickets: store);
        rig.Pipeline!.Resume();
        rig.Pipeline.JobTick(PipelineStage.Implement);
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("implement", build.Stage);

        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.DoesNotContain(rig.Store.List(), r => r.Stage == "test");

        // The build ends: the build job, looking first, leaves the project for the merge job's test.
        EndRun(rig, build, true);
        rig.Pipeline.JobTick(PipelineStage.Implement);
        Assert.Equal(WorkItemStatus.Queued, ItemOf(rig, "p2").Status);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        var test = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", test.Stage);

        // Once the test is going, the merge job wants nothing more: when it ends, the build job takes the project again.
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(rig, test, true);
        rig.Pipeline.JobTick(PipelineStage.Implement);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "p2").Status);
    }

    [Fact]
    public async Task BEH_ORCH_12_with_only_the_merge_job_on_a_run_that_ends_leaves_the_project_for_the_test_the_merge_job_wants()
    {
        // His 2026-11-20 01:20Z comment on claude-code-bot#145: "I still don't see things getting merged". Production runs
        // the merge job alone, so a planned ticket's build starts the moment the run before it ends, never from a job tick,
        // and the reservation above was read by the build job only: seven pull requests were built overnight, none tested.
        var store = new MemoryTicketStore();
        foreach (var ticket in new[] { BuiltSeed("a", 1), PlannedSeed("p1", 1), PlannedSeed("p2", 2) })
        {
            store.Save(ticket);
        }

        using var rig = new Rig(mergeJob: true, tickets: store);
        rig.Pipeline!.Resume();
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("implement", build.Stage);

        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.DoesNotContain(rig.Store.List(), r => r.Stage == "test");

        // The build ends: the next planned ticket waits, and the merge job's next look starts the test.
        EndRun(rig, build, true);
        Assert.Equal(WorkItemStatus.Queued, ItemOf(rig, "p2").Status);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        var test = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", test.Stage);

        // When the test ends, the waiting build goes.
        EndRun(rig, test, true);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "p2").Status);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_reservation_the_merge_job_no_longer_needs_starts_what_waited_behind_it()
    {
        // The merge job wanted the project, then found nothing to test (the pull request was merged elsewhere): the build
        // that waited must not wait for some other run's end that may never come.
        var store = new MemoryTicketStore();
        foreach (var ticket in new[] { BuiltSeed("a", 1), PlannedSeed("p1", 1), PlannedSeed("p2", 2) })
        {
            store.Save(ticket);
        }

        using var rig = new Rig(mergeJob: true, tickets: store);
        rig.Pipeline!.Resume();
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        EndRun(rig, build, true);
        Assert.Equal(WorkItemStatus.Queued, ItemOf(rig, "p2").Status);

        rig.Merges.Answer = new PullRequestMerge { Merged = true };
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.True(ItemOf(rig, "a").Merged);
        Assert.Equal(WorkItemStatus.Running, ItemOf(rig, "p2").Status);
    }

    [Fact]
    public async Task BEH_ORCH_12_no_other_ticket_of_the_project_merges_while_its_test_run_is_in_flight()
    {
        // b (priority 1) is the top item and needs a test; a waits behind it. Another project is not held.
        using var rig = ResolveRig(null, BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("x", 3, "other"));
        rig.Merges.AnswerFor[PullOf(2)] = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Equal(PipelineStage.Test, ItemOf(rig, "b").Stage);
        Assert.True(ItemOf(rig, "x", "other").Merged);

        rig.Merges.Asked.Clear();
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Empty(rig.Merges.Asked);
        Assert.False(ItemOf(rig, "a").Merged);
    }

    // ---- BEH-ORCH-18: the merge train --------------------------------------------------------------------------

    private const string TrainHead = "7a1n0000000000000000000000000000000000aa";

    private const string BaseHead = "ba5e0000000000000000000000000000000000bb";

    // A merger that can also build trains: GitHub's side of BEH-ORCH-18, with the head each pull request rode at named after it.
    private sealed class TrainMerger : IPullRequestMerger, IMergeTrain
    {
        // The rig's own merger, for the single way.
        public Merger Single { get; set; } = new();

        public bool Private { get; set; } = true;

        public HashSet<string> Conflicts { get; } = [];

        public string Base { get; set; } = BaseHead;

        public List<(string Repository, string Base, string Branch, IReadOnlyList<string> Pulls)> Built { get; } = [];

        public List<(string Url, string Sha)> MergedAt { get; } = [];

        // Pull requests whose head moved after the train was built, so GitHub will not merge the commit it rode at.
        public HashSet<string> Moved { get; } = [];

        public Task<IPullRequestMerge> MergeIfGreenAsync(string pullRequestUrl, string? repository, CancellationToken cancellationToken, bool updateFirst = false, string? testedSha = null) =>
            Single.MergeIfGreenAsync(pullRequestUrl, repository, cancellationToken, updateFirst, testedSha);

        public Task<TrainBuilt> BuildAsync(string repository, string baseBranch, string trainBranch, IReadOnlyList<string> pullRequestUrls, CancellationToken cancellationToken)
        {
            Built.Add((repository, baseBranch, trainBranch, pullRequestUrls));
            return Task.FromResult(Private
                ? new TrainBuilt(TrainHead, Base, pullRequestUrls.Where(u => !Conflicts.Contains(u)).Select(u => (u, HeadAt(u))).ToList(), pullRequestUrls.Where(Conflicts.Contains).ToList())
                : new TrainBuilt(null, null, [], [], NotPrivate: true));
        }

        public Task<string?> MergeAtAsync(string pullRequestUrl, string headSha, CancellationToken cancellationToken)
        {
            MergedAt.Add((pullRequestUrl, headSha));
            return Task.FromResult<string?>(Moved.Contains(pullRequestUrl) ? "its head moved since the train was built" : null);
        }

        public Task<string?> HeadOfAsync(string repository, string branch, CancellationToken cancellationToken) => Task.FromResult<string?>(Base);

        public static string HeadAt(string url) => "head-of-" + url[(url.LastIndexOf('/') + 1)..];
    }

    private static (Rig Rig, TrainMerger Train) TrainRig(params PipelineTicket[] seeded)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in seeded)
        {
            store.Save(ticket);
        }

        var train = new TrainMerger();
        var rig = new Rig(PriorityCorpus(), mergeJob: true, tickets: store, merger: train);
        train.Single = rig.Merges;
        rig.Merges.Answer = NeedsTest(HeadA);
        rig.AddProject("other");
        rig.Pipeline!.Resume();
        return (rig, train);
    }

    [Fact]
    public async Task BEH_ORCH_18_built_tickets_on_one_private_repo_ride_one_train_and_one_test_run_tests_it()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("c", 3, "demo", "BEH-B"));
        using var _ = rig;

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var built = Assert.Single(train.Built);
        Assert.Equal(("someone/demo", "dev", "kit/train/dev"), (built.Repository, built.Base, built.Branch));
        Assert.Equal(3, built.Pulls.Count);
        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", claim.Stage);
        Assert.Contains("kit/train/dev", claim.Task);
        Assert.Contains(TrainHead, claim.Task);
        Assert.Single(rig.Store.List(), r => r.Stage == "test");

        // While it runs, nothing of the project is merged or tested alone, and the train is not built again.
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Single(train.Built);
        Assert.Null(rig.Claim());
    }

    // ---- BEH-ORCH-18 slice 2: a project that names its suite (# kit:test) has it run with no model call ---------

    private static void NameSuite(Rig rig, string line)
    {
        var file = Path.Combine(rig.Root, "demo.beh");
        File.WriteAllText(file, line + "\n" + File.ReadAllText(file));
    }

    [Fact]
    public async Task BEH_ORCH_18_a_test_run_of_a_project_with_a_test_line_carries_the_command_and_the_branch_and_commit_its_task_names()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        NameSuite(rig, "# kit:test   ./ci.sh --all  ");
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", claim.Stage);
        Assert.Equal(("./ci.sh --all", "kit/work/a", HeadA), (claim.TestCommand, claim.TestBranch, claim.TestSha));
        // The task still says it all, for a runner older than the command.
        Assert.Contains("kit/work/a", claim.Task);
        Assert.Contains(HeadA, claim.Task);
    }

    [Fact]
    public async Task BEH_ORCH_12_a_fix_run_of_a_project_with_a_test_line_is_told_that_command_and_is_still_an_agent()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        NameSuite(rig, "# kit:test bash scripts/test-suite.sh");
        rig.Merges.Answer = NeedsTest(HeadA);
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRunFailed(rig, Assert.IsType<PoolClaim>(rig.Claim()), Red);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        var fix = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("fix", fix.Stage);
        Assert.Contains("run exactly `bash scripts/test-suite.sh`", fix.Task);
        Assert.Null(fix.TestCommand); // a fix run is the model's: only a test run is the command alone
    }

    [Fact]
    public async Task BEH_ORCH_18_a_test_run_of_a_project_with_no_test_line_carries_no_command()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", claim.Stage);
        Assert.Equal((null, null, null), (claim.TestCommand, claim.TestBranch, claim.TestSha));
    }

    [Fact]
    public async Task BEH_ORCH_18_a_trains_test_run_with_a_test_line_runs_the_command_on_the_train_branch_at_the_train_head()
    {
        var (rig, _) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _r = rig;
        NameSuite(rig, "# kit:test make test");

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(("make test", "kit/train/dev", TrainHead), (claim.TestCommand, claim.TestBranch, claim.TestSha));
    }

    [Fact]
    public void BEH_ORCH_18_only_a_test_run_carries_a_command()
    {
        using var rig = new Rig("# kit:test make test\n" + Corpus);

        rig.Note("a page that exports the list");

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.NotEqual("test", claim.Stage);
        Assert.Null(claim.TestCommand);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_ticket_on_an_app_reads_the_test_line_from_its_projects_primary_file()
    {
        // demo's primary is "other": the line there names the suite, and one in demo's own file is not read.
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        NameSuite(rig, "# kit:project other\n# kit:test ./not-this.sh");
        File.WriteAllText(Path.Combine(rig.Root, "other.beh"), "# kit:test ./project-wide.sh\n" + File.ReadAllText(Path.Combine(rig.Root, "other.beh")));
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        Assert.Equal("./project-wide.sh", Assert.IsType<PoolClaim>(rig.Claim()).TestCommand);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_primary_file_that_cannot_be_read_falls_back_to_the_agents_test_run()
    {
        using var rig = ResolveRig(null, BuiltSeed("a", 1));
        NameSuite(rig, "# kit:project gone");
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", claim.Stage);
        Assert.Null(claim.TestCommand);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_repo_refused_a_train_once_is_asked_again_at_the_next_look()
    {
        // The refusal is about the pull requests of that look (one had its own Actions run), not the repo for ever.
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        rig.Merges.Answer = new PullRequestMerge { Waiting = true };
        train.Private = false;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Null(rig.Claim());

        train.Private = true;
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal(2, train.Built.Count);
        Assert.Contains("kit/train/dev", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_18_with_only_the_merge_job_on_a_train_gets_its_lead_projects_next_free_slot()
    {
        // Production's shape (claude-code-bot#145, 2026-11-20): builds start as runs end, not from a job.
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), PlannedSeed("p1", 1), PlannedSeed("p2", 2));
        using var _ = rig;
        var build = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("implement", build.Stage);

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Null(rig.Claim());

        EndRun(rig, build, true);
        Assert.Equal(WorkItemStatus.Queued, ItemOf(rig, "p2").Status);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        var test = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("test", test.Stage);
        Assert.Contains("kit/train/dev", test.Task);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_train_test_run_is_shown_as_the_work_item_of_the_tickets_riding_it()
    {
        // Runs → Now shows what is riding on the test run, so he can see it without opening the bundles.
        var (rig, _) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("c", 3, "demo", "BEH-C"));
        using var _r = rig;

        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);

        var run = Assert.Single(rig.Store.List(), r => r.Stage == "test");
        Assert.Equal("train: b, a, c", run.WorkItem);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_restart_forgets_the_train_and_the_next_look_builds_it_again()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.Single(train.Built);

        // Kit restarts: the tickets are kept, but the train and its test run are not (held in memory only).
        using var restarted = new Rig(PriorityCorpus(), mergeJob: true, tickets: rig.Tickets, merger: train, root: rig.Root);
        restarted.Pipeline!.Resume();
        Assert.Null(restarted.Claim());

        await restarted.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal(2, train.Built.Count);
        Assert.Contains("kit/train/dev", Assert.IsType<PoolClaim>(restarted.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_rider_whose_head_moved_is_refused_and_the_riders_after_it_go_the_single_way()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("c", 3, "demo", "BEH-C"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        var order = train.Built[0].Pulls;
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);
        train.Moved.Add(order[1]);
        rig.Merges.Asked.Clear();

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        // The first rider merged at the commit it rode at; the second was refused and the look stopped there, so the
        // third was never tried through the train.
        Assert.Equal(order.Take(2).Select(u => (u, TrainMerger.HeadAt(u))).ToList(), train.MergedAt);
        Assert.Single(train.Built);

        // The riders that did not merge go the single way: the first rider is not asked again, and the second is.
        Assert.DoesNotContain(order[0], rig.Merges.Asked);
        Assert.Contains(order[1], rig.Merges.Asked);
        Assert.DoesNotContain("kit/train/", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_train_that_passed_merges_each_pull_request_in_order_at_the_commit_it_rode_at()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        var order = train.Built[0].Pulls;
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal(order.Select(u => (u, TrainMerger.HeadAt(u))).ToList(), train.MergedAt);
        Assert.True(ItemOf(rig, "a").Merged);
        Assert.True(ItemOf(rig, "b").Merged);
        Assert.All(rig.Tickets.Read("demo"), t => Assert.Equal(TicketState.Merged, t.State));
    }

    [Fact]
    public async Task BEH_ORCH_18_a_base_that_moved_after_the_train_was_built_merges_nothing_and_the_train_is_built_again()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);
        train.Base = "m0ved000000000000000000000000000000000cc";

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Empty(train.MergedAt);
        Assert.False(ItemOf(rig, "a").Merged);
        Assert.Equal(2, train.Built.Count);
        Assert.Equal("test", Assert.IsType<PoolClaim>(rig.Claim()).Stage);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_passed_train_whose_base_cannot_be_read_waits_and_one_whose_rider_changed_merges_nothing()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), true);

        // GitHub could not say where the base is: nothing is merged, nothing is rebuilt, and no test is paid for again.
        train.Base = null!;
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Empty(train.MergedAt);
        Assert.Single(train.Built);
        Assert.Null(rig.Claim());

        // A triage rewrote a rider's bundle meanwhile, so it is no longer built: the train without it was never tested, and
        // none of it is merged.
        train.Base = BaseHead;
        rig.Note("b should also sort by name");
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal(200, rig.FinishWith(triage, new { slug = "b", text = BundleText("b") }).Status);
        Assert.False(rig.Pipeline.Items().Any(i => i.Project == "demo" && i.Slug == "b" && i is { Stage: PipelineStage.Implement, Status: WorkItemStatus.Done }));
        await rig.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Empty(train.MergedAt);
        Assert.False(ItemOf(rig, "a").Merged);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_train_that_failed_stops_no_ticket_and_its_riders_go_the_single_way()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        EndRun(rig, Assert.IsType<PoolClaim>(rig.Claim()), false);

        Assert.All(new[] { ItemOf(rig, "a"), ItemOf(rig, "b") }, i => Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done), (i.Stage, i.Status)));
        rig.Merges.Asked.Clear();

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Single(train.Built);
        Assert.Single(rig.Merges.Asked);
        var alone = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains(HeadA, alone.Task);
        Assert.DoesNotContain("kit/train/", alone.Task);
    }

    [Fact]
    public async Task BEH_ORCH_19_a_train_whose_test_run_was_lost_is_built_again_rather_than_sending_its_riders_the_single_way()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var _ = rig;
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        var lost = Assert.IsType<PoolClaim>(rig.Claim());
        rig.Store.SetStatus(lost.Id, AgentRunStatus.Failed, DateTimeOffset.UtcNow, RunnerPool.LostFailure);
        rig.Pipeline.RunEnded(lost.Id, false, failure: RunnerPool.LostFailure);

        Assert.All(new[] { ItemOf(rig, "a"), ItemOf(rig, "b") }, i => Assert.Equal((PipelineStage.Implement, WorkItemStatus.Done), (i.Stage, i.Status)));

        await rig.Pipeline.MergeTickAsync(CancellationToken.None);

        Assert.Equal(2, train.Built.Count);
        Assert.Contains("kit/train/", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_18_a_rider_that_conflicts_leaves_the_train_and_a_public_repo_gets_none()
    {
        var (rig, train) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"), BuiltSeed("c", 3, "demo", "BEH-B"));
        using var _ = rig;
        train.Conflicts.Add(PullOf(3));
        await rig.Pipeline!.MergeTickAsync(CancellationToken.None);
        Assert.DoesNotContain(PullOf(3), Assert.IsType<PoolClaim>(rig.Claim()).Task.Split('\n').First(l => l.StartsWith("This branch is a merge train", StringComparison.Ordinal)));

        var (open, publicTrain) = TrainRig(BuiltSeed("a", 1, "demo", "BEH-B"), BuiltSeed("b", 2, "demo", "BEH-A"));
        using var __ = open;
        publicTrain.Private = false;
        await open.Pipeline!.MergeTickAsync(CancellationToken.None);
        await open.Pipeline.MergeTickAsync(CancellationToken.None);
        Assert.Single(publicTrain.Built);
        Assert.DoesNotContain("kit/train/", Assert.IsType<PoolClaim>(open.Claim()).Task);
    }

    [Fact]
    public async Task BEH_ORCH_12_with_the_merge_switch_off_no_test_is_asked_for_or_run()
    {
        using var rig = MergeRig(mergeJob: false, merge: true, BuiltSeed("a", 1));
        rig.Merges.Answer = NeedsTest(HeadA);

        await rig.Pipeline!.MergeReadyAsync(CancellationToken.None);

        Assert.Equal([false], rig.Merges.UpdateFirst);
        Assert.Equal([null], rig.Merges.TestedSha);
        Assert.Null(rig.Claim());
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Test);
    }

    [Fact]
    public void BEH_ORCH_12_the_test_task_names_the_commit_and_branch_and_forbids_changing_anything()
    {
        var bundle = ContextBundle.Parse(Specced("a")).Bundle!;

        var task = TestStage.BuildTask("demo", bundle, "dev", HeadA);

        Assert.Contains($"check out exactly commit {HeadA} (a detached checkout)", task);
        Assert.Contains("Fetch branch kit/work/a from origin", task);
        Assert.Contains("whole test suite", task);
        Assert.Contains("the run succeeds only if the whole suite passed at that commit", task);
        Assert.Contains($"must END with exactly one of these two lines", task);
        Assert.Contains($"`KIT-TEST: PASS {HeadA}`", task);
        Assert.Contains("`KIT-TEST: FAIL`", task);
        Assert.Contains($"checked out at commit {HeadA} when you finish: the runner checks HEAD", task);
        Assert.Contains("do not edit, commit or push anything, do not open a pull request", task);
        Assert.Contains("## Bundle (.kit/bundles/a.md)", task);
        Assert.True(task.Length <= KitRouter.MaxTask);
    }

    [Fact]
    public void BEH_ORCH_12_the_test_stage_runs_on_triages_model_and_the_build_stages_turns_unless_set()
    {
        Assert.Null(KitSettings.ParseStageModelTest(null));
        Assert.Null(KitSettings.ParseStageModelTest(" "));
        Assert.Equal("claude-opus-5-5", KitSettings.ParseStageModelTest(" claude-opus-5-5 "));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageModelTest("not a model!"));
        Assert.Null(KitSettings.ParseStageTurnsTest(null));
        Assert.Equal(9, KitSettings.ParseStageTurnsTest(" 9 "));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageTurnsTest("0"));
        Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageTurnsTest("many"));
        var settings = new KitSettings("d", "r", null, "dist");
        Assert.Equal((null, null), (settings.StageModelTest, settings.StageTurnsTest));

        var models = Models with { Triage = "m-tri", Implement = "m-build" };
        Assert.Equal("m-tri", Orchestrator.ModelFor(PipelineStage.Test, models));
        Assert.Equal("m-test", Orchestrator.ModelFor(PipelineStage.Test, models with { Test = "m-test" }));
        Assert.Equal(StageTurnSettings.DefaultImplement, Orchestrator.TurnsFor(PipelineStage.Test, StageTurnSettings.Defaults));
        Assert.Equal(5, Orchestrator.TurnsFor(PipelineStage.Test, StageTurnSettings.Defaults with { Test = 5 }));
    }

    // ---- BEH-TICKET-1 to 4: a ticket is not a spec; triage turns loose input into a change and a ticket; blocked is a tag;
    // technical design and implementation follow a ready ticket. The same rig as the BEH-ORCH cards above.

    // A question for him an escalated review raises, with the default he gets if he stays silent (BEH-TICKET-3).
    private const string Question = "which sort order does he want? Silence: sort by date, newest first";

    private static string Escalated(string text, string question) => text.Replace("Cards:", $"Review: escalated — {question}\nCards:");

    [Fact]
    public void BEH_TICKET_1_a_ticket_on_the_board_shows_its_status_and_open_questions_and_no_spec_text()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");

        var list = Assert.IsType<TicketList>(rig.Router.Route("GET", "/api/projects/demo/tickets").Body);

        var ticket = Assert.Single(list.Tickets);
        Assert.Equal(("ready", "the design run failed"), (ticket.State, ticket.BlockedBecause));
        Assert.Equal(["Blocked: the design run failed"], ticket.Comments.Select(c => c.Body));
        Assert.Equal(new[] { "Slug", "Title", "State", "Priority", "Cards", "PullRequest", "BlockedBecause", "DependsOn", "WaitingOn", "Comments" }, typeof(ITicketView).GetProperties().Select(p => p.Name));
        var json = JsonSerializer.Serialize(list);
        Assert.DoesNotContain("src/List.cs", json);
        Assert.DoesNotContain("sort by date", json);
    }

    [Fact]
    public void BEH_TICKET_1_the_spec_of_a_change_is_read_from_that_changes_feature_branch()
    {
        using var rig = new Rig();

        var spec = Triaged(rig);

        Assert.Contains("Check out branch kit/work/list-sorting from origin", spec.Task);
        Assert.Contains("Read the cards under Cards in the spec at demo.beh", spec.Task);
        Assert.Equal("kit/work/list-sorting", TriageStage.Branch(Ticket(rig).Slug));
    }

    [Fact]
    public void BEH_TICKET_1_two_changes_give_two_tickets_each_on_its_own_feature_branch()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date and export");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") }, new { slug = "list-export", text = BundleText("list-export") });

        var tickets = rig.Tickets.Read("demo");
        Assert.Equal(["list-export", "list-sorting"], tickets.Select(t => t.Slug).OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(2, tickets.Select(t => TriageStage.Branch(t.Slug)).Distinct().Count());
        Assert.Equal(["kit/work/list-export", "kit/work/list-sorting"], tickets.Select(t => TriageStage.Branch(t.Slug)).OrderBy(s => s, StringComparer.Ordinal));
    }

    // ---- a note triage has taken shows a triage tag (BEH-TICKET-12) ---------------------------------

    // The Notes page's read of the project's notes, as the route serves it.
    private static List<JsonElement> NotesOf(Rig rig) =>
        JsonSerializer.SerializeToElement(rig.Router.Route("GET", "/api/projects/demo/notes").Body, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("notes").EnumerateArray().ToList();

    private static bool TriagedTag(JsonElement note) => note.TryGetProperty("triaged", out var t) && t.GetBoolean();

    [Fact]
    public void BEH_TICKET_12_a_note_triage_has_not_reached_shows_no_triage_tag_and_keeps_its_source_tag()
    {
        using var rig = new Rig();
        rig.Router.Route("POST", "/api/projects/demo/notes", body: Json(new { text = "the list should sort by date", from = "chat" }));

        var note = Assert.Single(NotesOf(rig));
        Assert.False(TriagedTag(note));
        Assert.Equal("chat", note.GetProperty("from").GetString());
    }

    [Fact]
    public void BEH_TICKET_12_a_note_triage_turned_into_a_bundle_shows_the_triage_tag_beside_its_source_tag()
    {
        using var rig = new Rig();
        rig.Router.Route("POST", "/api/projects/demo/notes", body: Json(new { text = "the list should sort by date", from = "chat" }));

        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));

        var note = Assert.Single(NotesOf(rig));
        Assert.True(TriagedTag(note));
        Assert.Equal("chat", note.GetProperty("from").GetString());
    }

    [Fact]
    public void BEH_TICKET_12_a_note_triage_set_aside_shows_the_triage_tag()
    {
        using var rig = new Rig();
        rig.Note("test");

        Assert.Null(rig.Claim());
        Assert.True(TriagedTag(Assert.Single(NotesOf(rig))));
    }

    [Fact]
    public void BEH_TICKET_12_a_note_triage_put_in_the_backlog_shows_the_triage_tag()
    {
        using var rig = new Rig();
        rig.Note("it would be nice to export the list as csv someday");

        rig.FinishWith(Assert.IsType<PoolClaim>(rig.Claim()), new { slug = TriageStage.Backlog, text = BundleText(TriageStage.Backlog, "an idea for later") });

        Assert.True(TriagedTag(Assert.Single(NotesOf(rig))));
    }

    [Fact]
    public void BEH_TICKET_12_the_triage_mark_is_stored_beside_the_note_and_the_note_text_is_byte_identical()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        var bytesBefore = File.ReadAllBytes(rig.NotesFile);
        var textBefore = NotesOf(rig)[0].GetProperty("text").GetString();

        rig.Finish(Assert.IsType<PoolClaim>(rig.Claim()));

        // The mark lives in the triaged-notes store, keyed by the note; the notes file is not edited.
        Assert.Equal(bytesBefore, File.ReadAllBytes(rig.NotesFile));
        Assert.Single(rig.Sorted.Read("demo"));
        var note = Assert.Single(NotesOf(rig));
        Assert.True(TriagedTag(note));
        Assert.Equal(textBefore, note.GetProperty("text").GetString());
    }

    [Fact]
    public void BEH_TICKET_12_a_note_the_user_writes_with_the_word_Triaged_in_its_text_shows_no_triage_tag()
    {
        using var rig = new Rig();
        rig.Note("Triaged: the list should sort by date");

        var note = Assert.Single(NotesOf(rig));
        Assert.False(TriagedTag(note));
        Assert.Equal("Triaged: the list should sort by date", note.GetProperty("text").GetString());
    }

    [Fact]
    public void BEH_TICKET_2_a_note_reaches_triage_and_makes_a_ticket()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal(TicketState.Ready, Ticket(rig).State);
    }

    [Fact]
    public void BEH_TICKET_2_a_comment_on_a_card_reaches_triage_and_makes_a_ticket()
    {
        using var rig = new Rig();
        rig.Note("sorting should be stable", behaviour: "BEH-A");

        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("sorting should be stable", triage.Task);
        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal(TicketState.Ready, Ticket(rig).State);
    }

    [Fact]
    public void BEH_TICKET_2_a_chat_message_he_has_Kit_note_reaches_triage_as_a_note_and_makes_a_ticket()
    {
        // The Chat page saves what he asks it to note through the notes route, as a note: the server writes nothing for a chat turn.
        using var rig = new Rig();
        rig.Note("the list should sort by date, as we discussed in chat");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal(TicketState.Ready, Ticket(rig).State);
    }

    [Fact]
    public void BEH_TICKET_2_triage_makes_its_spec_change_on_a_feature_branch_and_never_on_the_default_branch()
    {
        var task = TriageStage.BuildTask("demo", [("demo.notes.md#x", "the list should sort by date")], []).Text;

        Assert.Contains("on branch kit/work/<work-item-slug>", task);
        Assert.Contains("not the default branch", task);
        Assert.DoesNotContain("on the default branch", task);
    }

    [Fact]
    public void BEH_TICKET_2_a_card_triage_removes_is_marked_to_be_deleted_with_its_reason_and_not_deleted_outright()
    {
        var task = TriageStage.BuildTask("demo", [("demo.notes.md#x", "drop the export")], []).Text;

        Assert.Contains("Delete no card", task);
        Assert.Contains("contract my assumption: delete this card, because <reason>", task);
        Assert.Contains("Delete no card: when a note says one should go, add to it", task);
    }

    [Fact]
    public void BEH_TICKET_2_a_note_that_asks_for_two_separate_changes_gives_two_tickets_one_per_change_each_on_its_own_feature_branch()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date and also export as csv");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") }, new { slug = "list-export", text = BundleText("list-export") });

        var tickets = rig.Tickets.Read("demo");
        Assert.Equal(["list-export", "list-sorting"], tickets.Select(t => t.Slug).OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(["kit/work/list-export", "kit/work/list-sorting"], tickets.Select(t => TriageStage.Branch(t.Slug)).OrderBy(s => s, StringComparer.Ordinal));
    }

    [Fact]
    public void BEH_TICKET_2_the_triage_task_asks_for_one_work_item_for_each_separate_change_a_note_asks_for()
    {
        var task = TriageStage.BuildTask("demo", [("demo.notes.md#x", "the list should sort by date and also export as csv")], []).Text;

        Assert.Contains("A note that asks for two separate changes gets one work item for each change", task);
    }

    [Fact]
    public void BEH_TICKET_2_a_note_that_asks_for_one_change_gives_one_ticket_not_a_split()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        var ticket = Assert.Single(rig.Tickets.Read("demo"));
        Assert.Equal(("list-sorting", "kit/work/list-sorting"), (ticket.Slug, TriageStage.Branch(ticket.Slug)));
    }

    [Fact]
    public void BEH_TICKET_2_a_second_note_waits_while_triage_runs_for_the_first_and_its_triage_starts_only_after_the_first_notes_tickets_are_written()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        var first = Assert.IsType<PoolClaim>(rig.Claim());

        rig.Note("the list should export as csv");

        Assert.Null(rig.Claim());
        Assert.Empty(rig.Tickets.Read("demo"));

        rig.FinishWith(first, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Single(rig.Tickets.Read("demo"));
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the triage stage", second.Task);
        Assert.Contains("the list should export as csv", second.Task);
    }

    [Fact]
    public void BEH_TICKET_2_a_second_note_is_triaged_against_the_tickets_the_first_note_made_so_it_adds_no_duplicate_ticket()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });
        // The first note's ticket is made; its spec run is claimed next, and the second note waits behind it.
        var spec = Assert.IsType<PoolClaim>(rig.Claim());

        rig.Note("the list should sort by date, newest first");
        var second = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the triage stage", second.Task);
        Assert.Contains("list-sorting", second.Task);
        Assert.Contains("do NOT open a second work item for it", second.Task);
        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });
        rig.FinishWith(second, new { slug = "list-sorting", text = BundleText("list-sorting").Replace("sort by date", "sort by date, newest first") });
        Assert.Equal(["list-sorting"], rig.Tickets.Read("demo").Select(t => t.Slug));
    }

    [Fact]
    public void BEH_TICKET_3_a_ticket_with_an_open_question_for_him_is_blocked_and_stays_the_same_ticket()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);
        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Escalated(Specced("list-sorting", "two cards may conflict"), Question) });

        var ticket = Assert.Single(rig.Tickets.Read("demo"));
        Assert.Equal(("list-sorting", TicketState.Ready, Question), (ticket.Slug, ticket.State, ticket.BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_3_blocked_combines_with_ready_and_setting_and_clearing_the_tag_leaves_the_state_ready()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");
        Assert.Equal((TicketState.Ready, "the design run failed"), (Ticket(rig).State, Ticket(rig).BlockedBecause));

        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date" }));
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal((TicketState.Ready, (string?)null), (Ticket(rig).State, Ticket(rig).BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_3_his_reply_is_recorded_on_the_ticket_and_the_ticket_moves_to_ready_once_no_question_is_open()
    {
        using var rig = new Rig();
        rig.Finish(Triaged(rig), status: "failed");

        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "sort by date, newest first" }));
        Assert.Equal(["Blocked: the design run failed", "sort by date, newest first"], rig.Tickets.Comments("demo", "list-sorting").Select(c => c.Body));
        Assert.Equal(TicketState.Ready, Ticket(rig).State);
        Assert.NotNull(Ticket(rig).BlockedBecause);

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal((TicketState.Ready, (string?)null), (Ticket(rig).State, Ticket(rig).BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_3_if_he_stays_silent_on_a_blocked_ticket_triage_acts_on_the_default_written_on_it()
    {
        using var rig = new Rig();
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Escalated(Specced("list-sorting", "two cards may conflict"), Question) });
        Assert.Contains("Silence: sort by date, newest first", Ticket(rig).BlockedBecause);

        // He says nothing. The next note makes triage run, and it is told the default on the blocked ticket.
        rig.Note("the export should keep the sort order");
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("## Blocked, no reply from him (act on the default written on each)\n- list-sorting [ready] Sort the list: sort by date, newest first\n", triage.Task);

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal((TicketState.Ready, (string?)null), (Ticket(rig).State, Ticket(rig).BlockedBecause));
        Assert.Contains("end the note with \"Silence: <what you would do if he says nothing>\"", ReviewStage.BuildTask("demo", ContextBundle.Parse(BundleText("list-sorting", "unsure")).Bundle!));
    }

    // Two epics: the first is parked out of scope, so the goal is EPIC-LIST. Under it: BEH-A (priority 2, in a sub-feature),
    // BEH-B (no priority), a proposal, a denied card, a built card; BEH-OTHER is under no epic.
    private const string DriveCorpus = """
        # kit:repo someone/demo@dev
        # kit:drive on

        epic EPIC-LATER "Exports, out of scope for now"

        epic EPIC-LIST "A list a user can keep"

        feature FEAT-EXPORT "Export"
          in EPIC-LATER

        feature FEAT-LIST "The list"
          in EPIC-LIST

        feature FEAT-SORT "Sorting the list"
          in FEAT-LIST

        behaviour BEH-X "A user exports the list"
          in FEAT-EXPORT
          pending

        behaviour BEH-B "A user adds an item"
          in FEAT-LIST
          pending
          contract an item has a name

        behaviour BEH-P "A user shares the list"
          in FEAT-LIST
          source inferred
          review unreviewed
          priority 1
          pending

        behaviour BEH-D "A user deletes the list"
          in FEAT-LIST
          review denied the list is never deleted
          priority 1
          pending

        behaviour BEH-DONE "A user sees the list"
          in FEAT-LIST

        behaviour BEH-A "A user sorts the list"
          in FEAT-SORT
          priority 2
          pending

        behaviour BEH-OTHER "A user signs in"
          priority 1
          pending
        """;

    [Fact]
    public void BEH_TICKET_11_an_idle_project_with_the_drive_line_starts_its_goals_next_card_at_spec_and_says_so()
    {
        using var rig = new Rig(DriveCorpus);

        Assert.Equal([("demo", "BEH-A")], rig.Pipeline!.DriveTick());

        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the design stage", claim.Task);
        Assert.Contains("Work-item: beh-a", claim.Task);
        Assert.Contains("create it from the branch you started on", claim.Task);
        Assert.Contains("the next card toward the goal EPIC-LIST", Assert.IsType<ContextBundle>(rig.Pipeline.Bundle("demo", "beh-a")).Context);
        var ticket = Assert.Single(rig.Tickets.Read("demo"));
        Assert.Equal(("beh-a", TicketState.Ready, 2), (ticket.Slug, ticket.State, ticket.Priority));
        Assert.NotNull(ticket.Bundle);
        Assert.StartsWith("Kit picked this up as the next card toward the goal EPIC-LIST \"A list a user can keep\"", rig.Tickets.Comments("demo", "beh-a")[^1].Body);
    }

    [Fact]
    public void BEH_TICKET_11_a_project_with_no_drive_line_waits_for_his_notes()
    {
        using var rig = new Rig(DriveCorpus.Replace("# kit:drive on\n", ""));
        Assert.DoesNotContain("kit:drive", DriveCorpus.Replace("# kit:drive on\n", ""));

        Assert.Empty(rig.Pipeline!.DriveTick());
        Assert.Null(rig.Claim());
    }

    [Theory]
    [InlineData("# kit:drive off")]
    [InlineData("# kit:drive")]
    [InlineData("# kit:driver on")]
    public void BEH_TICKET_11_a_drive_line_not_spelled_on_reads_as_off(string line)
    {
        Assert.False(DriveDirective.Read($"# kit:repo someone/demo@dev\n{line}\n"));
        Assert.True(DriveDirective.Read($"# kit:repo someone/demo@dev\n{DriveDirective.Line()}\n"));
    }

    [Fact]
    public void BEH_TICKET_11_a_project_moves_one_card_at_a_time_and_a_run_that_fails_holds_the_driver_instead_of_draining_the_epic()
    {
        using var rig = new Rig(DriveCorpus);
        rig.Pipeline!.DriveTick();
        var claim = Assert.IsType<PoolClaim>(rig.Claim());

        Assert.Empty(rig.Pipeline.DriveTick());

        rig.Finish(claim, status: "failed");
        var a = rig.Pipeline.Items().Single(i => i.Slug == "beh-a");
        Assert.Equal(WorkItemStatus.Stopped, a.Status);
        Assert.True(Pipeline.Retryable(a.StoppedBecause));

        Assert.Empty(rig.Pipeline.DriveTick());
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_TICKET_11_a_built_pull_request_not_yet_merged_keeps_the_project_busy()
    {
        var tickets = new MemoryTicketStore();
        tickets.Save(new PipelineTicket("demo", "list-sorting", "Sort the list", TicketState.Built, 3, ["BEH-OTHER"], BundleText("list-sorting"), "https://github.com/someone/demo/pull/7", null, false));
        using var rig = new Rig(DriveCorpus, tickets: tickets);
        rig.Pipeline!.Resume();
        Assert.Contains(rig.Pipeline.Items(), i => i is { Slug: "list-sorting", Stage: PipelineStage.Implement, Status: WorkItemStatus.Done, Merged: false });

        Assert.Empty(rig.Pipeline.DriveTick());
    }

    [Fact]
    public void BEH_TICKET_11_a_card_another_ticket_already_holds_under_its_own_slug_is_not_driven_again()
    {
        var tickets = new MemoryTicketStore();
        tickets.Save(new PipelineTicket("demo", "list-sorting", "Sort the list", TicketState.Merged, 2, ["BEH-A"], BundleText("list-sorting"), "https://github.com/someone/demo/pull/7", null, false));
        using var rig = new Rig(DriveCorpus, tickets: tickets);

        Assert.Equal([("demo", "BEH-B")], rig.Pipeline!.DriveTick());
    }

    [Fact]
    public void BEH_TICKET_11_a_proposal_a_denied_card_one_in_review_a_paused_one_and_a_card_under_no_epic_are_never_driven()
    {
        var corpus = DriveCorpus.Replace("""
            behaviour BEH-OTHER
            """, """
            behaviour BEH-R "A user renames the list"
              in FEAT-LIST
              review requested is the name unique?
              priority 1
              pending

            behaviour BEH-Z "A user archives the list"
              in FEAT-LIST
              priority 1
              pending
              paused

            behaviour BEH-OTHER
            """);
        Assert.Contains("BEH-Z", corpus);

        var goal = Assert.NotNull(Pipeline.Goal(new CorpusParser().ParseCorpus(corpus, "demo.beh")));
        Assert.Equal("EPIC-LIST", goal.Epic.Id);
        Assert.Equal(["BEH-B", "BEH-A"], goal.Cards.Select(c => c.Id));
    }

    [Fact]
    public void BEH_TICKET_11_a_migrated_ticket_with_no_bundle_is_driven_but_a_blocked_one_waits_for_him()
    {
        var tickets = new MemoryTicketStore();
        tickets.Save(new PipelineTicket("demo", "beh-a", "A user sorts the list", TicketState.Ready, 2, ["BEH-A"], null, null, null, false, "his review was asked for"));
        tickets.Save(new PipelineTicket("demo", "beh-b", "A user adds an item", TicketState.New, 3, ["BEH-B"], null, null, null, false));
        using var rig = new Rig(DriveCorpus, tickets: tickets);

        Assert.Equal([("demo", "BEH-B")], rig.Pipeline!.DriveTick());

        var b = rig.Tickets.Read("demo").Single(t => t.Slug == "beh-b");
        Assert.Equal(TicketState.Ready, b.State);
        Assert.Contains("an item has a name", b.Bundle);
        Assert.Equal("his review was asked for", rig.Tickets.Read("demo").Single(t => t.Slug == "beh-a").BlockedBecause);
    }

    [Fact]
    public void BEH_TICKET_11_a_goal_epic_with_only_proposals_and_denied_cards_left_has_nothing_to_drive()
    {
        var corpus = DriveCorpus.Replace("  in FEAT-SORT\n  priority 2\n  pending\n", "  in FEAT-SORT\n").Replace("  in FEAT-LIST\n  pending\n", "  in FEAT-LIST\n");
        Assert.Equal(DriveCorpus.Split("pending").Length - 2, corpus.Split("pending").Length);
        using var rig = new Rig(corpus);

        // EPIC-LIST still has its proposal and denied card pending, so it is the goal, with nothing the driver may take.
        Assert.Empty(rig.Pipeline!.DriveTick());
        Assert.Null(rig.Claim());
    }

    private const string SilenceCorpus = """
        # kit:repo someone/demo@dev
        # kit:silence 24

        behaviour BEH-A "A user sees the list"
          actor engineer
        """;

    // list-sorting blocked on Question, whose default is "sort by date, newest first", with nothing else in flight.
    private static void BlockedWithDefault(Rig rig)
    {
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Escalated(Specced("list-sorting", "two cards may conflict"), Question) });
        Assert.Contains("Silence: sort by date, newest first", Ticket(rig).BlockedBecause);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_TICKET_10_once_the_silence_line_has_passed_with_no_reply_kit_starts_a_triage_that_acts_on_the_default_with_no_note()
    {
        var clock = new Ticking();
        using var rig = new Rig(corpus: SilenceCorpus, clock: clock);
        BlockedWithDefault(rig);

        clock.Advance(TimeSpan.FromHours(23));
        Assert.Empty(rig.Pipeline!.SilenceTick());
        Assert.Null(rig.Claim());

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal([("demo", "list-sorting")], rig.Pipeline.SilenceTick());
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the triage stage for project \"demo\"", triage.Task);
        Assert.Contains("## New notes (0)", triage.Task);
        Assert.Contains("## Blocked, no reply from him (act on the default written on each)\n- list-sorting [ready] Sort the list: sort by date, newest first\n", triage.Task);
        Assert.Equal("No reply for 24h, so Kit is acting on the default: sort by date, newest first. Reply to change it.", rig.Tickets.Comments("demo", "list-sorting")[^1].Body);

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal((TicketState.Ready, (string?)null), (Ticket(rig).State, Ticket(rig).BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_10_a_project_with_no_silence_line_waits_for_him_however_long_he_is_silent()
    {
        var clock = new Ticking();
        using var rig = new Rig(clock: clock);
        BlockedWithDefault(rig);

        clock.Advance(TimeSpan.FromDays(30));

        Assert.Empty(rig.Pipeline!.SilenceTick());
        Assert.Null(rig.Claim());
        Assert.NotNull(Ticket(rig).BlockedBecause);
    }

    [Fact]
    public void BEH_TICKET_10_kit_acts_once_on_a_block_so_a_triage_that_leaves_it_blocked_starts_no_loop()
    {
        var clock = new Ticking();
        using var rig = new Rig(corpus: SilenceCorpus, clock: clock);
        BlockedWithDefault(rig);
        clock.Advance(TimeSpan.FromHours(24));
        Assert.Single(rig.Pipeline!.SilenceTick());

        // The triage reports nothing for the ticket, so it stays blocked on the same question.
        Assert.Equal(200, rig.Routes.Finished(rig.Claim()!.Token, Json(new { status = "finished", bundles = Array.Empty<object>() })).Status);
        Assert.NotNull(Ticket(rig).BlockedBecause);

        clock.Advance(TimeSpan.FromDays(3));
        Assert.Empty(rig.Pipeline.SilenceTick());
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_TICKET_10_a_blocked_ticket_with_no_comments_is_acted_on_one_silence_after_kit_first_sees_it()
    {
        var clock = new Ticking();
        using var rig = new Rig(corpus: SilenceCorpus, clock: clock);
        // As BEH-TICKET-9 migrates one: blocked on a question with a default, and no thread at all.
        rig.Tickets.Save(new PipelineTicket("demo", "old-work", "Old work", TicketState.Ready, 5, [], null, null, null, false, Question));

        Assert.Empty(rig.Pipeline!.SilenceTick());
        clock.Advance(TimeSpan.FromHours(23));
        Assert.Empty(rig.Pipeline.SilenceTick());
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal([("demo", "old-work")], rig.Pipeline.SilenceTick());
        Assert.Contains("- old-work [ready] Old work: sort by date, newest first\n", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_TICKET_10_another_kit_comment_on_the_ticket_does_not_restart_the_silence()
    {
        var clock = new Ticking();
        using var rig = new Rig(corpus: SilenceCorpus, clock: clock);
        BlockedWithDefault(rig);
        clock.Advance(TimeSpan.FromHours(20));
        rig.Tickets.Comment(new TicketComment("demo", "list-sorting", Pipeline.KitAuthor, "Fixed: triage rewrote the malformed bundle to its shape.", clock.GetUtcNow()));
        clock.Advance(TimeSpan.FromHours(4));

        Assert.Equal([("demo", "list-sorting")], rig.Pipeline!.SilenceTick());
    }

    [Fact]
    public void BEH_TICKET_10_a_ticket_he_has_replied_on_is_not_silent_and_kit_does_not_act_on_its_default()
    {
        var clock = new Ticking();
        using var rig = new Rig(corpus: SilenceCorpus, clock: clock);
        BlockedWithDefault(rig);
        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "oldest first" }));
        var replyTriage = rig.Claim();
        Assert.NotNull(replyTriage);

        clock.Advance(TimeSpan.FromDays(2));

        Assert.Empty(rig.Pipeline!.SilenceTick());
    }

    [Theory]
    [InlineData("# kit:silence 24\n", 24)]
    [InlineData("#kit:silence 1\n", 1)]
    [InlineData("# kit:silence 720\n", 720)]
    [InlineData("# kit:silence 0\n", null)]
    [InlineData("# kit:silence 721\n", null)]
    [InlineData("# kit:silence soon\n", null)]
    [InlineData("# kit:silence -3\n", null)]
    [InlineData("# kit:silenced 24\n", null)]
    [InlineData("# kit:repo a/b@dev\n", null)]
    public void BEH_TICKET_10_the_silence_line_is_a_whole_number_of_hours_from_1_to_720_and_anything_else_is_off(string corpus, int? hours)
    {
        Assert.Equal(hours is { } h ? TimeSpan.FromHours(h) : null, SilenceDirective.Read(corpus));
    }

    [Fact]
    public void BEH_TICKET_4_a_ready_ticket_goes_to_technical_design_then_to_implementation_in_that_order()
    {
        using var rig = new Rig();
        var design = Triaged(rig);
        Assert.Contains("You are the design stage for project \"demo\"", design.Task);
        Assert.Equal(TicketState.Ready, Ticket(rig).State);

        rig.FinishWith(design, new { slug = "list-sorting", text = Specced("list-sorting") });

        var implement = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("You are the implement stage for project \"demo\"", implement.Task);
        Assert.Equal(TicketState.Planned, Ticket(rig).State);

        rig.FinishWith(implement, new { slug = "list-sorting", text = Built("list-sorting") });

        Assert.Equal(TicketState.Built, Ticket(rig).State);
    }

    [Fact]
    public void BEH_TICKET_4_technical_design_can_block_its_ticket_with_a_question_and_clear_it_when_no_question_is_open()
    {
        using var rig = new Rig();
        rig.FinishWith(Triaged(rig), new { slug = "list-sorting", text = Specced("list-sorting", flag: "two cards may conflict") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Escalated(Specced("list-sorting", "two cards may conflict"), Question) });
        Assert.Equal((TicketState.Ready, Question), (Ticket(rig).State, Ticket(rig).BlockedBecause));

        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "newest first" }));
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Equal((TicketState.Ready, (string?)null), (Ticket(rig).State, Ticket(rig).BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_4_implementation_can_block_its_ticket_with_a_question_and_clear_it_when_no_question_is_open()
    {
        using var rig = new Rig();
        var implement = Specced(rig);
        rig.FinishWith(implement, new { slug = "list-sorting", text = Built("list-sorting", flag: "unsure which sort") });
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = Escalated(Built("list-sorting", "unsure which sort"), Question) });
        Assert.Equal((TicketState.Planned, Question), (Ticket(rig).State, Ticket(rig).BlockedBecause));

        rig.Router.Route("POST", "/api/projects/demo/tickets/list-sorting/comments", body: Json(new { body = "newest first" }));
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = BundleText("list-sorting") });

        Assert.Null(Ticket(rig).BlockedBecause);
    }

    // A bundle whose Cards item has no "- " (line 4), so ContextBundle.Parse refuses it.
    private static string MalformedCards(string slug) =>
        $"# Sort the list\nWork-item: {slug}\nCards:\nBEH-A\nNotes:\n- demo.notes.md#x\nFiles:\n- src/List.cs\nContext:\nsort by date\n";

    // A triage stopped on a malformed bundle, then a later triage that rewrote it to the shape with the same Cards and Notes.
    private static void RewriteMalformedBundle(Rig rig)
    {
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = MalformedCards("list-sorting") });
        rig.Note("and sort by name too");
        rig.FinishWith(Assert.IsType<PoolClaim>(rig.Claim()), new { slug = "list-sorting", text = BundleText("list-sorting") });
    }

    [Fact]
    public void BEH_TICKET_5_a_bundle_that_fails_its_shape_check_is_listed_on_the_board_with_the_line_that_is_wrong_and_no_build_starts()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");

        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = MalformedCards("list-sorting") });

        var ticket = Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "list-sorting");
        Assert.Equal("its bundle is malformed: line 4 is not a \"- item\" in Cards", ticket.BlockedBecause);
        Assert.Null(rig.Claim());
    }

    [Fact]
    public void BEH_TICKET_5_a_well_formed_bundle_is_not_listed_as_malformed_and_its_build_run_starts_as_before()
    {
        using var rig = new Rig();
        var spec = Triaged(rig);
        Assert.Null(Ticket(rig).BlockedBecause);

        rig.FinishWith(spec, new { slug = "list-sorting", text = Specced("list-sorting") });

        Assert.Null(Ticket(rig).BlockedBecause);
        Assert.Contains("You are the implement stage for project \"demo\"", Assert.IsType<PoolClaim>(rig.Claim()).Task);
    }

    [Fact]
    public void BEH_TICKET_5_triage_rewrites_a_malformed_bundle_so_that_it_parses_keeps_its_cards_and_notes_and_puts_each_item_on_its_own_line()
    {
        using var rig = new Rig();
        rig.Note("the list should sort by date");
        rig.FinishWith(rig.Claim()!, new { slug = "list-sorting", text = MalformedCards("list-sorting") });

        rig.Note("and sort by name too");
        var triage = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Contains("## Malformed bundles (rewrite each)", triage.Task);
        Assert.Contains("- list-sorting [new] ", triage.Task);
        Assert.Contains("its bundle is malformed: line 4 is not a \"- item\" in Cards", triage.Task);
        Assert.Contains("Keep its Cards and Notes items unchanged", triage.Task);
        Assert.Contains("every list item on its own \"- \" line", triage.Task);

        rig.FinishWith(triage, new { slug = "list-sorting", text = BundleText("list-sorting") });

        var item = Assert.Single(rig.Pipeline!.Items(), i => i.Slug == "list-sorting");
        Assert.Equal((PipelineStage.Design, WorkItemStatus.Running), (item.Stage, item.Status));
        var bundle = rig.Pipeline.Bundle("demo", "list-sorting")!;
        Assert.Equal(["BEH-A"], bundle.Cards);
        Assert.Equal(["demo.notes.md#x"], bundle.Notes);
        Assert.Contains("Cards:\n- BEH-A\nNotes:\n- demo.notes.md#x\n", bundle.Render());
    }

    [Fact]
    public void BEH_TICKET_5_after_triage_rewrites_a_malformed_bundle_the_fix_is_recorded_beside_the_ticket()
    {
        using var rig = new Rig();

        RewriteMalformedBundle(rig);

        var fix = Assert.Single(rig.Tickets.Comments("demo", "list-sorting"), c => c.Body.StartsWith("Fixed: triage rewrote the malformed bundle", StringComparison.Ordinal));
        Assert.Equal("kit", fix.Author);
        Assert.Contains("It was: its bundle is malformed: line 4 is not a \"- item\" in Cards", fix.Body);
        Assert.Null(Ticket(rig).BlockedBecause);
    }

    // ---- BEH-TICKET-2, BEH-TICKET-14, BEH-TICKET-13 and BEH-ROUTE-2: a backlog ticket can depend on other tickets ----------

    // A ticket with a dependency mark. Its slug is the ticket id a dependency names.
    private static PipelineTicket Dependent(string slug, TicketState state, string[] dependsOn, string? blocked = null) =>
        new("demo", slug, slug, state, 2, ["BEH-A"], "bundle", null, null, false, blocked, dependsOn);

    private static PipelineTicket Named(string slug, TicketState state, string? stopped = null, string? blocked = null) =>
        new("demo", slug, slug, state, 2, [], null, null, stopped, false, blocked);

    private static MemoryTicketStore Tickets(params PipelineTicket[] tickets)
    {
        var store = new MemoryTicketStore();
        foreach (var ticket in tickets)
        {
            store.Save(ticket);
        }

        return store;
    }

    // Triage's bundle for a dependent ticket, as the pipeline reads it.
    private static string DependentBundle(string slug, params string[] dependsOn) =>
        new ContextBundle("Sort the list", slug, ["BEH-A"], [], [], "sort by date", DependsOn: dependsOn).Render();

    [Fact]
    public void BEH_TICKET_2_triage_adds_a_backlog_ticket_marked_as_depending_on_the_tickets_it_names()
    {
        using var rig = new Rig(tickets: Tickets(Named("ticket-x", TicketState.Ready)));
        rig.Note("sort the list once the import is in");

        rig.FinishWith(rig.Claim()!, new { slug = "dependent", text = DependentBundle("dependent", "ticket-x") });

        var ticket = Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "dependent");
        Assert.Equal(["ticket-x"], ticket.DependsOn);
        Assert.Null(ticket.BlockedBecause);
        Assert.DoesNotContain(rig.Pipeline!.Items(), i => i.Stage == PipelineStage.Design);
    }

    [Fact]
    public void BEH_TICKET_2_a_dependency_naming_no_ticket_is_a_question_on_the_dependent_ticket_and_is_not_added_silently()
    {
        using var rig = new Rig();
        rig.Note("sort the list once the import is in");

        rig.FinishWith(rig.Claim()!, new { slug = "dependent", text = DependentBundle("dependent", "no-such-ticket") });

        var ticket = Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "dependent");
        Assert.Contains("no-such-ticket", ticket.BlockedBecause);
        Assert.Equal(["no-such-ticket"], ticket.DependsOn);
        Assert.Contains(rig.Tickets.Comments("demo", "dependent"), c => c.Author == "kit" && c.Body.Contains("no-such-ticket"));
    }

    [Fact]
    public void BEH_TICKET_14_the_mark_is_kept_on_the_ticket_not_in_the_spec_and_the_board_shows_what_it_waits_on()
    {
        using var rig = new Rig(tickets: Tickets(Named("ticket-x", TicketState.Ready)));
        rig.Note("sort the list once the import is in");

        rig.FinishWith(rig.Claim()!, new { slug = "dependent", text = DependentBundle("dependent", "ticket-x") });

        Assert.Equal(Corpus, File.ReadAllText(Path.Combine(rig.Root, "demo.beh")));
        var list = Assert.IsType<TicketList>(rig.Router.Route("GET", "/api/projects/demo/tickets").Body);
        var ticket = Assert.Single(list.Tickets, t => t.Slug == "dependent");
        Assert.Equal(["ticket-x"], ticket.DependsOn);
        Assert.Equal(["ticket-x"], ticket.WaitingOn);
    }

    [Theory]
    [InlineData(TicketState.Merged, new string[] { })]
    [InlineData(TicketState.Stopped, new[] { "ticket-x" })]
    [InlineData(TicketState.Ready, new[] { "ticket-x" })]
    public void BEH_TICKET_14_a_dependency_reaching_merged_is_met_and_a_denied_or_unfinished_one_stays_unmet(TicketState state, string[] waits)
    {
        using var rig = new Rig(tickets: Tickets(
            Named("ticket-x", state, stopped: state == TicketState.Stopped ? "denied by him" : null),
            Dependent("dependent", TicketState.Ready, ["ticket-x"])));

        var list = Assert.IsType<TicketList>(rig.Router.Route("GET", "/api/projects/demo/tickets").Body);
        Assert.Equal(waits, Assert.Single(list.Tickets, t => t.Slug == "dependent").WaitingOn);
    }

    [Fact]
    public void BEH_ROUTE_2_a_backlog_item_with_an_unmet_dependency_does_not_wake_the_pipeline()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            Named("ticket-x", TicketState.Ready),
            Dependent("beh-a", TicketState.Ready, ["ticket-x"])));

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);
    }

    [Fact]
    public void BEH_ROUTE_2_the_same_item_with_every_dependency_met_wakes_the_pipeline()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            Named("ticket-x", TicketState.Merged),
            Dependent("beh-a", TicketState.Ready, ["ticket-x"])));

        rig.Pipeline!.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal(("beh-a", PipelineStage.Design, WorkItemStatus.Running), (item.Slug, item.Stage, item.Status));
    }

    [Fact]
    public void BEH_TICKET_13_a_dependent_ticket_is_skipped_by_the_wake_and_reported_as_waiting_not_as_blocked()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            Named("ticket-x", TicketState.Ready),
            Dependent("beh-a", TicketState.Ready, ["ticket-x"])));

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);
        Assert.Empty(rig.Pipeline.Items().Where(i => i.Status == WorkItemStatus.Stopped));
        var list = Assert.IsType<TicketList>(rig.Router.Route("GET", "/api/projects/demo/tickets").Body);
        var ticket = Assert.Single(list.Tickets, t => t.Slug == "beh-a");
        Assert.Null(ticket.BlockedBecause);
        Assert.Equal(["ticket-x"], ticket.WaitingOn);
    }

    [Fact]
    public void BEH_TICKET_13_once_the_last_dependency_is_met_the_dependent_ticket_is_eligible_and_wakes_under_BEH_ROUTE_2_with_no_note()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            Named("ticket-x", TicketState.Merged),
            Named("ticket-y", TicketState.Ready),
            Dependent("beh-a", TicketState.Ready, ["ticket-x", "ticket-y"])));
        rig.Pipeline!.ScheduleChanged("demo");
        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);

        rig.Tickets.Save(Named("ticket-y", TicketState.Merged));
        rig.Pipeline.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal(("beh-a", PipelineStage.Design, WorkItemStatus.Running), (item.Slug, item.Stage, item.Status));
    }

    [Fact]
    public void BEH_TICKET_13_a_ticket_triage_made_with_a_dependency_waits_as_triaged_and_goes_to_spec_once_the_dependency_is_met_and_it_is_scheduled()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(Named("ticket-x", TicketState.Ready)));
        rig.Note("sort the list once the import is in");
        rig.FinishWith(rig.Claim()!, new { slug = "beh-a", text = DependentBundle("beh-a", "ticket-x") });
        // Built reading (BEH-ORCH-3): this spec started beside the triage, so ticket-x does not hold it back (review vs BEH-TICKET-13).
        var held = Assert.Single(rig.Pipeline!.Items(), i => i.Stage == PipelineStage.Design);
        Assert.Equal(("beh-a", WorkItemStatus.Running), (held.Slug, held.Status));

        rig.Tickets.Save(Named("ticket-x", TicketState.Merged));
        rig.Pipeline.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);
        Assert.Equal(("beh-a", WorkItemStatus.Running), (item.Slug, item.Status));
    }

    [Fact]
    public void BEH_TICKET_13_the_driver_skips_a_waiting_ticket_and_takes_the_next_card_by_priority_with_no_unmet_dependency()
    {
        using var rig = new Rig(DriveCorpus, tickets: Tickets(
            Named("ticket-x", TicketState.Ready),
            Dependent("dependent", TicketState.Ready, ["ticket-x"])));

        Assert.Equal([("demo", "BEH-B")], rig.Pipeline!.DriveTick());
    }

    [Fact]
    public void BEH_TICKET_13_a_dependency_on_a_blocked_ticket_is_unmet_so_the_dependent_keeps_waiting_and_the_blocked_ticket_keeps_its_own_block()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            Named("ticket-x", TicketState.Ready, blocked: "a question for him"),
            Dependent("beh-a", TicketState.Ready, ["ticket-x"])));

        rig.Pipeline!.ScheduleChanged("demo");

        Assert.DoesNotContain(rig.Pipeline.Items(), i => i.Stage == PipelineStage.Design);
        Assert.Equal("a question for him", Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "ticket-x").BlockedBecause);
        Assert.Null(Assert.Single(rig.Tickets.Read("demo"), t => t.Slug == "beh-a").BlockedBecause);
    }

    [Fact]
    public void BEH_TICKET_2_the_triage_task_tells_triage_how_to_name_the_tickets_a_new_one_depends_on()
    {
        using var rig = new Rig();
        rig.Note("sort the list once the import is in");

        var task = Assert.IsType<PoolClaim>(rig.Claim()).Task;

        Assert.Contains("add \"Depends-on: <ticket-slug>, ...\" before Cards", task);
        Assert.Contains("To wait for tickets to merge, add \"Depends-on: <ticket-slug>, ...\" before Cards", task);
        Assert.Contains("a name that matches none stops the item with a question", task);
    }

    [Fact]
    public void BEH_TICKET_13_regression_a_ticket_with_no_dependency_mark_is_woken_exactly_as_before()
    {
        using var rig = new Rig(ScheduledCorpus, scheduled: true, schedule: "BEH-A\n", tickets: Tickets(
            new PipelineTicket("demo", "beh-a", "beh-a", TicketState.Ready, 2, ["BEH-A"], "bundle", null, null, false, null)));

        rig.Pipeline!.ScheduleChanged("demo");

        var item = Assert.Single(rig.Pipeline.Items());
        Assert.Equal(("beh-a", PipelineStage.Design, WorkItemStatus.Running), (item.Slug, item.Stage, item.Status));
        Assert.Empty(Assert.Single(rig.Tickets.Read("demo")).DependsOn ?? []);
    }
}
