using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Database;

/// <summary>
/// <see cref="IPullRequestOpener"/> over GitHub's REST API (kit#147). Two calls at most: find
/// an open pull request from the head into the base, and only if there is none, create one —
/// so pressing Commit twice proposes the work once.
/// </summary>
/// <param name="http">Sent every request; tests hand it a fake handler.</param>
/// <param name="tokens">
/// <c>KIT_GIT_TOKEN</c>, or the GitHub App installation (kit#88). Asked per request, so a minted
/// token that has expired is replaced rather than sent. Sent as a header and never written into
/// a reason, because a reason is shown in the UI.
/// </param>
/// <param name="repository"><c>owner/name</c>, usually <see cref="RepositoryFromRemote"/> of the clone's <c>origin</c>.</param>
/// <param name="api">Default <c>https://api.github.com/</c>.</param>
public sealed partial class GitHubPullRequestOpener(
    HttpClient http,
    IGitHubTokenSource tokens,
    string? repository,
    Uri? api = null) : IPullRequestOpener, IPullRequestMerger, IMergeTrain, IPendingEditsReader, IRemoteCatchUp
{
    private static readonly Uri DefaultApi = new("https://api.github.com/");

    // A request may name a project's own repository instead, so the clone's is kept apart from the parameter that names it.
    private readonly string? clones = repository;

    /// <summary>
    /// <c>owner/name</c> from a GitHub remote URL in any of the forms <c>git remote get-url</c>
    /// prints (https, with or without credentials or <c>.git</c>; scp-style and <c>ssh://</c>),
    /// or null for anything that is not github.com — a guess here would open a pull request
    /// against the wrong repository.
    /// </summary>
    public static string? RepositoryFromRemote(string? url)
    {
        var m = RemotePattern().Match((url ?? string.Empty).Trim());
        return m.Success ? $"{m.Groups["owner"].Value}/{m.Groups["name"].Value}" : null;
    }

    /// <inheritdoc />
    public async Task<IPullRequestResult> OpenAsync(string head, string baseBranch, string title, string body, string? repository = null, CancellationToken cancellationToken = default)
    {
        repository ??= clones;

        // The repository first: minting an App token is itself a request to GitHub, and wasted on a
        // pod that could not use it.
        if (string.IsNullOrEmpty(repository) || repository.Split('/') is not [{ Length: > 0 } owner, { Length: > 0 }])
        {
            return new PullRequestResult { Reason = "Kit does not know which GitHub repository its clone came from, so it cannot open a pull request" };
        }

        string? token;
        try
        {
            token = await tokens.TokenAsync(cancellationToken);
        }
        catch (GitHubTokenException e)
        {
            return new PullRequestResult { Reason = e.Message };
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return new PullRequestResult { Reason = "no GitHub token is set (KIT_GIT_TOKEN), so Kit cannot open a pull request" };
        }

        var root = new Uri(api ?? DefaultApi, $"repos/{repository}/pulls");

        // GitHub matches `head` only in the owner:branch form; a bare branch name finds nothing and
        // would open a duplicate on every press.
        var query = $"?state=open&head={Uri.EscapeDataString($"{owner}:{head}")}&base={Uri.EscapeDataString(baseBranch)}";
        var found = await SendAsync(HttpMethod.Get, new Uri(root + query), token, null, cancellationToken);
        if (found.Reason is not null)
        {
            return new PullRequestResult { Reason = found.Reason };
        }

        if (found.Json is not { ValueKind: JsonValueKind.Array } list)
        {
            return new PullRequestResult { Reason = NotAPullRequest(found.Status) };
        }

        if (list.GetArrayLength() > 0)
        {
            return Identify(list[0]) is var (number, url)
                ? new PullRequestResult { AlreadyOpen = true, Number = number, Url = url }
                : new PullRequestResult { Reason = NotAPullRequest(found.Status) };
        }

        var payload = JsonSerializer.Serialize(new { title, head, @base = baseBranch, body });
        var created = await SendAsync(HttpMethod.Post, root, token, payload, cancellationToken);
        if (created.Reason is not null)
        {
            return new PullRequestResult { Reason = created.Reason };
        }

        return Identify(created.Json!.Value) is var (n, u)
            ? new PullRequestResult { Opened = true, Number = n, Url = u }
            : new PullRequestResult { Reason = NotAPullRequest(created.Status) };
    }

    /// <inheritdoc />
    /// <remarks>
    /// Two reads: GitHub's compare of the base against the head, then the open pull request
    /// between them. A head GitHub answers 404 for is an edits branch nobody has pushed to yet —
    /// nothing pending, not a failure, because that is every Kit before its first edit.
    /// </remarks>
    public async Task<IPendingEdits> PendingAsync(string head, string baseBranch, string? repository = null, CancellationToken cancellationToken = default)
    {
        repository ??= clones;
        if (string.IsNullOrEmpty(repository) || repository.Split('/') is not [{ Length: > 0 } owner, { Length: > 0 }])
        {
            return new PendingEdits { Reason = "Kit does not know which GitHub repository its clone came from, so it cannot list pending edits" };
        }

        string? token;
        try
        {
            token = await tokens.TokenAsync(cancellationToken);
        }
        catch (GitHubTokenException e)
        {
            return new PendingEdits { Reason = e.Message };
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return new PendingEdits { Reason = "no GitHub token is set (KIT_GIT_TOKEN), so Kit cannot list pending edits" };
        }

        // Each path segment escaped on its own: `kit/hosted` must reach GitHub as a slash, not %2F.
        // GitHub pages a comparison's commits; one page of 100 is more than one Commit ever carries,
        // and a longer branch says so rather than silently losing its newest edits.
        var compare = new Uri(api ?? DefaultApi, $"repos/{repository}/compare/{Segments(baseBranch)}...{Segments(head)}?per_page={PageSize}");
        var diff = await SendAsync(HttpMethod.Get, compare, token, null, cancellationToken);
        if (diff.Status == 404)
        {
            // A 404 names no culprit: the edits branch, the base, the repository and a token that
            // cannot see it all answer alike. Only a base GitHub can see makes it the edits branch
            // that is missing, which is every Kit before its first edit — nothing pending.
            var b = await SendAsync(HttpMethod.Get, new Uri(api ?? DefaultApi, $"repos/{repository}/branches/{Segments(baseBranch)}"), token, null, cancellationToken);
            return b.Reason is null
                ? new PendingEdits()
                : new PendingEdits { Reason = $"{diff.Reason}, and {baseBranch} could not be read either ({b.Reason}), so Kit cannot tell whether any edit is pending" };
        }

        if (diff.Reason is not null)
        {
            return new PendingEdits { Reason = diff.Reason };
        }

        if (diff.Json is not { ValueKind: JsonValueKind.Object } c
            || !c.TryGetProperty("commits", out var commits) || commits.ValueKind != JsonValueKind.Array)
        {
            return new PendingEdits { Reason = $"GitHub answered {diff.Status} with JSON that is not a comparison" };
        }

        // GitHub lists them oldest first; the panel reads newest first.
        var edits = commits.EnumerateArray().Select(Edit).OfType<IPendingEdit>().Reverse().ToList();
        if (edits.Count == 0)
        {
            return new PendingEdits();
        }

        var total = c.TryGetProperty("total_commits", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var n) ? n : edits.Count;
        var partial = total > commits.GetArrayLength()
            ? $"{head} is {total} commits ahead of {baseBranch}; only the oldest {commits.GetArrayLength()} are listed"
            : null;

        var query = $"?state=open&head={Uri.EscapeDataString($"{owner}:{head}")}&base={Uri.EscapeDataString(baseBranch)}";
        var found = await SendAsync(HttpMethod.Get, new Uri(new Uri(api ?? DefaultApi, $"repos/{repository}/pulls") + query), token, null, cancellationToken);
        if (found.Reason is not null)
        {
            // The edits are known even when the pull request is not: show them, and say what failed.
            return new PendingEdits { Edits = edits, Reason = partial is null ? found.Reason : $"{partial}; {found.Reason}" };
        }

        return found.Json is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0 && Identify(list[0]) is var (number, url)
            ? new PendingEdits { Edits = edits, PullNumber = number, PullUrl = url, Reason = partial }
            : new PendingEdits { Edits = edits, Reason = partial };
    }

    /// <inheritdoc />
    /// <remarks>
    /// Up to three calls: the pull request (state, head commit, mergeability), the Actions runs at that
    /// head commit, and the merge, which names the head commit it checked so a push after the check is
    /// answered 409 by GitHub (looked at again, not merged unseen). BEH-ORCH-12: with <c>updateFirst</c> on a private
    /// repo the Actions runs need not include a success, and the head commit must be <c>testedSha</c> (a Kit test run passed there).
    /// </remarks>
    public async Task<IPullRequestMerge> MergeIfGreenAsync(string pullRequestUrl, string? repository, CancellationToken cancellationToken, bool updateFirst = false, string? testedSha = null)
    {
        var page = PullPage().Match(pullRequestUrl ?? string.Empty);
        if (!page.Success)
        {
            return Refuse("its pull request address is not a GitHub pull request page");
        }

        var number = page.Groups["number"].Value;
        var repo = page.Groups["repo"].Success ? page.Groups["repo"].Value : repository ?? clones;
        if (string.IsNullOrEmpty(repo) || repo.Split('/') is not [{ Length: > 0 }, { Length: > 0 }])
        {
            return Refuse("Kit does not know which GitHub repository the pull request is in, so it cannot merge it");
        }

        string? token;
        try
        {
            token = await tokens.TokenAsync(cancellationToken);
        }
        catch (GitHubTokenException e)
        {
            return Refuse(e.Message);
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return Refuse("no GitHub token is set (KIT_GIT_TOKEN), so Kit cannot merge a pull request");
        }

        var root = new Uri(api ?? DefaultApi, $"repos/{repo}/");
        var pull = await SendAsync(HttpMethod.Get, new Uri(root, $"pulls/{number}"), token, null, cancellationToken);
        if (pull.Reason is not null)
        {
            return Unreadable(pull.Status, pull.Reason);
        }

        if (pull.Json is not { ValueKind: JsonValueKind.Object } p
            || !p.TryGetProperty("head", out var head) || head.ValueKind != JsonValueKind.Object
            || !head.TryGetProperty("sha", out var s) || s.ValueKind != JsonValueKind.String)
        {
            return Refuse(NotAPullRequest(pull.Status));
        }

        var sha = s.GetString()!;
        if (p.TryGetProperty("merged", out var already) && already.ValueKind == JsonValueKind.True)
        {
            return new PullRequestMerge { Merged = true };
        }

        if (!p.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String || state.GetString() != "open")
        {
            return Refuse("its pull request is closed");
        }

        if (updateFirst)
        {
            var behind = await UpdateIfBehindAsync(root, number, p, sha, token, cancellationToken);
            if (behind is not null)
            {
                return behind;
            }
        }

        var runs = await SendAsync(HttpMethod.Get, new Uri(root, $"actions/runs?head_sha={Uri.EscapeDataString(sha)}&per_page={PageSize}"), token, null, cancellationToken);
        if (runs.Status is 401 or 403 or 404)
        {
            return Refuse($"Kit cannot read Actions for this pull request ({runs.Reason}), so it will not merge it unchecked");
        }

        if (runs.Reason is not null)
        {
            return new PullRequestMerge { Waiting = true, Reason = runs.Reason };
        }

        if (runs.Json is not { ValueKind: JsonValueKind.Object } r
            || !r.TryGetProperty("workflow_runs", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return Refuse($"GitHub answered {runs.Status} with JSON that is not a list of checks");
        }

        // BEH-ORCH-12: a private repo's pull request into the base has no Actions run (CI runs only for main), so on the
        // merge job's path none is required; Kit's own test run stands in for it below. A run that exists still counts.
        // A public repo's pull request with no Actions run at its head is tested by Kit too: kit went public with CI
        // still running only for main (claude-code-bot#145), and waiting for a run that never starts merges nothing.
        var kitTests = updateFirst && (list.GetArrayLength() == 0 || (p.TryGetProperty("base", out var baseObj) && baseObj.ValueKind == JsonValueKind.Object
            && baseObj.TryGetProperty("repo", out var baseRepo) && baseRepo.ValueKind == JsonValueKind.Object
            && baseRepo.TryGetProperty("private", out var isPrivate) && isPrivate.ValueKind == JsonValueKind.True));
        var waiting = !kitTests && list.GetArrayLength() == 0;
        var succeeded = false;
        foreach (var run in list.EnumerateArray())
        {
            var done = run.ValueKind == JsonValueKind.Object
                && run.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() == "completed";
            if (!done)
            {
                waiting = true;
                continue;
            }

            var conclusion = run.TryGetProperty("conclusion", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            succeeded |= conclusion == "success";

            // A workflow whose condition skipped it, or that reported neutral, ran nothing that failed.
            if (conclusion is not ("success" or "skipped" or "neutral"))
            {
                var name = run.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : "a check";
                return Refuse($"{name} did not succeed ({conclusion ?? "no conclusion"})");
            }
        }

        // Only skipped runs so far proves nothing passed: wait for one that did.
        if (waiting || (!succeeded && !kitTests))
        {
            return new PullRequestMerge { Waiting = true };
        }

        // mergeable is null while GitHub is still working it out.
        if (!p.TryGetProperty("mergeable", out var mergeable) || mergeable.ValueKind == JsonValueKind.Null)
        {
            return new PullRequestMerge { Waiting = true };
        }

        if (mergeable.ValueKind != JsonValueKind.True)
        {
            return new PullRequestMerge { Conflict = true, HeadSha = sha, Reason = ConflictReason };
        }

        if (kitTests && testedSha != sha)
        {
            return new PullRequestMerge { NeedsTest = true, HeadSha = sha, Reason = $"no Kit test run has passed at {(sha.Length > 7 ? sha[..7] : sha)}" };
        }

        var payload = JsonSerializer.Serialize(new { sha, merge_method = "merge" });
        var merged = await SendAsync(HttpMethod.Put, new Uri(root, $"pulls/{number}/merge"), token, payload, cancellationToken);
        if (merged.Reason is null)
        {
            return new PullRequestMerge { Merged = true };
        }

        // 409: the head moved after the checks were read. Not merged unseen; the next look reads the new commit.
        return merged.Status == 409 ? new PullRequestMerge { Waiting = true, Reason = merged.Reason } : Unreadable(merged.Status, merged.Reason);
    }

    // BEH-ORCH-11, slice 7: null when the branch holds everything its base has (go on to the checks); otherwise the
    // answer to give now. A branch that was behind is updated and waited on: its checks must run on the new head.
    private async Task<PullRequestMerge?> UpdateIfBehindAsync(Uri root, string number, JsonElement pull, string sha, string token, CancellationToken cancellationToken)
    {
        if (!pull.TryGetProperty("base", out var b) || b.ValueKind != JsonValueKind.Object
            || !b.TryGetProperty("ref", out var r) || r.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(r.GetString()))
        {
            return Refuse(NotAPullRequest(200));
        }

        var baseRef = r.GetString()!;
        var compare = await SendAsync(HttpMethod.Get, new Uri(root, $"compare/{Segments(baseRef)}...{Uri.EscapeDataString(sha)}?per_page=1"), token, null, cancellationToken);
        if (compare.Reason is not null)
        {
            return Unreadable(compare.Status, compare.Reason);
        }

        if (compare.Json is not { ValueKind: JsonValueKind.Object } c
            || !c.TryGetProperty("behind_by", out var n) || n.ValueKind != JsonValueKind.Number || !n.TryGetInt32(out var behindBy))
        {
            return Refuse($"GitHub answered {compare.Status} with JSON that is not a comparison");
        }

        if (behindBy <= 0)
        {
            return null;
        }

        var update = await SendAsync(HttpMethod.Put, new Uri(root, $"pulls/{number}/update-branch"), token, JsonSerializer.Serialize(new { expected_head_sha = sha }), cancellationToken);
        if (update.Reason is null)
        {
            return new PullRequestMerge { Waiting = true, Reason = $"brought up to date with {baseRef}" };
        }

        // 422: GitHub could not merge the base in by itself, which is a conflict. 409: the head moved, look again.
        return update.Status switch
        {
            422 => new PullRequestMerge { Conflict = true, HeadSha = sha, Reason = ConflictReason },
            409 => new PullRequestMerge { Waiting = true, Reason = update.Reason },
            _ => Unreadable(update.Status, update.Reason),
        };
    }

    /// <inheritdoc />
    public async Task<TrainBuilt> BuildAsync(string repository, string baseBranch, string trainBranch, IReadOnlyList<string> pullRequestUrls, CancellationToken cancellationToken)
    {
        static TrainBuilt Failed(string reason) => new(null, null, [], [], Reason: reason);
        if (await TrainTokenAsync(cancellationToken) is not { } token)
        {
            return Failed("no GitHub token, so Kit cannot build a merge train");
        }

        var root = new Uri(api ?? DefaultApi, $"repos/{repository}/");
        var repo = await SendAsync(HttpMethod.Get, new Uri(api ?? DefaultApi, $"repos/{repository}"), token, null, cancellationToken);
        if (repo.Reason is not null || repo.Json is not { ValueKind: JsonValueKind.Object } r)
        {
            return Failed(repo.Reason ?? $"GitHub answered {repo.Status} with JSON that is not a repository");
        }

        // A public repo rides only when no pull request has an Actions run at its head: kit went public with CI still
        // running only for main (claude-code-bot#145), so Kit tests its pull requests, and one train saves a test each.
        if (!r.TryGetProperty("private", out var p) || p.ValueKind != JsonValueKind.True)
        {
            foreach (var url in pullRequestUrls)
            {
                var page = PullPage().Match(url);
                var pull = page.Success && page.Groups["repo"].Value == repository ? await SendAsync(HttpMethod.Get, new Uri(root, $"pulls/{page.Groups["number"].Value}"), token, null, cancellationToken) : default;
                if (pull.Json is not { ValueKind: JsonValueKind.Object } pj
                    || !pj.TryGetProperty("head", out var head) || head.ValueKind != JsonValueKind.Object
                    || !head.TryGetProperty("sha", out var hs) || hs.ValueKind != JsonValueKind.String)
                {
                    return Failed($"whether {url} has its own checks could not be read");
                }

                var runs = await SendAsync(HttpMethod.Get, new Uri(root, $"actions/runs?head_sha={Uri.EscapeDataString(hs.GetString()!)}&per_page=1"), token, null, cancellationToken);
                if (runs.Reason is not null || runs.Json is not { ValueKind: JsonValueKind.Object } rj
                    || !rj.TryGetProperty("workflow_runs", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    return Failed($"whether {url} has its own checks could not be read");
                }

                if (list.GetArrayLength() > 0)
                {
                    return new TrainBuilt(null, null, [], [], NotPrivate: true);
                }
            }
        }

        if (await HeadAsync(root, baseBranch, token, cancellationToken) is not { } baseSha)
        {
            return Failed($"the head of {baseBranch} could not be read");
        }

        // The train branch is reset to the base whether or not it exists: a train is rebuilt from scratch every time.
        var reset = await SendAsync(HttpMethod.Patch, new Uri(root, $"git/refs/heads/{Segments(trainBranch)}"), token, JsonSerializer.Serialize(new { sha = baseSha, force = true }), cancellationToken);
        if (reset.Status == 422)
        {
            reset = await SendAsync(HttpMethod.Post, new Uri(root, "git/refs"), token, JsonSerializer.Serialize(new { @ref = $"refs/heads/{trainBranch}", sha = baseSha }), cancellationToken);
        }

        if (reset.Reason is not null)
        {
            return Failed($"the train branch could not be set: {reset.Reason}");
        }

        var sha = baseSha;
        var riders = new List<(string, string)>();
        var conflicted = new List<string>();
        foreach (var url in pullRequestUrls)
        {
            var page = PullPage().Match(url);
            // A pull request of another repo, or one that cannot be read, cannot ride: it is left out like a conflict.
            var pull = page.Success && page.Groups["repo"].Value == repository ? await SendAsync(HttpMethod.Get, new Uri(root, $"pulls/{page.Groups["number"].Value}"), token, null, cancellationToken) : default;
            if (pull.Json is not { ValueKind: JsonValueKind.Object } pj
                || !pj.TryGetProperty("head", out var head) || head.ValueKind != JsonValueKind.Object
                || !head.TryGetProperty("sha", out var hs) || hs.ValueKind != JsonValueKind.String)
            {
                conflicted.Add(url);
                continue;
            }

            var headSha = hs.GetString()!;
            var merged = await SendAsync(HttpMethod.Post, new Uri(root, "merges"), token, JsonSerializer.Serialize(new { @base = trainBranch, head = headSha, commit_message = $"kit: merge train takes {url}" }), cancellationToken);
            // 409 is a conflict. Any other refusal leaves this one out too, so one bad pull request cannot stop every train.
            if (merged.Reason is not null)
            {
                conflicted.Add(url);
                continue;
            }

            // 201 is a new merge commit; 204 means the base already holds that head, so the train is unchanged.
            if (merged.Json is { ValueKind: JsonValueKind.Object } m && m.TryGetProperty("sha", out var ms) && ms.ValueKind == JsonValueKind.String)
            {
                sha = ms.GetString()!;
            }

            riders.Add((url, headSha));
        }

        return new TrainBuilt(sha, baseSha, riders, conflicted);
    }

    /// <inheritdoc />
    public async Task<string?> MergeAtAsync(string pullRequestUrl, string headSha, CancellationToken cancellationToken)
    {
        var page = PullPage().Match(pullRequestUrl ?? string.Empty);
        if (!page.Success)
        {
            return "its pull request address is not a GitHub pull request page";
        }

        if (await TrainTokenAsync(cancellationToken) is not { } token)
        {
            return "no GitHub token, so Kit cannot merge a pull request";
        }

        var root = new Uri(api ?? DefaultApi, $"repos/{page.Groups["repo"].Value}/");
        var merged = await SendAsync(HttpMethod.Put, new Uri(root, $"pulls/{page.Groups["number"].Value}/merge"), token, JsonSerializer.Serialize(new { sha = headSha, merge_method = "merge" }), cancellationToken);
        return merged.Reason;
    }

    /// <inheritdoc />
    public async Task<string?> HeadOfAsync(string repository, string branch, CancellationToken cancellationToken) =>
        await TrainTokenAsync(cancellationToken) is { } token
            ? await HeadAsync(new Uri(api ?? DefaultApi, $"repos/{repository}/"), branch, token, cancellationToken)
            : null;

    /// <inheritdoc />
    /// <remarks>BEH-USERS-12. A fast-forward is a non-forced ref update, so GitHub itself refuses it if the branch moved meanwhile.</remarks>
    public async Task<string?> CatchUpAsync(string repository, string head, string baseBranch, CancellationToken cancellationToken = default)
    {
        string Said(string what) => $"kit: {repository} {head}: {what}";
        if (await TrainTokenAsync(cancellationToken) is not { } token)
        {
            return Said("no GitHub token, so it was not brought up to date");
        }

        var root = new Uri(api ?? DefaultApi, $"repos/{repository}/");
        var compare = await SendAsync(HttpMethod.Get, new Uri(root, $"compare/{Segments(head)}...{Segments(baseBranch)}?per_page=1"), token, null, cancellationToken);
        if (compare.Reason is not null)
        {
            return Said($"could not compare with {baseBranch} ({compare.Reason})");
        }

        var status = compare.Json is { ValueKind: JsonValueKind.Object } c && c.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
        switch (status)
        {
            case "identical" or "behind":
                return null;
            case "ahead":
                if (await HeadAsync(root, baseBranch, token, cancellationToken) is not { } sha)
                {
                    return Said($"the head of {baseBranch} could not be read");
                }

                var moved = await SendAsync(HttpMethod.Patch, new Uri(root, $"git/refs/heads/{Segments(head)}"), token, JsonSerializer.Serialize(new { sha, force = false }), cancellationToken);
                return moved.Reason is null
                    ? Said($"fast-forwarded to {baseBranch} ({(sha.Length > 7 ? sha[..7] : sha)})")
                    : Said($"could not fast-forward to {baseBranch} — {moved.Reason}");
            case "diverged":
                var merged = await SendAsync(HttpMethod.Post, new Uri(root, "merges"), token, JsonSerializer.Serialize(new { @base = head, head = baseBranch, commit_message = $"kit: merge {baseBranch} into {head}" }), cancellationToken);

                // 204: nothing to merge. 409: a conflict, which a person resolves; Kit never forces.
                return merged.Status == 204 ? null
                    : merged.Reason is null ? Said($"merged {baseBranch}")
                    : merged.Status == 409 ? Said($"{baseBranch} conflicts with it, so it was not merged — {merged.Reason}")
                    : Said($"could not merge {baseBranch} — {merged.Reason}");
            default:
                return Said($"GitHub answered with a comparison Kit could not read (status {status ?? "missing"})");
        }
    }

    private async Task<string?> HeadAsync(Uri root, string branch, string token, CancellationToken cancellationToken)
    {
        var got = await SendAsync(HttpMethod.Get, new Uri(root, $"git/ref/heads/{Segments(branch)}"), token, null, cancellationToken);
        return got.Json is { ValueKind: JsonValueKind.Object } g
            && g.TryGetProperty("object", out var o) && o.ValueKind == JsonValueKind.Object
            && o.TryGetProperty("sha", out var s) && s.ValueKind == JsonValueKind.String
            && got.Reason is null
                ? s.GetString()
                : null;
    }

    // The token for a train call, or null with none: the type of a failure only, as elsewhere, never its text.
    private async Task<string?> TrainTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            var token = await tokens.TokenAsync(cancellationToken);
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (GitHubTokenException)
        {
            return null;
        }
    }

    private const string ConflictReason = "it has a conflict with its base branch";

    private static PullRequestMerge Refuse(string reason) => new() { Reason = reason };

    // A GitHub that could not be reached or answered 5xx will answer later; one that answered 4xx will not.
    private static PullRequestMerge Unreadable(int status, string reason) =>
        status is >= 400 and < 500 ? Refuse(reason) : new PullRequestMerge { Waiting = true, Reason = reason };

    [GeneratedRegex(@"^https://github\.com/(?<repo>[A-Za-z0-9-]+/[A-Za-z0-9._-]+)/pull/(?<number>[0-9]+)/?$")]
    private static partial Regex PullPage();

    private const int PageSize = 100;

    /// <summary>
    /// One compare entry as an edit, read back from the message <c>GitStore.Message</c> wrote
    /// (<c>kit: add BEH-7 (snip-it)</c>). Null for an entry that is not a commit object. A commit
    /// Kit did not write (a merge of dev, a hand push) keeps its first line and has no app.
    /// </summary>
    internal static PendingEdit? Edit(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object
            || !entry.TryGetProperty("sha", out var s) || s.ValueKind != JsonValueKind.String
            || !entry.TryGetProperty("commit", out var commit) || commit.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var message = commit.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : string.Empty;
        var first = message.Split('\n', 2)[0].Trim();
        string? when = commit.TryGetProperty("committer", out var who) && who.ValueKind == JsonValueKind.Object
            && who.TryGetProperty("date", out var d) && d.ValueKind == JsonValueKind.String
                ? d.GetString()
                : null;

        var sha = s.GetString()!;
        var kit = KitMessage().Match(first);
        var summary = kit.Success ? kit.Groups["what"].Value : first;
        return new PendingEdit
        {
            Sha = sha.Length > 7 ? sha[..7] : sha,
            Summary = summary,
            App = kit.Success && kit.Groups["app"].Success ? kit.Groups["app"].Value : null,
            Behaviour = kit.Success && BehaviourId().Match(summary) is { Success: true } b ? b.Value : null,
            When = when,
        };
    }

    private static string Segments(string branch) => string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));

    // A 2xx whose JSON is the wrong SHAPE is a sentence like every other outcome, never a throw:
    // reading a property off a non-object threw, and Commit answered an unhandled 500 (kit#160's blind review).
    private static string NotAPullRequest(int status) => $"GitHub answered {status} with JSON that is not a pull request";

    /// <summary>The number and page of a pull request object, or null when it is not one.</summary>
    private static (int Number, string Url)? Identify(JsonElement pr) =>
        pr.ValueKind == JsonValueKind.Object
        && pr.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var i)
        && pr.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String
            ? (i, u.GetString()!)
            : null;

    // One request, and which LAYER failed if it did: unreachable, slow, refused, or unreadable
    // need different fixes, the same split GitStore.Git makes for git (kit#39).
    private async Task<(JsonElement? Json, string? Reason, int Status)> SendAsync(HttpMethod method, Uri uri, string token, string? payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, uri);

        // Trimmed: a secret created from a file ends in a newline, and .NET throws a FormatException
        // for one in a header value — outside every catch below (kit#160's blind review).
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("kit", "1"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (payload is not null)
        {
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            return (null, $"GitHub could not be reached ({e.Message})", 0);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "GitHub did not answer in time", 0);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            JsonElement? json = null;
            try
            {
                json = text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : null;
            }
            catch (JsonException)
            {
                // Falls through: a success with an unreadable body is still unreadable.
            }

            var code = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                return (null, $"GitHub answered {code}: {Explain(response.StatusCode, json)}", code);
            }

            return json is null
                ? (null, $"GitHub answered {code} with a body Kit could not read", code)
                : (json, null, code);
        }
    }

    // GitHub's `message` is generic ("Validation Failed"); the useful sentence is usually in
    // errors[0].message ("No commits between dev and kit/hosted"), so both are kept.
    private static string Explain(HttpStatusCode status, JsonElement? json)
    {
        var parts = new List<string>();
        if (json is { ValueKind: JsonValueKind.Object } o)
        {
            if (o.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
            {
                parts.Add(m.GetString()!);
            }

            if (o.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in errs.EnumerateArray())
                {
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var em) && em.ValueKind == JsonValueKind.String)
                    {
                        parts.Add(em.GetString()!);
                    }
                }
            }
        }

        return parts.Count > 0 ? string.Join(" — ", parts) : status.ToString();
    }

    [GeneratedRegex(@"^(?:https://(?:[^@/]+@)?github\.com/|(?:ssh://)?git@github\.com[:/])(?<owner>[A-Za-z0-9-]+)/(?<name>[A-Za-z0-9._-]+?)(?:\.git)?/?$")]
    private static partial Regex RemotePattern();

    // GitStore.Message: `kit: {what}` or `kit: {what} ({app})`.
    [GeneratedRegex(@"^kit: (?<what>.+?)(?: \((?<app>[^()]+)\))?$")]
    private static partial Regex KitMessage();

    [GeneratedRegex(@"\bBEH-[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*")]
    private static partial Regex BehaviourId();
}
