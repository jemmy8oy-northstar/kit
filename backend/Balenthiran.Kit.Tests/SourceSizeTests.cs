namespace Balenthiran.Kit.Tests;

/// <summary>
/// BEH-DEBT-2: no hand-written backend file grows past <see cref="Ceiling"/> lines, and the ones
/// already past it only shrink. Pipeline.cs grew 2,247 → 2,912 lines in the 14 days its split
/// was deferred (Northstar Review 2026-12-10); a rule in a review record did not stop it, so the
/// rule is a test, where the agents that write these files meet it on their next run.
/// </summary>
public class SourceSizeTests
{
    private const int Ceiling = 1500;

    /// <summary>
    /// Files already over the ceiling on 2026-12-10, each with the line count it may not exceed.
    /// When one shrinks, lower its number in the same PR; when it is under the ceiling, delete its line.
    /// Never raise a number: a file that needs to grow is a file that needs splitting.
    /// </summary>
    private static readonly Dictionary<string, int> Grandfathered = new(StringComparer.Ordinal)
    {
        ["backend/Balenthiran.Kit.Tests/PipelineTests.cs"] = 5994,
        ["backend/Balenthiran.Kit.Services/Pipeline.cs"] = 2912,
        ["backend/Balenthiran.Kit.Services/KitRouter.cs"] = 1865,
        ["backend/Balenthiran.Kit.Tests/RunnerScriptTests.cs"] = 1720,
    };

    private static IEnumerable<(string Path, int Lines)> SourceFiles()
    {
        var backend = Path.Combine(RepoLayout.Root, "backend");
        foreach (var file in Directory.EnumerateFiles(backend, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(RepoLayout.Root, file).Replace('\\', '/');
            var parts = rel.Split('/');
            if (parts.Contains("bin") || parts.Contains("obj") || rel.EndsWith(".g.cs", StringComparison.Ordinal)
                || rel.EndsWith(".Designer.cs", StringComparison.Ordinal))
            {
                continue;
            }

            yield return (rel, File.ReadAllLines(file).Length);
        }
    }

    [Fact]
    public void BEH_DEBT_2_no_hand_written_backend_file_grows_past_the_ceiling_and_those_past_it_only_shrink()
    {
        var files = SourceFiles().ToList();

        // An empty population passes every rule; a moved backend/ must fail, not go quiet.
        Assert.True(files.Count > 100, $"found only {files.Count} .cs files under backend/: is the root right?");

        var over = files
            .Where(f => f.Lines > (Grandfathered.TryGetValue(f.Path, out var cap) ? cap : Ceiling))
            .Select(f => Grandfathered.TryGetValue(f.Path, out var cap)
                ? $"{f.Path}: {f.Lines} lines, grandfathered at {cap}. It may only shrink: split it rather than raise the number"
                : $"{f.Path}: {f.Lines} lines, over the {Ceiling}-line ceiling. Split it (partial classes by concern)")
            .ToList();
        Assert.True(over.Count == 0, "BEH-DEBT-2:\n" + string.Join("\n", over));
    }

    [Fact]
    public void BEH_DEBT_2_the_grandfathered_list_names_only_files_that_exist_and_are_still_over_the_ceiling()
    {
        var sizes = SourceFiles().ToDictionary(f => f.Path, f => f.Lines, StringComparer.Ordinal);

        // A stale line is a hole: a deleted file's allowance would cover a new file at that path, and
        // a number above the file's size is room to grow back into. So the number tracks the file down.
        var stale = Grandfathered
            .Where(g => !sizes.TryGetValue(g.Key, out var lines) || lines <= Ceiling || lines < g.Value)
            .Select(g => !sizes.TryGetValue(g.Key, out var lines)
                ? $"{g.Key} no longer exists: delete its line"
                : lines <= Ceiling
                    ? $"{g.Key} is {lines} lines, under the ceiling: delete its line"
                    : $"{g.Key} shrank to {lines} lines: lower its number from {g.Value} to {lines}")
            .ToList();
        Assert.True(stale.Count == 0, "BEH-DEBT-2:\n" + string.Join("\n", stale));
    }
}
