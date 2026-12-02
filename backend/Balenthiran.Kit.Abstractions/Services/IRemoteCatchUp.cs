namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>
/// Brings a project repository's base branch into its edits branch over GitHub's API (BEH-USERS-12):
/// a project whose spec lives in its own repository's <c>.kit/</c> has no clone to merge in, so
/// without this a pull request merged to <c>dev</c> never reaches the branch Kit reads and writes.
/// </summary>
public interface IRemoteCatchUp
{
    /// <summary>
    /// Fast-forwards <paramref name="head"/> to <paramref name="baseBranch"/> when it is an ancestor,
    /// merges when they have diverged, and does nothing when <paramref name="head"/> already holds
    /// everything. Never forces, and never throws for a GitHub or network failure. Returns a sentence
    /// saying what happened, or null when there was nothing to do.
    /// </summary>
    Task<string?> CatchUpAsync(string repository, string head, string baseBranch, CancellationToken cancellationToken = default);
}
