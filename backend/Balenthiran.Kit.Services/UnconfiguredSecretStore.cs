using Balenthiran.Kit.Abstractions.Services;

namespace Balenthiran.Kit.Services;

/// <summary>
/// The <see cref="ISecretStore"/> a Kit gets until a vault is configured. It keeps nothing: a write
/// and a listing are both refused, so a page cannot show "no secrets" for a store that was never read.
/// </summary>
public sealed class UnconfiguredSecretStore : ISecretStore
{
    private const string Reason = "no secrets vault is configured for this Kit, so secrets can be neither saved nor listed";

    /// <inheritdoc />
    public void Write(string app, string secret, string key, string value) => throw new SecretStoreUnavailableException(Reason);

    /// <inheritdoc />
    public IReadOnlyList<StoredSecret> List(string app) => throw new SecretStoreUnavailableException(Reason);
}
