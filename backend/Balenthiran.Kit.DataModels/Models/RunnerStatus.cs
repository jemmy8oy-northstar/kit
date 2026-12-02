using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

/// <inheritdoc cref="IRunnerStatus"/>
public sealed class RunnerStatus : IRunnerStatus
{
    [JsonPropertyOrder(1)]
    public DateTimeOffset? LastClaim { get; init; }

    [JsonPropertyOrder(2)]
    public required int Waiting { get; init; }
}
