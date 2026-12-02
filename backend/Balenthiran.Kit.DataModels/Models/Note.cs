using System.Text.Json.Serialization;
using Balenthiran.Kit.Abstractions.DataModels;

namespace Balenthiran.Kit.DataModels.Models;

/// <inheritdoc cref="INote"/>
public sealed class Note : INote
{
    [JsonPropertyOrder(1)]
    public required string At { get; init; }

    [JsonPropertyOrder(2)]
    public string Kind { get; init; } = "note";

    [JsonPropertyOrder(3)]
    public string? Behaviour { get; init; }

    [JsonPropertyOrder(4)]
    public string? Resolves { get; init; }

    [JsonPropertyOrder(5)]
    public required string Text { get; init; }

    [JsonPropertyOrder(6)]
    public List<NoteEntry> Thread { get; init; } = [];

    [JsonPropertyOrder(7)]
    public List<string> Questions { get; init; } = [];

    [JsonPropertyOrder(8)]
    public string? From { get; init; }

    /// <inheritdoc cref="INote.By"/>
    [JsonPropertyOrder(9)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? By { get; init; }

    /// <summary>BEH-TICKET-12: set by the router from the pipeline's record of triaged notes. Left out of the JSON when false, so an untriaged note's shape is unchanged.</summary>
    [JsonPropertyOrder(10)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Triaged { get; set; }

    IReadOnlyList<INoteEntry> INote.Thread => Thread;

    IReadOnlyList<string> INote.Questions => Questions;
}
