using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>The notes a project's page reads, marked as triaged where the pipeline's record says so (BEH-TICKET-12).</summary>
public sealed partial class KitRouter
{
    /// <summary>BEH-TICKET-12: <paramref name="app"/>'s notes, each marked triaged when the pipeline's record says a triage took it.</summary>
    private List<Note> TriagedNotes(string app)
    {
        var notes = Notes.Parse(corpora.ReadNotesText(app));
        foreach (var note in notes)
        {
            note.Triaged = pipeline?.IsTriaged(app, note) == true;
        }

        return notes;
    }
}
