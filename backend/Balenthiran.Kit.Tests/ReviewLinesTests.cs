using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// BEH-ADJ-1: his verdict replaces the review line in force. A card can carry two <c>review</c>
/// lines (an agent's <c>review requested</c> under <c>review unreviewed</c>) and the parser reads
/// the last; the writer used to rewrite the first, so on 2026-12-10 his deny of BEH-NAV-5 and of
/// BEH-SCHED-1 changed nothing and the same conflict was asked again.
/// </summary>
public class ReviewLinesTests
{
    private const string TwoReviews =
        "behaviour BEH-A \"a\"\n" +
        "  source defined x\n" +
        "  review unreviewed\n" +
        "  priority 2\n" +
        "  then sees field:F\n" +
        "  review requested conflict with BEH-B: approve to keep, deny to change\n" +
        "\n" +
        "behaviour BEH-B \"b\"\n" +
        "  review unreviewed\n" +
        "  review requested restate this\n" +
        "  then sees field:F\n";

    private readonly CorpusParser _parser = new();

    private readonly CorpusWriter _writer = new(new CorpusParser());

    [Fact]
    public void BEH_ADJ_1_a_card_with_two_review_lines_reads_the_last_one()
    {
        Assert.Equal("requested", _parser.Parse(TwoReviews, "t.beh")[0].Review.State);
    }

    [Theory]
    [InlineData("approved", null, "  review approved\n")]
    [InlineData("denied", "refuse the page", "  review denied refuse the page\n")]
    public void BEH_ADJ_1_a_verdict_on_a_card_with_two_review_lines_replaces_both_and_is_the_one_in_force(string state, string? note, string expected)
    {
        var r = _writer.SetReview(TwoReviews, "BEH-A", state, note);

        Assert.True(r.Ok, r.Reason);
        Assert.Equal(
            "behaviour BEH-A \"a\"\n  source defined x\n" + expected + "  priority 2\n  then sees field:F\n\n" + TwoReviews.Split("\n\n", 2)[1],
            r.Text);
        var a = _parser.Parse(r.Text!, "t.beh")[0];
        Assert.Equal(state, a.Review.State);
        Assert.Equal(note, a.Review.Note);
    }

    [Fact]
    public void BEH_ADJ_1_a_verdict_leaves_another_cards_two_review_lines_alone()
    {
        var r = _writer.SetReview(TwoReviews, "BEH-A", "approved");

        Assert.True(r.Ok, r.Reason);
        Assert.EndsWith("behaviour BEH-B \"b\"\n  review unreviewed\n  review requested restate this\n  then sees field:F\n", r.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BEH_ADJ_1_approving_a_paused_card_with_three_review_lines_in_any_order_leaves_one_and_resumes_it()
    {
        const string corpus =
            "behaviour BEH-A \"a\"\n" +
            "  review requested first\n" +
            "  source defined x\n" +
            "  paused\n" +
            "  review approved\n" +
            "  then sees field:F\n" +
            "  review unreviewed\n";

        var r = _writer.SetReview(corpus, "BEH-A", "approved");

        Assert.True(r.Ok, r.Reason);
        Assert.Equal("behaviour BEH-A \"a\"\n  review approved\n  source defined x\n  then sees field:F\n", r.Text);
        Assert.False(_parser.Parse(r.Text!, "t.beh")[0].Paused);
    }

    [Fact]
    public void BEH_ADJ_1_a_verdict_on_a_decision_with_two_review_lines_replaces_both()
    {
        const string corpus =
            "decision ADR-A-1 \"a\"\n" +
            "  part backend\n" +
            "  chosen x\n" +
            "  because y\n" +
            "  review unreviewed\n" +
            "  source defined docs/x.md#y\n" +
            "  review requested is this still true\n";

        var r = _writer.SetDecisionReview(corpus, "ADR-A-1", "approved");

        Assert.True(r.Ok, r.Reason);
        Assert.Equal(corpus.Replace("  review unreviewed\n", "  review approved\n", StringComparison.Ordinal).Replace("  review requested is this still true\n", string.Empty, StringComparison.Ordinal), r.Text);
        Assert.Equal("approved", _parser.ParseCorpus(r.Text!, "t.beh").Decisions[0].Review.State);

        var d = _writer.SetDecisionReview(corpus, "ADR-A-1", "denied", "it is not");
        Assert.True(d.Ok, d.Reason);
        var denied = _parser.ParseCorpus(d.Text!, "t.beh").Decisions[0].Review;
        Assert.Equal(("denied", "it is not"), (denied.State, denied.Note));
        Assert.DoesNotContain("is this still true", d.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// kit#1003, 2026-12-11 23:59Z: "it just keeps asking me the same thing over and over". His
    /// 2026-12-08 approve of BEH-NAV-4 rewrote the card's first review line, before this writer was
    /// fixed, and left its conflict request below it, which the parser reads, so Chat v2 asked it
    /// again. Fixing the writer did not repair cards written before it; this reads the committed
    /// corpus as text, not through the parser, because the parser's last-line rule is what hides it.
    /// </summary>
    [Fact]
    public void BEH_ADJ_1_no_card_in_the_committed_corpus_carries_more_than_one_review_line()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoLayout.Behaviours, "*.beh"))
        {
            string? card = null;
            var count = 0;
            foreach (var line in File.ReadLines(file).Append(string.Empty))
            {
                if (line.Length == 0 || line.StartsWith("behaviour ", StringComparison.Ordinal) || line.StartsWith("decision ", StringComparison.Ordinal))
                {
                    if (count > 1) offenders.Add($"{Path.GetFileName(file)} {card}: {count} review lines");
                    card = line.Length == 0 ? null : line.Split(' ')[1];
                    count = 0;
                }
                else if (card != null && line.StartsWith("  review ", StringComparison.Ordinal))
                {
                    count++;
                }
            }
        }

        Assert.True(offenders.Count == 0, "keep only the review line in force (the last one he or an agent wrote):\n" + string.Join("\n", offenders));
    }
}
