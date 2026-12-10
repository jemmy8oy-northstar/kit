namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>One key of a secret, and when it was last written.</summary>
public sealed record StoredKey(string Name, DateTimeOffset LastWritten);
