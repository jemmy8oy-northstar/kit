namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>One named secret: its keys, with no value.</summary>
public sealed record StoredSecret(string Name, IReadOnlyList<StoredKey> Keys);
