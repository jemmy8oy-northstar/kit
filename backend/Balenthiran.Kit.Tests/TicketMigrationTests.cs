using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// BEH-TICKET-9 (kit.beh): every project moves onto the ticket boards, and its open behaviour-board work is written as
/// tickets. The column-to-state mapping is the one written on BEH-TICKET-9. Fixtures only: no committed corpus is read here.
/// </summary>
public class TicketMigrationTests
{
    // One card per behaviour-board column, plus the two that get no ticket (done, and denied: the one "stopped" means).
    // The schedule lists IN_PROGRESS first, so it is the schedule's next.
    private const string Columns =
        "behaviour BEH-PROPOSED \"proposed\"\n  source inferred demo.notes.md#2026-11-01\n  review unreviewed\n  then sees field:F\n" +
        "behaviour BEH-BACKLOG \"backlog\"\n  pending\n  paused\n  then sees field:F\n" +
        "behaviour BEH-QUEUE \"queue\"\n  pending\n  then sees field:F\n" +
        "behaviour BEH-IN-PROGRESS \"in progress\"\n  pending\n  then sees field:F\n" +
        "behaviour BEH-BLOCKED \"blocked\"\n  pending\n  needs-context \"which colour?\"\n  then sees field:F\n" +
        "behaviour BEH-REVIEW \"review\"\n  pending\n  review requested check the sort order\n  then sees field:F\n" +
        "behaviour BEH-DONE \"done\"\n  then sees field:F\n" +
        "behaviour BEH-BUILT-BLOCKED \"built but blocked\"\n  needs-context \"add the key\"\n  then sees field:F\n" +
        "behaviour BEH-DENIED \"denied\"\n  pending\n  review denied wrong card\n  then sees field:F\n";

    private const string Schedule = "BEH-IN-PROGRESS\n";

    [Fact]
    public void BEH_TICKET_9_a_project_with_open_behaviours_gets_one_ticket_per_open_item_and_a_built_or_stopped_behaviour_gets_none()
    {
        var store = new MemoryTicketStore();

        var written = TicketMigration.Migrate("demo", new FakeCorpora(("demo", Columns, Schedule)), store);

        var slugs = store.Read("demo").Select(t => t.Slug).OrderBy(s => s, StringComparer.Ordinal).ToList();
        Assert.Equal(7, written);
        Assert.Equal(
            ["beh-backlog", "beh-blocked", "beh-built-blocked", "beh-in-progress", "beh-proposed", "beh-queue", "beh-review"],
            slugs);

        // A built card with nothing waiting on him, and a denied one, are on no column, so they get no ticket.
        Assert.DoesNotContain(store.Read("demo"), t => t.Slug is "beh-done" or "beh-denied");
    }

    [Fact]
    public void BEH_TICKET_9_each_migrated_ticket_carries_the_state_its_behaviour_shows_on_the_board()
    {
        var store = new MemoryTicketStore();
        TicketMigration.Migrate("demo", new FakeCorpora(("demo", Columns, Schedule)), store);
        var byCard = store.Read("demo").ToDictionary(t => t.Cards.Single());

        // proposed and backlog are new; queue is ready; in-progress is planned; blocked is ready blocked on its line.
        Assert.Equal((TicketState.New, (string?)null), (byCard["BEH-PROPOSED"].State, byCard["BEH-PROPOSED"].BlockedBecause));
        Assert.Equal((TicketState.New, (string?)null), (byCard["BEH-BACKLOG"].State, byCard["BEH-BACKLOG"].BlockedBecause));
        Assert.Equal((TicketState.Ready, (string?)null), (byCard["BEH-QUEUE"].State, byCard["BEH-QUEUE"].BlockedBecause));
        Assert.Equal((TicketState.Planned, (string?)null), (byCard["BEH-IN-PROGRESS"].State, byCard["BEH-IN-PROGRESS"].BlockedBecause));
        Assert.Equal((TicketState.Ready, "which colour?"), (byCard["BEH-BLOCKED"].State, byCard["BEH-BLOCKED"].BlockedBecause));

        // A pending card in review gets the state it would have without the request, blocked on that request.
        Assert.Equal((TicketState.Ready, "review requested: check the sort order"), (byCard["BEH-REVIEW"].State, byCard["BEH-REVIEW"].BlockedBecause));

        // A built card still waiting on him is built, blocked on its line.
        Assert.Equal((TicketState.Built, "add the key"), (byCard["BEH-BUILT-BLOCKED"].State, byCard["BEH-BUILT-BLOCKED"].BlockedBecause));
    }

    [Fact]
    public void BEH_TICKET_9_the_migration_covers_a_project_other_than_kit()
    {
        var store = new MemoryTicketStore();
        var corpora = new FakeCorpora(
            ("demo", "behaviour BEH-A \"a\"\n  pending\n  then sees field:F\n", ""),
            ("kit", "behaviour BEH-K \"k\"\n  pending\n  then sees field:F\n", ""));

        var written = TicketMigration.MigrateAll(corpora, store);

        Assert.Equal(2, written);
        Assert.Equal(["beh-a"], store.Read("demo").Select(t => t.Slug));
        Assert.Equal(["beh-k"], store.Read("kit").Select(t => t.Slug));
    }

    [Fact]
    public void BEH_TICKET_9_after_migration_every_card_is_still_there_with_the_same_text_including_the_eight_on_the_deletion_list()
    {
        // The eight cards BEH-TICKET-6 names as to be deleted, once the owner confirms that list.
        var deletion = new[] { "BEH-STAGE-1", "BEH-STAGE-7", "BEH-STAGE-8", "BEH-STAGE-9", "BEH-STAGE-10", "BEH-STAGE-11", "BEH-STAGE-12", "BEH-BOARD-1" };
        var text = string.Concat(deletion.Select(id => $"behaviour {id} \"{id}\"\n  pending\n  then sees field:F\n"));
        var corpora = new FakeCorpora(("demo", text, "BEH-STAGE-1\n"));
        var store = new MemoryTicketStore();

        TicketMigration.MigrateAll(corpora, store);

        Assert.Empty(corpora.Writes);
        Assert.Equal(text, corpora.Read("demo"));
        Assert.Equal(deletion.Length, new CorpusParser().Parse(corpora.Read("demo"), "demo.beh").Count);
    }

    [Fact]
    public void BEH_TICKET_9_a_project_with_no_open_behaviour_writes_no_tickets()
    {
        var store = new MemoryTicketStore();
        var corpora = new FakeCorpora(("demo", "behaviour BEH-A \"a\"\n  then sees field:F\n", ""));

        Assert.Equal(0, TicketMigration.MigrateAll(corpora, store));
        Assert.Empty(store.Read("demo"));
    }

    [Fact]
    public void BEH_TICKET_9_a_project_that_already_has_tickets_is_not_migrated_again()
    {
        var store = new MemoryTicketStore();
        var corpora = new FakeCorpora(("demo", Columns, Schedule));
        TicketMigration.MigrateAll(corpora, store);
        var before = store.Read("demo").Count;

        Assert.Equal(0, TicketMigration.MigrateAll(corpora, store));
        Assert.Equal(before, store.Read("demo").Count);
    }

    /// <summary>A corpus directory of fixtures: records every write, so a test can see that migration wrote none.</summary>
    private sealed class FakeCorpora(params (string App, string Text, string Schedule)[] apps) : ICorpusDirectory
    {
        private readonly Dictionary<string, (string Text, string Schedule)> byApp = apps.ToDictionary(a => a.App, a => (a.Text, a.Schedule));

        public List<string> Writes { get; } = [];

        public IReadOnlyList<string> Corpora() => byApp.Keys.Order(StringComparer.Ordinal).ToList();
        public string Read(string app) => byApp[app].Text;
        public System.Text.Json.Nodes.JsonObject Bindings(string app) => [];
        public string RelativePath(string app) => $"{app}.beh";
        public string RelativeBindingsPath(string app) => throw new NotSupportedException();
        public string FullPath(string app) => $"/nowhere/{app}.beh";
        public string FullBindingsPath(string app) => throw new NotSupportedException();
        public string ReadText(string app) => byApp[app].Text;
        public string? ReadBindingsText(string app) => throw new NotSupportedException();
        public void WriteText(string app, string text) => Writes.Add(app);
        public void WriteBindingsText(string app, string text) => throw new NotSupportedException();
        public string? ReadNotesText(string app) => throw new NotSupportedException();
        public void WriteNotesText(string app, string text) => throw new NotSupportedException();
        public string RelativeNotesPath(string app) => throw new NotSupportedException();
        public string FullNotesPath(string app) => throw new NotSupportedException();
        public string? ReadScheduleText(string app) => byApp[app].Schedule;
        public string? ReadTestsText(string app) => throw new NotSupportedException();
        public void WriteScheduleText(string app, string text) => Writes.Add(app);
        public string RelativeSchedulePath(string app) => throw new NotSupportedException();
        public string FullSchedulePath(string app) => throw new NotSupportedException();
    }
}
