namespace Balenthiran.Kit.Abstractions.Services;

/// <summary>Raised when no secrets vault is configured, so a secret can be neither written nor listed.</summary>
public sealed class SecretStoreUnavailableException(string reason) : Exception(reason);
