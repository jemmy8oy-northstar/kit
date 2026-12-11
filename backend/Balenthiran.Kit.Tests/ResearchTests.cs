using System.Net;
using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-SPECAGENT-5</c>: a new project's first analysis researches its market and competitors. The
/// model is a fake <see cref="IMarketResearch"/> for the routes; the tests of the real client script Anthropic's
/// HTTP answers and count the searches it makes. Each test uses its own temporary corpus, never the frozen one.
/// </summary>
public sealed class ResearchTests : IDisposable
{
    private const string ApiKey = "sk-ant-not-a-real-key-do-not-print";
    private const string Project = "newapp";
    private const string NewCorpus = "feature FEAT-NEW \"a new idea\"\n";
    private const string Products = "Closest: Acme Notes (free, $5 a month) and Beacon (team plan, $12 a seat). Your idea differs in offline sync.";

    private readonly string dir = Path.Combine(Path.GetTempPath(), "kit-research-" + Guid.NewGuid().ToString("N"));

    public ResearchTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    // ---- the project's first analysis (the start trigger) ----------------------------------------

    [Fact]
    public void BEH_SPECAGENT_5_A_new_projects_first_analysis_runs_market_research_once_and_writes_one_note_naming_the_products()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var research = new FakeResearch(Products);
        var router = Router(research);

        router.Route("GET", $"/api/projects/{Project}");
        router.Route("GET", $"/api/projects/{Project}");

        Assert.Single(research.Contexts);
        var notes = File.ReadAllText(Path.Combine(dir, Project + ".notes.md"));
        Assert.Equal(1, CountOf(notes, KitRouter.ResearchMarker));
        Assert.Contains(Products, notes, StringComparison.Ordinal);
    }

    [Fact]
    public void BEH_SPECAGENT_5_Opening_a_project_that_has_already_been_analysed_does_not_start_research()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        File.WriteAllText(Path.Combine(dir, Project + ".notes.md"), $"# notes\n\n{KitRouter.ResearchMarker}\n{Products}\n");
        var research = new FakeResearch(Products);

        Router(research).Route("GET", $"/api/projects/{Project}");

        Assert.Empty(research.Contexts);
    }

    [Fact]
    public void BEH_SPECAGENT_5_A_project_with_behaviours_already_in_it_is_not_new_and_is_not_researched_on_open()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), "feature FEAT-X \"x\"\n\nbehaviour BEH-X-1 \"a behaviour\"\n  layer ux\n");
        var research = new FakeResearch(Products);

        Router(research).Route("GET", $"/api/projects/{Project}");

        Assert.Empty(research.Contexts);
    }

    [Fact]
    public void BEH_SPECAGENT_5_Without_the_anthropic_key_research_does_not_run_and_no_note_is_written()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var router = Router(research: null);

        var asked = router.Route("POST", $"/api/projects/{Project}/research", body: JsonDocument.Parse("{}").RootElement);
        router.Route("GET", $"/api/projects/{Project}");

        Assert.Equal(503, asked.Status);
        Assert.Contains("kit-anthropic", Assert.IsType<ApiError>(asked.Body).Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(dir, Project + ".notes.md")));
    }

    // ---- asking again, and the daily allowance ----------------------------------------------------

    [Fact]
    public void BEH_SPECAGENT_5_Research_runs_again_only_when_he_asks_and_each_run_counts_as_one_reply_against_the_daily_limit()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var research = new FakeResearch(Products);
        var router = Router(research, limit: 3);
        var ask = JsonDocument.Parse("{}").RootElement;

        Assert.Equal(200, router.Route("POST", $"/api/projects/{Project}/research", body: ask).Status);
        Assert.Equal(200, router.Route("POST", $"/api/projects/{Project}/research", body: ask).Status);

        Assert.Equal(2, research.Contexts.Count);
        Assert.Equal(1, Assert.IsType<TriageStatus>(router.Route("GET", "/api/triage").Body).Remaining);
    }

    [Fact]
    public void BEH_SPECAGENT_5_KIT_TRIAGE_DAILY_LIMIT_set_to_0_switches_the_daily_cap_off_so_research_runs_are_not_refused()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var research = new FakeResearch(Products);
        var router = Router(research, limit: 0);
        var ask = JsonDocument.Parse("{}").RootElement;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(200, router.Route("POST", $"/api/projects/{Project}/research", body: ask).Status);
        }

        Assert.Equal(3, research.Contexts.Count);
    }

    [Fact]
    public void BEH_SPECAGENT_5_A_research_run_refused_by_the_daily_cap_does_not_run_the_model()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var research = new FakeResearch(Products);
        var router = Router(research, limit: 1);
        var ask = JsonDocument.Parse("{}").RootElement;
        Assert.Equal(200, router.Route("POST", $"/api/projects/{Project}/research", body: ask).Status);

        var refused = router.Route("POST", $"/api/projects/{Project}/research", body: ask);

        Assert.Equal(429, refused.Status);
        Assert.Single(research.Contexts);
    }

    [Fact]
    public void BEH_SPECAGENT_5_A_research_run_that_fails_costs_nothing_from_the_allowance_and_reports_that_it_failed()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var failing = new FakeResearch(text: null, failure: "the model's API answered 402, so there is no research; try again in a minute");
        var router = Router(failing, limit: 1);
        var ask = JsonDocument.Parse("{}").RootElement;

        var r = router.Route("POST", $"/api/projects/{Project}/research", body: ask);

        Assert.Equal(502, r.Status);
        Assert.Equal("research-failed", Assert.IsType<ApiError>(r.Body).Error);
        Assert.Contains("402", Assert.IsType<ApiError>(r.Body).Reason, StringComparison.Ordinal);
        Assert.Equal(1, Assert.IsType<TriageStatus>(router.Route("GET", "/api/triage").Body).Remaining);
        Assert.False(File.Exists(Path.Combine(dir, Project + ".notes.md")));
    }

    [Fact]
    public void BEH_SPECAGENT_5_A_research_model_that_throws_is_a_failed_run_that_costs_nothing()
    {
        File.WriteAllText(Path.Combine(dir, Project + ".beh"), NewCorpus);
        var router = Router(new FakeResearch(text: null, throws: new InvalidOperationException("boom")), limit: 1);

        var r = router.Route("POST", $"/api/projects/{Project}/research", body: JsonDocument.Parse("{}").RootElement);

        Assert.Equal(502, r.Status);
        Assert.Equal(1, Assert.IsType<TriageStatus>(router.Route("GET", "/api/triage").Body).Remaining);
    }

    // ---- the client: searches counted and capped, scripted over HTTP ------------------------------

    [Fact]
    public async Task BEH_SPECAGENT_5_A_research_run_makes_at_most_5_web_searches_and_stops_at_the_5th_even_when_the_model_asks_for_more()
    {
        // Four pauses asking for one search each, then a fifth that asks for one more. A sixth answer is scripted
        // only so a client that did not stop would send it: the run must send five requests and no more.
        var answers = new List<Func<HttpRequestMessage, HttpResponseMessage>>();
        for (var i = 0; i < 4; i++)
        {
            answers.Add(FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 1, text: null)));
        }

        answers.Add(FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 1, text: "Closest: Acme at $5.")));
        answers.Add(FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 1, text: "NEVER SENT")));
        var api = new FakeGitHub(answers.ToArray());
        var research = new AnthropicMarketResearch(new HttpClient(api), ApiKey);

        var reply = await research.ResearchAsync("THE SPEC");

        Assert.Equal(5, api.Sent.Count);
        Assert.Equal("Closest: Acme at $5.", reply.Text);
        foreach (var (_, _, _, body) in api.Sent)
        {
            var tool = JsonDocument.Parse(body!).RootElement.GetProperty("tools")[0];
            Assert.Equal("web_search", tool.GetProperty("name").GetString());
            Assert.Equal(5, tool.GetProperty("max_uses").GetInt32());
        }
    }

    [Fact]
    public async Task BEH_SPECAGENT_5_A_single_answer_that_asks_for_seven_searches_is_cut_at_the_cap_and_sends_no_further_request()
    {
        var api = new FakeGitHub(FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 7, text: "Stopped at five searches.")), FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 1, text: "NEVER SENT")));
        var research = new AnthropicMarketResearch(new HttpClient(api), ApiKey);

        var reply = await research.ResearchAsync("THE SPEC");

        Assert.Single(api.Sent);
        Assert.Equal("Stopped at five searches.", reply.Text);
    }

    [Fact]
    public async Task BEH_SPECAGENT_5_A_run_that_is_still_searching_at_the_cap_with_no_words_is_a_failure_not_an_empty_note()
    {
        var answers = Enumerable.Range(0, 5).Select(_ => FakeGitHub.Json(HttpStatusCode.OK, Pause(searches: 1, text: null))).ToArray();
        var research = new AnthropicMarketResearch(new HttpClient(new FakeGitHub(answers)), ApiKey);

        var reply = await research.ResearchAsync("THE SPEC");

        Assert.Null(reply.Text);
        Assert.NotNull(reply.Failure);
    }

    [Fact]
    public async Task BEH_SPECAGENT_5_An_API_refusal_is_a_failure_with_its_status_and_never_echoes_the_spec()
    {
        var api = new FakeGitHub(FakeGitHub.Json(HttpStatusCode.PaymentRequired, """{"error":{"message":"THE SPEC has no credit"}}"""));
        var research = new AnthropicMarketResearch(new HttpClient(api), ApiKey);

        var reply = await research.ResearchAsync("THE SPEC");

        Assert.Null(reply.Text);
        Assert.Contains("402", reply.Failure, StringComparison.Ordinal);
        Assert.DoesNotContain("THE SPEC", reply.Failure, StringComparison.Ordinal);
    }

    // ---- rig -------------------------------------------------------------------------------------

    private static string Pause(int searches, string? text)
    {
        var content = new List<object>();
        for (var i = 0; i < searches; i++)
        {
            content.Add(new { type = "server_tool_use", id = $"s{i}", name = "web_search", input = new { query = "q" } });
        }

        if (text is not null)
        {
            content.Add(new { type = "text", text });
        }

        return JsonSerializer.Serialize(new { stop_reason = "pause_turn", content });
    }

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        for (var at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private KitRouter Router(IMarketResearch? research, int limit = KitRouter.DefaultTriageLimit)
    {
        var corpora = new CorpusDirectory(dir, dir);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
        return new KitRouter(
            corpora,
            viewer,
            new UiBundle(Path.Combine(dir, "no-bundle-here")),
            null,
            new OriginPolicy(new UrlParser(), null),
            new SessionStore(),
            new SignInThrottle(),
            triage: new NoChat(),
            triageLimit: limit,
            research: research);
    }

    /// <summary>The model the routes are given in tests: it records each run's context, and answers with what it is told.</summary>
    private sealed class FakeResearch(string? text, string? failure = null, Exception? throws = null) : IMarketResearch
    {
        public string Model => "claude-haiku-5-5";

        public List<string> Contexts { get; } = [];

        public Task<TriageReply> ResearchAsync(string context, CancellationToken cancellationToken = default)
        {
            Contexts.Add(context);
            if (throws is not null)
            {
                throw throws;
            }

            return Task.FromResult(text is null ? new TriageReply(null, failure) : new TriageReply(text));
        }
    }

    /// <summary>The Inbox chat is not under test here; it is on, so the allowance's count can be read on GET /api/triage.</summary>
    private sealed class NoChat : ITriageChat
    {
        public string Model => "claude-haiku-5-5";

        public Task<TriageReply> ReplyAsync(string context, IReadOnlyList<TriageTurn> turns, string? instructions = null, bool actions = false, Func<IReadOnlyList<string>, string>? read = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TriageReply("unused"));
    }
}
