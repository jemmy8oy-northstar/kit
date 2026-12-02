namespace Balenthiran.Kit.Abstractions.DataModels;

/// <summary>One open note (kit#118): free text, not a behaviour, waiting to be folded into the spec.</summary>
public interface INote
{
    /// <summary>When it was left, UTC, to the minute: <c>2026-10-10 20:41Z</c>.</summary>
    string At { get; }

    /// <summary>
    /// <c>note</c>, a free comment; <c>request</c>, a behaviour asked for in prose (BEH-NOTE-4); or
    /// <c>resolution</c>, how a decision on the question sheet should go (BEH-NOTE-8).
    /// </summary>
    string Kind { get; }

    /// <summary>The behaviour it was left on, or null for one left on the project.</summary>
    string? Behaviour { get; }

    /// <summary>The question-sheet key a <c>resolution</c> answers; null for every other kind.</summary>
    string? Resolves { get; }

    /// <summary>Where it came from (BEH-NOTE-15): <c>chat</c>, <c>note-button</c> or <c>agent</c>; null when it did not say.</summary>
    string? From { get; }

    /// <summary>
    /// BEH-USERS-15: the GitHub login of the collaborator who left it, when it was not the operator;
    /// null for his own notes, which is every note left before sharing existed.
    /// </summary>
    string? By => null;

    /// <summary>BEH-TICKET-12: whether triage has taken it (a bundle, a set-aside or a backlog item came from it).</summary>
    bool Triaged { get; }

    /// <summary>What was typed, without anything written under it since.</summary>
    string Text { get; }

    /// <summary>Questions and answers written under the note, oldest first (BEH-NOTE-5/6).</summary>
    IReadOnlyList<INoteEntry> Thread { get; }

    /// <summary>
    /// The latest round of questions while nobody has answered it; empty otherwise. Non-empty is what
    /// puts a note under "Needs your answer".
    /// </summary>
    IReadOnlyList<string> Questions { get; }
}
