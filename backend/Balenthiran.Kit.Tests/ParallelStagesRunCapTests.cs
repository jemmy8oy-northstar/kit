using System.Text.Json;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;
using Balenthiran.Kit.WebApi;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-3</c> and <c>BEH-ORCH-14</c>, and <c>BEH-SCHED-1</c>: runs of different stage kinds on one
/// project start beside each other, one live run per stage kind per project, and a per-user cap on live runs
/// (<c>KIT_MAX_CONCURRENT_RUNS</c>, default 3) across all of a user's projects. Driven through the runner pool's
/// claim and report paths, as the runner pods drive it.
/// </summary>
public class ParallelStagesRunCapTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    private sealed class MovableClock(DateTimeOffset at) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = at;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Queued(string Id, string Token);

    private sealed class Rig
    {
        public Rig(int cap = RunnerPool.DefaultMaxConcurrentRuns)
        {
            Clock = new MovableClock(Start);
            Store = new MemoryAgentRunStore();
            Pool = new RunnerPool(Store, Clock, maxConcurrentRuns: cap);
            Routes = new RunnerPoolRoutes(Pool, Store, "pool-secret-do-not-print", TimeSpan.Zero);
        }

        public MovableClock Clock { get; }

        public MemoryAgentRunStore Store { get; }

        public RunnerPool Pool { get; }

        public RunnerPoolRoutes Routes { get; }

        /// <summary>A run queued for the pool, as a pipeline stage queues it: its owner, project and stage kind.</summary>
        public Queued Queue(string owner, string project, string? stage = null)
        {
            var token = Guid.NewGuid().ToString("N");
            var run = Store.Create(owner, project, "claude-test", AgentTokens.Hash(token), Clock.Now, null, stage);
            Pool.Enqueue(run, token, "octo/cat", "do the thing", null);
            return new Queued(run.Id, token);
        }

        /// <summary>The run id the next claim takes, or null when none may start now.</summary>
        public async Task<string?> ClaimNext() => (await Pool.ClaimAsync(TimeSpan.Zero))?.Id;

        /// <summary>The runner reports its run ended failing with <paramref name="failure"/>, as RunnerPoolRoutes answers it.</summary>
        public KitResponse FailWith(Queued run, string failure) =>
            Routes.Finished(run.Token, JsonSerializer.SerializeToElement(new { status = "failed", failure }));
    }

    // ---- BEH-ORCH-3: one live run per stage kind per project -------------------------------------

    [Fact]
    public async Task BEH_ORCH_3_a_triage_and_a_build_of_one_project_are_both_live_at_once_and_neither_waits()
    {
        var rig = new Rig();
        var triage = rig.Queue("alice", "kit", "triage");
        var build = rig.Queue("alice", "kit", "build");

        Assert.Equal(triage.Id, await rig.ClaimNext());
        Assert.Equal(build.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_ORCH_3_a_second_triage_waits_while_one_triage_is_live_and_a_second_build_waits_while_one_build_is_live()
    {
        var rig = new Rig();
        var triage = rig.Queue("alice", "kit", "triage");
        var secondTriage = rig.Queue("alice", "kit", "triage");
        var build = rig.Queue("alice", "kit", "build");
        var secondBuild = rig.Queue("alice", "kit", "build");

        Assert.Equal(triage.Id, await rig.ClaimNext());
        Assert.Equal(build.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == secondTriage.Id).Status);
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == secondBuild.Id).Status);

        Assert.Equal(200, rig.FailWith(build, "limit exit 1").Status);
        Assert.Equal(secondBuild.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == secondTriage.Id).Status);
    }

    [Fact]
    public async Task BEH_ORCH_3_a_triage_of_project_B_is_claimed_while_a_build_of_project_A_is_live()
    {
        var rig = new Rig();
        var build = rig.Queue("alice", "alpha", "build");
        var triage = rig.Queue("alice", "beta", "triage");

        Assert.Equal(build.Id, await rig.ClaimNext());
        Assert.Equal(triage.Id, await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_SCHED_1_a_build_claimed_first_does_not_hold_back_a_triage_of_its_project()
    {
        var rig = new Rig();
        var build = rig.Queue("alice", "kit", "build");
        var triage = rig.Queue("alice", "kit", "triage");

        Assert.Equal(build.Id, await rig.ClaimNext());
        Assert.Equal(triage.Id, await rig.ClaimNext());
    }

    // ---- BEH-ORCH-3: the per-user cap on live runs ------------------------------------------------

    [Fact]
    public void BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_unset_is_three()
    {
        var settings = KitSettings.FromEnvironment(_ => null, RepoLayout.Root);

        Assert.Equal(3, settings.MaxConcurrentRuns);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("three")]
    [InlineData("2.5")]
    public void BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_that_is_not_a_whole_number_above_zero_throws(string value)
    {
        var e = Assert.Throws<InvalidOperationException>(() => KitSettings.FromEnvironment(k => k == "KIT_MAX_CONCURRENT_RUNS" ? value : null, RepoLayout.Root));

        Assert.Contains("KIT_MAX_CONCURRENT_RUNS", e.Message);
    }

    [Fact]
    public async Task BEH_ORCH_3_with_KIT_MAX_CONCURRENT_RUNS_unset_a_fourth_run_of_one_user_waits_until_one_finishes()
    {
        var settings = KitSettings.FromEnvironment(_ => null, RepoLayout.Root);
        var rig = new Rig(settings.MaxConcurrentRuns);
        var one = rig.Queue("alice", "p1");
        var two = rig.Queue("alice", "p2");
        var three = rig.Queue("alice", "p3");
        var four = rig.Queue("alice", "p4");

        Assert.Equal(one.Id, await rig.ClaimNext());
        Assert.Equal(two.Id, await rig.ClaimNext());
        Assert.Equal(three.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());

        rig.Store.SetStatus(two.Id, AgentRunStatus.Finished, rig.Clock.Now);

        Assert.Equal(four.Id, await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_ORCH_3_KIT_MAX_CONCURRENT_RUNS_set_to_another_whole_number_is_that_limit()
    {
        var settings = KitSettings.FromEnvironment(k => k == "KIT_MAX_CONCURRENT_RUNS" ? "5" : null, RepoLayout.Root);
        var rig = new Rig(settings.MaxConcurrentRuns);
        var runs = Enumerable.Range(1, 6).Select(n => rig.Queue("alice", $"p{n}")).ToList();

        for (var n = 0; n < 5; n++)
        {
            Assert.Equal(runs[n].Id, await rig.ClaimNext());
        }

        Assert.Null(await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_ORCH_3_the_cap_counts_runs_across_all_projects_of_one_user()
    {
        var rig = new Rig(cap: 3);
        var onA = rig.Queue("alice", "alpha", "triage");
        var onB = rig.Queue("alice", "beta", "build");
        var onAgain = rig.Queue("alice", "alpha", "build");
        var fourth = rig.Queue("alice", "gamma", "triage");

        Assert.Equal(onA.Id, await rig.ClaimNext());
        Assert.Equal(onB.Id, await rig.ClaimNext());
        Assert.Equal(onAgain.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());

        rig.Store.SetStatus(onB.Id, AgentRunStatus.Finished, rig.Clock.Now);

        Assert.Equal(fourth.Id, await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_ORCH_3_another_users_live_runs_do_not_count_toward_a_users_cap()
    {
        var rig = new Rig(cap: 2);
        rig.Queue("bob", "p1");
        rig.Queue("bob", "p2");
        var alice1 = rig.Queue("alice", "p3");
        var alice2 = rig.Queue("alice", "p4");
        var alice3 = rig.Queue("alice", "p5");

        // Bob's two runs and Alice's first two are claimed: Bob's runs do not use up Alice's two. Her third waits.
        for (var n = 0; n < 4; n++)
        {
            Assert.NotNull(await rig.ClaimNext());
        }

        Assert.Null(await rig.ClaimNext());

        var claimed = rig.Store.List().Where(r => r.Owner == "alice" && r.Status == AgentRunStatus.Running).Select(r => r.Id).ToHashSet();
        Assert.Equal(new HashSet<string> { alice1.Id, alice2.Id }, claimed);
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == alice3.Id).Status);
    }

    // ---- BEH-ORCH-14: a run ended by its time limit or as lost frees only its own slot -----------

    [Fact]
    public async Task BEH_ORCH_14_a_build_that_passes_its_time_limit_fails_with_time_and_frees_only_the_build_slot()
    {
        var rig = new Rig();
        var triage = rig.Queue("alice", "kit", "triage");
        var build = rig.Queue("alice", "kit", "build");
        var nextBuild = rig.Queue("alice", "kit", "build");
        var nextTriage = rig.Queue("alice", "kit", "triage");

        Assert.Equal(triage.Id, await rig.ClaimNext());
        Assert.Equal(build.Id, await rig.ClaimNext());

        Assert.Equal(200, rig.FailWith(build, "time exit 124").Status);

        Assert.Equal(AgentRunStatus.Failed, rig.Store.List().Single(r => r.Id == build.Id).Status);
        Assert.Equal("time exit 124", rig.Store.List().Single(r => r.Id == build.Id).Failure);
        Assert.Equal(AgentRunStatus.Running, rig.Store.List().Single(r => r.Id == triage.Id).Status);
        Assert.Equal(nextBuild.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == nextTriage.Id).Status);
    }

    [Fact]
    public async Task BEH_ORCH_14_a_run_whose_runner_is_lost_frees_only_its_own_stage_slot()
    {
        var rig = new Rig();
        var triage = rig.Queue("alice", "kit", "triage");
        Assert.Equal(triage.Id, await rig.ClaimNext());
        rig.Clock.Now = Start.AddMinutes(100);
        var build = rig.Queue("alice", "kit", "build");
        Assert.Equal(build.Id, await rig.ClaimNext());
        var nextTriage = rig.Queue("alice", "kit", "triage");
        var nextBuild = rig.Queue("alice", "kit", "build");

        // The triage was claimed 151 minutes ago and is lost (a 150-minute lease); the build, 51 minutes in, is not.
        rig.Clock.Now = Start.AddMinutes(151);
        rig.Pool.FailLost(null);

        Assert.Equal(AgentRunStatus.Failed, rig.Store.List().Single(r => r.Id == triage.Id).Status);
        Assert.Equal(RunnerPool.LostFailure, rig.Store.List().Single(r => r.Id == triage.Id).Failure);
        Assert.Equal(AgentRunStatus.Running, rig.Store.List().Single(r => r.Id == build.Id).Status);
        Assert.Equal(nextTriage.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == nextBuild.Id).Status);
    }

    [Fact]
    public async Task BEH_ORCH_14_a_run_ended_by_its_time_limit_no_longer_counts_toward_its_users_cap()
    {
        var rig = new Rig(cap: 2);
        var first = rig.Queue("alice", "p1");
        var second = rig.Queue("alice", "p2");
        var waiting = rig.Queue("alice", "p3");
        Assert.Equal(first.Id, await rig.ClaimNext());
        Assert.Equal(second.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());

        rig.FailWith(first, "time exit 124");

        Assert.Equal(waiting.Id, await rig.ClaimNext());
    }

    [Fact]
    public async Task BEH_ORCH_14_a_run_lost_no_longer_counts_toward_its_users_cap()
    {
        var rig = new Rig(cap: 2);
        var lost = rig.Queue("alice", "p1");
        Assert.Equal(lost.Id, await rig.ClaimNext());
        rig.Clock.Now = Start.AddMinutes(100);
        var kept = rig.Queue("alice", "p2");
        Assert.Equal(kept.Id, await rig.ClaimNext());
        var waiting = rig.Queue("alice", "p3");
        var waitingToo = rig.Queue("alice", "p4");
        Assert.Null(await rig.ClaimNext());

        rig.Clock.Now = Start.AddMinutes(151);
        rig.Pool.FailLost(null);

        Assert.Equal(waiting.Id, await rig.ClaimNext());
        Assert.Null(await rig.ClaimNext());
        Assert.Equal(AgentRunStatus.Queued, rig.Store.List().Single(r => r.Id == waitingToo.Id).Status);
    }
}
