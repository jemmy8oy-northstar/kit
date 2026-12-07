using System.Text.Json;
using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.Abstractions.Exceptions;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// BEH-SPECAGENT-4's routes: talking an Inbox card through with the spec agent. The chat is held by
/// the page and sent whole each turn, so the server keeps nothing but today's count against the cap.
/// Without the optional <c>kit-anthropic</c> key <c>GET /api/triage</c> says <c>configured: false</c>
/// and a turn answers 503, so the Inbox offers no chat.
/// </summary>
public sealed partial class KitRouter
{
    /// <summary>
    /// Replies a day when <c>KIT_TRIAGE_DAILY_LIMIT</c> is unset. My assumption, his to change: a turn on
    /// Haiku re-reads about 10k cached tokens of spec, so a hundred is cents to a few dollars a day at most.
    /// </summary>
    public const int DefaultTriageLimit = 100;

    /// <summary>The most messages one chat sends: past it, the card wants deciding, not more talk.</summary>
    public const int MaxTriageTurns = 40;

    /// <summary>The longest one message may be, in characters.</summary>
    public const int MaxTriageText = 4000;

    private readonly object triageGate = new();
    private DateOnly triageDay;
    private int triageUsed;

    private DateOnly Today() => DateOnly.FromDateTime((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);

    /// <summary>Replies left today; the count starts again at midnight UTC.</summary>
    private int TriageRemaining()
    {
        lock (triageGate)
        {
            return triageDay == Today() ? Math.Max(0, triageLimit - triageUsed) : triageLimit;
        }
    }

    /// <summary>Takes one reply from today's allowance, or says there is none left.</summary>
    private bool TakeTriageTurn()
    {
        lock (triageGate)
        {
            if (triageDay != Today())
            {
                triageDay = Today();
                triageUsed = 0;
            }

            if (triageUsed >= triageLimit)
            {
                return false;
            }

            triageUsed++;
            return true;
        }
    }

    /// <summary>A turn that failed upstream gives its reply back: a refusal must not spend his allowance.</summary>
    private void ReturnTriageTurn()
    {
        lock (triageGate)
        {
            if (triageDay == Today() && triageUsed > 0)
            {
                triageUsed--;
            }
        }
    }

    /// <summary><c>GET /api/triage</c>: whether the chat is on, its model and today's allowance. Another user gets none (BEH-USERS-8).</summary>
    private KitResponse TriageState(string? cookie)
    {
        var on = triage is not null && !IsOtherUser(cookie);
        return Json(200, new TriageStatus
        {
            Configured = on,
            Model = on ? triage!.Model : null,
            Remaining = on ? TriageRemaining() : null,
        });
    }

    /// <summary>
    /// <c>POST /api/projects/:app/triage</c> with <c>{ behaviour, messages: [{ from: "user"|"agent", text }] }</c>:
    /// the spec agent's next reply. Past the write gates, so only the operator reaches here. It writes nothing.
    /// </summary>
    private KitResponse TriageTurn(string app, JsonElement? body)
    {
        if (triage is null)
        {
            return Json(503, new ApiError
            {
                Error = "triage-not-configured",
                Reason = "the spec agent is not switched on on this server yet: the kit-anthropic secret (Anthropic__ApiKey) is not set",
            });
        }

        if (body is not { ValueKind: JsonValueKind.Object } b)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the body must be a JSON object" });
        }

        if (Str(b, "behaviour") is not { Length: > 0 } id)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "behaviour must name the card being talked through" });
        }

        if (Turns(b) is not { } turns)
        {
            return Json(400, new ApiError
            {
                Error = "bad-request",
                Reason = $"messages must be 1 to {MaxTriageTurns} turns of {{ from, text }}, starting and ending with the user's and taking turns, each text 1 to {MaxTriageText} characters",
            });
        }

        var corpus = corpora.ReadText(app);
        if (TriageContext.Build(app, id, corpus) is not { } context)
        {
            return Json(404, new ApiError { Error = "no-such-behaviour", Reason = $"'{app}' has no behaviour {id}" });
        }

        return Ask(context, turns, null, read: ids => TriageContext.Read(corpus, ids));
    }

    /// <summary>
    /// <c>POST /api/projects/:app/chat</c> with <c>{ behaviour?, design?, messages }</c> (BEH-CHAT-1): the Chat page's
    /// next reply, about <paramref name="app"/> and, when named, the item in hand. The same agent, key and
    /// daily allowance as the Inbox's chat; its instructions say it may be about any project. It writes nothing.
    /// </summary>
    private KitResponse ChatTurn(string app, JsonElement? body)
    {
        if (triage is null)
        {
            return Json(503, new ApiError
            {
                Error = "triage-not-configured",
                Reason = "the spec agent is not switched on on this server yet: the kit-anthropic secret (Anthropic__ApiKey) is not set",
            });
        }

        if (body is not { ValueKind: JsonValueKind.Object } b)
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "the body must be a JSON object" });
        }

        // Absent is nothing in hand; present must name a card, so a typo is not silently a general chat.
        string? id = null;
        if (Field(b, "behaviour") is { } named && named.ValueKind != JsonValueKind.Null)
        {
            if (Str(b, "behaviour") is not { Length: > 0 } given)
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "behaviour, when given, must name the item in hand" });
            }

            id = given;
        }

        if (Turns(b) is not { } turns)
        {
            return Json(400, new ApiError
            {
                Error = "bad-request",
                Reason = $"messages must be 1 to {MaxTriageTurns} turns of {{ from, text }}, starting and ending with the user's and taking turns, each text 1 to {MaxTriageText} characters",
            });
        }

        // BEH-SPECAGENT-1: "design": true asks the agent to lead the project's first design. BEH-CHATV2-5:
        // "v2": true is Chat v2, where the agent saves what a topic settled without being asked. Anything but
        // a boolean is refused, so a typo is not silently the ordinary chat.
        if (!Flag(b, "design", out var design) || !Flag(b, "v2", out var v2))
        {
            return Json(400, new ApiError { Error = "bad-request", Reason = "design and v2, when given, must be true or false" });
        }

        // BEH-CHATV2-5: "autoNote": true is Chat v2, whose agent saves what is agreed by itself. Anything but a
        // boolean is refused, so a typo is not silently the ordinary chat.
        var autoNote = false;
        if (Field(b, "autoNote") is { } an && an.ValueKind != JsonValueKind.Null)
        {
            if (an.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return Json(400, new ApiError { Error = "bad-request", Reason = "autoNote, when given, must be true or false" });
            }

            autoNote = an.ValueKind == JsonValueKind.True;
        }

        var spec = corpora.ReadText(app);
        if (TriageContext.BuildChat(app, id, spec, corpora.Corpora()) is not { } context)
        {
            return Json(404, new ApiError { Error = "no-such-behaviour", Reason = $"'{app}' has no behaviour {id}" });
        }

        var instructions = TriageContext.ChatInstructions;
        if (v2)
        {
            instructions += " " + TriageContext.V2Instructions;
        }

        if (autoNote)
        {
            instructions += " " + TriageContext.AutoNoteInstructions;
        }

        if (design)
        {
            instructions += " " + TriageContext.DesignInstructions;
        }

        // BEH-ARCH-3: how involved the user chose to be, from the project's primary file (group members share it).
        if (DepthDirective.Instruction(DepthOf(app)) is { Length: > 0 } depth)
        {
            instructions += " " + depth;
        }

        return Ask(context, turns, instructions, chat: true, item: id, read: ids => TriageContext.Read(spec, ids));
    }

    /// <summary>An optional boolean field of <paramref name="body"/>: false when absent or null; false overall when it is anything but a boolean.</summary>
    private static bool Flag(JsonElement body, string name, out bool value)
    {
        value = false;
        if (Field(body, name) is not { } f || f.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        value = f.ValueKind == JsonValueKind.True;
        return f.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    /// <summary>The depth chosen by the primary file of <paramref name="app"/>'s project; the default when it cannot be read.</summary>
    private string DepthOf(string app)
    {
        try
        {
            return DepthDirective.Read(corpora.ReadText(viewer.View(app).Project));
        }
        catch (Exception e) when (e is ProjectionFailedException or IOException or KeyNotFoundException)
        {
            return DepthDirective.Behaviours;
        }
    }

    /// <summary>
    /// One reply from the spec agent against today's allowance; a failed reply gives its turn back. On the
    /// Chat page (<paramref name="chat"/>) the agent may also ask for an action (BEH-CHAT-6); one on an
    /// item is dropped when no <paramref name="item"/> is in hand, as there is nothing for it to act on.
    /// </summary>
    private KitResponse Ask(string context, List<TriageTurn> turns, string? instructions, bool chat = false, string? item = null, Func<IReadOnlyList<string>, string>? read = null)
    {
        if (!TakeTriageTurn())
        {
            return Json(429, new ApiError
            {
                Error = "triage-cap-reached",
                Reason = $"today's {triageLimit} spec-agent replies are used up; the count starts again at midnight UTC",
            });
        }

        // Sync over async, as Commit does: the host has no synchronisation context to deadlock on.
        TriageReply reply;
        try
        {
            reply = triage!.ReplyAsync(context, turns, instructions, chat, read).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            // Whatever the client did not foresee is still a turn with no reply: it gives the allowance back.
            Console.Error.WriteLine($"kit: a triage turn threw {e.GetType().Name}");
            reply = new TriageReply(null, "the model could not be asked, so there is no reply; try again in a minute");
        }

        var action = chat && reply.Action is { } a && TriageAction.Kinds.Contains(a.Kind) && (item is not null || !a.ActsOnItem()) ? a : null;
        if (reply.Text is not { } text || (text.Length == 0 && action is null))
        {
            ReturnTriageTurn();
            return Json(502, new ApiError { Error = "triage-failed", Reason = reply.Failure ?? "the model gave no reply" });
        }

        // BEH-CHAT-10: options only on the Chat page, and not on a reply that also acts.
        var options = chat && action is null && reply.Options is { Count: > 0 } o ? o : null;
        return Json(200, new TriageAnswer { Reply = text, Remaining = TriageRemaining(), Action = action, Options = options, Truncated = reply.Truncated });
    }

    /// <summary>The chat, or null when it is not one: the Messages API wants the user first and last, taking turns.</summary>
    private static List<TriageTurn>? Turns(JsonElement body)
    {
        if (Field(body, "messages") is not { ValueKind: JsonValueKind.Array } messages)
        {
            return null;
        }

        var turns = new List<TriageTurn>();
        foreach (var m in messages.EnumerateArray())
        {
            var from = Str(m, "from");
            if (from is not ("user" or "agent")
                || Str(m, "text") is not { } raw
                || raw.Trim() is not { Length: > 0 and <= MaxTriageText } text)
            {
                return null;
            }

            var user = from == "user";
            if (user != (turns.Count % 2 == 0))
            {
                return null;
            }

            turns.Add(new TriageTurn(user, text));
        }

        return turns.Count is > 0 and <= MaxTriageTurns && turns[^1].FromUser ? turns : null;
    }
}
