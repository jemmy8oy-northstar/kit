using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

/// <summary>One row of the project list: counts, not the projection.</summary>
public sealed class ProjectSummary : IProjectSummary
{
    [JsonPropertyOrder(1)]
    public required string App { get; init; }

    [JsonPropertyOrder(2)]
    public required string Corpus { get; init; }

    [JsonPropertyOrder(3)]
    public required bool NotReal { get; init; }

    [JsonPropertyOrder(4)]
    public required string? DuplicateOf { get; init; }

    [JsonPropertyOrder(5)]
    public required int Behaviours { get; init; }

    [JsonPropertyOrder(6)]
    public required int Conflicts { get; init; }

    [JsonPropertyOrder(7)]
    public required CoverageSummary Coverage { get; init; }

    [JsonPropertyOrder(8)]
    public required int Unreviewed { get; init; }

    // kit#237. Last, so every key already served keeps its place.
    [JsonPropertyOrder(9)]
    public required string Project { get; init; }

    // kit#284 slice 4, after `project` for the same reason; true or absent.
    [JsonPropertyOrder(10)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Idea { get; init; }

    bool IProjectSummary.Idea => Idea == true;

    // BEH-SETTINGS-4: "self" when this project's primary file carries `# kit:promote self`; absent otherwise.
    [JsonPropertyOrder(11)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Promote { get; init; }

    string? IProjectSummary.Promote => Promote;

    // BEH-NARR-2: "maintained" when this project's primary file carries `# kit:goal maintained`; absent otherwise.
    [JsonPropertyOrder(12)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Goal { get; init; }

    string? IProjectSummary.Goal => Goal;

    // BEH-CONFLICT-2: "ask" or "wait" when this project's primary file carries `# kit:conflicts ask|wait`; absent for the default (build).
    [JsonPropertyOrder(13)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OnConflict { get; init; }

    string? IProjectSummary.OnConflict => OnConflict;

    // BEH-ARCH-3: "goals" or "architecture" when this project's primary file carries `# kit:depth goals|architecture`; absent for the default (behaviours).
    [JsonPropertyOrder(14)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Depth { get; init; }

    string? IProjectSummary.Depth => Depth;

    // BEH-ORCH-15: true when the pipeline is on for this project (its primary file's `# kit:pipeline on|off`, else the
    // starting value); absent when off, and absent where Kit has no pipeline settings (local Kit), like Idea.
    [JsonPropertyOrder(15)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Pipeline { get; init; }

    bool IProjectSummary.Pipeline => Pipeline == true;

    // BEH-ORCH-13: "daily", "every-two-days" or "weekly" when this project's primary file carries `# kit:review ...`; absent when off (the default).
    [JsonPropertyOrder(16)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReviewCadence { get; init; }

    // BEH-SECAGENT-1: true when this project's primary file carries `# kit:security on`; absent when off (the default).
    [JsonPropertyOrder(17)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SecurityAudit { get; init; }

    ICoverageSummary IProjectSummary.Coverage => Coverage;
}
