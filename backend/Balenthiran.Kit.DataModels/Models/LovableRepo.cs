using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

/// <summary>One row of <c>repos</c> on <c>GET /api/github/lovable-repos</c> (BEH-LOVABLE-1).</summary>
public sealed class LovableRepo : ILovableRepo
{
    [JsonPropertyOrder(1)]
    public required string FullName { get; init; }

    [JsonPropertyOrder(2)]
    public required string HtmlUrl { get; init; }

    [JsonPropertyOrder(3)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PushedAt { get; init; }
}
