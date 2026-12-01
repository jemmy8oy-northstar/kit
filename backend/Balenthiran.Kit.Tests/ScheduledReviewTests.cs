using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-13</c>: a stronger model reviews each project's pipeline on the cadence its
/// <c># kit:review</c> line chooses. Off (no line) is the default and starts nothing.
/// </summary>
public class ScheduledReviewTests
{
    private sealed class Moving(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset At { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => At;
    }

    private sealed class Rig : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("kit-review-").FullName;

        public Rig(string cadenceLine)
        {
            File.WriteAllText(Path.Combine(root, "demo.beh"), $"# kit:repo someone/demo@dev\n{cadenceLine}\n\nbehaviour BEH-A \"A user sees the list\"\n  actor engineer\n");
            Store = new MemoryAgentRunStore();
            Pool = new RunnerPool(Store, Clock);
            Pipeline = new Pipeline(new CorpusDirectory(root, root), Pool, Store, new StageModelSettings("claude-haiku-5-5", "claude-opus-5-5", "claude-haiku-5-5", "claude-haiku-5-5"), clock: Clock, tickets: new MemoryTicketStore());
        }

        public Moving Clock { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

        public MemoryAgentRunStore Store { get; }

        public RunnerPool Pool { get; }

        public Pipeline Pipeline { get; }

        public PoolClaim? Claim() => Pool.ClaimAsync(TimeSpan.Zero).GetAwaiter().GetResult();

        public void Dispose() => Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void BEH_ORCH_13_a_project_with_no_review_line_is_off_and_starts_no_review()
    {
        using var rig = new Rig("");

        Assert.Empty(rig.Pipeline.ReviewTick());
        Assert.Null(rig.Claim());
        Assert.Empty(rig.Store.List());
        Assert.Equal("off", ReviewDirective.Read("# kit:repo a/b@dev\n"));
        Assert.Equal("off", ReviewDirective.Read("# kit:review hourly\n"));
    }

    [Theory]
    [InlineData("daily", 1)]
    [InlineData("every-two-days", 2)]
    [InlineData("weekly", 7)]
    public void BEH_ORCH_13_a_due_project_gets_one_review_run_on_the_stronger_model_and_not_another_within_its_period(string cadence, int days)
    {
        using var rig = new Rig(ReviewDirective.Line(cadence));

        Assert.Equal(["demo"], rig.Pipeline.ReviewTick());
        var claim = Assert.IsType<PoolClaim>(rig.Claim());
        Assert.Equal("claude-opus-5-5", claim.Model);
        Assert.Equal("someone/demo", claim.Repo);
        var run = Assert.Single(rig.Store.List());
        Assert.Equal(("review", ScheduledReviewStage.WorkItem), (run.Stage, run.WorkItem));

        rig.Clock.At = rig.Clock.At.AddDays(days).AddMinutes(-1);
        Assert.Empty(rig.Pipeline.ReviewTick());
        Assert.Null(rig.Claim());

        rig.Clock.At = rig.Clock.At.AddMinutes(2);
        Assert.Equal(["demo"], rig.Pipeline.ReviewTick());
        Assert.Equal(2, rig.Store.List().Count);
    }

    [Fact]
    public void BEH_ORCH_13_the_review_task_asks_for_notes_and_changes_no_code()
    {
        using var rig = new Rig(ReviewDirective.Line("daily"));
        rig.Pipeline.ReviewTick();

        var task = Assert.IsType<PoolClaim>(rig.Claim()).Task;

        Assert.Contains("neglected", task);
        Assert.Contains("merged pull requests", task);
        Assert.Contains("Architecture", task);
        Assert.Contains("as NOTES", task);
        Assert.Contains("demo.notes.md", task);
        Assert.Contains("Change no code", task);
        Assert.Contains("do not open a pull request", task);
    }

    [Fact]
    public void BEH_ORCH_13_the_cadence_is_set_per_project_and_every_project_starts_off()
    {
        var writer = new CorpusWriter(new CorpusParser());
        const string Plain = "# kit:repo o/r@dev\n\nbehaviour BEH-A \"A user sees the list\"\n  actor engineer\n";

        var weekly = writer.SetReviewCadence(Plain, "weekly");
        Assert.True(weekly.Ok);
        Assert.Equal("weekly", ReviewDirective.Read(weekly.Text!));
        Assert.Equal(weekly.Text, writer.SetReviewCadence(weekly.Text!, "weekly").Text);

        var off = writer.SetReviewCadence(weekly.Text!, "off");
        Assert.Equal(Plain, off.Text);
        Assert.False(writer.SetReviewCadence(Plain, "hourly").Ok);
    }
}
