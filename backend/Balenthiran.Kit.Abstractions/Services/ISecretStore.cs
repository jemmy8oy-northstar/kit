namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>
/// BEH-PROJCONF-1 and BEH-USERS-5: the seam between Kit and the place a project's secrets are kept
/// (OCI Vault for now, behind this interface so another vault is one implementation).
/// Write-only by design: there is deliberately no method that returns a value, so nothing built on
/// it can echo one back in a page, an API response or a log.
/// </summary>
public interface ISecretStore
{
    /// <summary>Write one key of a named secret of one project, replacing the key's value.</summary>
    void Write(string app, string secret, string key, string value);

    /// <summary>A project's secrets, each with its key names and when each key was last written. Never a value.</summary>
    IReadOnlyList<StoredSecret> List(string app);
}
