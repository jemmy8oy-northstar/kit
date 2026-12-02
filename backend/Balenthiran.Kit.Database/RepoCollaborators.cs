using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Database;

/// <summary>
/// BEH-USERS-15: <c>GET /repos/{owner}/{repo}/collaborators/{login}</c> with the operator's App
/// installation token — 204 is a collaborator, 404 is not, anything else could not be read. Each
/// answer is kept for <see cref="Life"/>, so opening a board does not ask GitHub once per request,
/// and someone removed from the repo loses the project within that time.
/// </summary>
/// <param name="http">Sent every request; tests hand it a fake handler.</param>
/// <param name="tokens">The operator's installation: the one that reaches his repos.</param>
/// <param name="clock">For the cache; the system clock when none is given.</param>
/// <param name="api">Default <c>https://api.github.com/</c>.</param>
public sealed partial class RepoCollaborators(HttpClient http, IGitHubTokenSource tokens, TimeProvider? clock = null, Uri? api = null) : IRepoCollaborators
{
    /// <summary>How long an answer, yes or no, is believed.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(5);

    private readonly Uri api = api ?? new Uri("https://api.github.com/");

    private readonly ConcurrentDictionary<(string Repository, string Login), (bool Yes, DateTimeOffset Until)> answers = new();

    /// <inheritdoc />
    public async Task<bool> IsCollaboratorAsync(string repository, string login, CancellationToken cancellationToken = default)
    {
        // Checked before either is put in a URL: an owner/name and a GitHub login, nothing else.
        if (!RepositoryName().IsMatch(repository) || repository.Split('/').Any(p => p is "." or "..") || !Login().IsMatch(login))
        {
            return false;
        }

        var key = (repository.ToLowerInvariant(), login.ToLowerInvariant());
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        if (answers.TryGetValue(key, out var kept) && kept.Until > now)
        {
            return kept.Yes;
        }

        string? token;
        try
        {
            token = await tokens.TokenAsync(cancellationToken);
        }
        catch (GitHubTokenException e)
        {
            throw new GitHubReadException(e.Message, e);
        }

        if (token is not { Length: > 0 })
        {
            throw new GitHubReadException("Kit has no GitHub App credential to ask who works on this project");
        }

        var parts = repository.Split('/');
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(api, $"repos/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/collaborators/{Uri.EscapeDataString(login)}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("kit", "1"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new GitHubReadException($"GitHub could not be reached to ask who works on {repository}", e);
        }

        using (response)
        {
            bool yes = response.StatusCode switch
            {
                HttpStatusCode.NoContent => true,
                HttpStatusCode.NotFound => false,
                _ => throw new GitHubReadException($"GitHub answered {(int)response.StatusCode} when asked who works on {repository}"),
            };

            answers[key] = (yes, now + Life);
            return yes;
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}\z")]
    private static partial Regex RepositoryName();

    // GitHub's own rule: letters, digits and single hyphens, at most 39 characters.
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z")]
    private static partial Regex Login();
}
