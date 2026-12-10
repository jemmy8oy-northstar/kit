using System.Text.RegularExpressions;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// <c># kit:test &lt;command&gt;</c> (BEH-ORCH-18 slice 2): a project's whole suite as one shell command, which a test run
/// runs with no model call. The first well-formed line wins; a malformed one is skipped, never half-read.
/// </summary>
public sealed class TestDirectiveTests
{
    [Theory]
    [InlineData("# kit:test ./ci.sh\n", "./ci.sh")]
    [InlineData("#   kit:test    dotnet test && npm test   \r\n", "dotnet test && npm test")]
    [InlineData("﻿# kit:test make test", "make test")]
    [InlineData("behaviour BEH-A \"x\"\n# kit:test ./later.sh\n", "./later.sh")]
    [InlineData("# kit:test\n# kit:test ./second.sh\n", "./second.sh")]
    [InlineData("# kit:test ./first.sh\n# kit:test ./second.sh\n", "./first.sh")]
    public void BEH_ORCH_18_the_first_well_formed_line_names_the_suite(string src, string command) =>
        Assert.Equal(command, TestDirective.Read(src));

    [Theory]
    [InlineData("")]
    [InlineData("# kit:repo o/r@dev\n")]
    [InlineData("# kit:test\n")]
    [InlineData("# kit:test    \n")]
    [InlineData("# kit:tests ./ci.sh\n")]
    [InlineData("# kit:test-all ./ci.sh\n")]
    [InlineData("  # kit:test ./ci.sh\n")]
    [InlineData("contract # kit:test ./ci.sh\n")]
    [InlineData("# kit:test ./ci.sh\u0007\n")]
    public void BEH_ORCH_18_text_with_no_well_formed_line_names_no_suite(string src) =>
        Assert.Null(TestDirective.Read(src));

    [Fact]
    public void BEH_ORCH_18_a_command_longer_than_the_limit_is_skipped_and_one_at_the_limit_is_read()
    {
        var at = new string('x', TestDirective.MaxLength);

        Assert.Equal(at, TestDirective.Read("# kit:test " + at));
        Assert.Null(TestDirective.Read("# kit:test " + at + "x"));
    }

    /// <summary>
    /// claude-code-bot#151: scripts/test-suite.sh is Kit's suite as one command, for a "# kit:test" line. Every command
    /// ci.yml runs is in it, so a step added to CI and not to the script fails here instead of passing every test run unseen.
    /// </summary>
    [Fact]
    public void BEH_ORCH_18_kits_suite_script_runs_every_command_its_ci_runs()
    {
        var script = Collapse(File.ReadAllText(Path.Combine(RepoLayout.Root, "scripts", "test-suite.sh")));
        var runs = CiRuns(File.ReadAllLines(Path.Combine(RepoLayout.Root, ".github", "workflows", "ci.yml")));

        Assert.Equal(8, runs.Count);
        Assert.DoesNotContain(runs, run => run.Length < 3);
        Assert.All(runs, run => Assert.Contains(run, script, StringComparison.Ordinal));
    }

    /// <summary>Kit's primary file names that script as its suite, so a test run of Kit needs no model call.</summary>
    [Fact]
    public void BEH_ORCH_18_kits_primary_file_names_the_suite_script()
    {
        var kit = File.ReadAllText(Path.Combine(RepoLayout.Root, "prototypes", "behaviour-ast", "behaviours", "kit.beh"));

        var command = TestDirective.Read(kit);

        Assert.NotNull(command);
        Assert.EndsWith("&& bash scripts/test-suite.sh", command, StringComparison.Ordinal);
    }

    private static string Collapse(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>The command of each <c>run:</c> step, a folded (<c>run: &gt;</c>) one joined onto one line. The
    /// <c>defaults: run:</c> mapping, which carries no command, is not a step.</summary>
    private static List<string> CiRuns(string[] lines)
    {
        var runs = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            var m = Regex.Match(lines[i], @"^(\s*)run:\s*(.*)$");
            if (!m.Success || m.Groups[2].Value.Length == 0)
            {
                continue;
            }

            // A literal block (`run: |`, as kit#919's gate is) is a block too: read as a command it was the
            // one character "|", which every script contains, so the check passed on any script at all.
            if (!Regex.IsMatch(m.Groups[2].Value.Trim(), @"^[>|][-+]?$"))
            {
                runs.Add(Collapse(m.Groups[2].Value));
                continue;
            }

            var indent = m.Groups[1].Value.Length;
            var folded = new List<string>();
            while (i + 1 < lines.Length && lines[i + 1].Trim().Length > 0 && lines[i + 1].Length - lines[i + 1].TrimStart().Length > indent)
            {
                folded.Add(lines[++i]);
            }

            runs.Add(Collapse(string.Join(" ", folded)));
        }

        return runs;
    }
}
