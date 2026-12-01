using System.Net;
using System.Text;
using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.Database;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// kit-ui.beh <c>BEH-LOVABLE-1</c>: the onboarding entry offers the user's own repos that Lovable's
/// GitHub sync has written to and that Kit has no corpus for.
/// </summary>
public class LovableReposTests
{
    [Fact]
    public async Task BEH_LOVABLE_1_a_repo_Lovables_sync_bot_committed_to_is_listed()
    {
        var gh = new Github()
            .Repo("ann-gh/by-login", Bot("lovable-dev[bot]", 1, "someone"))
            .Repo("ann-gh/by-id", Bot("renamed[bot]", 159125892, "someone"))
            .Repo("ann-gh/by-git-name", Bot(null, null, "gpt-engineer-app[bot]"));

        var found = await Reader(gh).LovableReposAsync(42, "ann-gh");

        Assert.Equal(["ann-gh/by-git-name", "ann-gh/by-id", "ann-gh/by-login"], found.Select(r => r.FullName).Order(StringComparer.Ordinal));
        var one = found.First(r => r.FullName == "ann-gh/by-login");
        Assert.Equal(("https://github.example/ann-gh/by-login", "2026-11-01T10:00:00Z"), (one.HtmlUrl, one.PushedAt));
        Assert.Contains("/repos/ann-gh/by-login/commits?per_page=30", gh.Requests);
    }

    [Fact]
    public async Task BEH_LOVABLE_1_a_repo_with_no_Lovable_commit_is_not_listed()
    {
        var gh = new Github()
            .Repo("ann-gh/plain", Bot("ann-gh", 7, "Ann"), Bot("dependabot[bot]", 49699333, "dependabot[bot]"))
            .Repo("ann-gh/blank");

        Assert.Empty(await Reader(gh).LovableReposAsync(42, "ann-gh"));
    }

    [Fact]
    public async Task BEH_LOVABLE_1_a_repo_owned_by_someone_else_is_refused_and_never_read()
    {
        var gh = new Github()
            .Repo("other-gh/their-app", Bot("lovable-dev[bot]", 159125892, "x"))
            .Repo("ANN-GH/mine", Bot("lovable-dev[bot]", 159125892, "x"));

        var found = await Reader(gh).LovableReposAsync(42, "ann-gh");

        // GitHub's logins are case-insensitive; the other owner's repo is not looked at at all.
        Assert.Equal(["ANN-GH/mine"], found.Select(r => r.FullName));
        Assert.DoesNotContain(gh.Requests, p => p.StartsWith("/repos/other-gh/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BEH_LOVABLE_1_a_repo_that_already_has_a_beh_file_is_a_project_not_an_onboarding_source()
    {
        var gh = new Github()
            .Repo("ann-gh/on-kit", ["behaviours/app.beh"], Bot("lovable-dev[bot]", 159125892, "x"))
            .Repo("ann-gh/not-yet", Bot("lovable-dev[bot]", 159125892, "x"));

        var found = await Reader(gh).LovableReposAsync(42, "ann-gh");

        Assert.Equal(["ann-gh/not-yet"], found.Select(r => r.FullName));
        Assert.Equal(["ann-gh/on-kit"], (await Reader(gh).ProjectsAsync(42)).Select(p => p.FullName));
    }

    [Fact]
    public async Task BEH_LOVABLE_1_GitHub_failing_is_a_reason_and_the_route_says_it_in_gitHubError()
    {
        var down = new Github { CommitsStatus = HttpStatusCode.Forbidden }.Repo("ann-gh/app", Bot("lovable-dev[bot]", 159125892, "x"));
        var e = await Assert.ThrowsAsync<GitHubReadException>(() => Reader(down).LovableReposAsync(42, "ann-gh"));
        Assert.Equal("GitHub answered 403 when reading ann-gh/app", e.Message);

        var router = Router(Linked(), new Failing(e.Message));
        var r = router.Route("GET", "/api/github/lovable-repos", SignIn(router));
        Assert.Equal(200, r.Status);
        var wire = JsonSerializer.Serialize(r.Body, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Equal("""{"repos":[],"gitHubError":"GitHub answered 403 when reading ann-gh/app"}""", wire);

        // Signed out: nothing is read; signed in with no GitHub connected: the health route's 404.
        Assert.Equal(401, router.Route("GET", "/api/github/lovable-repos").Status);
        var unlinked = Router(Seeded(), new Failing("unused"));
        Assert.Equal(404, unlinked.Route("GET", "/api/github/lovable-repos", SignIn(unlinked)).Status);
    }

    [Fact]
    public async Task BEH_LOVABLE_1_the_route_lists_the_owned_Lovable_repos_of_the_callers_own_account()
    {
        var gh = new Github()
            .Repo("ann-gh/app", Bot("lovable-dev[bot]", 159125892, "x"))
            .Repo("other-gh/app", Bot("lovable-dev[bot]", 159125892, "x"));
        var router = Router(Linked(), Reader(gh));

        var list = Assert.IsType<LovableRepoList>(router.Route("GET", "/api/github/lovable-repos", SignIn(router)).Body);

        Assert.Null(list.GitHubError);
        Assert.Equal(["ann-gh/app"], list.Repos.Select(r => r.FullName));
        await Task.CompletedTask;
    }

    private static UserProjects Reader(Github gh) => new(
        new HttpClient(gh), _ => new StaticGitHubTokenSource("ghs_user"), new Uri("https://api.github.example/"));

    private static AccountsTests.MemoryUsers Seeded()
    {
        var users = new AccountsTests.MemoryUsers();
        users.Add("ann", PasswordHash.Hash("ann-first-password", iterations: 1000));
        return users;
    }

    private static AccountsTests.MemoryUsers Linked()
    {
        var users = Seeded();
        users.SetGitHub("ann", new GitHubLink { Installation = 42, Account = "ann-gh" });
        return users;
    }

    private static string SignIn(IKitRouter router)
    {
        var body = JsonSerializer.SerializeToElement(new { username = "ann", password = "ann-first-password" });
        var r = router.Route("POST", "/api/session", body: body);
        Assert.Equal(200, r.Status);
        return r.SetCookie!.Split(';')[0];
    }

    private static KitRouter Router(IUserStore users, IUserProjects userProjects)
    {
        var corpora = new CorpusDirectory(RepoLayout.FrozenBehaviours, RepoLayout.FrozenRoot);
        var viewer = new ProjectViewer(corpora, new CorpusParser(), new BehaviourResolver(), new TestGenerator(), new ProjectReporter());
        return new KitRouter(
            corpora,
            viewer,
            new UiBundle(Path.Combine(RepoLayout.Root, "no-bundle-here")),
            "operator-pw",
            new OriginPolicy(new UrlParser(), null),
            new SessionStore(),
            new SignInThrottle(),
            users: users,
            userProjects: userProjects);
    }

    private sealed record Commit(string? Login, long? Id, string GitName);

    private static Commit Bot(string? login, long? id, string gitName) => new(login, id, gitName);

    /// <summary>An <see cref="IUserProjects"/> whose GitHub is down.</summary>
    private sealed class Failing(string why) : IUserProjects
    {
        public Task<IReadOnlyList<IUserProject>> ProjectsAsync(long installation, CancellationToken cancellationToken = default) => throw new GitHubReadException(why);

        public Task<IReadOnlyDictionary<string, string>> FilesAsync(long installation, string fullName, Func<string, bool> wanted, CancellationToken cancellationToken = default) => throw new GitHubReadException(why);

        public Task<IReadOnlyList<ILovableRepo>> LovableReposAsync(long installation, string account, CancellationToken cancellationToken = default) => throw new GitHubReadException(why);
    }

    /// <summary>GitHub as onboarding sees it: the installation's repos (with owners), each tree and each repo's recent commits.</summary>
    private sealed class Github : HttpMessageHandler
    {
        private readonly List<(string Full, string[] Files, Commit[] Commits)> repos = [];
        private readonly object gate = new();

        /// <summary>Path and query of every request sent.</summary>
        public List<string> Requests { get; } = [];

        public HttpStatusCode CommitsStatus { get; init; } = HttpStatusCode.OK;

        public Github Repo(string full, params Commit[] commits) => Repo(full, [], commits);

        public Github Repo(string full, string[] files, params Commit[] commits)
        {
            repos.Add((full, files, commits));
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (gate)
            {
                Requests.Add(path + request.RequestUri.Query);
            }

            if (path == "/installation/repositories")
            {
                var rows = repos.Select(r => new
                {
                    name = r.Full.Split('/')[1],
                    full_name = r.Full,
                    html_url = $"https://github.example/{r.Full}",
                    default_branch = "main",
                    pushed_at = "2026-11-01T10:00:00Z",
                    owner = new { login = r.Full.Split('/')[0] },
                });
                return Task.FromResult(Answer(HttpStatusCode.OK, JsonSerializer.Serialize(new { total_count = repos.Count, repositories = rows })));
            }

            foreach (var r in repos)
            {
                if (path == $"/repos/{r.Full}/git/trees/main")
                {
                    return Task.FromResult(Answer(HttpStatusCode.OK, JsonSerializer.Serialize(new { truncated = false, tree = r.Files.Select(f => new { path = f, type = "blob" }) })));
                }

                if (path == $"/repos/{r.Full}/commits")
                {
                    return Task.FromResult(Answer(CommitsStatus, JsonSerializer.Serialize(r.Commits.Select(c => new
                    {
                        author = c.Login is null ? null : new { login = c.Login, id = c.Id },
                        commit = new { author = new { name = c.GitName } },
                    }))));
                }
            }

            throw new InvalidOperationException($"unscripted request: {request.Method} {request.RequestUri}");
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
