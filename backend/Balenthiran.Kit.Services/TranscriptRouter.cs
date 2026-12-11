using System.Text.Json;
using System.Text.RegularExpressions;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Services;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh <c>BEH-TRANSCRIPT-1</c>: the router, with his Chat turns also written to the transcript volume.
/// It wraps <see cref="KitRouter"/> rather than living in it, so the router's answers are unchanged: the turn
/// is answered first, and a transcript is only ever written for a 200 Chat answer to his own session.
/// </summary>
/// <param name="inner">The router that answers every request.</param>
/// <param name="sessions">Who each session belongs to.</param>
/// <param name="password">The lock (<c>KIT_PASSWORD</c>). With none set, every request is the operator's, as the router treats it.</param>
/// <param name="writer">Where transcripts go. Writes nothing when its path is unset or not mounted.</param>
public sealed class TranscriptRouter(IKitRouter inner, ISessionStore sessions, string? password, TranscriptWriter writer) : IKitRouter
{
    private const string Cookie = "kit_session";

    private static readonly Regex ChatRoute = new(@"^/api/projects/([^/]+)/chat\z", RegexOptions.Compiled);

    // Locked like the router: a blank password is no lock at all.
    private readonly bool locked = !string.IsNullOrWhiteSpace(password);

    /// <inheritdoc />
    public IKitResponse Route(string method, string pathname, string? cookie = null, string? origin = null, JsonElement? body = null, string? bearer = null)
    {
        var answer = inner.Route(method, pathname, cookie, origin, body, bearer);

        if (method == "POST" && answer.Status == 200 && answer.Body is TriageAnswer { Reply.Length: > 0 } reply
            && ChatRoute.Match(pathname) is { Success: true } m && body is { ValueKind: JsonValueKind.Object } b
            && IsOperator(cookie) && Turns(b) is { Count: > 0 } turns)
        {
            writer.Save(Uri.UnescapeDataString(m.Groups[1].Value), turns, reply.Reply);
        }

        return answer;
    }

    /// <inheritdoc />
    public IGitWriteBack CatchUp(string dir) => inner.CatchUp(dir);

    /// <summary>His session: with a lock, the session's user is the operator; with none, the router serves only the operator.</summary>
    private bool IsOperator(string? cookie) => !locked || sessions.UserOf(TokenOf(cookie)) == ISessionStore.Operator;

    private static string? TokenOf(string? cookie)
    {
        foreach (var pair in (cookie ?? string.Empty).Split(';'))
        {
            var kv = pair.Trim();
            if (kv.StartsWith(Cookie + "=", StringComparison.Ordinal))
            {
                return kv.Substring(Cookie.Length + 1);
            }
        }

        return null;
    }

    /// <summary>The conversation as sent: each message's author and text, in order.</summary>
    private static List<TriageTurn>? Turns(JsonElement body)
    {
        if (!body.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var turns = new List<TriageTurn>();
        foreach (var m in messages.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("from", out var from) || !m.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            turns.Add(new TriageTurn(from.GetString() == "user", text.GetString()!));
        }

        return turns;
    }
}
