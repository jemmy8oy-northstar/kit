using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// BEH-ORCH-11 (claude-code-bot#151): .kit/memory.md merges by union locally, which GitHub's mergeability check ignores,
/// so a pull request whose only overlap is that log reads as conflicting while the run's merge finishes cleanly.
/// The resolve task must tell the run that a clean merge is still the fix and has to be pushed.
/// </summary>
public class ResolveStageTests
{
    [Fact]
    public void BEH_ORCH_11_the_resolve_task_says_a_merge_that_does_not_stop_is_still_pushed()
    {
        var bundle = ContextBundle.Parse("# Sort the list\nWork-item: a\nCards:\n- BEH-A\nNotes:\n- demo.notes.md#x\nFiles:\n- src/List.cs\nContext:\nsort by date\nTest plan:\n- BEH-A: sorted\n").Bundle!;

        var task = ResolveStage.BuildTask("demo", bundle, "dev");

        Assert.Contains("If the merge finishes without stopping, that is expected", task);
        Assert.Contains("GitHub keeps calling the pull request conflicting until it is pushed", task);
        Assert.Contains("never end the run with an unpushed merge", task);
        Assert.True(task.Length <= KitRouter.MaxTask);
    }
}
