using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

/// <inheritdoc cref="IUserUsage"/>
public sealed class UserUsage : IUserUsage
{
    [JsonPropertyOrder(1)]
    public required IReadOnlyList<IAgentRun> Runs { get; init; }

    [JsonPropertyOrder(2)]
    public required long InputTokens { get; init; }

    [JsonPropertyOrder(3)]
    public required long OutputTokens { get; init; }

    [JsonPropertyOrder(4)]
    public required long CacheWriteTokens { get; init; }

    [JsonPropertyOrder(5)]
    public required long CacheReadTokens { get; init; }

    [JsonPropertyOrder(6)]
    public required decimal CostUsd { get; init; }

    [JsonPropertyOrder(7)]
    public required decimal ChargedUsd { get; init; }

    [JsonPropertyOrder(8)]
    public required string Billing { get; init; }
}
