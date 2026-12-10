using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Database;

/// <summary>
/// A user's projects, read from their own GitHub (BEH-USERS-2): mints a token for the user's
/// installation of Kit's App, lists the repos the installation reaches, and keeps those whose
/// default branch holds a <c>.beh</c> file. Nothing is stored; every call asks GitHub, so a repo
/// the user removes from the installation, or a corpus they delete, is gone on the next read.
/// </summary>
/// <param name="http">Sent every request; tests hand it a fake handler.</param>
/// <param name="tokens">One token source per installation id — <c>GitHubAppTokenSource</c> in the server, which caches and refreshes each.</param>
/// <param name="api">Default <c>https://api.github.com/</c>.</param>
public sealed class UserProjects(HttpClient http, Func<long, IGitHubTokenSource> tokens, Uri? api = null) : IUserProjects
{
    private const int PerPage = 100;

    // 5,000 repos: past that the list is not one a person chooses a project from, and stopping
    // quietly would show a partial list as the whole of it.
    private const int MaxPages = 50;

    private const int TreeReads = 8;

    private readonly Uri api = api ?? new Uri("https://api.github.com/");

    private readonly ConcurrentDictionary<long, IGitHubTokenSource> sources = new();

    /// <inheritdoc />
    public async Task<IReadOnlyList<IUserProject>> ProjectsAsync(long installation, CancellationToken cancellationToken = default)
    {
        var token = await TokenAsync(installation, cancellationToken);
        var repos = await ReposAsync(token, cancellationToken);
        using var gate = new SemaphoreSlim(TreeReads);
        var found = await Task.WhenAll(repos.Select(async r =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return (Repo: r, Corpus: await CorpusAsync(token, r, cancellationToken));
            }
            finally
            {
                gate.Release();
            }
        }));

        return found
            .Where(f => f.Corpus.Count > 0)
            .Select(f => (IUserProject)new Project(f.Repo.Name, f.Repo.FullName, f.Repo.Url, f.Corpus))
            .ToList();
    }

    // BEH-LOVABLE-1: Lovable's GitHub sync commits as this GitHub App bot (login lovable-dev[bot], id 159125892);
    // its commits carry the git author name gpt-engineer-app[bot]. Any one of the three marks a Lovable repo.
    private const string LovableBotLogin = "lovable-dev[bot]";

    private const long LovableBotId = 159125892;

    private const string LovableGitName = "gpt-engineer-app[bot]";

    private const int LovableCommits = 30;

    /// <inheritdoc />
    public async Task<IReadOnlyList<ILovableRepo>> LovableReposAsync(long installation, string account, CancellationToken cancellationToken = default)
    {
        var token = await TokenAsync(installation, cancellationToken);
        var repos = await ReposAsync(token, cancellationToken);

        // Owned by the account the installation is on: GitHub's logins are case-insensitive. A repo that
        // names no owner cannot be shown to be the user's, so it is refused.
        var owned = repos.Where(r => r.DefaultBranch is not null && string.Equals(r.Owner, account, StringComparison.OrdinalIgnoreCase)).ToList();

        using var gate = new SemaphoreSlim(TreeReads);
        var found = await Task.WhenAll(owned.Select(async r =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                // A repo with a corpus is already a Kit project, and is in that list, not this one.
                var lovable = (await CorpusAsync(token, r, cancellationToken)).Count == 0 && await SyncedByLovableAsync(token, r, cancellationToken);
                return (Repo: r, Lovable: lovable);
            }
            finally
            {
                gate.Release();
            }
        }));

        return found.Where(f => f.Lovable).Select(f => (ILovableRepo)new Lovable(f.Repo.FullName, f.Repo.Url, f.Repo.PushedAt)).ToList();
    }

    private async Task<bool> SyncedByLovableAsync(string token, Repo repo, CancellationToken cancellationToken)
    {
        using var json = await GetAsync(token, $"repos/{repo.FullName}/commits?per_page={LovableCommits}", $"reading {repo.FullName}", cancellationToken);
        if (json is null)
        {
            return false;
        }

        if (json.RootElement is not { ValueKind: JsonValueKind.Array } commits)
        {
            throw new GitHubReadException($"GitHub's commits of {repo.FullName} were not in the shape Kit reads");
        }

        return commits.EnumerateArray().Any(c =>
            c.ValueKind == JsonValueKind.Object
            && ((c.TryGetProperty("author", out var who) && who.ValueKind == JsonValueKind.Object
                    && (Str(who, "login") == LovableBotLogin || (who.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var n) && n == LovableBotId)))
                || (c.TryGetProperty("commit", out var commit) && commit.ValueKind == JsonValueKind.Object && commit.TryGetProperty("author", out var git) && Str(git, "name") == LovableGitName)));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> FilesAsync(long installation, string fullName, Func<string, bool> wanted, CancellationToken cancellationToken = default)
    {
        var token = await TokenAsync(installation, cancellationToken);
        using var repo = await GetAsync(token, $"repos/{fullName}", $"reading {fullName}", cancellationToken)
            ?? throw new GitHubReadException($"GitHub answered 404 when reading {fullName}");
        if (Str(repo.RootElement, "default_branch") is not { } branch)
        {
            return new Dictionary<string, string>();
        }

        using var json = await GetAsync(token, $"repos/{fullName}/git/trees/{Uri.EscapeDataString(branch)}?recursive=1", $"reading {fullName}", cancellationToken);
        if (json is null)
        {
            return new Dictionary<string, string>();
        }

        if (json.RootElement is not { ValueKind: JsonValueKind.Object } o
            || !o.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array)
        {
            throw new GitHubReadException($"GitHub's tree of {fullName} was not in the shape Kit reads");
        }

        // A part of the tree would count part of the tests: a share that is quietly too low.
        if (o.TryGetProperty("truncated", out var cut) && cut.ValueKind == JsonValueKind.True)
        {
            throw new GitHubReadException($"GitHub listed only part of {fullName}, so Kit cannot count every test");
        }

        var listed = new List<(string Path, string Sha)>();
        foreach (var e in tree.EnumerateArray())
        {
            if (Str(e, "type") != "blob" || Str(e, "path") is not { } path || !wanted(path))
            {
                continue;
            }

            listed.Add((path, Str(e, "sha") ?? throw new GitHubReadException($"GitHub listed {path} in {fullName} with no sha")));
        }

        // Past this a read costs more of the installation's hourly allowance than one badge is worth.
        if (listed.Count > MaxFiles)
        {
            throw new GitHubReadException($"{fullName} has {listed.Count} files to read, more than the {MaxFiles} Kit reads for one project's health");
        }

        using var gate = new SemaphoreSlim(TreeReads);
        var read = await Task.WhenAll(listed.Select(async f =>
        {
            if (blobs.TryGetValue(f.Sha, out var kept))
            {
                return (f.Path, Text: kept);
            }

            await gate.WaitAsync(cancellationToken);
            try
            {
                return (f.Path, Text: await BlobAsync(token, fullName, f.Sha, cancellationToken));
            }
            finally
            {
                gate.Release();
            }
        }));

        return new SortedDictionary<string, string>(read.ToDictionary(f => f.Path, f => f.Text), StringComparer.Ordinal);
    }

    // Blob text by sha, across reads: a sha names one text for ever, so a second look at an unchanged
    // repo costs only its tree. Emptied past a bound, so a server up for months does not grow without one.
    private readonly ConcurrentDictionary<string, string> blobs = new(StringComparer.Ordinal);

    private const int MaxBlobs = 5_000;

    private const int MaxFiles = 500;

    private async Task<string> BlobAsync(string token, string fullName, string sha, CancellationToken cancellationToken)
    {
        using var request = Request(token, $"repos/{fullName}/git/blobs/{sha}");
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.raw+json"));
        string text;
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new GitHubReadException($"GitHub answered {(int)response.StatusCode} when reading a file of {fullName}");
            }

            text = new System.Text.UTF8Encoding(false).GetString(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }
        catch (HttpRequestException e)
        {
            throw new GitHubReadException($"GitHub could not be reached when reading {fullName} ({e.Message})", e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GitHubReadException($"GitHub did not answer in time when reading {fullName}", e);
        }

        if (blobs.Count >= MaxBlobs)
        {
            blobs.Clear();
        }

        blobs[sha] = text;
        return text;
    }

    private async Task<string> TokenAsync(long installation, CancellationToken cancellationToken)
    {
        string? token;
        try
        {
            token = await sources.GetOrAdd(installation, tokens).TokenAsync(cancellationToken);
        }
        catch (GitHubTokenException e)
        {
            throw new GitHubReadException(e.Message, e);
        }

        return token is { Length: > 0 } ? token : throw new GitHubReadException("Kit has no GitHub App credential to read your repositories with");
    }

    private HttpRequestMessage Request(string token, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(api, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("kit", "1"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }

    private async Task<List<Repo>> ReposAsync(string token, CancellationToken cancellationToken)
    {
        var all = new List<Repo>();
        for (var page = 1; page <= MaxPages; page++)
        {
            using var json = await GetAsync(token, $"installation/repositories?per_page={PerPage}&page={page}", "listing your repositories", cancellationToken)
                ?? throw new GitHubReadException("GitHub answered 404 when listing your repositories");
            if (json.RootElement is not { ValueKind: JsonValueKind.Object } o
                || !o.TryGetProperty("repositories", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                throw new GitHubReadException("GitHub's list of your repositories was not in the shape Kit reads");
            }

            var n = 0;
            foreach (var r in list.EnumerateArray())
            {
                n++;
                if (Str(r, "name") is { } name && Str(r, "full_name") is { } full && Str(r, "html_url") is { } url)
                {
                    // An empty repo has no default branch to read; GitHub names none for a branch-less repo.
                    all.Add(new Repo(name, full, url, Str(r, "default_branch"))
                    {
                        Owner = r.TryGetProperty("owner", out var owner) ? Str(owner, "login") : null,
                        PushedAt = Str(r, "pushed_at"),
                    });
                }
                else
                {
                    throw new GitHubReadException("GitHub's list of your repositories was not in the shape Kit reads");
                }
            }

            if (n < PerPage)
            {
                return all;
            }
        }

        throw new GitHubReadException($"you have more than {MaxPages * PerPage} repositories on this installation, more than Kit lists");
    }

    private async Task<List<string>> CorpusAsync(string token, Repo repo, CancellationToken cancellationToken)
    {
        if (repo.DefaultBranch is null)
        {
            return [];
        }

        var path = $"repos/{repo.FullName}/git/trees/{Uri.EscapeDataString(repo.DefaultBranch)}?recursive=1";
        using var json = await GetAsync(token, path, $"reading {repo.FullName}", cancellationToken);

        // GitHub answers 409 for a repository with no commits: no corpus, and nothing wrong.
        if (json is null)
        {
            return [];
        }

        if (json.RootElement is not { ValueKind: JsonValueKind.Object } o
            || !o.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array)
        {
            throw new GitHubReadException($"GitHub's tree of {repo.FullName} was not in the shape Kit reads");
        }

        // A tree GitHub truncated (about 100,000 entries) still lists what it did return.
        return tree.EnumerateArray()
            .Where(e => Str(e, "type") == "blob" && Str(e, "path") is { } p && p.EndsWith(".beh", StringComparison.Ordinal))
            .Select(e => Str(e, "path")!)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>The parsed answer, or null for the 409 GitHub gives an empty repository.</summary>
    private async Task<JsonDocument?> GetAsync(string token, string path, string doing, CancellationToken cancellationToken)
    {
        using var request = Request(token, path);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new GitHubReadException($"GitHub could not be reached when {doing} ({e.Message})", e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GitHubReadException($"GitHub did not answer in time when {doing}", e);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Conflict && path.Contains("/git/trees/", StringComparison.Ordinal))
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                // The status alone: a body could echo what it was sent.
                throw new GitHubReadException($"GitHub answered {(int)response.StatusCode} when {doing}");
            }

            try
            {
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            }
            catch (JsonException e)
            {
                throw new GitHubReadException($"GitHub answered {doing} with a body that is not JSON", e);
            }
        }
    }

    private sealed record Repo(string Name, string FullName, string Url, string? DefaultBranch)
    {
        public string? Owner { get; init; }

        public string? PushedAt { get; init; }
    }

    private sealed record Lovable(string FullName, string HtmlUrl, string? PushedAt) : ILovableRepo;

    private sealed record Project(string Name, string FullName, string Url, IReadOnlyList<string> Corpus) : IUserProject;
}
