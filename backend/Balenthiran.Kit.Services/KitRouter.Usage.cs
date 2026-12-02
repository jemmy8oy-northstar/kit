using Balenthiran.Kit.Abstractions.DataModels;
using Balenthiran.Kit.DataModels.Models;

namespace Balenthiran.Kit.Services;

/// <summary>
/// kit-ui.beh BEH-USERS-7: what a signed-in user's own runs used and cost. The owner comes from the session, never from
/// the request, so one user is never shown another's runs. Nothing is charged while no payment has been taken.
/// </summary>
public sealed partial class KitRouter
{
    /// <summary><c>Billing</c> while no payment has been taken: the cost shown is a bill to come, not a charge.</summary>
    public const string BillingNone = "none";

    /// <summary><c>GET /api/me/usage</c>: the signed-in user's own runs, and what they cost. Signed out is refused before routing.</summary>
    private KitResponse UsageRead(string? cookie)
    {
        if (MemoryOwner(cookie) is not { } me)
        {
            return Json(401, new ApiError { Error = "not-signed-in", Reason = "usage is served only to the signed-in user whose runs they are" });
        }

        var mine = agentRuns.List().Where(r => r.Owner == me).ToList();
        return Json(200, new UserUsage
        {
            Runs = mine,
            InputTokens = mine.Sum(r => r.InputTokens),
            OutputTokens = mine.Sum(r => r.OutputTokens),
            CacheWriteTokens = mine.Sum(r => r.CacheWriteTokens),
            CacheReadTokens = mine.Sum(r => r.CacheReadTokens),
            CostUsd = mine.Sum(r => r.CostUsd),
            ChargedUsd = 0m,
            Billing = BillingNone,
        });
    }
}
