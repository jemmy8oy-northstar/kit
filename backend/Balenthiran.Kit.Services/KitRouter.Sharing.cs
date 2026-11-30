using System.Data.Common;
using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-USERS-15: one of the operator's projects is shared with a test user when the project lives in
/// its own repository and GitHub says the user's connected account is a collaborator on it. A shared
/// project is listed for them and read like their own; of its writes they may leave a note (not a
/// resolution) and approve or deny a card, each signed with their login. Every other write stays his.
/// Anything Kit cannot establish (no link, no repo, GitHub unreadable) is "not shared": it fails closed.
/// </summary>
public sealed partial class KitRouter
{
    /// <summary>The login <paramref name="who"/> is shared <paramref name="app"/> as, or null when it is not shared with them.</summary>
    private string? SharedLogin(string who, string app)
    {
        if (collaborators is null || users is null || who == ISessionStore.Operator)
        {
            return null;
        }

        if (!corpora.Corpora().Contains(app, StringComparer.Ordinal) || corpora.OwnRepo(app) is not { } own)
        {
            return null;
        }

        IGitHubLink? link;
        try
        {
            link = LinkOf(who);
        }
        catch (DbException)
        {
            return null;
        }

        if (link?.Account is not { Length: > 0 } login || !Notes.IsLogin(login))
        {
            return null;
        }

        try
        {
            // Sync over async, as Commit does: the host has no synchronisation context to deadlock on.
            return collaborators.IsCollaboratorAsync(own.Repository, login).GetAwaiter().GetResult() ? login : null;
        }
        catch (Exception e)
        {
            // Every failure, a timeout included, is "not shared": a tester's page must not 500, nor see more.
            Console.Error.WriteLine($"kit: could not ask GitHub who works on {own.Repository}: {e.GetType().Name}");
            return null;
        }
    }

    /// <summary>The operator's projects shared with <paramref name="who"/>, as his own list shows them.</summary>
    private List<object> SharedProjects(string who) =>
        collaborators is null
            ? []
            : corpora.Corpora().Where(app => SharedLogin(who, app) is not null).Select(viewer.Summary).ToList();

    /// <summary>A per-project GET whose app is shared with <paramref name="who"/>. A name that does not decode is not.</summary>
    private bool IsSharedRead(string pathname, string who)
    {
        var m = new[] { OneProject, NotesRoute, PendingRoute, ScheduleRoute, HistoryRoute }
            .Select(route => route.Match(pathname))
            .FirstOrDefault(x => x.Success);
        return m is not null && DecodeUriComponent(m.Groups[1].Value) is { } app && SharedLogin(who, app) is not null;
    }

    /// <summary>
    /// The write a collaborator may make on a shared project, made; or null when this is not one,
    /// which the caller answers 403 not-yours as it always has.
    /// </summary>
    private KitResponse? SharedWrite(string pathname, string who, JsonElement? body)
    {
        // A reply on a ticket answers Kit's questions; it is signed with their login, as a note is.
        if (TicketCommentRoute.Match(pathname) is { Success: true } reply)
        {
            return DecodeUriComponent(reply.Groups[1].Value) is { } project && SharedLogin(who, project) is { } author
                // Never a bare login: "kit" is Kit's own author name, and a reply must not pass for Kit's or his.
                ? TicketReply($"{author} (a collaborator)", reply.Groups[1].Value, reply.Groups[2].Value, body)
                : null;
        }

        var notes = NotesRoute.Match(pathname);
        var edit = Behaviours.Match(pathname);
        var review = edit.Success && edit.Groups[3].Value == "review" && !edit.Groups[4].Success;
        if (!notes.Success && !review)
        {
            return null;
        }

        var m = notes.Success ? notes : edit;
        if (DecodeUriComponent(m.Groups[1].Value) is not { } app || SharedLogin(who, app) is not { } login)
        {
            return null;
        }

        if (body is not { ValueKind: JsonValueKind.Object } b)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the body must be a JSON object" });
        }

        lock (writeGate)
        {
            return notes.Success ? LeaveNote(app, b, login) : Edit(app, edit, b, login);
        }
    }

    /// <summary>A tickets read (<c>/api/projects/:project/tickets</c>) by a test user the project is shared with.</summary>
    private bool IsSharedTickets(string? cookie, string rawProject) =>
        IsOtherUser(cookie) && DecodeUriComponent(rawProject) is { } project && SharedLogin(UserOf(cookie)!, project) is not null;

    /// <summary>A commit summary, naming the collaborator who made the edit when it was not the operator.</summary>
    private static string ByLine(string summary, string? by) => by is null ? summary : $"{summary} (by {by}, a collaborator)";
}
