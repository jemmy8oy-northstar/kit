using System.Text.Json.Serialization;

namespace Balenthiran.Kit.DataModels.Models;

/// <summary>
/// The body of <c>GET /api/github/lovable-repos</c> (BEH-LOVABLE-1). A GitHub that could not be read
/// says so in <c>gitHubError</c>, as <c>/api/projects</c> does, because an empty list would read as
/// "you have no Lovable app".
/// </summary>
public sealed class LovableRepoList
{
    [JsonPropertyOrder(1)]
    public required List<LovableRepo> Repos { get; init; }

    [JsonPropertyOrder(2)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GitHubError { get; init; }
}
