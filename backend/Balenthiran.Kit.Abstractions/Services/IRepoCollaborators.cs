namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>
/// BEH-USERS-15: whether a GitHub account is a collaborator on one of the operator's repositories,
/// asked with the operator's own App installation, so a project of his is shared with exactly the
/// people GitHub says can work on it, and Kit keeps no list of its own.
/// </summary>
public interface IRepoCollaborators
{
    /// <summary>
    /// True when <paramref name="login"/> is a collaborator on <paramref name="repository"/>
    /// (<c>owner/name</c>), false when GitHub says they are not. Throws
    /// <see cref="Exceptions.GitHubReadException"/> when GitHub could not be asked: could-not-look,
    /// which every caller treats as "not shared", never as a yes.
    /// </summary>
    Task<bool> IsCollaboratorAsync(string repository, string login, CancellationToken cancellationToken = default);
}
