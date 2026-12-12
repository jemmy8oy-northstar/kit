using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// Files committed beside the engine that only <c>kit.test.js</c> read: the question sheet he was
/// handed, the bindings files and the frozen goldens. Ported when the Node engine was deleted
/// (kit#119), because each of them outlives it.
/// </summary>
public class CommittedArtefactTests
{
    private static string MovedCorpora => Path.Combine(RepoLayout.Fixtures, "MovedCorpora");

    /// <summary>
    /// Someone answers a question and edits the corpus, and the sheet in <c>docs/</c> keeps asking
    /// it — or the sheet is hand-edited and the corpus never learns. Either way it reads as current
    /// while being stale. Checkable only because the sheet carries no timestamp.
    /// </summary>
    [Theory]
    [InlineData("james-habits-app", "james-habits-app@e75de89")]
    [InlineData("language-vocab", "language-vocab@8228db7")]
    public void The_committed_sheet_is_byte_identical_to_what_kit_sheet_produces_now(string corpus, string rev)
    {
        var committed = Path.Combine(RepoLayout.Root, "docs", "sheets", $"{corpus}.md");
        var report = new KitReport(new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter(), new QuestionSheet(), new CheckFileSystem(RepoLayout.Root));

        // language-vocab's corpus moved to its own repo (BEH-USERS-12); a fixture copy keeps the sheet checkable.
        var dir = File.Exists(Path.Combine(RepoLayout.Behaviours, $"{corpus}.beh")) ? RepoLayout.Behaviours : MovedCorpora;
        var run = report.Run([corpus, "--rev", rev, "--dir", dir], sheet: true);

        Assert.Equal(0, run.ExitCode);
        Assert.True(File.ReadAllText(committed) == run.Stdout,
            $"docs/sheets/{corpus}.md is stale — re-run `kit sheet {corpus} --rev {rev}` and commit its output");
    }

    /// <summary>
    /// Kit serves every committed corpus, but CI's gates only check kit and kit-ui, so a typo in any
    /// other app's corpus shipped green and took that project's page down on hosted (whos-accountable,
    /// 2026-10-26: <c>BEH-LEADER-1"The core…</c>, a missing space).
    /// </summary>
    /// <summary>
    /// BEH-SPECAGENT-5: the card records the research's assumptions as unreviewed contracts (the five-search cap,
    /// when a run happens, one reply each), so he can deny them later. Checked against the committed card itself.
    /// </summary>
    [Fact]
    public void BEH_SPECAGENT_5_card_carries_the_unreviewed_contract_for_the_cap_the_triggers_and_the_allowance()
    {
        var text = File.ReadAllText(Path.Combine(RepoLayout.Behaviours, "kit-ui.beh"));
        var start = text.IndexOf("\nbehaviour BEH-SPECAGENT-5 ", StringComparison.Ordinal);
        Assert.True(start >= 0, "kit-ui.beh has no card BEH-SPECAGENT-5");
        var next = text.IndexOf("\nbehaviour ", start + 1, StringComparison.Ordinal);
        var card = text[start..(next < 0 ? text.Length : next)];

        Assert.Contains("contract my assumption (default on ticket beh-specagent-5, no reply from him): at most 5 searches per research run; research runs only when the project starts or when he asks; each run counts as one reply against KIT_TRIAGE_DAILY_LIMIT", card, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_committed_corpus_parses()
    {
        var files = Directory.GetFiles(RepoLayout.Behaviours, "*.beh");
        Assert.True(files.Length >= 5, $"could not look: only {files.Length} corpus file(s)");

        var failures = new List<string>();
        foreach (var file in files)
        {
            try { new CorpusParser().ParseCorpus(File.ReadAllText(file), Path.GetFileName(file)); }
            catch (Exception e) { failures.Add($"{Path.GetFileName(file)}: {e.Message}"); }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// BEH-PR-2: the dev -> main release is switched on for kit alone. A <c># kit:promote self</c>
    /// line in any other committed corpus would grant a release nobody asked for, and kit's own
    /// line going missing would turn kit's release off without a word.
    /// </summary>
    [Fact]
    public void BEH_PR_2_kit_is_the_only_committed_corpus_whose_promote_switch_is_on()
    {
        var kit = Path.Combine(RepoLayout.Behaviours, "kit.beh");
        Assert.True(PromoteDirective.IsGranted(File.ReadAllText(kit)), "kit.beh has no `# kit:promote self` line");

        var others = Directory.GetFiles(RepoLayout.Behaviours, "*.beh")
            .Where(f => f != kit)
            .Where(f => PromoteDirective.Lines(File.ReadAllText(f).Split('\n')).Any())
            .Select(Path.GetFileName)
            .ToList();
        Assert.True(others.Count == 0, $"these corpora carry a kit:promote line but are not kit: {string.Join(", ", others)}");
    }

    /// <summary>
    /// A bindings file with no <c>.beh</c> beside it is an ORPHAN — bindings for a corpus that no
    /// longer exists, which nothing else in Kit would ever mention. And the map is keyed by noun,
    /// or the generator's lookups miss without a word.
    /// </summary>
    [Fact]
    public void Every_bindings_file_is_keyed_by_noun_and_belongs_to_a_corpus_beside_it()
    {
        // snip-it's corpus moved to its own repo (BEH-USERS-12); its fixture copy stands in for it here.
        var files = Directory.GetFiles(RepoLayout.Behaviours, "*.bindings.json")
            .Concat(Directory.GetFiles(MovedCorpora, "*.bindings.json")).ToArray();
        Assert.True(files.Length >= 3, $"could not look: only {files.Length} bindings file(s)");

        var total = 0;
        foreach (var file in files)
        {
            var app = Path.GetFileName(file)[..^".bindings.json".Length];
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, $"{app}.beh")),
                $"{app}.bindings.json has no corpus beside it — it binds nouns nothing can reference");

            var real = JsonNode.Parse(File.ReadAllText(file))!.AsObject().Where(kv => !kv.Key.StartsWith('_')).ToList();
            Assert.True(real.Count >= 1, $"{app}.bindings.json binds nothing — delete it rather than ship an empty one");
            foreach (var (noun, value) in real)
            {
                Assert.Matches(@"^[a-z]+:[A-Za-z][\w.]*$", noun);
                Assert.True(value is JsonObject, $"{app}: {noun} is not an object");
            }

            total += real.Count;
        }

        Assert.True(total >= 20, $"only {total} bindings across the estate to reason about");
    }

    /// <summary>
    /// The goldens are frozen now — nothing re-records them, so a corpus change means editing a
    /// golden by hand. A date pasted in makes it differ every day; an absolute path makes it pass
    /// here and fail on a runner. Both are quiet, so both are checked over every golden.
    /// </summary>
    [Fact]
    public void No_golden_carries_a_timestamp_or_an_absolute_path()
    {
        var goldens = Directory.GetFiles(RepoLayout.Conformance, "*.json", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(RepoLayout.Fixtures, "*.json", SearchOption.AllDirectories))
            .ToList();
        Assert.True(goldens.Count >= 10, $"could not look: only {goldens.Count} golden(s)");

        var offenders = goldens
            .Select(g => (g, text: File.ReadAllText(g)))
            .Where(x => Regex.IsMatch(x.text, @"\b20\d\d-\d\d-\d\dT\d\d:") || Regex.IsMatch(x.text, @"(/data|/home|/tmp|/Users)/"))
            .Select(x => Path.GetRelativePath(RepoLayout.Root, x.g))
            .ToList();
        Assert.True(offenders.Count == 0, $"these goldens carry a timestamp or an absolute path: {string.Join(", ", offenders)}");
    }

    private static readonly string Beh = Path.Combine(RepoLayout.Behaviours, "kit-ui.beh");
    private static readonly string Notes = Path.Combine(RepoLayout.Behaviours, "kit-ui.notes.md");
    private static readonly string Sched = Path.Combine(RepoLayout.Behaviours, "kit-ui.schedule");

    /// <summary>The lines of one behaviour: its header and the indented lines under it, up to the next top-level line.</summary>
    private static string Block(string text, string id)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(lines, l => l.StartsWith($"behaviour {id} ", StringComparison.Ordinal));
        Assert.True(start >= 0, $"no behaviour {id} in kit-ui.beh");

        var end = start + 1;
        while (end < lines.Length && (lines[end].Length == 0 || char.IsWhiteSpace(lines[end][0])))
        {
            end++;
        }

        return string.Join("\n", lines[start..end]);
    }

    /// <summary>The body of one dated section of kit-ui.notes.md, up to the next heading.</summary>
    private static string NoteSection(string heading)
    {
        var lines = File.ReadAllText(Notes).Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(lines, l => l == "## " + heading);
        Assert.True(start >= 0, $"no note '## {heading}' in kit-ui.notes.md");

        var end = start + 1;
        while (end < lines.Length && !lines[end].StartsWith("## ", StringComparison.Ordinal))
        {
            end++;
        }

        return string.Join("\n", lines[(start + 1)..end]);
    }

    private static IReadOnlyList<Balenthiran.Kit.Abstractions.DataModels.IBehaviour> Corpus() =>
        new CorpusParser().Parse(File.ReadAllText(Beh), "kit-ui.beh");

    // ---- BEH-USERS-5: the vault answer, recorded ---------------------------------------------

    [Fact]
    public void BEH_USERS_5_records_the_OCI_Vault_answer_with_its_source_note()
    {
        var card = Block(File.ReadAllText(Beh), "BEH-USERS-5");

        Assert.Contains("contract his answer (kit-ui.notes.md#2026-11-03-2337): OCI Vault for now", card);
        Assert.Contains("OCI Vault for now", NoteSection("2026-11-03 23:37Z"));
    }

    [Fact]
    public void BEH_USERS_5_says_Kit_writes_a_secret_but_can_never_read_it_back()
    {
        var card = Block(File.ReadAllText(Beh), "BEH-USERS-5");

        Assert.Contains("Kit can write a value but never read it back", card);
        Assert.Contains("cannot read one back", card);
    }

    [Fact]
    public void BEH_USERS_5_keeps_the_storage_choice_behind_a_seam()
    {
        var card = Block(File.ReadAllText(Beh), "BEH-USERS-5");

        Assert.Contains("The storage choice stays behind a seam", card);
    }

    // ---- BEH-USERS-5: its priority is below BEH-USERS-9's ---------------------------------------

    [Fact]
    public void BEH_USERS_5_is_pending_at_priority_3_below_BEH_USERS_9_as_the_owner_asked()
    {
        var corpus = Corpus();
        var secrets = corpus.Single(b => b.Id == "BEH-USERS-5");
        var agent = corpus.Single(b => b.Id == "BEH-USERS-9");

        Assert.True(secrets.Pending);
        Assert.Equal(3, secrets.Priority);
        Assert.Equal(2, agent.Priority);
        Assert.True(agent.Priority < secrets.Priority, "BEH-USERS-9 must be the sooner one");
    }

    // ---- BEH-USERS-9: pending at priority 2 and first on the schedule ---------------------------

    [Fact]
    public void BEH_USERS_9_is_pending_at_priority_2_and_stands_before_BEH_USERS_5_on_the_schedule()
    {
        var agent = Corpus().Single(b => b.Id == "BEH-USERS-9");
        var ids = Schedule.Parse(File.ReadAllText(Sched));

        Assert.True(agent.Pending);
        Assert.Equal(2, agent.Priority);
        Assert.Contains("BEH-USERS-9", ids);
        Assert.Contains("BEH-USERS-5", ids);
        Assert.True(ids.IndexOf("BEH-USERS-9") < ids.IndexOf("BEH-USERS-5"));
    }

    // ---- BEH-SCHED-2: a reorder changes only the order ------------------------------------------

    /// <summary>A built id may stay listed and shows as done (the schedule's own rule), so only duplicates and unknown ids are wrong.</summary>
    [Fact]
    public void BEH_SCHED_2_the_schedule_lists_each_id_once_and_each_is_a_behaviour_in_the_corpus()
    {
        var known = Corpus().Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var ids = Schedule.Parse(File.ReadAllText(Sched));
        var listed = File.ReadAllLines(Sched)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0])
            .ToList();

        Assert.Equal(listed.Count, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Contains(id, known));
    }

    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    public void BEH_SCHED_2_a_reorder_of_the_real_schedule_keeps_the_same_ids(string action)
    {
        var before = Schedule.Parse(File.ReadAllText(Sched));

        var (after, error, _) = Schedule.Change(before, action, "BEH-USERS-9");

        Assert.Null(error);
        Assert.NotNull(after);
        Assert.Equal(before.OrderBy(x => x, StringComparer.Ordinal), after!.OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>
    /// BEH-UI-7, BEH-UI-8, BEH-UI-9: the runs page's cards and details are declared in kit-ui.beh beside the run page
    /// (BEH-VIS-1, BEH-VIS-2), and not in kit.beh, which is the command-line layer.
    /// </summary>
    [Fact]
    public void BEH_UI_9_the_run_cards_and_details_are_declared_in_kit_ui_beh_beside_the_run_page()
    {
        var ui = File.ReadAllText(Path.Combine(RepoLayout.Behaviours, "kit-ui.beh"));
        var kit = File.ReadAllText(Path.Combine(RepoLayout.Behaviours, "kit.beh"));

        foreach (var id in new[] { "BEH-UI-7", "BEH-UI-8", "BEH-UI-9", "BEH-VIS-1", "BEH-VIS-2" })
        {
            Assert.Contains($"behaviour {id} \"", ui, StringComparison.Ordinal);
            Assert.DoesNotContain($"behaviour {id} \"", kit, StringComparison.Ordinal);
        }
        Assert.True(ui.IndexOf("behaviour BEH-UI-8 \"", StringComparison.Ordinal) > ui.IndexOf("behaviour BEH-VIS-2 \"", StringComparison.Ordinal));
    }

    // ---- BEH-CONFLICT-4: parked until he says go on the design ----------------------------------

    [Fact]
    public void BEH_CONFLICT_4_stays_pending_with_needs_context_and_unreviewed_so_the_parked_state_shows()
    {
        var card = Corpus().Single(b => b.Id == "BEH-CONFLICT-4");

        Assert.True(card.Pending);
        Assert.NotNull(card.NeedsContext);
        Assert.Contains("needs a design first", card.NeedsContext!, StringComparison.Ordinal);
        Assert.Equal("unreviewed", card.Review.State);
    }

    [Fact]
    public void BEH_CONFLICT_4_keeps_the_verb_matching_guess_open_for_him_to_deny()
    {
        var card = Block(File.ReadAllText(Beh), "BEH-CONFLICT-4");

        Assert.Contains("contract my assumption: this needs design before it is built; verb matching on the existing parse comes before any vector index", card);
    }

    /// <summary>
    /// BEH-ADJ-1, kit#1003, 2026-12-11 23:59Z: "it just keeps asking me the same thing over and
    /// over". His 2026-12-08 approve of BEH-NAV-4 rewrote the card's first review line, before the
    /// writer was fixed (ReviewLinesTests), and left its conflict request below it, which the parser
    /// reads, so Chat v2 asked it again. Fixing the writer did not repair cards written before it.
    /// This reads the committed corpus as text, not through the parser, because the parser's
    /// last-line rule is what hides the leftover.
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
