using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit#986: a build wrote tests naming its three cards in their titles, linked none of them and left each `pending`, so
/// the gate (which only refused a pending card a LINKED test names) passed and Kit's Queue offered the cards again.
/// A pending card that a test title names must now say why it is still pending.
/// </summary>
public class PendingNamedByTestTests
{
    private const string Built = "behaviour BEH-A1 \"built\"\n  when opens page:Home\n\n";
    private const string Mapping = "{ \"BEH-A1\": [ { \"file\": \"a.test.ts\", \"title\": \"a works (BEH-A1)\" } ] }";

    private static (int ExitCode, string Stdout) Check(string pendingCard, string tests)
    {
        var root = Directory.CreateTempSubdirectory("kit-check-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "behaviours"));
            Directory.CreateDirectory(Path.Combine(root, "repo"));
            File.WriteAllText(Path.Combine(root, "behaviours", "app.beh"), Built + pendingCard);
            File.WriteAllText(Path.Combine(root, "behaviours", "app.tests.json"), Mapping);
            File.WriteAllText(Path.Combine(root, "repo", "a.test.ts"), "it('a works (BEH-A1)', () => {});\n" + tests);
            var run = new KitCheck(new CorpusParser(), new BehaviourResolver(), new TestTitleReader(), new CheckFileSystem(root))
                .Run(["app", "--repo", "repo", "--dir", "behaviours"]);
            return (run.ExitCode, run.Stdout);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private const string Pending = "behaviour BEH-P1 \"not linked\"\n  pending\n  when opens page:Home\n";

    [Fact]
    public void A_pending_card_an_unlinked_test_title_names_fails_the_gate()
    {
        var (code, stdout) = Check(Pending, "it('the row is compact (BEH-P1)', () => {});\n");

        Assert.Equal(1, code);
        Assert.Contains("✗ BEH-P1: a test names this behaviour in its title (a.test.ts:2) but it is still marked pending and does not say why", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pending_card_with_a_left_line_says_why_and_passes()
    {
        var (code, stdout) = Check(Pending + "  contract left: the phone menu\n", "it('the row is compact (BEH-P1)', () => {});\n");

        Assert.Equal(0, code);
        Assert.DoesNotContain("✗", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pending_card_holding_a_question_says_why_and_passes()
    {
        var (code, _) = Check(Pending + "  needs-context \"which order?\"\n", "it('the row is compact (BEH-P1)', () => {});\n");

        Assert.Equal(0, code);
    }

    [Fact]
    public void A_title_naming_a_longer_id_is_not_the_pending_card()
    {
        var (code, _) = Check(Pending, "it('another card (BEH-P10, BEH-P1-B)', () => {});\n");

        Assert.Equal(0, code);
    }

    [Fact]
    public void A_pending_card_no_test_names_is_still_just_pending()
    {
        var (code, stdout) = Check(Pending, string.Empty);

        Assert.Equal(0, code);
        Assert.Contains("◌ BEH-P1: pending", stdout, StringComparison.Ordinal);
    }
}
