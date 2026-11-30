using System.Net;
using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;
using Balenthiran.Kit.WebApi;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-USERS-15</c> (kit#930): one of the operator's projects is shared with a test user
/// when it lives in its own repo and GitHub says their connected account is a collaborator there. They
/// see it in their list and read it; they may leave a note (signed with their login) and approve or deny
/// a card; every other write stays his, and anything Kit cannot establish fails closed.
/// </summary>
public class SharedProjectsTests
{
    private const string Operator = "operator-pw";
    private const string AnnPassword = "ann-first-password";
    private const string? Origin = null;

    private static readonly ProjectSource Beta = ProjectSource.Parse("o/beta@kit/edits:.kit")!;

    private const string BetaCorpus = "behaviour BEH-B \"b\"\n  review unreviewed\n  when opens page:Home\n";

    [Fact]
    public async Task BEH_USERS_15_a_collaborator_lists_and_reads_the_shared_project_and_nothing_else_of_his()
    {
        var (router, _, _) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var cookie = SignIn(router, "ann");

        var list = Assert.IsType<ProjectList>(router.Route("GET", "/api/projects", cookie).Body);
        Assert.Equal(["beta"], list.Projects.Select(NameOf));

        Assert.Equal(200, router.Route("GET", "/api/projects/beta", cookie).Status);
        Assert.Equal(200, router.Route("GET", "/api/projects/beta/notes", cookie).Status);

        // His projects the clone holds have no repo of their own to be a collaborator on.
        var his = new CorpusDirectory(RepoLayout.FrozenBehaviours, RepoLayout.FrozenRoot).Corpora().First();
        AssertNotYours(router.Route("GET", $"/api/projects/{his}", cookie));
    }

    [Fact]
    public async Task BEH_USERS_15_someone_who_is_not_a_collaborator_is_refused_as_before()
    {
        var (router, _, _) = await Rig(new Collaborators { ["o/beta"] = ["bob-gh"] });
        var cookie = SignIn(router, "ann");

        Assert.Empty(Assert.IsType<ProjectList>(router.Route("GET", "/api/projects", cookie).Body).Projects);
        AssertNotYours(router.Route("GET", "/api/projects/beta", cookie));
        AssertNotYours(router.Route("POST", "/api/projects/beta/notes", cookie, Origin, Json(new { text = "hi" })));
    }

    [Fact]
    public async Task BEH_USERS_15_a_github_that_cannot_be_asked_shares_nothing()
    {
        var (router, _, _) = await Rig(new Collaborators { Unreadable = true });
        var cookie = SignIn(router, "ann");

        Assert.Empty(Assert.IsType<ProjectList>(router.Route("GET", "/api/projects", cookie).Body).Projects);
        AssertNotYours(router.Route("GET", "/api/projects/beta", cookie));
    }

    [Fact]
    public async Task BEH_USERS_15_a_collaborators_note_is_signed_with_their_login_in_the_file_and_the_commit()
    {
        var (router, d, writer) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var cookie = SignIn(router, "ann");

        var r = router.Route("POST", "/api/projects/beta/notes", cookie, Origin, Json(new { text = "can we add flights?" }));

        Assert.Equal(200, r.Status);
        var note = Assert.Single(Notes.Parse(d.ReadNotesText("beta")));
        Assert.Equal("ann-gh", note.By);
        Assert.Equal("can we add flights?", note.Text);
        Assert.Contains("(by ann-gh, a collaborator)", writer.Puts.Single().Message);
    }

    [Fact]
    public async Task BEH_USERS_15_a_collaborator_approves_a_card_and_the_commit_names_them()
    {
        var (router, d, writer) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var cookie = SignIn(router, "ann");

        var r = router.Route("POST", "/api/projects/beta/behaviours/BEH-B/review", cookie, Origin, Json(new { state = "approved" }));

        Assert.Equal(200, r.Status);
        Assert.Contains("review approved (by ann-gh, a collaborator)", d.ReadText("beta"));
        Assert.Contains("(by ann-gh, a collaborator)", writer.Puts.Single().Message);
    }

    [Theory]
    [InlineData("unreviewed")]
    [InlineData("requested")]
    public async Task BEH_USERS_15_a_collaborator_cannot_set_any_review_but_approve_or_deny(string state)
    {
        var (router, d, writer) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var cookie = SignIn(router, "ann");

        AssertNotYours(router.Route("POST", "/api/projects/beta/behaviours/BEH-B/review", cookie, Origin, Json(new { state })));
        Assert.Empty(writer.Puts);
        Assert.Contains("review unreviewed", d.ReadText("beta"));
    }

    [Fact]
    public async Task BEH_USERS_15_a_github_that_throws_anything_shares_nothing_and_never_500s()
    {
        var (router, _, _) = await Rig(new Collaborators { Throws = new TaskCanceledException("timed out") });
        var cookie = SignIn(router, "ann");

        Assert.Equal(200, router.Route("GET", "/api/projects", cookie).Status);
        AssertNotYours(router.Route("GET", "/api/projects/beta", cookie));
    }

    [Fact]
    public async Task BEH_USERS_15_every_other_write_to_a_shared_project_stays_the_operators()
    {
        var (router, _, writer) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var cookie = SignIn(router, "ann");

        (string Path, object Body)[] writes =
        [
            ("/api/projects/beta/notes", new { kind = "resolution", resolves = "q1", text = "yes" }),
            ("/api/projects/beta/notes/dismiss", new { index = 0, at = "2026-11-30 08:00Z" }),
            ("/api/projects/beta/behaviours/BEH-B/paused", new { paused = true }),
            ("/api/projects/beta/behaviours/BEH-B/priority", new { priority = 1 }),
            ("/api/projects/beta/behaviours/BEH-B/remove", new { }),
            ("/api/projects/beta/behaviours", new { id = "BEH-N", title = "new" }),
            ("/api/projects/beta/promote", new { mode = "self" }),
            ("/api/projects/beta/runs", new { model = "any" }),
            ("/api/commit", new { app = "beta" }),
        ];

        foreach (var (path, body) in writes)
        {
            var r = router.Route("POST", path, cookie, Origin, Json(body));
            Assert.True(r.Status == 403, $"{path} answered {r.Status}, not 403");
        }

        Assert.Empty(writer.Puts);
    }

    [Fact]
    public async Task BEH_USERS_15_a_collaborator_reads_and_replies_on_the_shared_projects_tickets_and_no_one_else_does()
    {
        var (router, _, _) = await Rig(new Collaborators { ["o/beta"] = ["ann-gh"] });
        var ann = SignIn(router, "ann");

        Assert.Equal(200, router.Route("GET", "/api/projects/beta/tickets", ann).Status);

        // Past the gate: with no pipeline on this rig, the reply reaches "pipeline-off", not "not-yours".
        var reply = router.Route("POST", "/api/projects/beta/tickets/t1/comments", ann, Origin, Json(new { body = "flights please" }));
        Assert.Equal(409, reply.Status);
        Assert.Equal("pipeline-off", Json(reply.Body!).GetProperty("error").GetString());

        var (other, _, _) = await Rig(new Collaborators { ["o/beta"] = ["bob-gh"] });
        var stranger = SignIn(other, "ann");
        AssertNotYours(other.Route("GET", "/api/projects/beta/tickets", stranger));
        AssertNotYours(other.Route("POST", "/api/projects/beta/tickets/t1/comments", stranger, Origin, Json(new { body = "x" })));
    }

    [Fact]
    public void BEH_USERS_15_triage_is_told_a_collaborators_note_is_not_the_operators()
    {
        Assert.Equal("(Left by ann-gh, a collaborator on this project's repo, not the operator: cite it as ann-gh's note, never as his.)\n(Left on card BEH-B.)\nhi", TriageStage.OnCard("BEH-B", "hi", "ann-gh"));
        Assert.Equal("hi", TriageStage.OnCard(null, "hi"));
    }

    [Fact]
    public void BEH_USERS_15_the_author_line_round_trips_and_cannot_be_written_for_a_login_github_would_refuse()
    {
        var at = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);

        var signed = Notes.Append(null, "beta", "hello", null, at, "note-button", "ann-gh");
        var note = Assert.Single(Notes.Parse(signed));
        Assert.Equal(("ann-gh", "note-button", "hello"), (note.By, note.From, note.Text));

        var bad = Notes.Append(null, "beta", "hello", null, at, null, "ann gh -->\n## 2026");
        Assert.Null(Assert.Single(Notes.Parse(bad)).By);
        Assert.DoesNotContain("by:", bad);

        // The operator's notes say nothing of an author, as before.
        Assert.Null(Assert.Single(Notes.Parse(Notes.Append(null, "beta", "mine", null, at))).By);
    }

    [Fact]
    public async Task BEH_USERS_15_github_answers_204_for_a_collaborator_404_for_anyone_else_and_is_kept_for_a_while()
    {
        var handler = new Answers { ["/repos/o/beta/collaborators/ann-gh"] = HttpStatusCode.NoContent, ["/repos/o/beta/collaborators/bob-gh"] = HttpStatusCode.NotFound };
        var clock = new Clock { Now = DateTimeOffset.Parse("2026-11-30T08:00:00Z") };
        var c = new RepoCollaborators(new HttpClient(handler), new Token("t"), clock);

        Assert.True(await c.IsCollaboratorAsync("o/beta", "ann-gh"));
        Assert.False(await c.IsCollaboratorAsync("o/beta", "bob-gh"));
        Assert.True(await c.IsCollaboratorAsync("o/beta", "ANN-gh"));
        Assert.Equal(2, handler.Asked.Count);

        clock.Now += RepoCollaborators.Life + TimeSpan.FromSeconds(1);
        Assert.True(await c.IsCollaboratorAsync("o/beta", "ann-gh"));
        Assert.Equal(3, handler.Asked.Count);
        Assert.All(handler.Asked, a => Assert.Equal("Bearer t", a.Auth));
    }

    [Fact]
    public async Task BEH_USERS_15_any_other_answer_is_could_not_look_and_a_bad_name_never_reaches_github()
    {
        var handler = new Answers { ["/repos/o/beta/collaborators/ann-gh"] = HttpStatusCode.Forbidden };
        var c = new RepoCollaborators(new HttpClient(handler), new Token("t"));

        await Assert.ThrowsAsync<GitHubReadException>(() => c.IsCollaboratorAsync("o/beta", "ann-gh"));
        await Assert.ThrowsAsync<GitHubReadException>(() => new RepoCollaborators(new HttpClient(handler), new Token(null)).IsCollaboratorAsync("o/beta", "ann-gh"));

        Assert.False(await c.IsCollaboratorAsync("o/beta", "../x"));
        Assert.False(await c.IsCollaboratorAsync("../beta", "ann-gh"));
        Assert.False(await c.IsCollaboratorAsync("o/beta/collaborators", "ann-gh"));
        Assert.Single(handler.Asked);
    }

    // ---- rigs --------------------------------------------------------------------------------

    private static string? NameOf(object summary) => JsonSerializer.SerializeToElement(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("app").GetString();

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static void AssertNotYours(IKitResponse r)
    {
        Assert.Equal(403, r.Status);
        Assert.Equal("not-yours", Json(r.Body!).GetProperty("error").GetString());
    }

    private static string SignIn(KitRouter router, string? name, string password = AnnPassword)
    {
        var body = JsonSerializer.SerializeToElement(name is null ? new { password } : (object)new { username = name, password });
        var r = router.Route("POST", "/api/session", body: body);
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    private static async Task<(KitRouter Router, GitHubCorpusDirectory D, Writer W)> Rig(Collaborators collaborators)
    {
        var writer = new Writer();
        var d = new GitHubCorpusDirectory(new CorpusDirectory(RepoLayout.FrozenBehaviours, RepoLayout.FrozenRoot), [Beta], new OneRead(), writer);
        await d.RefreshAsync();
        var viewer = new ProjectViewer(d, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());

        var users = new AccountsTests.MemoryUsers();
        users.Add("ann", PasswordHash.Hash(AnnPassword, iterations: 1000));
        users.SetGitHub("ann", new GitHubLink { Installation = 42, Account = "ann-gh" });

        var router = new KitRouter(
            d,
            viewer,
            new UiBundle(Path.Combine(RepoLayout.Root, "no-bundle-here")),
            Operator,
            new OriginPolicy(new UrlParser(), null),
            new SessionStore(),
            new SignInThrottle(),
            users: users,
            collaborators: collaborators);
        return (router, d, writer);
    }

    /// <summary>Each repo's collaborators, as GitHub would answer; or a GitHub that cannot be read.</summary>
    private sealed class Collaborators : Dictionary<string, string[]>, IRepoCollaborators
    {
        public bool Unreadable { get; init; }

        public Exception? Throws { get; init; }

        public Task<bool> IsCollaboratorAsync(string repository, string login, CancellationToken cancellationToken = default) =>
            Throws is not null ? throw Throws
            : Unreadable
                ? throw new GitHubReadException("GitHub did not answer")
                : Task.FromResult(TryGetValue(repository, out var people) && people.Contains(login));
    }

    private sealed class OneRead : IGitHubCorpusReader
    {
        public Task<ICorpusSnapshot> ReadAsync(IProjectSource source, ICorpusSnapshot? previous = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICorpusSnapshot>(new CorpusSnapshot
            {
                Source = source,
                Files = new Dictionary<string, ISnapshotFile>(StringComparer.Ordinal)
                {
                    ["beta.beh"] = new SnapshotFile { Sha = "b1", Text = BetaCorpus },
                },
            });
    }

    private sealed class Writer : IGitHubCorpusWriter
    {
        public List<(string File, string Message)> Puts { get; } = [];

        public Task<(string Blob, string Commit)> PutAsync(IProjectSource source, string fileName, string text, string? sha, string message, CancellationToken cancellationToken = default)
        {
            Puts.Add((fileName, message));
            return Task.FromResult(($"blob{Puts.Count}", $"c{Puts.Count}"));
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Token(string? value) : IGitHubTokenSource
    {
        public Task<string?> TokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(value);
    }

    /// <summary>GitHub, scripted by path; records each request's path and credential.</summary>
    private sealed class Answers : Dictionary<string, HttpStatusCode>
    {
        public List<(string Path, string? Auth)> Asked { get; } = [];

        public static implicit operator HttpMessageHandler(Answers a) => new Handler(a);

        private sealed class Handler(Answers a) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                a.Asked.Add((path, request.Headers.Authorization?.ToString()));
                return Task.FromResult(new HttpResponseMessage(a.TryGetValue(path, out var s) ? s : HttpStatusCode.NotFound));
            }
        }
    }
}
