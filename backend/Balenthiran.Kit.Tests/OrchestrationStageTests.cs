using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Services;
using Balenthiran.Kit.WebApi;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-ORCH-1</c> (the triage task and its context bundle) and <c>BEH-ORCH-2</c> (the flag, and the
/// model for each stage as a setting). All pure: nothing here starts a run.
/// </summary>
public class OrchestrationStageTests
{
    private static ContextBundle Sample(string? flag = null) => new(
        "Runs show their stage",
        "run-stage-badge",
        ["BEH-USERS-9", "new: a stage badge on each run"],
        ["kit-ui.notes.md#2026-11-04-1807", "chat:abc"],
        ["backend/Balenthiran.Kit.Services/KitRouter.Runs.cs"],
        "The runs list is built in KitRouter.Runs.cs.\n\nCards: this line is just context.",
        flag);

    // ---- BEH-ORCH-1: the bundle ------------------------------------------------------------------

    [Fact]
    public void BEH_ORCH_1_A_bundle_renders_and_parses_back_to_the_same_bundle()
    {
        var parsed = ContextBundle.Parse(Sample().Render());

        Assert.True(parsed.Ok, parsed.Error);
        var b = parsed.Bundle!;
        Assert.Equal("Runs show their stage", b.Title);
        Assert.Equal("run-stage-badge", b.Slug);
        Assert.Equal(["BEH-USERS-9", "new: a stage badge on each run"], b.Cards);
        Assert.Equal(["kit-ui.notes.md#2026-11-04-1807", "chat:abc"], b.Notes);
        Assert.Equal(["backend/Balenthiran.Kit.Services/KitRouter.Runs.cs"], b.Files);
        Assert.Equal(Sample().Context, b.Context);
        Assert.Null(b.Flag);
    }

    [Fact]
    public void BEH_ORCH_2_A_flag_with_its_reason_survives_the_round_trip()
    {
        var parsed = ContextBundle.Parse(Sample("two cards disagree about who may start a run").Render());

        Assert.True(parsed.Ok, parsed.Error);
        Assert.Equal("two cards disagree about who may start a run", parsed.Bundle!.Flag);
    }

    [Fact]
    public void BEH_ORCH_2_A_flag_without_a_reason_is_refused()
    {
        var text = Sample("x").Render().Replace("Flag: x", "Flag:");

        var parsed = ContextBundle.Parse(text);

        Assert.False(parsed.Ok);
        Assert.Contains("flag", parsed.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BEH_ORCH_1_A_bundle_with_no_slug_is_refused_with_the_reason()
    {
        var parsed = ContextBundle.Parse(Sample().Render().Replace("Work-item: run-stage-badge", "Work-item:"));

        Assert.False(parsed.Ok);
        Assert.Contains("slug", parsed.Error);
    }

    [Theory]
    [InlineData("Run Stage")]
    [InlineData("run_stage")]
    [InlineData("../escape")]
    [InlineData("-leading")]
    [InlineData("double--hyphen")]
    public void BEH_ORCH_1_A_slug_that_is_not_safe_in_a_branch_name_is_refused(string slug)
    {
        var parsed = ContextBundle.Parse(Sample().Render().Replace("run-stage-badge", slug));

        Assert.False(parsed.Ok);
        Assert.Contains("slug", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_1_A_bundle_with_an_unknown_section_is_refused_naming_it()
    {
        var parsed = ContextBundle.Parse(Sample().Render().Replace("Files:", "Tests:"));

        Assert.False(parsed.Ok);
        Assert.Contains("Tests:", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_1_A_bundle_with_sections_out_of_order_is_refused()
    {
        var text = "# t\nWork-item: a-b\nNotes:\n- n\nCards:\n- BEH-X-1\nFiles:\nContext:\n";

        var parsed = ContextBundle.Parse(text);

        Assert.False(parsed.Ok);
        Assert.Contains("Cards:", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_1_A_bundle_with_no_cards_is_refused()
    {
        var parsed = ContextBundle.Parse("# t\nWork-item: a-b\nCards:\nNotes:\n- n\nFiles:\nContext:\nx\n");

        Assert.False(parsed.Ok);
        Assert.Contains("Cards is empty", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_1_A_card_that_is_neither_an_id_nor_new_is_refused()
    {
        var parsed = ContextBundle.Parse(Sample().Render().Replace("- BEH-USERS-9", "- the runs one"));

        Assert.False(parsed.Ok);
        Assert.Contains("the runs one", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_1_A_card_id_with_a_note_in_brackets_reads_as_the_id()
    {
        // ticket-depends-on-tickets' triage bundle, 2026-12-02: it stopped on these lines.
        var text = "# Backlog tickets can depend on other tickets\nWork-item: ticket-depends-on-tickets\nCards:\n"
            + "- BEH-TICKET-2 (changed: triage may add a dependent backlog ticket)\n"
            + "- BEH-TICKET-12 (new: triage marks a backlog ticket as depending on tickets; board shows them)\n"
            + "- new: a third card\nNotes:\n- kit.notes.md#2026-12-02 08:01Z\nFiles:\nContext:\nx\n";

        var parsed = ContextBundle.Parse(text);

        Assert.True(parsed.Ok, parsed.Error);
        Assert.Equal(["BEH-TICKET-2", "BEH-TICKET-12", "new: a third card"], parsed.Bundle!.Cards);
    }

    [Theory]
    [InlineData("- BEH-TICKET-2 changed")]
    [InlineData("- the BEH-TICKET-2 (changed)")]
    [InlineData("- BEH-TICKET-2 (changed) and more")]
    public void BEH_ORCH_1_A_card_with_a_note_not_in_trailing_brackets_is_still_refused(string line)
    {
        var parsed = ContextBundle.Parse(Sample().Render().Replace("- BEH-USERS-9", line));

        Assert.False(parsed.Ok);
    }

    [Fact]
    public void BEH_ORCH_2_Several_flag_lines_are_one_flag_at_the_highest_level()
    {
        // beh-users-7's bundle, 2026-12-02: the implement stage added a second Flag under design's, and it stopped.
        var text = Sample("x").Render().Replace("Flag: x\n",
            "Flag: only part of BEH-USERS-7 is built (level: high)\nFlag: the reading mixes £ and $ (level: low)\nReview: revised — states the rate\n");

        var parsed = ContextBundle.Parse(text);

        Assert.True(parsed.Ok, parsed.Error);
        Assert.Equal("only part of BEH-USERS-7 is built; the reading mixes £ and $ (level: high)", parsed.Bundle!.Flag);
        Assert.Equal(FlagLevel.High, FlagLevels.Of(parsed.Bundle.Flag));
        Assert.Equal(ReviewOutcome.Revised, parsed.Bundle.Review!.Outcome);
        Assert.True(ContextBundle.Parse(parsed.Bundle.Render()).Ok);
    }

    [Fact]
    public void BEH_ORCH_2_Two_low_flags_stay_low_and_an_unlevelled_one_makes_them_high()
    {
        var low = ContextBundle.Parse(Sample("x").Render().Replace("Flag: x\n", "Flag: a (level: low)\nFlag: b (level: low)\n"));
        var high = ContextBundle.Parse(Sample("x").Render().Replace("Flag: x\n", "Flag: a (level: low)\nFlag: b\n"));

        Assert.Equal("a; b (level: low)", low.Bundle!.Flag);
        Assert.Equal(FlagLevel.High, FlagLevels.Of(high.Bundle!.Flag));
    }

    [Fact]
    public void BEH_ORCH_2_An_empty_flag_among_several_is_still_refused()
    {
        var parsed = ContextBundle.Parse(Sample("x").Render().Replace("Flag: x\n", "Flag: a (level: low)\nFlag:\n"));

        Assert.False(parsed.Ok);
        Assert.Contains("flag", parsed.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("just some prose")]
    [InlineData("# only a title")]
    public void BEH_ORCH_1_Text_that_is_not_a_bundle_is_an_error_not_an_exception(string text)
    {
        var parsed = ContextBundle.Parse(text);

        Assert.False(parsed.Ok);
        Assert.False(string.IsNullOrWhiteSpace(parsed.Error));
    }

    [Fact]
    public void BEH_ORCH_1_Rendering_a_bundle_that_could_not_be_parsed_throws()
    {
        var badSlug = Sample() with { Slug = "Bad Slug" };
        var noCards = Sample() with { Cards = [] };
        Assert.Throws<InvalidOperationException>(() => badSlug.Render());
        Assert.Throws<InvalidOperationException>(() => noCards.Render());
    }

    // ---- BEH-ORCH-1: the task --------------------------------------------------------------------

    private static readonly (string, string)[] Notes =
    [
        ("kit-ui.notes.md#2026-11-04-1807", "make the run list show which stage it is"),
        ("chat:abc", "and tell me when a stage is flagged"),
    ];

    private static readonly (string, string)[] Cards =
    [
        ("BEH-ORCH-1", "New notes and chat are triaged"),
        ("BEH-USERS-9", "Agent runs"),
    ];

    [Fact]
    public void BEH_ORCH_1_The_task_names_the_branch_and_the_bundle_path_and_the_project()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;

        Assert.Contains("\"kit\"", task);
        Assert.Contains("kit/work/<work-item-slug>", task);
        Assert.Contains(".kit/bundles/<work-item-slug>.md", task);
        Assert.Equal("kit/work/run-stage-badge", TriageStage.Branch("run-stage-badge"));
        Assert.Equal(".kit/bundles/run-stage-badge.md", TriageStage.BundlePath("run-stage-badge"));
    }

    [Fact]
    public void BEH_ORCH_1_The_task_carries_every_note_ref_and_text_and_every_card()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;

        foreach (var (reference, text) in Notes)
        {
            Assert.Contains(reference, task);
            Assert.Contains(text, task);
        }

        Assert.Contains("BEH-ORCH-1: New notes and chat are triaged", task);
        Assert.Contains("BEH-USERS-9: Agent runs", task);
        Assert.DoesNotContain("TRUNCATED", task);
    }

    [Fact]
    public void BEH_ORCH_16_The_triage_task_writes_the_spec_change_unreviewed_deletes_no_card_and_stops_after_pushing()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards, specPath: "kit.beh").Text;

        Assert.Contains("push", task);
        Assert.Contains("STOP", task);
        Assert.Contains("Edit the spec at kit.beh", task);
        Assert.Contains("\"review unreviewed\"", task);
        Assert.Contains("Delete no card", task);
        Assert.Contains("Do not edit any note", task);
    }

    [Fact]
    public void BEH_ORCH_16_The_triage_task_writes_a_new_card_as_pending_and_sends_a_note_to_the_card_already_sourced_from_it()
    {
        // claude-code-bot#151: kit#832 re-carded a 2026-11-15 note whose two pending cards already existed, without a
        // pending line, so the gate failed for cards nothing built and its fix run was not allowed to say so.
        var task = TriageStage.BuildTask("kit", Notes, Cards, specPath: "kit.beh").Text;

        Assert.Contains("the lines \"review unreviewed\" and \"pending\"", task);
        Assert.Contains("Reuse a card already sourced from the note.", task);
        Assert.True(task.Length <= KitRouter.MaxTask, $"{task.Length} > {KitRouter.MaxTask}");
    }

    [Fact]
    public void BEH_ORCH_1_The_task_sends_a_note_that_asks_for_nothing_to_the_set_aside_item_with_a_flag()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;

        Assert.Contains($"work item \"{TriageStage.SetAside}\"", task);
        Assert.Contains("with a Flag line saying why", task);
    }

    [Fact]
    public void BEH_ORCH_1_The_task_sends_an_idea_for_later_to_the_backlog_item_unbuilt()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;

        Assert.Contains($"work item \"{TriageStage.Backlog}\"", task);
        Assert.Contains("idea for later", task);
        Assert.True(task.Length <= KitRouter.MaxTask);
    }

    [Theory]
    [InlineData("test", true)]
    [InlineData("Test", true)]
    [InlineData("This is a test.", true)]
    [InlineData("  Testing!  ", true)]
    [InlineData("ignore", true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("test the login page", false)]
    [InlineData("the list should sort by date", false)]
    [InlineData("test 2", false)]
    public void BEH_ORCH_1_The_noise_rule_catches_only_an_empty_or_test_word_note(string text, bool noise)
    {
        Assert.Equal(noise, NoteNoise.IsNoise(text));
    }

    [Fact]
    public void BEH_ORCH_1_A_new_work_branch_is_cut_from_the_branch_the_run_started_on_not_the_default()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;

        Assert.Contains("create it from the branch you started on, not the default branch", task);
    }

    [Fact]
    public void BEH_ORCH_1_A_long_note_is_truncated_and_the_task_says_so()
    {
        var long_ = new string('x', TriageStage.MaxNoteChars + 500);

        var task = TriageStage.BuildTask("kit", [("kit-ui.notes.md#big", long_)], Cards).Text;

        Assert.DoesNotContain(long_, task);
        Assert.Contains(new string('x', TriageStage.MaxNoteChars), task);
        Assert.Contains("[truncated: 500 more characters, read kit-ui.notes.md#big", task);
        Assert.Contains("TRUNCATED", task);
    }

    [Fact]
    public void BEH_ORCH_1_Many_notes_stay_within_the_total_cap_and_every_taken_ref_is_listed()
    {
        var notes = Enumerable.Range(0, 20).Select(i => ($"n.md#{i:D2}", new string('§', TriageStage.MaxNoteChars))).ToArray();

        var built = TriageStage.BuildTask("kit", notes, Cards);

        Assert.Equal(TriageStage.MaxTotalNoteChars, built.Text.Count(c => c == '§'));
        Assert.InRange(built.NotesTaken, 3, notes.Length);
        foreach (var (reference, _) in notes.Take(built.NotesTaken))
        {
            Assert.Contains($"### {reference}\n", built.Text);
        }

        Assert.Contains($"## New notes ({built.NotesTaken})", built.Text);
        Assert.Contains("TRUNCATED", built.Text);
    }

    [Fact]
    public void BEH_ORCH_1_A_triage_task_for_a_corpus_the_size_of_kits_fits_a_run_and_leaves_the_rest_for_later()
    {
        var notes = Enumerable.Range(0, 60).Select(i => ($"kit-ui.notes.md#2026-11-05-{i:D4}", new string('n', 3000))).ToArray();
        var cards = Enumerable.Range(0, 300).Select(i => ($"BEH-CARD-{i}", new string('t', 100))).ToArray();

        var built = TriageStage.BuildTask("kit", notes, cards);

        Assert.InRange(built.Text.Length, KitRouter.MaxTask - 400, KitRouter.MaxTask);
        Assert.InRange(built.NotesTaken, 1, 59);
        Assert.Contains($"### {notes[built.NotesTaken - 1].Item1}\n", built.Text);
        Assert.DoesNotContain($"### {notes[built.NotesTaken].Item1}\n", built.Text);
        Assert.Contains("## Existing cards (300)", built.Text);
        Assert.Contains("- BEH-CARD-0: ", built.Text);
        Assert.DoesNotContain("- BEH-CARD-299: ", built.Text);
        Assert.Matches(@"\[\d+ more cards not listed: read the project's spec files for them\]\n\z", built.Text);
    }

    [Fact]
    public void BEH_ORCH_1_Every_card_is_listed_when_they_fit_and_no_more_cards_line_is_added()
    {
        var built = TriageStage.BuildTask("kit", Notes, Cards);

        Assert.Equal(Notes.Length, built.NotesTaken);
        Assert.Contains("- BEH-USERS-9: Agent runs\n", built.Text);
        Assert.DoesNotContain("more cards not listed", built.Text);
    }

    [Fact]
    public void BEH_ORCH_1_A_note_whose_ref_alone_cannot_fit_a_run_is_refused()
    {
        var huge = new string('r', KitRouter.MaxTask);

        var ex = Assert.Throws<InvalidOperationException>(() => TriageStage.BuildTask("kit", [(huge, "x")], Cards));

        Assert.Contains($"does not fit a triage task of {KitRouter.MaxTask} characters", ex.Message);
    }

    [Fact]
    public void BEH_ORCH_1_Full_ticket_malformed_and_blocked_lists_never_crowd_out_a_short_note()
    {
        // kit-ui, 2026-12-10: a 400-character note stopped triage as "does not fit a triage task of 8000 characters",
        // because each list was capped on its own and the three together outgrew the task (claude-code-bot#151).
        var title = new string('t', TriageStage.MaxTicketTitle);
        var open = Enumerable.Range(0, 50).Select(i => new PipelineTicket("kit-ui", $"open-ticket-{i}", title, TicketState.Ready, 3, ["BEH-A-1", "BEH-B-2", "BEH-C-3", "BEH-D-4"], null, null, null, false)).ToList();
        var malformed = Enumerable.Range(0, 12).Select(i => new PipelineTicket("kit-ui", $"bad-bundle-{i}", title, TicketState.New, 3, ["BEH-A-1"], null, null, TriageStage.MalformedPrefix + new string('m', 300), false)).ToList();
        var silent = Enumerable.Range(0, 25).Select(i => new PipelineTicket("kit-ui", $"blocked-{i}", title, TicketState.New, 3, ["BEH-A-1"], null, null, null, false, "he must decide. " + TriageStage.SilencePrefix + new string('d', 200))).ToList();
        var note = ("kit-ui.notes.md#2026-12-10 19:01Z", new string('n', 400));

        var built = TriageStage.BuildTask("kit-ui", [note], Cards, open, "kit-ui.beh", silent, malformed);

        Assert.Equal(1, built.NotesTaken);
        Assert.Contains(note.Item2, built.Text);
        Assert.True(built.Text.Length <= KitRouter.MaxTask, $"task is {built.Text.Length} characters");
        Assert.Contains("open-ticket-49", built.Text);
    }

    [Fact]
    public void BEH_ORCH_1_The_format_the_task_describes_is_one_the_parser_accepts()
    {
        var task = TriageStage.BuildTask("kit", Notes, Cards).Text;
        var start = task.IndexOf("```\n", StringComparison.Ordinal) + 4;
        var shape = task[start..task.IndexOf("```\n", start, StringComparison.Ordinal)];

        foreach (var section in new[] { "Work-item:", "Cards:", "Notes:", "Files:", "Context:" })
        {
            Assert.Contains(section, shape);
        }
    }

    // ---- BEH-ORCH-2: the review ------------------------------------------------------------------

    private static ContextBundle Reviewed(ReviewOutcome outcome, string note = "checked the files") =>
        Sample("two cards disagree") with { Review = new BundleReview(outcome, note) };

    [Theory]
    [InlineData(ReviewOutcome.Agreed, "agreed")]
    [InlineData(ReviewOutcome.Revised, "revised")]
    [InlineData(ReviewOutcome.Escalated, "escalated")]
    public void BEH_ORCH_2_A_review_survives_the_round_trip_straight_after_the_flag(ReviewOutcome outcome, string word)
    {
        var text = Reviewed(outcome, "who may start a run? — needs a person").Render();

        Assert.Contains($"Flag: two cards disagree\nReview: {word} — who may start a run? — needs a person\nCards:", text);
        var parsed = ContextBundle.Parse(text);
        Assert.True(parsed.Ok, parsed.Error);
        Assert.Equal("two cards disagree", parsed.Bundle!.Flag);
        Assert.Equal(new BundleReview(outcome, "who may start a run? — needs a person"), parsed.Bundle.Review);
    }

    [Fact]
    public void BEH_ORCH_2_A_review_without_the_flag_it_answers_is_refused()
    {
        var bundle = Sample() with { Review = new BundleReview(ReviewOutcome.Agreed, "fine") };

        Assert.Equal("a review needs the flag it answers", bundle.Check());
        Assert.Throws<InvalidOperationException>(() => bundle.Render());
        var parsed = ContextBundle.Parse(Reviewed(ReviewOutcome.Agreed).Render().Replace("Flag: two cards disagree\n", ""));
        Assert.False(parsed.Ok);
        Assert.Contains("needs the flag", parsed.Error);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("Agreed")]
    [InlineData("1")]
    [InlineData("")]
    public void BEH_ORCH_2_A_review_with_an_unknown_outcome_word_is_refused(string word)
    {
        var text = Reviewed(ReviewOutcome.Agreed).Render().Replace("Review: agreed", $"Review: {word}");

        var parsed = ContextBundle.Parse(text);

        Assert.False(parsed.Ok);
        Assert.Contains($"outcome \"{word}\"", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_2_A_review_outside_the_enum_is_refused()
    {
        var bundle = Sample("x") with { Review = new BundleReview((ReviewOutcome)99, "fine") };

        Assert.Contains("agreed, revised or escalated", bundle.Check());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("one\ntwo")]
    [InlineData("one\r\ntwo")]
    public void BEH_ORCH_2_A_review_note_that_is_empty_or_spans_lines_is_refused(string note)
    {
        var bundle = Reviewed(ReviewOutcome.Revised, note);

        Assert.Equal("the review needs a one-line note", bundle.Check());
        Assert.Throws<InvalidOperationException>(() => bundle.Render());
    }

    [Fact]
    public void BEH_ORCH_2_A_review_line_with_no_note_is_refused_when_read_back()
    {
        var parsed = ContextBundle.Parse(Reviewed(ReviewOutcome.Agreed).Render().Replace("Review: agreed — checked the files", "Review: agreed"));

        Assert.False(parsed.Ok);
        Assert.Contains("one-line note", parsed.Error);
    }

    [Fact]
    public void BEH_ORCH_2_A_review_task_needs_a_flagged_bundle_nobody_has_reviewed()
    {
        var unflagged = Assert.Throws<InvalidOperationException>(() => ReviewStage.BuildTask("kit", Sample()));
        var done = Assert.Throws<InvalidOperationException>(() => ReviewStage.BuildTask("kit", Reviewed(ReviewOutcome.Agreed)));

        Assert.Contains("flagged", unflagged.Message);
        Assert.Contains("already", done.Message);
    }

    [Fact]
    public void BEH_ORCH_2_The_review_task_carries_the_flag_the_branch_the_path_and_the_bundle()
    {
        var bundle = Sample("two cards disagree about who may start a run");

        var task = ReviewStage.BuildTask("kit", bundle);

        Assert.Contains("\"kit\"", task);
        Assert.Contains("reason \"two cards disagree about who may start a run\"", task);
        Assert.Contains("branch kit/work/run-stage-badge", task);
        Assert.Contains("Edit .kit/bundles/run-stage-badge.md", task);
        Assert.Contains("```\n" + bundle.Render() + "```", task);
        Assert.Contains("ONLY the files it lists under Files", task);
        Assert.Contains("Do NOT search the repo", task);
        Assert.Contains("Review: agreed|revised|escalated — <one-line note>", task);
        Assert.Contains("Keep the Flag line", task);
        Assert.Contains("STOP", task);
        Assert.Contains("do not open a pull request", task);
    }

    [Fact]
    public void BEH_ORCH_2_A_bundle_too_long_to_carry_is_read_from_its_branch_and_the_task_still_fits_a_run()
    {
        var bundle = Sample("x") with { Context = new string('c', KitRouter.MaxTask) };

        var task = ReviewStage.BuildTask("kit", bundle);

        Assert.InRange(task.Length, 1, KitRouter.MaxTask);
        Assert.DoesNotContain(new string('c', 100), task);
        Assert.Contains("too long to carry here: read it at .kit/bundles/run-stage-badge.md on that branch first", task);
    }

    [Fact]
    public void BEH_ORCH_2_The_tally_counts_flagged_bundles_by_outcome_and_ignores_unflagged_ones()
    {
        var tally = ReviewStage.Tally(
        [
            Sample(),
            Sample() with { Slug = "other" },
            Reviewed(ReviewOutcome.Agreed),
            Reviewed(ReviewOutcome.Agreed),
            Reviewed(ReviewOutcome.Revised),
            Reviewed(ReviewOutcome.Escalated),
            Sample("still waiting"),
        ]);

        Assert.Equal(new ReviewTally(Flagged: 5, Awaiting: 1, Agreed: 2, Revised: 1, Escalated: 1), tally);
        Assert.Equal(new ReviewTally(0, 0, 0, 0, 0), ReviewStage.Tally([Sample()]));
    }

    // ---- BEH-ORCH-2: the model per stage ---------------------------------------------------------

    [Fact]
    public void BEH_ORCH_2_Stage_models_default_to_haiku_for_triage_and_opus_for_review()
    {
        Assert.Equal("claude-haiku-5-5", KitSettings.ParseStageModelTriage(null));
        Assert.Equal("claude-opus-5-5", KitSettings.ParseStageModelReview("  "));
        Assert.Equal("claude-haiku-5-5", new KitSettings("d", "r", null, "dist").StageModelTriage);
        Assert.Equal("claude-opus-5-5", new KitSettings("d", "r", null, "dist").StageModelReview);
    }

    [Fact]
    public void BEH_ORCH_2_A_stage_model_is_read_from_the_environment_or_refused()
    {
        Assert.Equal("claude-sonnet-5-5", KitSettings.ParseStageModelTriage(" claude-sonnet-5-5 "));
        Assert.Equal("claude-fable-1", KitSettings.ParseStageModelReview("claude-fable-1"));
        foreach (var bad in new[] { "has space", "-leading", "a/b", "x;rm", new string('a', 65) })
        {
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageModelTriage(bad));
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageModelReview(bad));
            Assert.Throws<InvalidOperationException>(() => KitSettings.ParseStageModelReviewLow(bad));
        }
    }

    [Fact]
    public void BEH_ORCH_2_The_low_review_model_defaults_to_sonnet_and_is_read_from_the_environment()
    {
        Assert.Equal("claude-sonnet-5-5", KitSettings.ParseStageModelReviewLow(null));
        Assert.Equal("claude-sonnet-5-5", new KitSettings("d", "r", null, "dist").StageModelReviewLow);
        Assert.Equal("claude-haiku-5-5", KitSettings.ParseStageModelReviewLow(" claude-haiku-5-5 "));
    }

    [Theory]
    [InlineData("unsure (level: low)", FlagLevel.Low)]
    [InlineData("unsure (level: high)", FlagLevel.High)]
    [InlineData("unsure (LEVEL:  LOW) ", FlagLevel.Low)]
    [InlineData("unsure", FlagLevel.High)]
    [InlineData("unsure (level: mid)", FlagLevel.High)]
    [InlineData("(level: low) but then more", FlagLevel.High)]
    [InlineData("", FlagLevel.High)]
    [InlineData(null, FlagLevel.High)]
    public void BEH_ORCH_2_A_flags_level_is_read_from_its_end_and_anything_else_is_high(string? flag, FlagLevel expected)
    {
        Assert.Equal(expected, FlagLevels.Of(flag));
    }

    [Fact]
    public void BEH_ORCH_2_Only_a_low_flag_reviews_on_the_low_model()
    {
        var models = new StageModelSettings("m-triage", "m-review", "m-spec", "m-build", "m-low");

        Assert.Equal("m-low", Orchestrator.ModelFor(PipelineStage.Review, models, "x (level: low)"));
        Assert.Equal("m-review", Orchestrator.ModelFor(PipelineStage.Review, models, "x"));
        Assert.Equal("m-spec", Orchestrator.ModelFor(PipelineStage.Design, models, "x (level: low)"));
    }

    [Fact]
    public void BEH_ORCH_2_Each_stage_is_told_what_the_two_levels_mean()
    {
        Assert.Contains("(level: low)", FlagLevels.Guidance);
        Assert.Contains("(level: high)", FlagLevels.Guidance);
        var triage = TriageStage.BuildTask("kit", Notes, Cards).Text;
        Assert.Contains("level: low", triage);
        Assert.Contains("level: high", triage);
        Assert.True(triage.Length <= 8000);
    }

    [Fact]
    public void Triage_is_told_the_bundle_size_limit()
    {
        // claude-code-bot#152: a limit the agent cannot see is one it cannot keep.
        var triage = TriageStage.BuildTask("kit", Notes, Cards).Text;
        Assert.Contains("Keep every bundle under 10,000 characters", triage);
        Assert.True(TriageStage.MaxBundleChars < 16000);
    }
}
