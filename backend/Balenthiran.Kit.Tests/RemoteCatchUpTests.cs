using System.Net;
using System.Text.Json;
using Balenthiran.Kit.Database;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// BEH-USERS-12: a project whose spec is in its own repository's <c>.kit/</c> has its base branch brought into
/// <c>kit/hosted</c> over the API. The properties that matter are which requests are sent — a fast-forward is never
/// forced, nothing is written when nothing is behind, and a conflict is said, not retried or overridden.
/// </summary>
public class RemoteCatchUpTests
{
    private const string Repo = "someone/tracks";
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private static GitHubPullRequestOpener Opener(FakeGitHub gh) => new(new HttpClient(gh), new StaticGitHubTokenSource("ghp_x"), null);

    private static Func<HttpRequestMessage, HttpResponseMessage> Compare(string status) =>
        FakeGitHub.Json(HttpStatusCode.OK, $$"""{"status":"{{status}}"}""");

    [Fact]
    public async Task Ahead_is_fast_forwarded_with_force_false()
    {
        var gh = new FakeGitHub(
            Compare("ahead"),
            FakeGitHub.Json(HttpStatusCode.OK, $$$"""{"object":{"sha":"{{{Sha}}}"}}"""),
            FakeGitHub.Json(HttpStatusCode.OK, "{}"));

        var said = await Opener(gh).CatchUpAsync(Repo, "kit/hosted", "dev");

        Assert.Contains("fast-forwarded", said);
        Assert.Equal("https://api.github.com/repos/someone/tracks/compare/kit/hosted...dev?per_page=1", gh.Sent[0].Uri.AbsoluteUri);
        var patch = gh.Sent[2];
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal("https://api.github.com/repos/someone/tracks/git/refs/heads/kit/hosted", patch.Uri.AbsoluteUri);
        using var sent = JsonDocument.Parse(patch.Body!);
        Assert.Equal(Sha, sent.RootElement.GetProperty("sha").GetString());
        Assert.False(sent.RootElement.GetProperty("force").GetBoolean());
    }

    [Theory]
    [InlineData("identical")]
    [InlineData("behind")]
    public async Task Nothing_to_bring_in_writes_nothing(string status)
    {
        var gh = new FakeGitHub(Compare(status));

        Assert.Null(await Opener(gh).CatchUpAsync(Repo, "kit/hosted", "dev"));

        // Any second request would throw as unscripted.
        Assert.Equal(HttpMethod.Get, Assert.Single(gh.Sent).Method);
    }

    [Fact]
    public async Task Diverged_is_merged_into_the_edits_branch()
    {
        var gh = new FakeGitHub(Compare("diverged"), FakeGitHub.Json(HttpStatusCode.Created, $$"""{"sha":"{{Sha}}"}"""));

        var said = await Opener(gh).CatchUpAsync(Repo, "kit/hosted", "dev");

        Assert.Contains("merged dev", said);
        var post = gh.Sent[1];
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal("https://api.github.com/repos/someone/tracks/merges", post.Uri.AbsoluteUri);
        using var sent = JsonDocument.Parse(post.Body!);
        Assert.Equal("kit/hosted", sent.RootElement.GetProperty("base").GetString());
        Assert.Equal("dev", sent.RootElement.GetProperty("head").GetString());
    }

    [Fact]
    public async Task A_merge_with_nothing_to_merge_says_nothing()
    {
        var gh = new FakeGitHub(Compare("diverged"), _ => new HttpResponseMessage(HttpStatusCode.NoContent));

        Assert.Null(await Opener(gh).CatchUpAsync(Repo, "kit/hosted", "dev"));
    }

    [Fact]
    public async Task A_conflict_is_said_and_never_forced_or_retried()
    {
        var gh = new FakeGitHub(Compare("diverged"), FakeGitHub.Json(HttpStatusCode.Conflict, """{"message":"Merge conflict"}"""));

        var said = await Opener(gh).CatchUpAsync(Repo, "kit/hosted", "dev");

        Assert.Contains("conflicts", said);
        Assert.Equal(2, gh.Sent.Count);
        Assert.DoesNotContain(gh.Sent, s => s.Method == HttpMethod.Patch || s.Body?.Contains("force") == true);
    }
}
