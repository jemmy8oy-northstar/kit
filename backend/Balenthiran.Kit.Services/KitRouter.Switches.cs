using System.Text.Json;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;
using Balenthiran.Kit.Database;

namespace Balenthiran.Kit.Services;

/// <summary>
/// The per-project switches that each write one <c># kit:</c> line in the project's primary file, committed like any
/// edit: the security agent (BEH-SECAGENT-1) and how involved the user is (BEH-ARCH-3). Kept apart from
/// <c>KitRouter.cs</c> to hold its line ceiling (BEH-DEBT-2); the behaviour is unchanged.
/// </summary>
public sealed partial class KitRouter
{
    private static readonly Regex SecurityRoute = new(@"^/api/projects/([^/]+)/security\z", RegexOptions.Compiled);

    /// <summary>
    /// BEH-SECAGENT-1: switch the security agent on or off for this project — the <c># kit:security</c> line in the
    /// project's primary file, committed like any edit; off, the default, is no line. Same shape and refusals as
    /// <see cref="SetReviewCadence"/>.
    /// </summary>
    private KitResponse SetSecurity(string app, JsonElement body)
    {
        if (Field(body, "on") is not { ValueKind: JsonValueKind.True or JsonValueKind.False } on)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "on must be true or false" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var turnOn = on.ValueKind == JsonValueKind.True;
        var result = writer.SetSecurity(corpora.ReadText(app), turnOn);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set the security agent for {app} {(turnOn ? "on" : "off")}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }

    /// <summary>
    /// BEH-ARCH-3: choose how involved the user is in this project — the <c># kit:depth</c> line in the
    /// project's primary file, committed like any edit; behaviours, the default, is no line. Same shape and
    /// refusals as <see cref="SetConflictMode"/>.
    /// </summary>
    private KitResponse SetDepth(string app, JsonElement body)
    {
        if (Field(body, "mode") is not { ValueKind: JsonValueKind.String } mode || !DepthDirective.Modes.Contains(mode.GetString()!))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = $"mode must be one of {string.Join(", ", DepthDirective.Modes)}" });
        }

        string project;
        try
        {
            project = viewer.View(app).Project;
        }
        catch (ProjectionFailedException e)
        {
            return Json(500, new ApiError { Error = "projection-failed", Reason = e.Message });
        }

        if (project != app)
        {
            return Json(409, new ApiError { Error = "not-primary", Reason = $"{app} is part of project {project}; the choice lives in {project}'s own file, so set it there" });
        }

        var chosen = mode.GetString()!;
        var result = writer.SetDepth(corpora.ReadText(app), chosen);
        if (!result.Ok)
        {
            return Json(409, new ApiError { Error = result.Error!, Reason = result.Reason! });
        }

        corpora.WriteText(app, result.Text!);
        return Json(200, GitOutcome(corpora.FullPath(app), $"set how involved the user is in {app} to {chosen}", app, new WriteOutcome { App = app, File = corpora.RelativePath(app), Note = NotCommitted }));
    }
}
